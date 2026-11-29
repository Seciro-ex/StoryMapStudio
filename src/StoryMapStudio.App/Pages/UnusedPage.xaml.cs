using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Assets;
using StoryMapStudio.Core.Series;

namespace StoryMapStudio.App;

public partial class UnusedPage : UserControl, IStudioPage
{
    private readonly Studio _s = Studio.Current;
    private UnusedReport? _report;
    private string? _initFor;

    public sealed class Item : INotifyPropertyChanged
    {
        private bool _selected = true;
        public required UnusedFile File { get; init; }
        public bool Selected { get => _selected; set { _selected = value; PropertyChanged?.Invoke(this, new(nameof(Selected))); } }
        public string SizeText => File.Bytes >= 1 << 20 ? $"{File.Bytes / 1024.0 / 1024.0:F1} {L.T("МБ", "MB")}" : $"{File.Bytes / 1024.0:F0} {L.T("КБ", "KB")}";
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public UnusedPage() => InitializeComponent();

    public void OnShown()
    {
        if (_initFor == _s.CurrentMap) return;
        _initFor = _s.CurrentMap;
        // Папки по умолчанию: аддон карты, content рядом с VMF, дополнительные папки из настроек.
        var roots = new List<string>();
        if (_s.CurrentMap is { } m)
        {
            if (_s.Game is { } g) roots.Add(Path.Combine(g.AddonsDir, "sms_" + Path.GetFileNameWithoutExtension(m)));
            roots.Add(Path.Combine(Path.GetDirectoryName(m)!, "content"));
        }
        roots.AddRange(_s.Settings.ExtraContentDirs);
        Roots.Text = string.Join(Environment.NewLine, roots.Where(Directory.Exists).Distinct());

        // Карты: текущая + остальные карты серий, где она есть.
        var maps = new List<string>();
        if (_s.CurrentBsp is { } bsp) maps.Add(bsp);
        if (_s.CurrentMap is { } cur)
            foreach (var series in MapSeries.LoadAll(_s.Settings).Where(se => se.Maps.Any(x => x.Equals(cur, StringComparison.OrdinalIgnoreCase))))
                foreach (var sm in series.Maps)
                {
                    var b = sm.EndsWith(".bsp", StringComparison.OrdinalIgnoreCase) ? sm : Path.ChangeExtension(sm, ".bsp");
                    if (File.Exists(b)) maps.Add(b);
                }
        Maps.Text = string.Join(Environment.NewLine, maps.Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private static List<string> Lines(TextBox b) =>
        b.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => x.Trim('"')).ToList();

    private void AddRoot_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { InitialDirectory = _s.Game?.AddonsDir };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true) Roots.Text = (Roots.Text.TrimEnd() + Environment.NewLine + dlg.FolderName).Trim();
    }

    private void AddMap_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "BSP (*.bsp)|*.bsp", Multiselect = true, InitialDirectory = _s.Game?.MapsDir };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true)
            Maps.Text = (Maps.Text.TrimEnd() + Environment.NewLine + string.Join(Environment.NewLine, dlg.FileNames)).Trim();
    }

    public void RunFind() => Find_Click(this, new RoutedEventArgs());

    private async void Find_Click(object sender, RoutedEventArgs e)
    {
        var roots = Lines(Roots);
        var maps = Lines(Maps);
        if (roots.Count == 0)
        {
            MessageBox.Show(Window.GetWindow(this), L.T("Укажите хотя бы одну папку контента.", "Add at least one content folder."));
            return;
        }
        UnusedReport? rep = null;
        await _s.RunAsync(L.T("Поиск неиспользуемого контента", "Finding unused content"), "unused", (log, ct) =>
        {
            rep = UnusedFinder.Find(_s.RequireGame(), roots, maps, _s.Settings.ExtraContentDirs, log, ct);
            return Task.CompletedTask;
        });
        if (rep is null) return;
        _report = rep;
        Files.ItemsSource = rep.Unused.OrderBy(u => u.GamePath).Select(u => new Item { File = u }).ToList();
        SumText.Text = L.T($"Не используется: {rep.Unused.Count} из {rep.TotalFiles} файлов — {rep.UnusedBytes / 1024.0 / 1024.0:F1} МБ из {rep.TotalBytes / 1024.0 / 1024.0:F1} МБ",
            $"Unused: {rep.Unused.Count} of {rep.TotalFiles} files — {rep.UnusedBytes / 1024.0 / 1024.0:F1} MB of {rep.TotalBytes / 1024.0 / 1024.0:F1} MB");
        WarnBox.Visibility = rep.Warnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        WarnText.Text = string.Join("\n", rep.Warnings);
        Actions.IsEnabled = rep.Unused.Count > 0;
    }

    private IEnumerable<Item> Items => Files.ItemsSource as IEnumerable<Item> ?? Enumerable.Empty<Item>();

    private void All_Click(object sender, RoutedEventArgs e) { foreach (var i in Items) i.Selected = true; }
    private void None_Click(object sender, RoutedEventArgs e) { foreach (var i in Items) i.Selected = false; }

    private void Quarantine_Click(object sender, RoutedEventArgs e)
    {
        if (_report is null) return;
        var sel = Items.Where(i => i.Selected).Select(i => i.File).ToList();
        if (sel.Count == 0) return;
        UnusedFinder.MoveToQuarantine(_report, sel);
        Find_Click(sender, e);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        var sel = Items.Where(i => i.Selected).Select(i => i.File).ToList();
        if (sel.Count == 0) return;
        if (ChoiceDialog.Show(Window.GetWindow(this), L.T("Удаление", "Delete"),
                L.T($"Переместить {sel.Count} файлов ({sel.Sum(s => s.Bytes) / 1024.0 / 1024.0:F1} МБ) в Корзину?",
                    $"Move {sel.Count} files ({sel.Sum(s => s.Bytes) / 1024.0 / 1024.0:F1} MB) to the Recycle Bin?"),
                L.T("Их можно будет вернуть из Корзины.", "They can be restored from the Recycle Bin."),
                new[] { L.T("Удалить в Корзину", "Delete to Recycle Bin"), L.T("Отмена", "Cancel") }, accent: 1, glyph: "", brushKey: "WarnBrush") != 0)
            return;
        int n = 0;
        foreach (var f in sel)
        {
            try
            {
                FileSystem.DeleteFile(f.FullPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                n++;
            }
            catch (Exception ex) { AppLog.Warn("unused", $"{f.FullPath}: {ex.Message}"); }
        }
        AppLog.Info("unused", L.T($"Перемещено в Корзину: {n} файлов", $"Moved to the Recycle Bin: {n} files"));
        _s.InvalidateCaches();
        Find_Click(sender, e);
    }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (Files.SelectedItem is Item i) Studio.OpenInExplorer(i.File.FullPath);
    }

    private void SaveList_Click(object sender, RoutedEventArgs e)
    {
        if (_report is null) return;
        var dlg = new SaveFileDialog { Filter = L.T("Текст (*.txt)|*.txt", "Text (*.txt)|*.txt"), FileName = "unused_content.txt" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        var sb = new StringBuilder();
        sb.AppendLine(SumText.Text).AppendLine();
        foreach (var u in _report.Unused) sb.AppendLine($"{u.GamePath}\t{u.Bytes}\t{u.FullPath}");
        File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
    }
}

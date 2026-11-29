using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Versions;

namespace StoryMapStudio.App;

public partial class VersionsPage : UserControl, IStudioPage
{
    private readonly Studio _s = Studio.Current;

    private sealed record Item(VmfSnapshot Snap)
    {
        public string When => Snap.Time.ToString("dd.MM.yyyy  HH:mm:ss");
        public string Note => Snap.Note;
        public string Size => $"{Snap.Size / 1024.0:F0} {L.T("КБ", "KB")}";
    }

    private sealed record DiffLine(string Text, Brush Brush, FontWeight Weight);

    public VersionsPage() => InitializeComponent();

    public void OnShown() => Refresh();

    private void Refresh()
    {
        List.Items.Clear();
        Diff.Items.Clear();
        var vmf = _s.CurrentVmf;
        SaveBtn.IsEnabled = vmf is not null;
        if (vmf is null)
        {
            DiffTitle.Text = L.T("ВЕРСИИ ЕСТЬ ТОЛЬКО У VMF", "ONLY VMF FILES HAVE VERSIONS");
            return;
        }
        foreach (var v in VmfVersions.List(vmf)) List.Items.Add(new Item(v));
        DiffTitle.Text = List.Items.Count == 0 ? L.T("ВЕРСИЙ ПОКА НЕТ — НАЖМИТЕ «СОХРАНИТЬ»", "NO VERSIONS YET — PRESS “SAVE”") : L.T("РАЗНИЦА", "DIFFERENCES");
        if (List.Items.Count > 0) List.SelectedIndex = 0;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_s.CurrentVmf is not { } vmf) return;
        var snap = VmfVersions.Save(vmf, Note.Text.Trim().Length > 0 ? Note.Text.Trim() : L.T("сохранено вручную", "saved manually"));
        if (snap is null) MessageBox.Show(Window.GetWindow(this), L.T("Карта не менялась с последней версии.", "The map has not changed since the last version."));
        Note.Clear();
        Refresh();
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e) => CompareCurrent_Click(sender, e);

    private void CompareCurrent_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is Item it && _s.CurrentVmf is { } vmf)
            Show(it.Snap.Path, vmf, L.T($"ВЕРСИЯ {it.When}  →  ТЕКУЩИЙ ФАЙЛ", $"VERSION {it.When}  →  CURRENT FILE"));
    }

    private void ComparePrev_Click(object sender, RoutedEventArgs e)
    {
        int i = List.SelectedIndex;
        if (i < 0 || i + 1 >= List.Items.Count) return;
        var cur = (Item)List.Items[i];
        var prev = (Item)List.Items[i + 1];
        Show(prev.Snap.Path, cur.Snap.Path, $"{prev.When}  →  {cur.When}");
    }

    private void Show(string a, string b, string title)
    {
        Diff.Items.Clear();
        DiffTitle.Text = title;
        try
        {
            var d = VmfDiff.Compare(a, b);
            var plus = (Brush)FindResource("OkBrush");
            var minus = (Brush)FindResource("ErrorBrush");
            var warn = (Brush)FindResource("WarnBrush");
            var text = (Brush)FindResource("Text");
            var dim = (Brush)FindResource("TextDim");
            if (d.IsEmpty)
            {
                Diff.Items.Add(new DiffLine(L.T("Изменений нет.", "No changes."), dim, FontWeights.Normal));
                return;
            }
            Diff.Items.Add(new DiffLine(L.T("Браши мира: ", "World brushes: ") + $"{d.OldWorldBrushes} → {d.NewWorldBrushes}   (+{d.BrushesAdded}  −{d.BrushesRemoved})", text, FontWeights.SemiBold));
            void Section(string t, List<VmfDiff.EntityChange> list, Brush b)
            {
                if (list.Count == 0) return;
                Diff.Items.Add(new DiffLine("", dim, FontWeights.Normal));
                Diff.Items.Add(new DiffLine($"{t} ({list.Count})", b, FontWeights.SemiBold));
                foreach (var c in list.OrderBy(c => c.ClassName).ThenBy(c => c.Name))
                {
                    Diff.Items.Add(new DiffLine($"  {c.ClassName}  «{c.Name ?? L.T("без имени", "unnamed")}»  #{c.Id}", text, FontWeights.Normal));
                    foreach (var line in c.Details.Take(30))
                        Diff.Items.Add(new DiffLine("      " + line,
                            line.StartsWith('+') ? plus : line.StartsWith('−') ? minus : dim, FontWeights.Normal));
                }
            }
            Section(L.T("Добавлено", "Added"), d.Added, plus);
            Section(L.T("Удалено", "Removed"), d.Removed, minus);
            Section(L.T("Изменено", "Changed"), d.Changed, warn);
        }
        catch (Exception ex)
        {
            Diff.Items.Add(new DiffLine(L.T("Не удалось сравнить: ", "Comparison failed: ") + ex.Message, (Brush)FindResource("ErrorBrush"), FontWeights.Normal));
        }
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not Item it || _s.CurrentVmf is not { } vmf) return;
        var hammerWarn = Core.Scenes.VmfBuilder.IsHammerRunning()
            ? L.T("\n\nHammer сейчас открыт: если в нём открыта эта карта, закройте её без сохранения, иначе Hammer перезапишет файл.",
                "\n\nHammer is running: if this map is open there, close it without saving, otherwise Hammer will overwrite the file.")
            : "";
        if (MessageBox.Show(Window.GetWindow(this),
                L.T($"Вернуть {Path.GetFileName(vmf)} к версии от {it.When}?\nТекущее состояние тоже сохранится как версия.",
                    $"Restore {Path.GetFileName(vmf)} to the version from {it.When}?\nThe current state will also be saved as a version.") + hammerWarn,
                L.T("Восстановление", "Restore"), MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        VmfVersions.Restore(vmf, it.Snap);
        Refresh();
    }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is Item it) Studio.OpenInExplorer(it.Snap.Path);
    }
}

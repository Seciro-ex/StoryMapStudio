using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Logic;
using StoryMapStudio.Core.Release;
using StoryMapStudio.Core.Series;

namespace StoryMapStudio.App;

public partial class SeriesPage : UserControl, IStudioPage
{
    private readonly Studio _s = Studio.Current;
    private List<MapSeries> _all = new();
    private MapSeries? _cur;
    private bool _loading;

    private sealed record MapRow(int Number, string Name, string Path, string Status, Brush StatusBrush);
    private sealed record LinkRow(string Glyph, Brush Brush, string Title, string Detail);

    public SeriesPage() => InitializeComponent();

    private Brush R(string k) => (Brush)FindResource(k);

    public void OnShown() => Reload(_cur?.Name);

    private void Reload(string? select)
    {
        _all = MapSeries.LoadAll(_s.Settings);
        SeriesList.ItemsSource = _all;
        SeriesList.SelectedItem = _all.FirstOrDefault(s => s.Name == select) ?? _all.FirstOrDefault();
        if (SeriesList.SelectedItem is null) Show(null);
    }

    private void SeriesList_SelectionChanged(object sender, SelectionChangedEventArgs e) => Show(SeriesList.SelectedItem as MapSeries);

    private void Show(MapSeries? s)
    {
        _cur = s;
        Editor.IsEnabled = RightPane.IsEnabled = s is not null;
        _loading = true;
        SName.Text = s?.Name ?? "";
        STitle.Text = s?.AddonTitle ?? "";
        STag.SelectedItem = STag.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Content == (s?.Tag ?? "scenic")) ?? STag.Items[0];
        _loading = false;
        Links.ItemsSource = null;
        LinksHint.Visibility = Visibility.Visible;
        BuildResult.Text = "";
        RefreshMaps();
    }

    private void RefreshMaps()
    {
        if (_cur is null) { MapList.ItemsSource = null; return; }
        MapList.ItemsSource = _cur.Maps.Select((p, i) =>
        {
            string status;
            Brush b;
            if (!File.Exists(p)) { status = L.T("✖ файл не найден: ", "✖ file not found: ") + p; b = R("ErrorBrush"); }
            else if (p.EndsWith(".vmf", StringComparison.OrdinalIgnoreCase) && !File.Exists(Path.ChangeExtension(p, ".bsp")))
            { status = L.T("VMF, ещё не скомпилирована", "VMF, not compiled yet"); b = R("WarnBrush"); }
            else { status = p; b = R("TextFaint"); }
            return new MapRow(i + 1, MapSeries.MapName(p), p, status, b);
        }).ToList();
    }

    private void SaveCur(string? oldName = null)
    {
        if (_cur is null) return;
        _cur.Save(_s.Settings, oldName);
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        var name = "my_story";
        for (int i = 2; _all.Any(s => s.Name == name); i++) name = "my_story" + i;
        var s = new MapSeries { Name = name };
        if (_s.CurrentMap is { } m) s.Maps.Add(m);
        s.Save(_s.Settings);
        AppLog.Info("series", L.T("Создана серия ", "Series created: ") + name);
        Reload(name);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_cur is null) return;
        if (ChoiceDialog.Show(Window.GetWindow(this), L.T("Серия карт", "Map series"),
                L.T($"Удалить серию «{_cur.Name}»? Сами карты не удаляются.", $"Delete series “{_cur.Name}”? The maps themselves stay."),
                null, new[] { L.T("Удалить", "Delete"), L.T("Отмена", "Cancel") }, accent: 1) != 0) return;
        _cur.Delete(_s.Settings);
        Reload(null);
    }

    private void Fields_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_cur is null || _loading) return;
        var old = _cur.Name;
        var name = new string(SName.Text.Trim().Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' ? c : '_').ToArray());
        if (name.Length == 0) name = old;
        _cur.Name = name;
        _cur.AddonTitle = string.IsNullOrWhiteSpace(STitle.Text) ? null : STitle.Text.Trim();
        SaveCur(old);
        if (old != name) Reload(name);
    }

    private void STag_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_cur is null || _loading || STag.SelectedItem is not ComboBoxItem i) return;
        _cur.Tag = (string)i.Content;
        SaveCur();
    }

    private void AddCurrent_Click(object sender, RoutedEventArgs e)
    {
        if (_cur is null || _s.CurrentMap is not { } m || _cur.Maps.Contains(m, StringComparer.OrdinalIgnoreCase)) return;
        _cur.Maps.Add(m);
        SaveCur();
        RefreshMaps();
    }

    private void AddFile_Click(object sender, RoutedEventArgs e)
    {
        if (_cur is null) return;
        var dlg = new OpenFileDialog { Filter = L.T("Карты (*.vmf;*.bsp)|*.vmf;*.bsp", "Maps (*.vmf;*.bsp)|*.vmf;*.bsp"), Multiselect = true };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        foreach (var f in dlg.FileNames.Where(f => !_cur.Maps.Contains(f, StringComparer.OrdinalIgnoreCase))) _cur.Maps.Add(f);
        SaveCur();
        RefreshMaps();
    }

    private void Move(int d)
    {
        if (_cur is null || MapList.SelectedIndex is var i && (i < 0 || i + d < 0 || i + d >= _cur.Maps.Count)) return;
        (_cur.Maps[i], _cur.Maps[i + d]) = (_cur.Maps[i + d], _cur.Maps[i]);
        SaveCur();
        RefreshMaps();
        MapList.SelectedIndex = i + d;
    }

    private void Up_Click(object sender, RoutedEventArgs e) => Move(-1);
    private void Down_Click(object sender, RoutedEventArgs e) => Move(1);

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (_cur is null || MapList.SelectedItem is not MapRow r) return;
        _cur.Maps.RemoveAt(r.Number - 1);
        SaveCur();
        RefreshMaps();
    }

    private void MakeCurrent_Click(object sender, RoutedEventArgs e)
    {
        if (MapList.SelectedItem is MapRow r && File.Exists(r.Path)) _s.CurrentMap = r.Path;
    }

    private async void Check_Click(object sender, RoutedEventArgs e)
    {
        if (_cur is null) return;
        SeriesReport? rep = null;
        var series = _cur;
        await _s.RunAsync(L.T("Проверка переходов серии", "Checking series transitions"), "series", (log, ct) =>
        {
            rep = SeriesTools.Check(series, ct);
            return Task.CompletedTask;
        });
        if (rep is null) return;
        var rows = new List<LinkRow>();
        foreach (var l in rep.Links)
        {
            bool ok = l.ToIndex >= 0 && (l.Kind == LinkKind.Command || (l.LandmarkInFrom && l.LandmarkInTo));
            var detail = l.Kind == LinkKind.Command
                ? L.T("командой: ", "by command: ") + l.Via
                : $"trigger_changelevel «{l.Via}», landmark «{l.Landmark ?? "—"}»" +
                  (l.Landmark is null ? "" : $" ({L.T("здесь", "here")} {(l.LandmarkInFrom ? "✔" : "✖")}, {L.T("там", "there")} {(l.LandmarkInTo ? "✔" : "✖")})");
            rows.Add(new LinkRow(ok ? "" : "", ok ? R("OkBrush") : R("WarnBrush"), $"{l.FromMap}  →  {l.ToMap}", detail));
        }
        foreach (var i in rep.Issues.Where(i => i.Severity != IssueSeverity.Info || rep.Links.Count == 0))
            rows.Add(new LinkRow(i.Severity == IssueSeverity.Error ? "" : i.Severity == IssueSeverity.Warning ? "" : "",
                i.Severity == IssueSeverity.Error ? R("ErrorBrush") : i.Severity == IssueSeverity.Warning ? R("WarnBrush") : R("InfoBrush"),
                i.Map, i.Message));
        if (rows.Count == 0) rows.Add(new LinkRow("", R("InfoBrush"), L.T("Переходов не найдено", "No transitions found"),
            L.T("Добавьте trigger_changelevel (шаблон «Смена уровня») и info_landmark с одинаковым именем на обеих картах.",
                "Add a trigger_changelevel (the “Level change” template) and an info_landmark with the same name on both maps.")));
        Links.ItemsSource = rows;
        LinksHint.Visibility = Visibility.Collapsed;
    }

    private async void Build_Click(object sender, RoutedEventArgs e)
    {
        if (_cur is null || _cur.Maps.Count == 0) return;
        var series = _cur;
        // Сначала проверка переходов: при ошибках спрашиваем, продолжать ли.
        SeriesReport? rep = null;
        await _s.RunAsync(L.T("Проверка переходов серии", "Checking series transitions"), "series", (log, ct) =>
        {
            rep = SeriesTools.Check(series, ct);
            return Task.CompletedTask;
        });
        if (rep is null) return;
        if (rep.Errors > 0 && ChoiceDialog.Show(Window.GetWindow(this), L.T("Серия карт", "Map series"),
                L.T($"В переходах ошибок: {rep.Errors}. Собрать всё равно?", $"Transitions have {rep.Errors} errors. Build anyway?"),
                string.Join("\n", rep.Issues.Where(i => i.Severity == IssueSeverity.Error).Select(i => $"• {i.Map}: {i.Message}")),
                new[] { L.T("Собрать", "Build"), L.T("Отмена", "Cancel") }, accent: 1, glyph: "", brushKey: "WarnBrush") != 0)
            return;

        var profile = Profile.SelectedIndex switch { 0 => CompileProfile.Fast, 2 => CompileProfile.Final, 3 => CompileProfile.None, _ => CompileProfile.Normal };
        var o = new SeriesTools.BuildOptions(profile, Cubemaps.IsChecked == true, Install.IsChecked == true, Gma.IsChecked == true);
        string? gma = null;
        bool ok = await _s.RunAsync(L.T("Сборка серии ", "Building series ") + series.Name, "series", async (log, ct) =>
            gma = await SeriesTools.BuildAsync(series, o, _s.Settings, _s.RequireGame(), log, ct));
        if (!ok) return;
        BuildResult.Text = L.T($"Готово: {series.Maps.Count} карт", $"Done: {series.Maps.Count} maps") + (gma is null ? "" : "\n" + gma);
        RefreshMaps();
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        if (_cur is null) return;
        var dir = Path.Combine(MapSeries.Dir(_s.Settings), _cur.Name);
        Studio.OpenInExplorer(Directory.Exists(dir) ? dir : MapSeries.Dir(_s.Settings));
    }
}

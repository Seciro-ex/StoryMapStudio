using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Scenes;

namespace StoryMapStudio.App;

public partial class ScenesPage : UserControl, IStudioPage
{
    private readonly Studio _s = Studio.Current;
    private readonly Dictionary<string, TextBox> _paramBoxes = new();
    private StoryScript _script = new();
    private string? _scriptFor;
    private Dialogue? _dialogue;
    private ObservableCollection<DialogueLine> _lines = new();


    public ScenesPage()
    {
        InitializeComponent();
        Templates.ItemsSource = SceneTemplates.All;
        Templates.SelectedIndex = 0;
    }

    public void OnShown()
    {
        var vmf = _s.CurrentVmf;
        Subtitle.Text = vmf is null
            ? L.T("Откройте VMF (вверху окна): шаблоны и диалоги вставляются в исходник карты. Префаб можно сохранить и без него.",
                "Open a VMF (top of the window): templates and dialogues are inserted into the map source. A prefab can be saved without one.")
            : L.T($"Карта: {Path.GetFileName(vmf)}. Перед каждой вставкой сохраняется версия — её можно откатить на странице «Версии».",
                $"Map: {Path.GetFileName(vmf)}. A version is saved before every insertion — roll back on the Versions page.");
        IntoVmf.IsEnabled = vmf is not null;
        if (vmf is null) AsPrefab.IsChecked = true;
        if (vmf != _scriptFor) LoadScript();
    }

    // ============================================================ шаблоны

    private SceneTemplate? Selected => Templates.SelectedItem as SceneTemplate;

    private void Templates_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Selected is not { } t) return;
        TplTitle.Text = t.Title;
        TplDesc.Text = t.Description;
        UsageBox.Visibility = Visibility.Collapsed;
        ParamGrid.Children.Clear();
        ParamGrid.RowDefinitions.Clear();
        _paramBoxes.Clear();
        var all = new List<TemplateParam>
        {
            new("__name", L.T("Префикс имён", "Name prefix"), t.Id,
                L.T("Все сущности получат имена вида префикс_start, префикс_door…", "All entities get names like prefix_start, prefix_door…")),
            new("__origin", L.T("Точка вставки (X Y Z)", "Insertion point (X Y Z)"), "0 0 0", ""),
        };
        all.AddRange(t.Params);
        foreach (var p in all)
        {
            ParamGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = p.Label, Style = (Style)FindResource("FieldLabel"), ToolTip = p.Hint.Length > 0 ? p.Hint : null };
            var box = new TextBox { Text = p.Default, Margin = new Thickness(0, 3, 0, 3), ToolTip = p.Hint.Length > 0 ? p.Hint : null };
            Grid.SetRow(label, ParamGrid.RowDefinitions.Count - 1);
            Grid.SetRow(box, ParamGrid.RowDefinitions.Count - 1);
            Grid.SetColumn(box, 1);
            ParamGrid.Children.Add(label);
            ParamGrid.Children.Add(box);
            _paramBoxes[p.Key] = box;
        }
    }

    private void CreateTemplate_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } t) return;
        try
        {
            var name = _paramBoxes["__name"].Text.Trim();
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[A-Za-z0-9_]+$"))
                throw new FormatException(L.T("Префикс: только латиница, цифры и _.", "Prefix: latin letters, digits and _ only."));
            var origin = Vec3.Parse(_paramBoxes["__origin"].Text);
            var p = _paramBoxes.Where(kv => !kv.Key.StartsWith("__")).ToDictionary(kv => kv.Key, kv => kv.Value.Text.Trim());
            var ents = t.Build(name, origin, p);
            AppLog.Info("scenes", L.T($"Шаблон «{t.Title}»: {name} в ({origin}), сущностей {ents.Count}",
                $"Template “{t.Title}”: {name} at ({origin}), {ents.Count} entities"));
            if (!Insert(ents, L.T($"шаблон «{t.Title}» ({name})", $"template “{t.Title}” ({name})"), name)) return;
            UsageBox.Visibility = Visibility.Visible;
            UsageText.Text = L.T($"Готово: {ents.Count} сущностей", $"Done: {ents.Count} entities") +
                             $" ({string.Join(", ", ents.Select(x => x.Name).Where(n => n is not null).Take(8))}).\n{t.Usage}";
        }
        catch (Exception ex)
        {
            AppLog.Error("scenes", L.T("Шаблон: ", "Template: ") + ex.Message, ex);
            MessageBox.Show(Window.GetWindow(this), ex.Message, L.T("Шаблон", "Template"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Вставка в VMF или сохранение префаба — по выбранному режиму.</summary>
    private bool Insert(List<VmfEntity> ents, string note, string fileHint, bool? toVmf = null)
    {
        var owner = Window.GetWindow(this);
        if ((toVmf ?? IntoVmf.IsChecked == true) && _s.CurrentVmf is { } vmf)
        {
            if (VmfBuilder.IsHammerRunning() && MessageBox.Show(owner,
                    L.T("Hammer сейчас открыт. Если в нём открыта эта карта, вставленное пропадёт, когда Hammer сохранит её.\n\n" +
                        "Закройте карту в Hammer (можно сохранить) и нажмите «ОК». После вставки откройте карту заново.",
                        "Hammer is running. If this map is open there, the inserted entities will be lost when Hammer saves it.\n\n" +
                        "Close the map in Hammer (saving is fine) and press OK. Reopen the map after the insertion."),
                    L.T("Hammer открыт", "Hammer is open"), MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
                return false;
            VmfBuilder.InsertIntoVmf(vmf, ents, note);
            return true;
        }
        var dlg = new SaveFileDialog
        {
            Filter = "VMF (*.vmf)|*.vmf", FileName = fileHint + "_prefab.vmf",
            InitialDirectory = _s.CurrentVmf is { } v ? Path.GetDirectoryName(v) : null,
        };
        if (dlg.ShowDialog(owner) != true) return false;
        VmfBuilder.WritePrefab(dlg.FileName, ents);
        return true;
    }

    private void OpenHammer_Click(object sender, RoutedEventArgs e)
    {
        try { _s.OpenHammer(_s.CurrentVmf); }
        catch (Exception ex) { MessageBox.Show(Window.GetWindow(this), ex.Message); }
    }

    // ============================================================ сценарий

    private void LoadScript()
    {
        _scriptFor = _s.CurrentVmf;
        try { _script = _scriptFor is null ? new StoryScript() : StoryScript.Load(_scriptFor); }
        catch (Exception ex)
        {
            AppLog.Error("script", L.T("Не удалось прочитать сценарий: ", "Cannot read the script: ") + ex.Message, ex);
            _script = new StoryScript();
        }
        RefreshDialogues();
    }

    private void RefreshDialogues(Dialogue? select = null)
    {
        Dialogues.ItemsSource = null;
        Dialogues.ItemsSource = _script.Dialogues;
        Dialogues.SelectedItem = select ?? _script.Dialogues.FirstOrDefault();
        DialogueEditor.IsEnabled = Dialogues.SelectedItem is not null;
        if (Dialogues.SelectedItem is null) ShowDialogue(null);
    }

    private void Dialogues_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        SyncLines();
        ShowDialogue(Dialogues.SelectedItem as Dialogue);
    }

    private void ShowDialogue(Dialogue? d)
    {
        _dialogue = d;
        DialogueEditor.IsEnabled = d is not null;
        IssuesBox.Visibility = Visibility.Collapsed;
        if (d is null)
        {
            _lines = new();
            Lines.ItemsSource = _lines;
            DName.Text = DOrigin.Text = DTextY.Text = "";
            DTotal.Text = "";
            return;
        }
        DName.Text = d.Name;
        DOrigin.Text = d.Origin;
        DTextY.Text = d.TextY.ToString(CultureInfo.InvariantCulture);
        _lines = new ObservableCollection<DialogueLine>(d.Lines);
        _lines.CollectionChanged += (_, _) => { SyncLines(); UpdateTotal(); };
        Lines.ItemsSource = _lines;
        UpdateTotal();
    }

    private void SyncLines()
    {
        if (_dialogue is not null) _dialogue.Lines = _lines.ToList();
    }

    private void UpdateTotal()
    {
        double t = _lines.Sum(l => Math.Max(0, l.Pause) + Math.Max(0.1, l.Duration));
        DTotal.Text = L.T($"{_lines.Count} реплик • {t:0.#} с • запуск: {_dialogue?.Name}_start → Trigger",
            $"{_lines.Count} lines • {t:0.#} s • start: {_dialogue?.Name}_start → Trigger");
    }

    private void DialogueFields_Changed(object sender, RoutedEventArgs e)
    {
        if (_dialogue is null) return;
        _dialogue.Name = DName.Text.Trim();
        _dialogue.Origin = DOrigin.Text.Trim();
        if (double.TryParse(DTextY.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
            _dialogue.TextY = Math.Clamp(y, 0, 1);
        var sel = _dialogue;
        RefreshDialogues(sel);
    }

    private void Lines_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e) =>
        Dispatcher.BeginInvoke(() => { SyncLines(); UpdateTotal(); });

    private void AddDialogue_Click(object sender, RoutedEventArgs e)
    {
        var d = new Dialogue { Name = $"dialogue{_script.Dialogues.Count + 1}" };
        d.Lines.Add(new DialogueLine { Speaker = L.T("Персонаж", "Character"), Text = L.T("Первая реплика", "First line"), Duration = 3 });
        _script.Dialogues.Add(d);
        RefreshDialogues(d);
    }

    private void RemoveDialogue_Click(object sender, RoutedEventArgs e)
    {
        if (Dialogues.SelectedItem is not Dialogue d) return;
        if (MessageBox.Show(Window.GetWindow(this), L.T($"Удалить диалог «{d.Name}» из сценария? Уже вставленные в карту сущности останутся.",
                    $"Delete dialogue “{d.Name}” from the script? Entities already inserted into the map stay."),
                L.T("Сценарий", "Script"), MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        _script.Dialogues.Remove(d);
        RefreshDialogues();
    }

    private void AddLine_Click(object sender, RoutedEventArgs e)
    {
        var last = _lines.LastOrDefault();
        var line = new DialogueLine { Speaker = last?.Speaker ?? "", Color = last?.Color ?? "255 255 255", Duration = 3 };
        int at = Lines.SelectedIndex >= 0 ? Lines.SelectedIndex + 1 : _lines.Count;
        _lines.Insert(at, line);
        Lines.SelectedItem = line;
    }

    private void RemoveLine_Click(object sender, RoutedEventArgs e)
    {
        if (Lines.SelectedItem is DialogueLine l) _lines.Remove(l);
    }

    private void Up_Click(object sender, RoutedEventArgs e) => Move(-1);
    private void Down_Click(object sender, RoutedEventArgs e) => Move(1);

    private void Move(int d)
    {
        int i = Lines.SelectedIndex;
        if (i < 0 || i + d < 0 || i + d >= _lines.Count) return;
        _lines.Move(i, i + d);
        Lines.SelectedIndex = i + d;
    }

    private async void DurationFromSound_Click(object sender, RoutedEventArgs e)
    {
        var lines = _lines.Where(l => l.Sound.Length > 0).ToList();
        if (lines.Count == 0) return;
        int updated = 0;
        await _s.RunAsync(L.T("Длительность реплик по звукам", "Line durations from sounds"), "script", (log, ct) =>
        {
            var idx = _s.GetIndex();
            foreach (var l in lines)
            {
                var data = idx.ReadBytes("sound/" + l.Sound.Replace('\\', '/').TrimStart('/'));
                if (data is null) { log(L.T("! не найден: ", "! not found: ") + l.Sound); continue; }
                if (StoryScript.WavDuration(data) is { } sec)
                {
                    Dispatcher.Invoke(() => l.Duration = Math.Round(sec + 0.3, 1));
                    updated++;
                }
                else log(L.T("! длительность не определить (не WAV): ", "! cannot get the duration (not a WAV): ") + l.Sound);
            }
            log(L.T($"Обновлено реплик: {updated}", $"Lines updated: {updated}"));
            return Task.CompletedTask;
        });
        Lines.Items.Refresh();
        UpdateTotal();
    }

    private async void PlaySound_Click(object sender, RoutedEventArgs e)
    {
        if (Lines.SelectedItem is not DialogueLine { Sound.Length: > 0 } l) return;
        byte[]? data = null;
        var path = "sound/" + l.Sound.Replace('\\', '/').TrimStart('/');
        await _s.RunAsync(L.T("Загрузка звука", "Loading sound"), "script", (log, ct) =>
        {
            data = _s.GetIndex().ReadBytes(path) ?? throw new FileNotFoundException(L.T("Звук не найден: ", "Sound not found: ") + l.Sound);
            return Task.CompletedTask;
        });
        if (data is not null) AudioPreview.Play(path, data);
    }

    private void StopSound_Click(object sender, RoutedEventArgs e) => AudioPreview.Stop();

    private void ImportCsv_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "CSV (*.csv;*.txt)|*.csv;*.txt" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        var lines = StoryScript.FromCsv(File.ReadAllText(dlg.FileName, Encoding.UTF8));
        if (_lines.Count > 0 && MessageBox.Show(Window.GetWindow(this),
                L.T($"Заменить {_lines.Count} реплик на {lines.Count} из файла?", $"Replace {_lines.Count} lines with {lines.Count} from the file?"),
                L.T("Импорт", "Import"), MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        _lines.Clear();
        foreach (var l in lines) _lines.Add(l);
        AppLog.Info("script", L.T($"Импортировано реплик: {lines.Count} из {dlg.FileName}", $"Imported {lines.Count} lines from {dlg.FileName}"));
    }

    private void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        if (_dialogue is null) return;
        SyncLines();
        var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = _dialogue.Name + ".csv" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        // BOM нужен, чтобы Excel открыл кириллицу правильно.
        File.WriteAllText(dlg.FileName, StoryScript.ToCsv(_dialogue), new UTF8Encoding(true));
        AppLog.Info("script", L.T("Экспорт: ", "Exported: ") + dlg.FileName);
    }

    private async Task<bool> ValidateAsync()
    {
        if (_dialogue is null) return false;
        SyncLines();
        List<StoryScript.ScriptIssue>? issues = null;
        var d = _dialogue;
        await _s.RunAsync(L.T("Проверка диалога", "Validating dialogue"), "script", (log, ct) =>
        {
            issues = StoryScript.Validate(d, _s.Game is null ? null : _s.GetIndex());
            return Task.CompletedTask;
        });
        if (issues is null) return false;
        IssuesBox.Visibility = issues.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        IssuesText.Text = string.Join("\n", issues.Select(i => (i.Line > 0 ? L.T($"Реплика {i.Line}: ", $"Line {i.Line}: ") : "") + i.Message));
        foreach (var i in issues) AppLog.Warn("script", L.T($"{d.Name}, реплика {i.Line}: {i.Message}", $"{d.Name}, line {i.Line}: {i.Message}"));
        return issues.All(i => i.Line != 0); // «реплика 0» — ошибка в имени диалога
    }

    private async void Validate_Click(object sender, RoutedEventArgs e)
    {
        await ValidateAsync();
        if (IssuesBox.Visibility != Visibility.Visible)
            AppLog.Info("script", L.T($"Диалог {_dialogue?.Name}: замечаний нет", $"Dialogue {_dialogue?.Name}: no issues"));
    }

    private void SaveScript_Click(object sender, RoutedEventArgs e)
    {
        SyncLines();
        if (_s.CurrentVmf is not { } vmf)
        {
            MessageBox.Show(Window.GetWindow(this), L.T("Сценарий хранится рядом с VMF — откройте VMF вверху окна.",
                "The script is stored next to the VMF — open a VMF at the top of the window."));
            return;
        }
        _script.Save(vmf);
    }

    private async void InsertDialogue_Click(object sender, RoutedEventArgs e) => await InsertDialogue(prefab: false);
    private async void PrefabDialogue_Click(object sender, RoutedEventArgs e) => await InsertDialogue(prefab: true);

    private async Task InsertDialogue(bool prefab)
    {
        if (_dialogue is null) return;
        if (!await ValidateAsync())
        {
            MessageBox.Show(Window.GetWindow(this), L.T("Исправьте имя диалога (латиница, цифры, _).", "Fix the dialogue name (latin letters, digits, _)."));
            return;
        }
        try
        {
            var ents = StoryScript.Build(_dialogue);
            if (!prefab && _s.CurrentVmf is null) prefab = true;
            if (Insert(ents, L.T("диалог ", "dialogue ") + _dialogue.Name, _dialogue.Name, toVmf: !prefab) && _s.CurrentVmf is { } vmf)
                _script.Save(vmf);
        }
        catch (Exception ex)
        {
            AppLog.Error("script", L.T("Диалог: ", "Dialogue: ") + ex.Message, ex);
            MessageBox.Show(Window.GetWindow(this), ex.Message, L.T("Диалог", "Dialogue"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}

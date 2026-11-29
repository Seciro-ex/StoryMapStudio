using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Game;
using StoryMapStudio.Core.Tools;
using StoryMapStudio.Core.Workshop;

namespace StoryMapStudio.App;

/// <summary>Мастер первого запуска: язык → Garry's Mod → инструменты → папки → итог.</summary>
public partial class SetupWizard : Window
{
    private readonly Studio _s = Studio.Current;
    private const int Steps = 5;
    private int _step;
    private bool _restart;
    private bool _finished;
    private bool _loadingLang;

    private sealed record StepItem(string Mark, string Title, Brush CircleBrush, Brush TextBrush, FontWeight Weight);
    private sealed record Chip(string Text, Brush Brush);
    private sealed record SummaryItem(string Glyph, Brush Brush, string Title, string Detail);
    private sealed record LangItem(string Code, string Name);

    private SetupWizard(int step)
    {
        InitializeComponent();
        _step = step;
        _loadingLang = true;
        foreach (var (code, name) in L.Languages) LangBox.Items.Add(new LangItem(code, name));
        LangBox.SelectedItem = LangBox.Items.Cast<LangItem>().First(i => i.Code == L.Lang);
        _loadingLang = false;

        var st = _s.Settings;
        Gmod.Text = st.GmodRoot ?? _s.Game?.Root ?? GameInstall.Detect()?.Root ?? "";
        Library.Text = SuggestLibrary(st.LibraryDir);
        ExtraDirs.Text = string.Join(Environment.NewLine, st.ExtraContentDirs);
        Closing += (_, e) =>
        {
            // Закрытие крестиком = «пропустить»: настройки, выбранные по пути, всё равно сохраняем.
            if (!_restart && !_finished) Save(markCompleted: true);
        };
        ShowStep();
    }

    /// <summary>Показывает мастер (модально). После него применяет язык и при желании открывает руководство.</summary>
    public static void Run(Window? owner)
    {
        var startLang = L.Lang;
        int step = 0;
        SetupWizard w;
        do
        {
            w = new SetupWizard(step);
            if (owner is { IsVisible: true }) w.Owner = owner;
            else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            AppLog.Info("ui", L.T("Мастер настройки", "Setup wizard"));
            w.ShowDialog();
            step = w._step;
        } while (w._restart);

        bool guide = w._finished && w.OpenGuide.IsChecked == true;
        if (L.Lang != startLang) MainWindow.SwitchLanguage(L.Lang);
        if (guide && Application.Current.MainWindow is MainWindow mw) mw.Show("NavGuide");
    }

    /// <summary>Отладка интерфейса: открыть мастер на шаге step, сохранить снимок в file и закрыть без сохранения настроек.</summary>
    public static async Task SnapshotAsync(Window owner, int step, string file)
    {
        var w = new SetupWizard(step) { Owner = owner, _restart = true }; // _restart — чтобы закрытие не сохраняло настройки
        w.Show();
        await Task.Delay(1500);
        await w.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)w.ActualWidth, (int)w.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(w);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using (var fs = File.Create(file)) enc.Save(fs);
        w.Close();
    }

    /// <summary>Если библиотека указывает на папку с исходниками программы — предлагаем отдельную.</summary>
    private static string SuggestLibrary(string current)
    {
        bool inSources = Directory.Exists(current) && Directory.EnumerateFiles(current, "*.sln").Any();
        return inSources
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "StoryMapStudio Library")
            : current;
    }

    // ------------------------------------------------------------ навигация

    private string[] StepTitles =>
    [
        L.T("Добро пожаловать", "Welcome"),
        "Garry's Mod",
        L.T("Инструменты", "Tools"),
        L.T("Папки", "Folders"),
        L.T("Готово", "Done"),
    ];

    private void ShowStep()
    {
        for (int i = 0; i < Steps; i++) ((FrameworkElement)FindName("Step" + i)).Visibility = i == _step ? Visibility.Visible : Visibility.Collapsed;
        var accent = (Brush)FindResource("Accent");
        var ok = (Brush)FindResource("OkBrush");
        var dim = (Brush)FindResource("Bg3");
        StepList.ItemsSource = StepTitles.Select((t, i) => new StepItem(
            i < _step ? "✓" : (i + 1).ToString(), t,
            i < _step ? ok : i == _step ? accent : dim,
            i == _step ? (Brush)FindResource("Text") : (Brush)FindResource("TextDim"),
            i == _step ? FontWeights.SemiBold : FontWeights.Normal)).ToList();
        BackBtn.Visibility = _step == 0 ? Visibility.Hidden : Visibility.Visible;
        NextBtn.Content = _step == Steps - 1 ? L.T("Начать работу", "Get started") : L.T("Далее →", "Next →");
        switch (_step)
        {
            case 1: UpdateGmodState(); break;
            case 2: BuildToolCards(); break;
            case 3: UpdateLibraryHint(); break;
            case 4: BuildSummary(); break;
        }
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_step == 1 && !new GameInstall(Gmod.Text.Trim()).IsValid &&
            ChoiceDialog.Show(this, "Garry's Mod",
                L.T("В этой папке не найден Garry's Mod. Без него не будут работать компиляция, Hammer и проверка логики.",
                    "Garry's Mod was not found in this folder. Compiling, Hammer and logic checks will not work without it."),
                null, new[] { L.T("Указать папку", "Choose folder"), L.T("Продолжить без него", "Continue without it") },
                accent: 0, glyph: "", brushKey: "WarnBrush") != 1)
            return;
        if (_step == 1) ApplyGmod();
        if (_step == 3) ApplyFolders();
        if (_step == Steps - 1)
        {
            Save(markCompleted: true);
            _finished = true;
            Close();
            return;
        }
        _step++;
        ShowStep();
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (_step == 1) ApplyGmod();
        if (_step == 3) ApplyFolders();
        _step = Math.Max(0, _step - 1);
        ShowStep();
    }

    private void Skip_Click(object sender, RoutedEventArgs e) => Close();

    private void Save(bool markCompleted)
    {
        if (_step >= 1) ApplyGmod();
        if (_step >= 3) ApplyFolders();
        _s.Settings.SetupCompleted = markCompleted || _s.Settings.SetupCompleted;
        _s.SaveSettings(_s.Settings);
        AppLog.Info("ui", L.T("Мастер настройки завершён", "Setup wizard finished"));
    }

    // ------------------------------------------------------------ 0. язык

    private void LangBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingLang || LangBox.SelectedItem is not LangItem item || item.Code == L.Lang) return;
        L.Set(item.Code);
        _s.Settings.Language = item.Code;
        _restart = true; // мастер откроется заново уже на новом языке
        Close();
    }

    // ------------------------------------------------------------ 1. Garry's Mod

    private void Gmod_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded) UpdateGmodState();
    }

    private void UpdateGmodState()
    {
        var g = new GameInstall(Gmod.Text.Trim().Trim('"'));
        var ok = (Brush)FindResource("OkBrush");
        var bad = (Brush)FindResource("ErrorBrush");
        if (!g.IsValid)
        {
            GmodState.Text = L.T("✖ Garry's Mod не найден в этой папке. Нужна папка …\\steamapps\\common\\GarrysMod.",
                "✖ Garry's Mod was not found here. You need the …\\steamapps\\common\\GarrysMod folder.");
            GmodState.Foreground = bad;
            GmodTools.ItemsSource = null;
            return;
        }
        GmodState.Text = L.T("✔ Garry's Mod найден", "✔ Garry's Mod found");
        GmodState.Foreground = ok;
        Chip C(string name, string path) => new($"{(File.Exists(path) ? "✔" : "✖")} {name}", File.Exists(path) ? ok : bad);
        GmodTools.ItemsSource = new List<Chip>
        {
            C("vbsp", g.Vbsp), C("vvis", g.Vvis), C("vrad", g.Vrad), C("bspzip", g.BspZip), C("gmad", g.Gmad),
            g.Hammer is { } h ? new Chip("✔ " + Path.GetFileNameWithoutExtension(h), ok) : new Chip("✖ Hammer", bad),
            FgdFile() ? new Chip("✔ FGD", ok) : new Chip("✖ FGD", bad),
        };
        bool FgdFile() => File.Exists(Path.Combine(g.Root, "bin", "garrysmod.fgd")) || File.Exists(Path.Combine(g.Root, "bin", "base.fgd"));
    }

    private void Detect_Click(object sender, RoutedEventArgs e)
    {
        var g = GameInstall.Detect();
        if (g is null) GmodState.Text = L.T("Не удалось найти Garry's Mod в библиотеках Steam — укажите папку вручную.",
            "Could not find Garry's Mod in Steam libraries — choose the folder manually.");
        else Gmod.Text = g.Root;
    }

    private void BrowseGmod_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog();
        if (dlg.ShowDialog(this) == true) Gmod.Text = dlg.FolderName;
    }

    private void ApplyGmod()
    {
        var path = Gmod.Text.Trim().Trim('"');
        _s.Settings.GmodRoot = path.Length == 0 ? null : path;
    }

    // ------------------------------------------------------------ 2. инструменты

    private sealed record ToolInfo(string Key, string Name, string Description, bool Optional, string? Url, Func<string?> Get, Action<string> Set);

    private List<ToolInfo> Tools() =>
    [
        new(ToolManager.BspSource, "BSPSource",
            L.T("Декомпиляция BSP → VMF. Нужен для страницы «Декомпиляция». Скачайте bspsrc-windows.zip, распакуйте и выберите bspsrc.bat (Java не нужна).",
                "BSP → VMF decompiling, needed for the Decompile page. Download bspsrc-windows.zip, extract it and choose bspsrc.bat (no Java needed)."),
            false, "https://github.com/ata4/bspsrc/releases", () => _s.Settings.BspSourcePath, p => _s.Settings.BspSourcePath = p),
        new(ToolManager.Crowbar, "Crowbar",
            L.T("Исходники моделей (QC/SMD) при декомпиляции. Нужен именно CrowbarCommandLineDecomp.exe — обычный Crowbar.exe с окном не подойдёт.",
                "Model sources (QC/SMD) when decompiling. It must be CrowbarCommandLineDecomp.exe — the regular windowed Crowbar.exe will not work."),
            true, "https://github.com/UltraTechX/Crowbar-Command-Line", () => _s.Settings.CrowbarPath, p => _s.Settings.CrowbarPath = p),
        new(ToolManager.SteamCmd, "SteamCMD",
            L.T("Скачивание предметов Workshop, на которые вы не подписаны. Можно установить официальную версию от Valve одной кнопкой.",
                "Downloads Workshop items you are not subscribed to. The official Valve version can be installed with one button."),
            true, null, () => _s.Settings.SteamCmdPath, p => _s.Settings.SteamCmdPath = p),
    ];

    private void BuildToolCards()
    {
        ToolCards.Children.Clear();
        foreach (var t in Tools()) ToolCards.Children.Add(ToolCard(t));
    }

    private UIElement ToolCard(ToolInfo t)
    {
        var path = t.Get();
        var panel = new StackPanel();
        var head = new DockPanel();
        var tag = new TextBlock
        {
            Text = t.Optional ? L.T("необязательно", "optional") : L.T("рекомендуется", "recommended"),
            FontSize = 11, Foreground = (Brush)FindResource("TextFaint"), VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(tag, Dock.Right);
        head.Children.Add(tag);
        head.Children.Add(new TextBlock { Text = t.Name, FontWeight = FontWeights.SemiBold, FontSize = 15 });
        panel.Children.Add(head);
        panel.Children.Add(new TextBlock { Text = t.Description, Style = (Style)FindResource("Hint") });

        string state;
        Brush brush;
        bool external = false;
        if (string.IsNullOrEmpty(path)) { state = L.T("Не подключён", "Not added"); brush = (Brush)FindResource("TextFaint"); }
        else if (!File.Exists(path)) { state = L.T("✖ Файл не найден: ", "✖ File not found: ") + path; brush = (Brush)FindResource("ErrorBrush"); }
        else if (ToolManager.IsInternal(path)) { state = L.T("✔ В папке программы", "✔ In the program folder"); brush = (Brush)FindResource("OkBrush"); }
        else
        {
            state = L.T("Сейчас используется внешний файл: ", "Currently uses an external file: ") + path;
            brush = (Brush)FindResource("WarnBrush");
            external = true;
        }
        if (t.Key == ToolManager.Crowbar && path is not null && Path.GetFileName(path).Equals("Crowbar.exe", StringComparison.OrdinalIgnoreCase))
        {
            state += L.T("\nЭто версия с окном — она не понимает командную строку. Выберите CrowbarCommandLineDecomp.exe.",
                "\nThis is the windowed version — it does not understand the command line. Choose CrowbarCommandLineDecomp.exe.");
            brush = (Brush)FindResource("WarnBrush");
        }
        panel.Children.Add(new TextBlock { Text = state, Foreground = brush, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });

        var buttons = new WrapPanel();
        Button B(string text, RoutedEventHandler click, bool accent = false)
        {
            var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
            if (accent) b.Style = (Style)FindResource("AccentButton");
            b.Click += click;
            buttons.Children.Add(b);
            return b;
        }
        if (external) B(L.T("Скопировать в программу", "Copy into the program"), async (_, _) => await Import(t, path!), accent: true);
        B(L.T("Выбрать файл…", "Choose file…"), async (_, _) =>
        {
            var dlg = new OpenFileDialog { Filter = L.T("Программы (*.exe;*.bat;*.cmd;*.jar)|*.exe;*.bat;*.cmd;*.jar", "Programs (*.exe;*.bat;*.cmd;*.jar)|*.exe;*.bat;*.cmd;*.jar") };
            if (dlg.ShowDialog(this) == true) await Import(t, dlg.FileName);
        }, accent: string.IsNullOrEmpty(path) && !t.Optional);
        if (t.Url is { } url)
            B(L.T("Где скачать", "Where to download"), (_, _) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }));
        if (t.Key == ToolManager.SteamCmd && (string.IsNullOrEmpty(path) || !File.Exists(path)))
            B(L.T("Установить от Valve", "Install from Valve"), async (_, _) => await InstallSteamCmd());
        panel.Children.Add(buttons);
        return new Border { Style = (Style)FindResource("Panel"), Child = panel };
    }

    private async Task Import(ToolInfo t, string file)
    {
        var result = await ToolImport.ImportAsync(this, t.Key, file);
        if (result is null) return;
        t.Set(result);
        _s.Settings.Save();
        BuildToolCards();
    }

    private async Task InstallSteamCmd()
    {
        if (ChoiceDialog.Show(this, "SteamCMD",
                L.T("Скачать официальный SteamCMD от Valve в папку программы?", "Download the official SteamCMD from Valve into the program folder?"),
                WorkshopClient.SteamCmdZipUrl + "\n→ " + ToolManager.DirFor(ToolManager.SteamCmd),
                new[] { L.T("Скачать", "Download"), L.T("Отмена", "Cancel") }) != 0) return;
        string? exe = null;
        await _s.RunAsync(L.T("Установка SteamCMD", "Installing SteamCMD"), "workshop", async (log, ct) =>
            exe = await new WorkshopClient(_s.Settings, _s.Game, log).InstallSteamCmdAsync(ct));
        if (exe is null) return;
        _s.Settings.SteamCmdPath = exe;
        _s.Settings.Save();
        BuildToolCards();
    }

    // ------------------------------------------------------------ 3. папки

    private void UpdateLibraryHint()
    {
        LibraryHint.Text = L.T("Внутри появятся папки workshop, decompiled и releases. Инструменты лежат отдельно: ",
            "workshop, decompiled and releases folders will appear inside. Tools are stored separately: ") + ToolManager.ToolsDir;
    }

    private void BrowseLibrary_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog();
        if (dlg.ShowDialog(this) == true) Library.Text = dlg.FolderName;
    }

    private void ApplyFolders()
    {
        var lib = Library.Text.Trim().Trim('"');
        if (lib.Length > 0) _s.Settings.LibraryDir = lib;
        _s.Settings.ExtraContentDirs = ExtraDirs.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.Trim('"')).ToList();
    }

    // ------------------------------------------------------------ 4. итог

    private void BuildSummary()
    {
        var ok = (Brush)FindResource("OkBrush");
        var warn = (Brush)FindResource("WarnBrush");
        var dim = (Brush)FindResource("TextFaint");
        var g = new GameInstall(_s.Settings.GmodRoot ?? "");
        var items = new List<SummaryItem>
        {
            g.IsValid
                ? new("", ok, "Garry's Mod", g.Root + (g.Hammer is null ? "" : "  •  " + Path.GetFileNameWithoutExtension(g.Hammer)))
                : new("", warn, "Garry's Mod", L.T("не найден — компиляция и Hammer работать не будут", "not found — compiling and Hammer will not work")),
        };
        foreach (var t in Tools())
        {
            var p = t.Get();
            items.Add(string.IsNullOrEmpty(p) || !File.Exists(p)
                ? new("", t.Optional ? dim : warn, t.Name, L.T("не подключён", "not added") + (t.Optional ? "" : L.T(" — декомпиляция в VMF будет недоступна", " — VMF decompiling will be unavailable")))
                : new("", ToolManager.IsInternal(p) ? ok : warn, t.Name,
                    ToolManager.IsInternal(p) ? L.T("в папке программы", "in the program folder") : L.T("внешний путь: ", "external path: ") + p));
        }
        items.Add(new("", ok, L.T("Библиотека", "Library"), _s.Settings.LibraryDir));
        items.Add(new("", ok, L.T("Язык", "Language"), L.Languages.First(x => x.Code == L.Lang).Name));
        Summary.ItemsSource = items;
    }
}

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using StoryMapStudio.Core;

namespace StoryMapStudio.App;

/// <summary>Страница, которой нужно знать, что её показали (обновить данные под текущую карту).</summary>
public interface IStudioPage
{
    void OnShown();
}

public partial class MainWindow : Window
{
    private readonly Studio _s = Studio.Current;
    private readonly Dictionary<string, Func<UserControl>> _factories;
    private readonly Dictionary<string, UserControl> _pages = new();

    private sealed record MapItem(string Path)
    {
        public string Name => System.IO.Path.GetFileName(Path);
        public string Dir => System.IO.Path.GetDirectoryName(Path) ?? "";
    }

    public MainWindow()
    {
        InitializeComponent();
        _factories = new()
        {
            [nameof(NavLogic)] = () => new LogicView(),
            [nameof(NavSimulator)] = () => new SimulatorPage(),
            [nameof(NavSeries)] = () => new SeriesPage(),
            [nameof(NavUnused)] = () => new UnusedPage(),
            [nameof(NavScenes)] = () => new ScenesPage(),
            [nameof(NavContent)] = () => new ContentPage(),
            [nameof(NavVersions)] = () => new VersionsPage(),
            [nameof(NavTextures)] = () => new TexturesPage(),
            [nameof(NavChecks)] = () => new ChecksPage(),
            [nameof(NavRelease)] = () => new ReleasePage(),
            [nameof(NavWorkshop)] = () => new WorkshopPage(),
            [nameof(NavDecompile)] = () => new DecompilePage(),
            [nameof(NavGuide)] = () => new GuidePage(),
            [nameof(NavSettings)] = () => new SettingsPage(),
        };

        Action<bool> onBusy = busy => Dispatcher.Invoke(() =>
        {
            Busy.Visibility = CancelBtn.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            StatusText.Text = busy ? _s.BusyTitle + "…" : L.T("Готово", "Ready");
        });
        Action onGame = () => Dispatcher.Invoke(UpdateGame);
        Action onMap = () => Dispatcher.Invoke(UpdateMaps);
        _s.BusyChanged += onBusy;
        _s.GameChanged += onGame;
        _s.CurrentMapChanged += onMap;
        UpdateGame();
        UpdateMaps();

        Loaded += OnLoaded;
        Closed += (_, _) =>
        {
            _s.BusyChanged -= onBusy;
            _s.GameChanged -= onGame;
            _s.CurrentMapChanged -= onMap;
            Console.Detach();
            if (!_reopening) _s.Cancel();
        };
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        var argv = Environment.GetCommandLineArgs();
        if (_startPage is not null)
        {
            Show(_startPage);
            await MaybeSnapshot(argv);
            return;
        }
        // StoryMapStudio.App.exe карта.vmf|карта.bsp [--page Имя] [--snapshot out.png]
        var file = argv.Skip(1).FirstOrDefault(a => File.Exists(a) &&
            (a.EndsWith(".vmf", StringComparison.OrdinalIgnoreCase) || a.EndsWith(".bsp", StringComparison.OrdinalIgnoreCase)));
        if (file is not null)
        {
            AppLog.Info("ui", L.T($"Открыт из командной строки: {file}", $"Opened from the command line: {file}"));
            _s.CurrentMap = Path.GetFullPath(file);
        }
        int pi = Array.IndexOf(argv, "--page");
        var page = pi > 0 && pi + 1 < argv.Length ? "Nav" + argv[pi + 1] : file is not null ? nameof(NavLogic) : nameof(NavLogic);
        if (FindName(page) is RadioButton rb) rb.IsChecked = true;
        else NavLogic.IsChecked = true;
        // --tab N — открыть вкладку внутри страницы (для отладки интерфейса).
        int ti = Array.IndexOf(argv, "--tab");
        if (ti > 0 && ti + 1 < argv.Length && int.TryParse(argv[ti + 1], out var tab) &&
            PageHost.Content is FrameworkElement fe && fe.FindName("Tabs") is TabControl tc)
            tc.SelectedIndex = tab;
        // --select <путь или имя> — выбрать файл в «Контенте» или узел в «Логике».
        int sel = Array.IndexOf(argv, "--select");
        if (sel > 0 && sel + 1 < argv.Length)
        {
            if (PageHost.Content is ContentPage cp) cp.ShowPath(argv[sel + 1]);
            else if (PageHost.Content is LogicView lv) { await Task.Delay(1500); lv.SelectByName(argv[sel + 1]); }
            else if (PageHost.Content is SimulatorPage simp) { await Task.Delay(2000); simp.RunStarter(int.Parse(argv[sel + 1])); }
            else if (PageHost.Content is UnusedPage up) { await Task.Delay(500); up.RunFind(); }
        }

        // --switch-lang en|ru — проверить переключение языка на лету (окно пересоздаётся).
        int sw = Array.IndexOf(argv, "--switch-lang");
        if (sw > 0 && sw + 1 < argv.Length)
        {
            await Task.Delay(500);
            SwitchLanguage(argv[sw + 1]);
            return;
        }
        // --wizard N out.png — снимок мастера на шаге N (отладка).
        int wz = Array.IndexOf(argv, "--wizard");
        if (wz > 0 && wz + 2 < argv.Length)
        {
            await SetupWizard.SnapshotAsync(this, int.Parse(argv[wz + 1]), argv[wz + 2]);
            Close();
            return;
        }
        if (Array.IndexOf(argv, "--snapshot") < 0 && !_s.Settings.SetupCompleted)
        {
            // Первый запуск — мастер настройки поверх главного окна.
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            SetupWizard.Run(this);
            return;
        }
        await MaybeSnapshot(argv);
    }

    private async Task MaybeSnapshot(string[] argv)
    {
        int si = Array.IndexOf(argv, "--snapshot");
        if (si > 0 && si + 1 < argv.Length)
        {
            // Отладка интерфейса: дать странице загрузиться, сохранить снимок окна и выйти.
            for (int i = 0; i < 40 && (_s.IsBusy || i < 6); i++) await Task.Delay(250);
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var bmp = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bmp.Render(this);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(argv[si + 1])) enc.Save(fs);
            AppLog.Info("ui", L.T("Снимок окна: ", "Window snapshot: ") + argv[si + 1]);
            Close();
        }
    }

    // ------------------------------------------------------------ навигация

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton rb) return;
        Show(rb.Name);
    }

    public object? CurrentPage => PageHost.Content;

    public void Show(string navName)
    {
        if (!_pages.TryGetValue(navName, out var page))
        {
            page = _factories[navName]();
            _pages[navName] = page;
        }
        PageHost.Content = page;
        AppLog.Debug("ui", $"Страница: {navName[3..]}");
        if (page is IStudioPage sp) sp.OnShown();
        if (FindName(navName) is RadioButton rb && rb.IsChecked != true) rb.IsChecked = true;
    }

    // ------------------------------------------------------------ верхняя панель

    private bool _updatingMaps;

    private void UpdateMaps()
    {
        _updatingMaps = true;
        MapBox.Items.Clear();
        foreach (var m in _s.Settings.RecentMaps.Where(File.Exists)) MapBox.Items.Add(new MapItem(m));
        MapBox.SelectedItem = MapBox.Items.Cast<MapItem>().FirstOrDefault(m =>
            m.Path.Equals(_s.CurrentMap, StringComparison.OrdinalIgnoreCase));
        _updatingMaps = false;
        HammerBtn.IsEnabled = _s.Game?.Hammer is not null;
        Title = _s.CurrentMap is null ? "Story Map Studio" : $"{Path.GetFileName(_s.CurrentMap)} — Story Map Studio";
        if (PageHost.Content is IStudioPage sp) sp.OnShown();
    }

    private void MapBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingMaps || MapBox.SelectedItem is not MapItem m) return;
        _s.CurrentMap = m.Path;
    }

    private void OpenMap_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = L.T("Карты (*.vmf;*.bsp)|*.vmf;*.bsp|Исходники Hammer (*.vmf)|*.vmf|Скомпилированные (*.bsp)|*.bsp",
                "Maps (*.vmf;*.bsp)|*.vmf;*.bsp|Hammer sources (*.vmf)|*.vmf|Compiled (*.bsp)|*.bsp"),
            InitialDirectory = _s.CurrentMap is { } c ? Path.GetDirectoryName(c) : null,
        };
        if (dlg.ShowDialog(this) == true) _s.CurrentMap = dlg.FileName;
    }

    private void UpdateGame()
    {
        var g = _s.Game;
        GameText.Text = g is null ? L.T("Garry's Mod не найден — откройте «Настройки»", "Garry's Mod not found — open Settings")
            : $"GMod: {g.Root}   •   {Path.GetRelativePath(g.Root, g.BinDir)}   •   {Path.GetFileNameWithoutExtension(g.Hammer ?? L.T("без Hammer", "no Hammer"))}";
        HammerText.Text = g?.Hammer?.Contains("plusplus", StringComparison.OrdinalIgnoreCase) == true ? "Hammer++" : "Hammer";
        HammerBtn.IsEnabled = g?.Hammer is not null;
    }

    private void Hammer_Click(object sender, RoutedEventArgs e)
    {
        try { _s.OpenHammer(_s.CurrentVmf); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message); }
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        if (_s.CurrentMap is { } m) Studio.OpenInExplorer(m);
    }

    private void Library_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_s.Settings.LibraryDir);
        Studio.OpenInExplorer(_s.Settings.LibraryDir);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _s.Cancel();

    // ------------------------------------------------------------ тестовый запуск

    private bool _gameWatching;

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        if (_s.CurrentMap is not { } map)
        {
            MessageBox.Show(this, L.T("Выберите карту вверху окна.", "Choose a map at the top of the window."));
            return;
        }
        if (_gameWatching)
        {
            MessageBox.Show(this, L.T("Игра уже запущена из студии — закройте её, чтобы запустить тест заново.",
                "The game is already running from the studio — close it to start a new test."));
            return;
        }
        bool force = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        Core.Release.TestSession? session = null;
        await _s.RunAsync(L.T("Тестовый запуск", "Test run"), "test", async (log, ct) =>
            session = await new Core.Release.TestRunner(_s.Settings, _s.RequireGame(), log)
                .LaunchAsync(map, force, Core.Release.CompileProfile.Fast, ct));
        if (session is null) return;

        // Чтение консоли игры идёт в фоне и не блокирует другие операции студии.
        _gameWatching = true;
        TestBtn.Opacity = 0.6;
        StatusText.Text = L.T("Игра запущена — её консоль в журнале (категория game)", "The game is running — its console is in the log (category game)");
        try
        {
            var (warns, errors) = await Task.Run(() => Core.Release.TestRunner.TailAsync(session));
            StatusText.Text = L.T($"Тест окончен: предупреждений {warns}, ошибок {errors}", $"Test finished: {warns} warnings, {errors} errors");
        }
        finally
        {
            _gameWatching = false;
            TestBtn.Opacity = 1;
        }
    }

    /// <summary>Смена языка: окно пересоздаётся с новыми текстами на том же месте и той же странице.</summary>
    public static void SwitchLanguage(string code)
    {
        var s = Studio.Current;
        if (s.IsBusy)
        {
            MessageBox.Show(L.T("Дождитесь окончания операции.", "Wait for the current operation to finish."));
            return;
        }
        s.Settings.Language = code;
        s.Settings.Save();
        L.Set(code);
        AppLog.Info("ui", L.T("Язык: русский", "Language: English"));
        var old = (MainWindow)Application.Current.MainWindow!;
        var page = old._pages.FirstOrDefault(p => p.Value == old.PageHost.Content).Key ?? nameof(NavLogic);
        var fresh = new MainWindow
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = old.Left, Top = old.Top, Width = old.Width, Height = old.Height, WindowState = old.WindowState,
        };
        fresh._startPage = page;
        Application.Current.MainWindow = fresh;
        fresh.Show();
        old._reopening = true;
        old.Close();
    }

    private string? _startPage;
    private bool _reopening;
}

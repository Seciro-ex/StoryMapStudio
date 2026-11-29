using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Game;
using StoryMapStudio.Core.Tools;
using StoryMapStudio.Core.Workshop;

namespace StoryMapStudio.App;

public partial class SettingsPage : UserControl, IStudioPage
{
    private readonly Studio _s = Studio.Current;

    private sealed record LangItem(string Code, string Name);
    private bool _loadingLang;

    public SettingsPage()
    {
        InitializeComponent();
        ArgsHint.Text = L.T("{bsp} — карта, {out} — VMF", "{bsp} — map, {out} — VMF");
        _loadingLang = true;
        foreach (var (code, name) in L.Languages) LangBox.Items.Add(new LangItem(code, name));
        LangBox.SelectedItem = LangBox.Items.Cast<LangItem>().First(i => i.Code == L.Lang);
        _loadingLang = false;
    }

    private void LangBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingLang || LangBox.SelectedItem is not LangItem item || item.Code == L.Lang) return;
        // Пересоздание окна — после текущего события, чтобы не ломать обработку выбора.
        Dispatcher.BeginInvoke(() => MainWindow.SwitchLanguage(item.Code));
    }

    public void OnShown()
    {
        var st = _s.Settings;
        SettingsPath.Text = L.T("Хранятся в ", "Stored in ") + AppSettings.FilePath;
        Gmod.Text = st.GmodRoot ?? "";
        BspSrc.Text = st.BspSourcePath ?? "";
        BspSrcArgs.Text = st.BspSourceArgs;
        Java.Text = st.JavaPath ?? "";
        Crowbar.Text = st.CrowbarPath ?? "";
        SteamCmd.Text = st.SteamCmdPath ?? "";
        Library.Text = st.LibraryDir;
        ExtraDirs.Text = string.Join(Environment.NewLine, st.ExtraContentDirs);
        CheckLibrary();
        UpdateToolStates();
    }

    private static readonly Dictionary<string, string> ToolKeys = new()
    {
        ["BspSrc"] = ToolManager.BspSource,
        ["Crowbar"] = ToolManager.Crowbar,
        ["SteamCmd"] = ToolManager.SteamCmd,
    };

    /// <summary>Под каждым инструментом: внутри программы он или по внешнему пути.</summary>
    private void UpdateToolStates()
    {
        foreach (var name in ToolKeys.Keys)
        {
            var box = (TextBox)FindName(name);
            var state = (TextBlock)FindName(name + "State");
            var btn = (Button)FindName(name + "Import");
            var path = N(box.Text);
            if (path is null)
            {
                state.Text = L.T("Не указан", "Not set");
                state.Foreground = (System.Windows.Media.Brush)FindResource("TextFaint");
                btn.Visibility = Visibility.Collapsed;
            }
            else if (!File.Exists(path))
            {
                state.Text = L.T("✖ Файл не найден", "✖ File not found");
                state.Foreground = (System.Windows.Media.Brush)FindResource("ErrorBrush");
                btn.Visibility = Visibility.Collapsed;
            }
            else if (ToolManager.IsInternal(path))
            {
                state.Text = L.T("✔ В папке программы", "✔ In the program folder");
                state.Foreground = (System.Windows.Media.Brush)FindResource("OkBrush");
                btn.Visibility = Visibility.Collapsed;
            }
            else
            {
                state.Text = L.T("Внешний путь — если файл удалят или переместят, инструмент перестанет работать",
                    "External path — if the file is moved or deleted, the tool stops working");
                state.Foreground = (System.Windows.Media.Brush)FindResource("WarnBrush");
                btn.Visibility = Visibility.Visible;
            }
        }
    }

    /// <summary>Копирует инструмент в папку программы и сразу сохраняет новый путь.</summary>
    private async Task ImportAndSave(string boxName, string file)
    {
        var box = (TextBox)FindName(boxName);
        var result = await ToolImport.ImportAsync(Window.GetWindow(this), ToolKeys[boxName], file);
        if (result is null) return;
        box.Text = result;
        switch (boxName)
        {
            case "BspSrc": _s.Settings.BspSourcePath = result; break;
            case "Crowbar": _s.Settings.CrowbarPath = result; break;
            case "SteamCmd": _s.Settings.SteamCmdPath = result; break;
        }
        _s.Settings.Save();
        UpdateToolStates();
    }

    private async void ImportTool_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string name } || N(((TextBox)FindName(name)).Text) is not { } path) return;
        await ImportAndSave(name, path);
    }

    private void Wizard_Click(object sender, RoutedEventArgs e) => SetupWizard.Run(Window.GetWindow(this));

    private void ToolsFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(ToolManager.ToolsDir);
        Studio.OpenInExplorer(ToolManager.ToolsDir);
    }

    private void CheckLibrary()
    {
        // Библиотека внутри папки с исходниками программы засоряет её скачанными картами и релизами.
        bool inSources = Directory.Exists(Library.Text) && Directory.EnumerateFiles(Library.Text, "*.sln").Any();
        LibraryWarn.Visibility = inSources ? Visibility.Visible : Visibility.Collapsed;
        LibraryWarn.Text = L.T("Эта папка — исходники Story Map Studio. Лучше выбрать отдельную, например Documents\\StoryMapStudio Library.",
            "This folder holds the Story Map Studio sources. Better pick a separate one, e.g. Documents\\StoryMapStudio Library.");
    }

    private static string? N(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Trim('"');

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var st = _s.Settings;
        st.GmodRoot = N(Gmod.Text);
        st.BspSourcePath = N(BspSrc.Text);
        // Аргументы не чистим от кавычек — они там нужны.
        st.BspSourceArgs = string.IsNullOrWhiteSpace(BspSrcArgs.Text) ? new AppSettings().BspSourceArgs : BspSrcArgs.Text.Trim();
        st.JavaPath = N(Java.Text);
        st.CrowbarPath = N(Crowbar.Text);
        st.SteamCmdPath = N(SteamCmd.Text);
        st.LibraryDir = N(Library.Text) ?? new AppSettings().LibraryDir;
        st.ExtraContentDirs = ExtraDirs.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.Trim('"')).ToList();
        _s.SaveSettings(st);
        CheckLibrary();
        UpdateToolStates();
        if (_s.Game is null)
            MessageBox.Show(Window.GetWindow(this), L.T("Сохранено, но в указанной папке нет Garry's Mod (garrysmod/gameinfo.txt).",
                "Saved, but the folder does not contain Garry's Mod (garrysmod/gameinfo.txt)."));
        if (st.CrowbarPath is { } cb && Path.GetFileName(cb).Equals("Crowbar.exe", StringComparison.OrdinalIgnoreCase))
            AppLog.Warn("settings", L.T("Указан Crowbar.exe с окном — для декомпиляции моделей нужен CrowbarCommandLineDecomp.exe",
                "The windowed Crowbar.exe is set — model decompiling needs CrowbarCommandLineDecomp.exe"));
    }

    private void Detect_Click(object sender, RoutedEventArgs e)
    {
        var g = GameInstall.Detect();
        if (g is null) MessageBox.Show(Window.GetWindow(this), L.T("Garry's Mod не найден в библиотеках Steam.", "Garry's Mod was not found in Steam libraries."));
        else Gmod.Text = g.Root;
    }

    private void BrowseGmod_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog();
        if (dlg.ShowDialog() == true) Gmod.Text = dlg.FolderName;
    }

    private void BrowseLibrary_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog();
        if (dlg.ShowDialog() == true)
        {
            Library.Text = dlg.FolderName;
            CheckLibrary();
        }
    }

    private async void BrowseTool_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string target } || FindName(target) is not TextBox box) return;
        var dlg = new OpenFileDialog
        {
            Filter = L.T("Программы (*.exe;*.bat;*.cmd;*.jar)|*.exe;*.bat;*.cmd;*.jar|Все файлы|*.*",
                "Programs (*.exe;*.bat;*.cmd;*.jar)|*.exe;*.bat;*.cmd;*.jar|All files|*.*"),
        };
        if (dlg.ShowDialog() != true) return;
        // BSPSource, Crowbar и SteamCMD сразу копируются в папку программы; Java остаётся по своему пути.
        if (ToolKeys.ContainsKey(target)) await ImportAndSave(target, dlg.FileName);
        else box.Text = dlg.FileName;
    }

    private void Logs_Click(object sender, RoutedEventArgs e) =>
        new LogViewerWindow { Owner = Window.GetWindow(this) }.Show();

    private async void InstallSteamCmd_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Window.GetWindow(this),
                L.T("Скачать официальный SteamCMD от Valve?", "Download the official SteamCMD from Valve?") +
                $"\n\n{WorkshopClient.SteamCmdZipUrl}\n→ {ToolManager.DirFor(ToolManager.SteamCmd)}",
                "SteamCMD", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        string? exe = null;
        await _s.RunAsync(L.T("Установка SteamCMD", "Installing SteamCMD"), "workshop", async (log, ct) =>
            exe = await new WorkshopClient(_s.Settings, _s.Game, log).InstallSteamCmdAsync(ct));
        if (exe is null) return;
        SteamCmd.Text = exe;
        _s.Settings.SteamCmdPath = exe;
        _s.Settings.Save();
        UpdateToolStates();
    }
}

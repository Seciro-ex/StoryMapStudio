using System.Diagnostics;
using System.IO;
using System.Windows;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Assets;
using StoryMapStudio.Core.Formats;
using StoryMapStudio.Core.Game;

namespace StoryMapStudio.App;

/// <summary>
/// Общее состояние приложения для всех страниц: настройки, игра, текущая карта,
/// кэш индекса контента и FGD, запуск фоновых операций с отменой.
/// </summary>
public sealed class Studio
{
    public static Studio Current { get; } = new();

    public AppSettings Settings { get; private set; } = AppSettings.Load();
    public GameInstall? Game { get; private set; }

    private string? _currentMap;
    /// <summary>Текущая карта (VMF или BSP), с которой работают страницы.</summary>
    public string? CurrentMap
    {
        get => _currentMap;
        set
        {
            if (string.Equals(_currentMap, value, StringComparison.OrdinalIgnoreCase)) return;
            _currentMap = value;
            if (value is not null)
            {
                Settings.RecentMaps.RemoveAll(m => m.Equals(value, StringComparison.OrdinalIgnoreCase));
                Settings.RecentMaps.Insert(0, value);
                if (Settings.RecentMaps.Count > 12) Settings.RecentMaps.RemoveRange(12, Settings.RecentMaps.Count - 12);
                Settings.Save();
                AppLog.Info("ui", L.T("Текущая карта: ", "Current map: ") + value);
            }
            CurrentMapChanged?.Invoke();
        }
    }

    public event Action? CurrentMapChanged;
    public event Action? GameChanged;
    public event Action<bool>? BusyChanged;

    public string? CurrentVmf => CurrentMap is { } m && m.EndsWith(".vmf", StringComparison.OrdinalIgnoreCase) ? m : null;

    /// <summary>BSP текущей карты: сама карта, если это BSP, или скомпилированный BSP рядом с VMF.</summary>
    public string? CurrentBsp
    {
        get
        {
            if (CurrentMap is null) return null;
            if (CurrentMap.EndsWith(".bsp", StringComparison.OrdinalIgnoreCase)) return CurrentMap;
            var b = Path.ChangeExtension(CurrentMap, ".bsp");
            return File.Exists(b) ? b : null;
        }
    }

    private Studio()
    {
        RefreshGame();
        _currentMap = Settings.RecentMaps.FirstOrDefault(File.Exists);
    }

    public void RefreshGame()
    {
        Game = !string.IsNullOrWhiteSpace(Settings.GmodRoot) ? new GameInstall(Settings.GmodRoot) : GameInstall.Detect();
        if (Game is not { IsValid: true })
        {
            Game = null;
            AppLog.Warn("ui", L.T("Garry's Mod не найден", "Garry's Mod not found"));
        }
        else
        {
            Settings.GmodRoot ??= Game.Root;
            AppLog.Debug("ui", $"GMod: {Game.Root}, инструменты: {Game.BinDir}, Hammer: {Game.Hammer ?? "нет"}");
        }
        InvalidateCaches();
        GameChanged?.Invoke();
    }

    public void SaveSettings(AppSettings s)
    {
        Settings = s;
        s.Save();
        AppLog.Info("ui", L.T("Настройки сохранены", "Settings saved"));
        AppLog.Debug("ui", L.T("Настройки: ", "Settings: ") + System.Text.Json.JsonSerializer.Serialize(s));
        RefreshGame();
    }

    public GameInstall RequireGame() =>
        Game ?? throw new InvalidOperationException(L.T("Garry's Mod не найден. Укажите папку в «Настройках».",
            "Garry's Mod not found. Set the folder in Settings."));

    // ------------------------------------------------------------ кэши

    private ContentIndex? _index;
    private FgdFile? _fgd;
    private readonly object _cacheLock = new();

    public void InvalidateCaches()
    {
        lock (_cacheLock)
        {
            _index = null;
            _fgd = null;
        }
    }

    /// <summary>Индекс всего контента игры (строится один раз, ~секунды). Вызывать из фонового потока.</summary>
    public ContentIndex GetIndex()
    {
        lock (_cacheLock)
        {
            if (_index is not null) return _index;
            var extra = new List<string>(Settings.ExtraContentDirs);
            if (CurrentVmf is { } vmf)
            {
                var local = Path.Combine(Path.GetDirectoryName(vmf)!, "content");
                if (Directory.Exists(local)) extra.Insert(0, local);
            }
            using var op = AppLog.Begin("content", L.T("Индексация контента", "Indexing content"));
            _index = ContentIndex.Build(RequireGame(), extra, AppLog.For("content"));
            return _index;
        }
    }

    public FgdFile? GetFgd()
    {
        lock (_cacheLock)
        {
            if (_fgd is null && Game is not null) _fgd = FgdFile.LoadForGame(Game);
            return _fgd;
        }
    }

    // ------------------------------------------------------------ фоновые операции

    private CancellationTokenSource? _cts;
    public bool IsBusy => _cts is not null;
    public string? BusyTitle { get; private set; }

    /// <summary>Запускает операцию в фоне. Возвращает true, если она завершилась успешно.</summary>
    public async Task<bool> RunAsync(string title, string category, Func<Action<string>, CancellationToken, Task> job)
    {
        if (_cts is not null)
        {
            MessageBox.Show(Application.Current.MainWindow!, L.T($"Сейчас выполняется «{BusyTitle}». Дождитесь окончания или нажмите «Отмена».",
                    $"“{BusyTitle}” is running. Wait for it to finish or press Cancel."),
                "Story Map Studio", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        _cts = new CancellationTokenSource();
        BusyTitle = title;
        BusyChanged?.Invoke(true);
        var log = AppLog.For(category);
        AppLog.Info(category, $"▶ {title}");
        var sw = Stopwatch.StartNew();
        try
        {
            var ct = _cts.Token;
            await Task.Run(() => job(log, ct), ct);
            AppLog.Info(category, L.T($"✔ {title}: готово за {sw.Elapsed:mm\\:ss}", $"✔ {title}: done in {sw.Elapsed:mm\\:ss}"));
            return true;
        }
        catch (OperationCanceledException)
        {
            AppLog.Warn(category, L.T($"{title}: отменено через {sw.Elapsed:mm\\:ss}", $"{title}: cancelled after {sw.Elapsed:mm\\:ss}"));
            return false;
        }
        catch (Exception ex)
        {
            AppLog.Error(category, $"{title}: {ex.Message}", ex);
            MessageBox.Show(Application.Current.MainWindow!, ex.Message + L.T("\n\nПодробности — в консоли и в журнале.", "\n\nDetails are in the console and the log."),
                title, MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            BusyTitle = null;
            BusyChanged?.Invoke(false);
        }
    }

    public void Cancel() => _cts?.Cancel();

    // ------------------------------------------------------------ утилиты

    public static void OpenInExplorer(string path)
    {
        try
        {
            if (File.Exists(path)) Process.Start("explorer.exe", $"/select,\"{path}\"");
            else if (Directory.Exists(path)) Process.Start("explorer.exe", $"\"{path}\"");
            else AppLog.Warn("ui", L.T("Не найдено: ", "Not found: ") + path);
        }
        catch (Exception e) { AppLog.Warn("ui", L.T($"Не удалось открыть {path}: {e.Message}", $"Cannot open {path}: {e.Message}")); }
    }

    public void OpenHammer(string? vmf = null)
    {
        var hammer = RequireGame().Hammer ?? throw new InvalidOperationException(L.T("Hammer не найден.", "Hammer not found."));
        AppLog.Info("ui", L.T("Запуск ", "Starting ") + Path.GetFileName(hammer) + (vmf is null ? "" : L.T(" с ", " with ") + vmf));
        Process.Start(new ProcessStartInfo(hammer, vmf is null ? "" : $"\"{vmf}\"")
        {
            WorkingDirectory = Path.GetDirectoryName(hammer)!,
            UseShellExecute = false,
        });
    }
}

using System.Diagnostics;
using System.Text;
using StoryMapStudio.Core.Game;
using StoryMapStudio.Core.Tools;

namespace StoryMapStudio.Core.Release;

public sealed record TestSession(string MapName, string ConsoleLog, long StartOffset, DateTime Started);

/// <summary>
/// Тестовый запуск в один клик: (быстрая компиляция, если VMF новее BSP) → копия в garrysmod/maps →
/// GMod в окне с developer 1 и -condebug → вывод консоли игры построчно идёт в журнал студии.
/// </summary>
public sealed class TestRunner(AppSettings settings, GameInstall game, Action<string> log)
{
    /// <summary>Нужно ли перекомпилировать: нет BSP или VMF изменён позже.</summary>
    public static bool NeedsCompile(string vmf)
    {
        var bsp = Path.ChangeExtension(vmf, ".bsp");
        return !File.Exists(bsp) || File.GetLastWriteTime(vmf) > File.GetLastWriteTime(bsp);
    }

    public async Task<TestSession> LaunchAsync(string mapPath, bool forceCompile, CompileProfile profile, CancellationToken ct = default)
    {
        using var op = AppLog.Begin("test", L.T("Тестовый запуск", "Test run"), mapPath);
        string bsp;
        if (mapPath.EndsWith(".vmf", StringComparison.OrdinalIgnoreCase))
        {
            if (forceCompile || NeedsCompile(mapPath))
            {
                log(L.T($"Компиляция ({profile})…", $"Compiling ({profile})…"));
                bsp = await new ReleasePipeline(settings, game, log).CompileOnlyAsync(mapPath, profile, ct);
            }
            else
            {
                bsp = Path.ChangeExtension(mapPath, ".bsp");
                log(L.T("BSP свежий — компиляция не нужна", "The BSP is up to date — no compile needed"));
            }
        }
        else bsp = mapPath;

        if (CubemapBuilder.IsGameRunning())
            throw new ToolFailedException(L.T("Garry's Mod уже запущен — закройте его, и тест запустит карту заново.",
                "Garry's Mod is already running — close it and the test will start the map again."));
        if (!CubemapBuilder.IsSteamRunning())
            throw new ToolFailedException(L.T("Steam не запущен — без него игра не стартует.", "Steam is not running — the game will not start without it."));

        var name = Path.GetFileNameWithoutExtension(bsp);
        var target = Path.Combine(game.MapsDir, name + ".bsp");
        if (!Path.GetFullPath(target).Equals(Path.GetFullPath(bsp), StringComparison.OrdinalIgnoreCase))
            File.Copy(bsp, target, overwrite: true);
        log(L.T("Карта скопирована: ", "Map copied: ") + target);

        var consoleLog = Path.Combine(game.GameDir, "console.log");
        long offset = File.Exists(consoleLog) ? new FileInfo(consoleLog).Length : 0;
        var exe = new CubemapBuilder(game, log).GameExe;
        var args = $"-game garrysmod -windowed -w 1600 -h 900 -novid -condebug -console -multirun " +
                   $"+developer 1 +sv_cheats 1 +maxplayers 1 +map {name}";
        AppLog.Debug("process", L.T("Запуск: ", "Start: ") + $"\"{exe}\" {args}");
        Process.Start(new ProcessStartInfo(exe, args) { WorkingDirectory = game.Root, UseShellExecute = false })
            ?.Dispose();
        log(L.T($"Garry's Mod запускается с картой {name}. Консоль игры будет видна здесь.",
            $"Garry's Mod is starting with map {name}. The game console will show up here."));
        return new TestSession(name, consoleLog, offset, DateTime.Now);
    }

    /// <summary>Строка консоли игры похожа на проблему?</summary>
    public static LogLevel Classify(string line)
    {
        var l = line.ToLowerInvariant();
        if (l.Contains("lua error") || l.Contains("[error]") || l.Contains("stack traceback") || l.Contains("engine error") || l.Contains("fatal"))
            return LogLevel.Error;
        if (l.Contains("error") || l.Contains("missing") || l.Contains("not found") || l.Contains("couldn't") || l.Contains("could not")
            || l.Contains("failed") || l.Contains("can't find") || l.Contains("unable to") || l.Contains("bad ") || l.Contains("warning"))
            return LogLevel.Warn;
        return LogLevel.Info;
    }

    /// <summary>
    /// Читает новые строки console.log, пока игра работает. Возвращает (предупреждений, ошибок).
    /// </summary>
    public static async Task<(int warns, int errors)> TailAsync(TestSession s, CancellationToken ct = default)
    {
        int warns = 0, errors = 0;
        long pos = s.StartOffset;
        var pending = new StringBuilder();
        var sw = Stopwatch.StartNew();
        bool seenGame = false;
        DateTime? goneSince = null;
        var seen = new HashSet<string>();
        while (!ct.IsCancellationRequested)
        {
            if (File.Exists(s.ConsoleLog))
            {
                try
                {
                    using var fs = new FileStream(s.ConsoleLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    if (fs.Length < pos) pos = 0; // файл пересоздан
                    if (fs.Length > pos)
                    {
                        fs.Position = pos;
                        var buf = new byte[fs.Length - pos];
                        int read = await fs.ReadAsync(buf, ct);
                        pos += read;
                        pending.Append(Encoding.UTF8.GetString(buf, 0, read));
                        var text = pending.ToString();
                        int last = text.LastIndexOf('\n');
                        if (last >= 0)
                        {
                            foreach (var raw in text[..last].Split('\n'))
                            {
                                var line = raw.TrimEnd('\r');
                                if (line.Length == 0) continue;
                                var lvl = Classify(line);
                                if (lvl == LogLevel.Error) errors++;
                                else if (lvl == LogLevel.Warn) warns++;
                                // Повторяющиеся предупреждения (каждый кадр) пишем один раз.
                                if (lvl != LogLevel.Info && !seen.Add(line)) continue;
                                AppLog.Write(lvl, "game", line);
                            }
                            pending.Clear().Append(text[(last + 1)..]);
                        }
                    }
                }
                catch (IOException) { }
            }

            bool running = CubemapBuilder.IsGameRunning();
            if (running) { seenGame = true; goneSince = null; }
            else if (seenGame) goneSince ??= DateTime.Now;
            if (goneSince is { } g && DateTime.Now - g > TimeSpan.FromSeconds(4)) break;
            if (!seenGame && sw.Elapsed > TimeSpan.FromSeconds(90)) break;
            await Task.Delay(400, ct).ContinueWith(_ => { });
        }
        AppLog.Info("test", L.T($"Игра закрыта. В консоли игры: предупреждений {warns}, ошибок {errors}.",
            $"The game was closed. Game console: {warns} warnings, {errors} errors."));
        return (warns, errors);
    }
}

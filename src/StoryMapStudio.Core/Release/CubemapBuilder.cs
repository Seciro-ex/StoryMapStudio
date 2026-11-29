using System.Diagnostics;
using StoryMapStudio.Core.Formats;
using StoryMapStudio.Core.Game;
using StoryMapStudio.Core.Tools;

namespace StoryMapStudio.Core.Release;

/// <summary>
/// Автосборка кубмапов: копирует карту в garrysmod/maps, запускает игру с -buildcubemaps
/// (движок строит кубмапы, вшивает их в BSP и закрывается), затем забирает BSP обратно.
/// Для карт с HDR делается два прохода: LDR и HDR.
/// </summary>
public sealed class CubemapBuilder(GameInstall game, Action<string> log)
{
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(15);

    public string GameExe
    {
        get
        {
            foreach (var p in new[] { Path.Combine(game.Root, "gmod.exe"), Path.Combine(game.Root, "bin", "win64", "gmod.exe"),
                         Path.Combine(game.Root, "hl2.exe") })
                if (File.Exists(p)) return p;
            throw new ToolFailedException(L.T("Не найден gmod.exe в папке игры.", "gmod.exe not found in the game folder."));
        }
    }

    public static bool IsGameRunning() => Process.GetProcesses().Any(p =>
    {
        try { return p.ProcessName.Equals("gmod", StringComparison.OrdinalIgnoreCase) || p.ProcessName.Equals("hl2", StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    });

    public static bool IsSteamRunning() => Process.GetProcessesByName("steam").Length > 0;

    /// <summary>Строит кубмапы в bspPath (файл изменяется на месте). Возвращает число найденных текстур кубмапов.</summary>
    public async Task<int> BuildAsync(string bspPath, CancellationToken ct = default)
    {
        using var op = AppLog.Begin("cubemaps", L.T("Сборка кубмапов", "Building cubemaps"), bspPath);
        try
        {
            return await BuildCoreAsync(bspPath, ct);
        }
        catch (Exception e)
        {
            op.Fail(e);
            throw;
        }
    }

    private async Task<int> BuildCoreAsync(string bspPath, CancellationToken ct)
    {
        var name = Path.GetFileNameWithoutExtension(bspPath);
        var bsp = BspFile.Open(bspPath);
        int samples = bsp.Lumps[42].Length / 16;
        if (samples == 0)
        {
            log(L.T("! На карте нет env_cubemap — собирать нечего.", "! The map has no env_cubemap — nothing to build."));
            return 0;
        }
        if (IsGameRunning()) throw new ToolFailedException(L.T("Garry's Mod уже запущен — закройте его перед сборкой кубмапов.",
            "Garry's Mod is already running — close it before building cubemaps."));
        if (!IsSteamRunning()) throw new ToolFailedException(L.T("Steam не запущен — без него игра не стартует.",
            "Steam is not running — the game will not start without it."));

        // Копия в папку игры (существующую карту с тем же именем сохраняем).
        var target = Path.Combine(game.MapsDir, name + ".bsp");
        string? backup = null;
        if (File.Exists(target) && !Path.GetFullPath(target).Equals(Path.GetFullPath(bspPath), StringComparison.OrdinalIgnoreCase))
        {
            backup = target + ".sms-backup";
            File.Copy(target, backup, overwrite: true);
        }
        File.Copy(bspPath, target, overwrite: true);
        log(L.T($"Кубмапов на карте: {samples}. Карта скопирована в {target}", $"Cubemaps on the map: {samples}. The map was copied to {target}"));

        bool hdr = bsp.Lumps[53].Length > 0;
        var passes = hdr ? new[] { 0, 2 } : new[] { 0 };
        try
        {
            foreach (var level in passes)
            {
                ct.ThrowIfCancellationRequested();
                log(L.T($"-- Запуск игры: кубмапы {(level == 2 ? "HDR" : "LDR")}. Окно игры закроется само.",
                    $"-- Starting the game: {(level == 2 ? "HDR" : "LDR")} cubemaps. The game window closes by itself."));
                var args = $"-game garrysmod -windowed -noborder -w 1024 -h 768 -novid -nojoy -nosteamcontroller -multirun " +
                           $"-buildcubemaps +mat_specular 0 +mat_hdr_level {level} +sv_cheats 1 +maxplayers 1 +map {name}";
                var sw = Stopwatch.StartNew();
                var psi = new ProcessStartInfo(GameExe, args) { WorkingDirectory = game.Root, UseShellExecute = false };
                AppLog.Debug("process", L.T("Запуск: ", "Start: ") + $"\"{psi.FileName}\" {args}");
                using var p = Process.Start(psi) ?? throw new ToolFailedException(L.T("Не удалось запустить игру.", "Cannot start the game."));
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(Timeout);
                try
                {
                    await p.WaitForExitAsync(timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    try { p.Kill(entireProcessTree: true); } catch { }
                    if (ct.IsCancellationRequested) throw;
                    throw new ToolFailedException(L.T($"Игра не закрылась за {Timeout.TotalMinutes:0} мин — сборка кубмапов прервана.",
                        $"The game did not close within {Timeout.TotalMinutes:0} min — cubemap building was aborted."));
                }
                log(L.T($"   игра закрылась через {sw.Elapsed:mm\\:ss} (код {p.ExitCode})", $"   the game closed after {sw.Elapsed:mm\\:ss} (code {p.ExitCode})"));
                // Лаунчер gmod.exe может запустить игру отдельным процессом — ждём, пока она закроется.
                var wait = Stopwatch.StartNew();
                while (IsGameRunning() && wait.Elapsed < Timeout)
                {
                    ct.ThrowIfCancellationRequested();
                    await Task.Delay(1000, ct);
                }
            }

            var built = BspFile.Open(target).ListPakfile().Count(f =>
                f.StartsWith($"materials/maps/{name}/c", StringComparison.OrdinalIgnoreCase) && f.EndsWith(".vtf", StringComparison.OrdinalIgnoreCase));
            if (built == 0)
                throw new ToolFailedException(L.T("Игра закрылась, но кубмапов в карте нет. Откройте журнал игры (garrysmod/console.log) " +
                                                  "или соберите вручную: map " + name + " → buildcubemaps.",
                    "The game closed, but the map has no cubemaps. Check the game log (garrysmod/console.log) " +
                    "or build them manually: map " + name + " → buildcubemaps."));
            File.Copy(target, bspPath, overwrite: true);
            log(L.T($"Кубмапы собраны: {built} текстур", $"Cubemaps built: {built} textures"));
            return built;
        }
        finally
        {
            if (backup is not null)
            {
                File.Copy(backup, target, overwrite: true);
                File.Delete(backup);
            }
        }
    }
}

using StoryMapStudio.Core.Assets;
using StoryMapStudio.Core.Formats;
using StoryMapStudio.Core.Game;
using StoryMapStudio.Core.Tools;

namespace StoryMapStudio.Core.Decompile;

public sealed class DecompileOptions
{
    public required string BspPath { get; init; }
    public required string OutputDir { get; init; }
    /// <summary>BSP → VMF через BSPSource.</summary>
    public bool MakeVmf { get; init; } = true;
    /// <summary>Распаковать встроенный контент (pakfile).</summary>
    public bool ExtractPakfile { get; init; } = true;
    /// <summary>Пропустить materials/maps/&lt;карта&gt;/ — патчи кубмапов, при перекомпиляции они создаются заново.</summary>
    public bool SkipCubemapPatches { get; init; } = true;
    /// <summary>Декомпилировать модели из pakfile в исходники (QC/SMD) через Crowbar.</summary>
    public bool DecompileModels { get; init; }
    /// <summary>Скопировать контент в garrysmod/addons/&lt;имя&gt;, чтобы Hammer видел модели и текстуры.</summary>
    public bool MountForHammer { get; init; } = true;
    /// <summary>Записать отчёт о внешних зависимостях (аддоны Workshop, отсутствующие файлы).</summary>
    public bool WriteDependencyReport { get; init; } = true;
}

public sealed class DecompileResult
{
    public string? VmfPath { get; set; }
    public string ContentDir { get; set; } = "";
    public int PakFiles { get; set; }
    public string? MountedAddonDir { get; set; }
    public string? ReportPath { get; set; }
}

/// <summary>Декомпиляция карты: VMF + контент + исходники моделей.</summary>
public sealed class MapDecompiler(AppSettings settings, GameInstall game, Action<string> log)
{
    public async Task<DecompileResult> RunAsync(DecompileOptions o, CancellationToken ct = default)
    {
        Directory.CreateDirectory(o.OutputDir);
        var name = Path.GetFileNameWithoutExtension(o.BspPath);
        using var file = AppLog.AddFile(Path.Combine(o.OutputDir, "decompile.log"));
        using var op = AppLog.Begin("decompile", L.T("Декомпиляция ", "Decompiling ") + name,
            $"bsp={o.BspPath}, vmf={o.MakeVmf}, pak={o.ExtractPakfile}, models={o.DecompileModels}, mount={o.MountForHammer}");
        try
        {
            return await RunCoreAsync(o, name, ct);
        }
        catch (Exception e)
        {
            op.Fail(e);
            throw;
        }
    }

    private async Task<DecompileResult> RunCoreAsync(DecompileOptions o, string name, CancellationToken ct)
    {
        var bsp = BspFile.Open(o.BspPath);
        var result = new DecompileResult { ContentDir = Path.Combine(o.OutputDir, "content") };
        log(L.T("== Декомпиляция ", "== Decompiling ") + $"{name} (VBSP v{bsp.Version}) → {o.OutputDir}");

        if (o.MakeVmf)
        {
            ct.ThrowIfCancellationRequested();
            var vmf = Path.Combine(o.OutputDir, name + ".vmf");
            await RunBspSourceAsync(o.BspPath, vmf, ct);
            if (!File.Exists(vmf)) throw new ToolFailedException(L.T("BSPSource не создал VMF — смотрите лог выше.", "BSPSource did not create a VMF — see the log above."));
            result.VmfPath = vmf;
            log($"VMF: {vmf}");
        }

        if (o.ExtractPakfile)
        {
            ct.ThrowIfCancellationRequested();
            log(L.T("Распаковка встроенного контента...", "Extracting embedded content..."));
            result.PakFiles = bsp.ExtractPakfile(result.ContentDir, log);
            if (o.SkipCubemapPatches)
            {
                var patches = Path.Combine(result.ContentDir, "materials", "maps", name);
                if (Directory.Exists(patches)) Directory.Delete(patches, recursive: true);
            }
            log(L.T($"Файлов распаковано: {result.PakFiles}", $"Files extracted: {result.PakFiles}"));
        }

        if (o.DecompileModels && Directory.Exists(result.ContentDir))
        {
            var mdls = Directory.EnumerateFiles(result.ContentDir, "*.mdl", SearchOption.AllDirectories).ToList();
            if (mdls.Count > 0)
            {
                if (settings.CrowbarPath is not { } crowbar || !File.Exists(crowbar))
                    log(L.T("! Crowbar не указан в настройках — модели не декомпилированы.", "! Crowbar is not set in Settings — models were not decompiled."));
                else if (Path.GetFileName(crowbar).Equals("Crowbar.exe", StringComparison.OrdinalIgnoreCase))
                    log(L.T("! Указан Crowbar.exe — это версия с окном, она не понимает командную строку. " +
                            "Нужен CrowbarCommandLineDecomp.exe (отдельная сборка Crowbar для командной строки).",
                        "! Crowbar.exe is set — it is the windowed version and does not understand the command line. " +
                        "You need CrowbarCommandLineDecomp.exe (a separate command-line build of Crowbar)."));
                else
                {
                    var srcDir = Path.Combine(o.OutputDir, "modelsrc");
                    foreach (var mdl in mdls)
                    {
                        ct.ThrowIfCancellationRequested();
                        var rel = Path.GetRelativePath(result.ContentDir, Path.GetDirectoryName(mdl)!);
                        var outDir = Path.Combine(srcDir, rel, Path.GetFileNameWithoutExtension(mdl));
                        Directory.CreateDirectory(outDir);
                        var a = settings.CrowbarArgs.Replace("{mdl}", mdl).Replace("{out}", outDir);
                        int code = await ProcessRunner.RunAsync(crowbar, a, null, log, ct);
                        if (code != 0) log(L.T($"! Crowbar: ошибка на {Path.GetFileName(mdl)} (код {code})", $"! Crowbar: failed on {Path.GetFileName(mdl)} (code {code})"));
                    }
                    log(L.T("Исходники моделей: ", "Model sources: ") + srcDir);
                }
            }
        }

        if (o.MountForHammer && Directory.Exists(result.ContentDir) && result.PakFiles > 0)
        {
            var addon = Path.Combine(game.AddonsDir, "sms_" + name);
            log(L.T("Подключение контента к игре и Hammer: ", "Mounting content for the game and Hammer: ") + addon);
            CopyDir(result.ContentDir, addon);
            result.MountedAddonDir = addon;
        }

        if (o.WriteDependencyReport)
        {
            ct.ThrowIfCancellationRequested();
            log(L.T("Анализ внешних зависимостей...", "Analysing external dependencies..."));
            var idx = ContentIndex.Build(game, settings.ExtraContentDirs, log);
            var report = new DependencyCollector(idx, log).Collect(bsp);
            result.ReportPath = Path.Combine(o.OutputDir, "dependencies.txt");
            await File.WriteAllTextAsync(result.ReportPath, report.ToText(idx), new System.Text.UTF8Encoding(true), ct);
            int missing = report.Of(AssetSource.Missing).Count();
            int addons = report.Of(AssetSource.WorkshopAddon).Select(a => a.Location).Distinct().Count();
            log(L.T($"Отчёт: {result.ReportPath} (не найдено: {missing}, нужно аддонов Workshop: {addons})",
                $"Report: {result.ReportPath} (missing: {missing}, Workshop addons needed: {addons})"));
        }

        log(L.T("== Декомпиляция завершена", "== Decompiling finished"));
        return result;
    }

    private async Task RunBspSourceAsync(string bsp, string vmf, CancellationToken ct)
    {
        var tool = settings.BspSourcePath;
        if (string.IsNullOrEmpty(tool) || !File.Exists(tool))
            throw new ToolFailedException(L.T("Не указан BSPSource. Скачайте его (github.com/ata4/bspsrc/releases) и укажите путь в настройках.",
                "BSPSource is not set. Download it (github.com/ata4/bspsrc/releases) and set the path in Settings."));

        var toolArgs = settings.BspSourceArgs.Replace("{bsp}", bsp).Replace("{out}", vmf);
        string exe, args;
        var ext = Path.GetExtension(tool).ToLowerInvariant();
        if (ext == ".jar")
        {
            exe = ResolveJava() ?? throw new ToolFailedException(L.T("Для bspsrc.jar нужна Java — укажите java.exe в настройках.",
                "bspsrc.jar needs Java — set java.exe in Settings."));
            args = $"-jar \"{tool}\" {toolArgs}";
        }
        else if (ext is ".bat" or ".cmd")
        {
            exe = Environment.GetEnvironmentVariable("ComSpec") ?? @"C:\Windows\System32\cmd.exe";
            args = $"/c \"\"{tool}\" {toolArgs}\"";
        }
        else
        {
            exe = tool;
            args = toolArgs;
        }
        log("BSPSource: BSP → VMF...");
        await ProcessRunner.RunCheckedAsync(exe, args, Path.GetDirectoryName(tool), log, ct);
    }

    private string? ResolveJava()
    {
        if (settings.JavaPath is { } j && File.Exists(j)) return j;
        var home = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (home is not null && File.Exists(Path.Combine(home, "bin", "java.exe"))) return Path.Combine(home, "bin", "java.exe");
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var p = Path.Combine(dir.Trim(), "java.exe");
            if (File.Exists(p)) return p;
        }
        return null;
    }

    internal static void CopyDir(string from, string to)
    {
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(to, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(f, dest, overwrite: true);
        }
    }
}

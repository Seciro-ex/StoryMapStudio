using System.Text;
using System.Text.Json;
using StoryMapStudio.Core.Assets;
using StoryMapStudio.Core.Formats;
using StoryMapStudio.Core.Game;
using StoryMapStudio.Core.Tools;

namespace StoryMapStudio.Core.Release;

public enum CompileProfile
{
    /// <summary>Без компиляции: на входе готовый BSP (например, после buildcubemaps).</summary>
    None,
    /// <summary>Быстро, для проверки: vvis -fast, vrad -fast -ldr.</summary>
    Fast,
    /// <summary>Обычная: vrad -both.</summary>
    Normal,
    /// <summary>Релизная: vrad -final -both -StaticPropLighting.</summary>
    Final,
}

public enum AssetTarget
{
    /// <summary>Упаковать контент внутрь BSP (bspzip) — карта самодостаточна.</summary>
    Bsp,
    /// <summary>Положить контент рядом с картой в аддон .gma — BSP меньше, удобно для больших сюжетных карт.</summary>
    Gma,
}

public sealed class ReleaseOptions
{
    /// <summary>VMF (будет скомпилирован) или BSP (только упаковка).</summary>
    public required string InputPath { get; init; }
    public CompileProfile Profile { get; init; } = CompileProfile.Normal;
    public bool PackAssets { get; init; } = true;
    /// <summary>Запустить игру с -buildcubemaps и вшить кубмапы в карту (до упаковки).</summary>
    public bool BuildCubemaps { get; init; }
    public AssetTarget AssetTarget { get; init; } = AssetTarget.Bsp;
    /// <summary>Паковать файлы из подключённых игр (mount.cfg). Учтите лицензии.</summary>
    public bool IncludeMountedContent { get; init; }
    /// <summary>Паковать файлы, найденные только в аддонах Workshop.</summary>
    public bool IncludeWorkshopAddonContent { get; init; }
    /// <summary>Остановиться, если какие-то файлы не найдены.</summary>
    public bool FailOnMissing { get; init; }
    public bool CopyToGame { get; init; } = true;
    public bool MakeGma { get; init; }
    public string? AddonTitle { get; init; }
    public string[] AddonTags { get; init; } = { "scenic" };
    public string? OutputDir { get; init; }
    public string? ExtraVbspArgs { get; init; }
    public string? ExtraVvisArgs { get; init; }
    public string? ExtraVradArgs { get; init; }
}

public sealed class ReleaseResult
{
    public string BspPath { get; set; } = "";
    public string? GmaPath { get; set; }
    public DependencyReport? Report { get; set; }
    public string? ReportPath { get; set; }
    public int PackedFiles { get; set; }
    public List<string> Warnings { get; } = new();
}

/// <summary>Подготовка к релизу: компиляция → сбор зависимостей → упаковка → .gma.</summary>
public sealed class ReleasePipeline(AppSettings settings, GameInstall game, Action<string> log)
{
    public async Task<ReleaseResult> RunAsync(ReleaseOptions o, CancellationToken ct = default)
    {
        var input = Path.GetFullPath(o.InputPath);
        var name = Path.GetFileNameWithoutExtension(input);
        var outDir = o.OutputDir ?? Path.Combine(settings.LibraryDir, "releases", name);
        Directory.CreateDirectory(outDir);
        // Полный журнал этой операции рядом с результатом.
        using var file = AppLog.AddFile(Path.Combine(outDir, "release.log"));
        using var op = AppLog.Begin("release", L.T("Релиз ", "Release ") + name,
            $"input={input}, profile={o.Profile}, pack={o.PackAssets}/{o.AssetTarget}, gma={o.MakeGma}, " +
            $"install={o.CopyToGame}, cubemaps={o.BuildCubemaps}, mounted={o.IncludeMountedContent}, workshop={o.IncludeWorkshopAddonContent}");
        try
        {
            return await RunCoreAsync(o, input, name, outDir, ct);
        }
        catch (Exception e)
        {
            op.Fail(e);
            throw;
        }
    }

    private async Task<ReleaseResult> RunCoreAsync(ReleaseOptions o, string input, string name, string outDir, CancellationToken ct)
    {
        var result = new ReleaseResult();
        log(L.T("== Подготовка к релизу: ", "== Preparing release: ") + $"{name} → {outDir}");

        // 1. Компиляция
        string compiledBsp;
        if (input.EndsWith(".vmf", StringComparison.OrdinalIgnoreCase))
        {
            if (o.Profile == CompileProfile.None)
            {
                compiledBsp = Path.ChangeExtension(input, ".bsp");
                if (!File.Exists(compiledBsp)) throw new ToolFailedException(L.T($"Компиляция выключена, а {compiledBsp} не существует.",
                    $"Compiling is off, but {compiledBsp} does not exist."));
            }
            else
            {
                Versions.VmfVersions.Save(input, L.T($"перед компиляцией ({o.Profile})", $"before compiling ({o.Profile})"));
                compiledBsp = await CompileAsync(input, o, result, ct);
            }
        }
        else compiledBsp = input;

        // Работаем с копией — исходный BSP не трогаем.
        var finalBsp = Path.Combine(outDir, name + ".bsp");
        if (!Path.GetFullPath(compiledBsp).Equals(finalBsp, StringComparison.OrdinalIgnoreCase))
            File.Copy(compiledBsp, finalBsp, overwrite: true);
        result.BspPath = finalBsp;

        if (o.BuildCubemaps)
        {
            ct.ThrowIfCancellationRequested();
            log(L.T("Сборка кубмапов в игре...", "Building cubemaps in the game..."));
            await new CubemapBuilder(game, log).BuildAsync(finalBsp, ct);
            result.Warnings.RemoveAll(w => w.Contains("buildcubemaps"));
        }

        // 2. Зависимости
        ct.ThrowIfCancellationRequested();
        log(L.T("Сбор зависимостей...", "Collecting dependencies..."));
        var extra = new List<string>(settings.ExtraContentDirs);
        var vmfDir = Path.GetDirectoryName(input)!;
        // Папка content/ рядом с VMF (так её создаёт декомпилятор) — тоже контент проекта.
        var localContent = Path.Combine(vmfDir, "content");
        if (Directory.Exists(localContent)) extra.Insert(0, localContent);

        var idx = ContentIndex.Build(game, extra, log);
        var report = new DependencyCollector(idx, log).Collect(BspFile.Open(finalBsp));
        result.Report = report;
        result.ReportPath = Path.Combine(outDir, "dependencies.txt");
        await File.WriteAllTextAsync(result.ReportPath, report.ToText(idx), new System.Text.UTF8Encoding(true), ct);

        var missing = report.Of(AssetSource.Missing).ToList();
        if (missing.Count > 0)
        {
            var msg = L.T($"Не найдено файлов: {missing.Count} (список в {result.ReportPath})", $"Missing files: {missing.Count} (list in {result.ReportPath})");
            result.Warnings.Add(msg);
            log("! " + msg);
            foreach (var m in missing.Take(15)) log("    " + m.GamePath);
            if (o.FailOnMissing) throw new ToolFailedException(L.T("Есть отсутствующие файлы — релиз остановлен.", "Some files are missing — the release was stopped."));
        }
        var addonDeps = report.Of(AssetSource.WorkshopAddon).Select(a => a.Location).Distinct().Count();
        if (addonDeps > 0 && !o.IncludeWorkshopAddonContent)
        {
            var msg = L.T($"Карта использует контент из {addonDeps} аддонов Workshop — укажите их как Required Items при публикации.",
                $"The map uses content from {addonDeps} Workshop addons — list them as Required Items when publishing.");
            result.Warnings.Add(msg);
            log("! " + msg);
        }

        // 3. Что упаковывать
        var toPack = report.Assets.Where(a =>
            a.Source == AssetSource.Custom ||
            (a.Source == AssetSource.Mounted && o.IncludeMountedContent) ||
            (a.Source == AssetSource.WorkshopAddon && o.IncludeWorkshopAddonContent)).ToList();

        var addonDir = Path.Combine(outDir, "addon");
        if (o.MakeGma || o.AssetTarget == AssetTarget.Gma)
        {
            if (Directory.Exists(addonDir)) Directory.Delete(addonDir, recursive: true);
            Directory.CreateDirectory(Path.Combine(addonDir, "maps"));
        }

        if (o.PackAssets && toPack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            if (o.AssetTarget == AssetTarget.Bsp)
                await PackIntoBspAsync(finalBsp, toPack, idx, outDir, ct);
            else
                foreach (var a in toPack) WriteAsset(idx, a, Path.Combine(addonDir, a.GamePath));
            result.PackedFiles = toPack.Count;
            log(L.T($"Упаковано файлов: {toPack.Count}", $"Packed files: {toPack.Count}") +
                (o.AssetTarget == AssetTarget.Bsp ? L.T(" (в BSP)", " (into the BSP)") : L.T(" (в аддон)", " (into the addon)")));
        }
        else log(L.T("Упаковывать нечего — все файлы есть в базовой игре или уже внутри BSP.",
            "Nothing to pack — all files are in the base game or already inside the BSP."));

        // 4. Копия в игру
        if (o.CopyToGame)
        {
            var dest = Path.Combine(game.MapsDir, name + ".bsp");
            File.Copy(finalBsp, dest, overwrite: true);
            log(L.T("Скопировано в игру: ", "Copied to the game: ") + dest);
        }

        // 5. Аддон .gma
        if (o.MakeGma)
        {
            ct.ThrowIfCancellationRequested();
            result.GmaPath = await MakeGmaAsync(o, name, finalBsp, vmfDir, addonDir, outDir, ct);
        }

        log(L.T("== Готово", "== Done"));
        foreach (var w in result.Warnings) log("! " + w);
        return result;
    }

    /// <summary>Только компиляция VMF (для тестового запуска и серии карт). Перед ней сохраняется версия VMF.</summary>
    public async Task<string> CompileOnlyAsync(string vmf, CompileProfile profile, CancellationToken ct = default)
    {
        Versions.VmfVersions.Save(vmf, L.T($"перед компиляцией ({profile})", $"before compiling ({profile})"));
        return await CompileAsync(Path.GetFullPath(vmf), new ReleaseOptions { InputPath = vmf, Profile = profile }, new ReleaseResult(), ct);
    }

    private async Task<string> CompileAsync(string vmf, ReleaseOptions o, ReleaseResult result, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(vmf)!;
        var stem = Path.Combine(dir, Path.GetFileNameWithoutExtension(vmf));
        var gameArg = $"-game \"{game.GameDir}\"";
        var lin = stem + ".lin";
        if (File.Exists(lin)) File.Delete(lin);

        log($"-- VBSP ({o.Profile})");
        await ProcessRunner.RunCheckedAsync(game.Vbsp, $"{gameArg} {o.ExtraVbspArgs} \"{stem}\"", dir, log, ct);
        if (File.Exists(lin))
            throw new ToolFailedException(L.T($"Карта протекает (leak)! Загрузите {Path.GetFileName(lin)} в Hammer: Map → Load Pointfile.",
                $"The map leaks! Load {Path.GetFileName(lin)} in Hammer: Map → Load Pointfile."));

        var visArgs = o.Profile == CompileProfile.Fast ? "-fast" : "";
        log("-- VVIS");
        await ProcessRunner.RunCheckedAsync(game.Vvis, $"{gameArg} {visArgs} {o.ExtraVvisArgs} \"{stem}\"", dir, log, ct);

        var radArgs = o.Profile switch
        {
            CompileProfile.Fast => "-fast -ldr",
            CompileProfile.Final => "-final -both -StaticPropLighting -StaticPropPolys",
            _ => "-both",
        };
        log("-- VRAD");
        await ProcessRunner.RunCheckedAsync(game.Vrad, $"{gameArg} {radArgs} {o.ExtraVradArgs} \"{stem}\"", dir, log, ct);

        var bsp = stem + ".bsp";
        if (!File.Exists(bsp)) throw new ToolFailedException(L.T("Компиляция не создала BSP.", "Compiling did not produce a BSP."));
        result.Warnings.Add(L.T("Не забудьте собрать кубмапы: включите «Собрать кубмапы в игре» или запустите карту и введите buildcubemaps.",
            "Remember to build cubemaps: enable “Build cubemaps in the game” or run the map and type buildcubemaps."));
        return bsp;
    }

    private async Task PackIntoBspAsync(string bsp, List<ResolvedAsset> assets, ContentIndex idx, string outDir, CancellationToken ct)
    {
        var staging = Path.Combine(outDir, "_staging");
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        var list = new StringBuilder();
        foreach (var a in assets)
        {
            // Файлы из папок берём как есть, из VPK/GMA — извлекаем во временную папку.
            string src;
            if (a.Source == AssetSource.Custom && a.Location is { } loc && File.Exists(loc)) src = loc;
            else
            {
                src = Path.Combine(staging, a.GamePath);
                WriteAsset(idx, a, src);
            }
            list.Append(a.GamePath).Append('\n').Append(Path.GetFullPath(src)).Append('\n');
        }
        var listPath = Path.Combine(outDir, "pack_list.txt");
        await File.WriteAllTextAsync(listPath, list.ToString(), new UTF8Encoding(false), ct);

        var packed = Path.Combine(outDir, "_packed.bsp");
        if (File.Exists(packed)) File.Delete(packed);
        log("-- BSPZIP");
        await ProcessRunner.RunCheckedAsync(game.BspZip,
            // -addorupdatelist: повторная упаковка обновляет уже лежащие в BSP файлы.
            // Лишние аргументы (например -game) bspzip из GMod не принимает.
            $"-addorupdatelist \"{bsp}\" \"{listPath}\" \"{packed}\"", outDir, log, ct);
        if (!File.Exists(packed)) throw new ToolFailedException(L.T("bspzip не создал файл.", "bspzip did not produce a file."));

        // Проверяем, что файлы действительно попали в pakfile.
        var inPak = new HashSet<string>(BspFile.Open(packed).ListPakfile().Select(VpkFile.Normalize));
        var lost = assets.Where(a => !inPak.Contains(a.GamePath)).ToList();
        if (lost.Count > 0)
            throw new ToolFailedException(L.T($"bspzip не упаковал {lost.Count} файлов, например {lost[0].GamePath}",
                $"bspzip did not pack {lost.Count} files, e.g. {lost[0].GamePath}"));

        File.Move(packed, bsp, overwrite: true);
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
    }

    private static void WriteAsset(ContentIndex idx, ResolvedAsset a, string dest)
    {
        var bytes = idx.ReadBytes(a.GamePath) ?? throw new FileNotFoundException(a.GamePath);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.WriteAllBytes(dest, bytes);
    }

    private async Task<string> MakeGmaAsync(ReleaseOptions o, string name, string bsp, string vmfDir, string addonDir,
        string outDir, CancellationToken ct)
    {
        File.Copy(bsp, Path.Combine(addonDir, "maps", name + ".bsp"), overwrite: true);

        // Иконка карты для меню: <имя>.png рядом с VMF.
        var thumb = Path.Combine(vmfDir, name + ".png");
        if (File.Exists(thumb))
        {
            Directory.CreateDirectory(Path.Combine(addonDir, "maps", "thumb"));
            File.Copy(thumb, Path.Combine(addonDir, "maps", "thumb", name + ".png"), overwrite: true);
        }

        var addonJson = new
        {
            title = o.AddonTitle ?? name,
            type = "map",
            tags = o.AddonTags,
            ignore = new[] { "*.vmf", "*.vmx", "*.log", "*.txt.bak" },
        };
        await File.WriteAllTextAsync(Path.Combine(addonDir, "addon.json"),
            JsonSerializer.Serialize(addonJson, new JsonSerializerOptions { WriteIndented = true }), ct);

        var gma = Path.Combine(outDir, name + ".gma");
        if (File.Exists(gma)) File.Delete(gma);
        log("-- GMAD");
        await ProcessRunner.RunCheckedAsync(game.Gmad, $"create -folder \"{addonDir}\" -out \"{gma}\"", outDir, log, ct);
        if (!File.Exists(gma)) throw new ToolFailedException(L.T("gmad не создал .gma (проверьте, что все файлы разрешены для аддонов).",
            "gmad did not create the .gma (check that all files are allowed in addons)."));
        log(L.T("Аддон: ", "Addon: ") + gma);
        log(L.T("Публикация: ", "Publishing: ") + "gmpublish.exe create -addon \"" + gma + "\" -icon " + L.T("<картинка 512x512.jpg>", "<image 512x512.jpg>"));
        return gma;
    }
}

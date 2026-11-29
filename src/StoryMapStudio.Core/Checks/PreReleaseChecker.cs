using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using StoryMapStudio.Core.Assets;
using StoryMapStudio.Core.Formats;
using StoryMapStudio.Core.Game;
using StoryMapStudio.Core.Logic;

namespace StoryMapStudio.Core.Checks;

public enum CheckSeverity { Error, Warning, Info, Ok }

public sealed record CheckItem(CheckSeverity Severity, string Category, string Title, string Detail = "",
    double? Value = null, double? Limit = null)
{
    public double? Percent => Value is { } v && Limit is { } l && l > 0 ? v / l * 100 : null;
    public string SeverityText => Severity switch
    {
        CheckSeverity.Error => L.T("Ошибка", "Error"),
        CheckSeverity.Warning => L.T("Внимание", "Warning"),
        CheckSeverity.Info => L.T("Инфо", "Info"),
        _ => "OK",
    };
}

public sealed class CheckReport
{
    public string? VmfPath { get; init; }
    public string? BspPath { get; init; }
    public List<CheckItem> Items { get; } = new();
    public int Errors => Items.Count(i => i.Severity == CheckSeverity.Error);
    public int Warnings => Items.Count(i => i.Severity == CheckSeverity.Warning);

    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine(L.T("Проверка перед релизом: ", "Pre-release checks: ") + (BspPath ?? VmfPath));
        sb.AppendLine(L.T($"Ошибок: {Errors}, предупреждений: {Warnings}", $"Errors: {Errors}, warnings: {Warnings}"));
        foreach (var g in Items.GroupBy(i => i.Category))
        {
            sb.AppendLine().AppendLine($"[{g.Key}]");
            foreach (var i in g)
            {
                var pct = i.Percent is { } p ? $"  ({i.Value:N0} / {i.Limit:N0}, {p:F0}%)" : "";
                sb.AppendLine($"  {i.SeverityText,-9} {i.Title}{pct}");
                if (i.Detail.Length > 0) sb.AppendLine("            " + i.Detail.Replace("\n", "\n            "));
            }
        }
        return sb.ToString();
    }
}

/// <summary>
/// Проверка карты перед выпуском: лимиты движка, освещение и vis, кубмапы, точки появления,
/// переключаемые лампы, логика, отсутствующий контент, имена файлов для Linux-серверов.
/// </summary>
public sealed class PreReleaseChecker(AppSettings settings, GameInstall game)
{
    // Лимиты Source SDK 2013 (bspfile.h): (ламп, размер записи, предел, название).
    private static (int lump, int size, int max, string name)[] Limits =>
    [
        (14, 48, 1024, L.T("Брашевые модели (func_*)", "Brush models (func_*)")),
        (18, 12, 8192, L.T("Браши", "Brushes")),
        (19, 8, 65536, L.T("Стороны брашей", "Brush sides")),
        (1, 20, 65536, L.T("Плоскости", "Planes")),
        (3, 12, 65536, L.T("Вершины", "Vertices")),
        (7, 56, 65536, L.T("Грани", "Faces")),
        (6, 72, 12288, "Texinfo"),
        (2, 32, 2048, L.T("Texdata (разные материалы)", "Texdata (distinct materials)")),
        (26, 176, 2048, L.T("Дисплейсменты", "Displacements")),
        (45, 352, 512, L.T("Оверлеи", "Overlays")),
    ];
    private const int MaxEntString = 384 * 1024;
    private const int MaxEntities = 8192;
    private const int MaxNodes = 4096;
    private const int MaxSwitchableLights = 32;

    private static string CatName => L.T("Имя карты", "Map name");
    private static string CatCompile => L.T("Компиляция", "Compile");
    private static string CatLimits => L.T("Лимиты движка", "Engine limits");
    private static string CatCubemaps => L.T("Кубмапы", "Cubemaps");
    private static string CatSize => L.T("Размер", "Size");
    private static string CatEntities => L.T("Сущности", "Entities");
    private static string CatLogic => L.T("Логика", "Logic");
    private static string CatContent => L.T("Контент", "Content");
    private static string CatGeometry => L.T("Геометрия", "Geometry");

    public CheckReport Run(string? vmfPath, string? bspPath, CancellationToken ct = default)
    {
        using var op = AppLog.Begin("checks", L.T("Проверка перед релизом", "Pre-release checks"), $"vmf={vmfPath}, bsp={bspPath}");
        var r = new CheckReport { VmfPath = vmfPath, BspPath = bspPath };
        var name = Path.GetFileNameWithoutExtension(bspPath ?? vmfPath ?? "");

        CheckName(r, name);
        if (vmfPath is not null) CheckVmf(r, vmfPath);

        if (bspPath is null || !File.Exists(bspPath))
        {
            r.Items.Add(new(CheckSeverity.Warning, CatCompile, L.T("Нет скомпилированного BSP", "No compiled BSP"),
                L.T("Большинство проверок (лимиты, освещение, контент) работают по BSP. Скомпилируйте карту.",
                    "Most checks (limits, lighting, content) work on the BSP. Compile the map.")));
            Log(r);
            return r;
        }

        var bsp = BspFile.Open(bspPath);
        ct.ThrowIfCancellationRequested();
        CheckLimits(r, bsp);
        CheckCompileStages(r, bsp, name);
        var ents = bsp.ReadEntities();
        CheckEntities(r, ents);
        ct.ThrowIfCancellationRequested();
        CheckLogic(r, bspPath);
        ct.ThrowIfCancellationRequested();
        CheckContent(r, bsp, vmfPath);
        Log(r);
        return r;
    }

    private static void Log(CheckReport r)
    {
        AppLog.Info("checks", L.T($"Проверка: ошибок {r.Errors}, предупреждений {r.Warnings}", $"Checks: {r.Errors} errors, {r.Warnings} warnings"));
        foreach (var i in r.Items.Where(i => i.Severity is CheckSeverity.Error or CheckSeverity.Warning))
            AppLog.Write(i.Severity == CheckSeverity.Error ? LogLevel.Warn : LogLevel.Info, "checks", $"{i.SeverityText}: {i.Title}");
    }

    private static void CheckName(CheckReport r, string name)
    {
        if (name.Length == 0) return;
        if (!Regex.IsMatch(name, "^[A-Za-z0-9_\\-]+$"))
            r.Items.Add(new(CheckSeverity.Error, CatName,
                L.T($"«{name}» содержит пробелы или не-латинские символы", $"“{name}” contains spaces or non-latin characters"),
                L.T("Команда map и серверы на Linux с таким именем работают плохо. Используйте латиницу, цифры, _ и -.",
                    "The map command and Linux servers handle such names badly. Use latin letters, digits, _ and -.")));
        else if (name.Any(char.IsUpper))
            r.Items.Add(new(CheckSeverity.Warning, CatName,
                L.T($"«{name}» содержит заглавные буквы", $"“{name}” contains capital letters"),
                L.T("На Linux-серверах имена файлов чувствительны к регистру, gmad тоже предупреждает об этом. Лучше переименовать VMF в нижний регистр до компиляции.",
                    "File names are case-sensitive on Linux servers, and gmad warns about it too. Rename the VMF to lowercase before compiling.")));
        else r.Items.Add(new(CheckSeverity.Ok, CatName, L.T($"«{name}» — корректное имя", $"“{name}” is a valid name")));
    }

    private static void CheckVmf(CheckReport r, string vmf)
    {
        var lin = Path.ChangeExtension(vmf, ".lin");
        if (File.Exists(lin) && File.GetLastWriteTime(lin) >= File.GetLastWriteTime(Path.ChangeExtension(vmf, ".bsp")).AddSeconds(-5))
            r.Items.Add(new(CheckSeverity.Error, CatCompile, L.T("Карта протекает (leak)", "The map leaks"),
                L.T($"Найден {Path.GetFileName(lin)}. В Hammer: Map → Load Pointfile — линия покажет дыру.",
                    $"Found {Path.GetFileName(lin)}. In Hammer: Map → Load Pointfile — the line shows the hole.")));
        var bsp = Path.ChangeExtension(vmf, ".bsp");
        if (File.Exists(bsp) && File.GetLastWriteTime(vmf) > File.GetLastWriteTime(bsp))
            r.Items.Add(new(CheckSeverity.Warning, CatCompile, L.T("VMF изменён после последней компиляции", "The VMF changed after the last compile"),
                L.T($"VMF: {File.GetLastWriteTime(vmf):dd.MM HH:mm}, BSP: {File.GetLastWriteTime(bsp):dd.MM HH:mm}. Проверка идёт по старому BSP.",
                    $"VMF: {File.GetLastWriteTime(vmf):dd.MM HH:mm}, BSP: {File.GetLastWriteTime(bsp):dd.MM HH:mm}. Checks use the old BSP.")));

        try
        {
            var root = KeyValues.ParseFile(vmf);
            int outside = 0;
            foreach (var e in root.Blocks("entity"))
                if (e["origin"] is { } o && o.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .Select(s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? Math.Abs(v) : 0)
                        .Any(v => v > 16384)) outside++;
            if (outside > 0)
                r.Items.Add(new(CheckSeverity.Error, CatGeometry, L.T($"Сущностей за пределами карты: {outside}", $"Entities outside the map: {outside}"),
                    L.T("Координаты больше ±16384 — движок их не поддерживает.", "Coordinates beyond ±16384 are not supported by the engine.")));
        }
        catch (Exception e) { r.Items.Add(new(CheckSeverity.Warning, CatCompile, L.T("Не удалось прочитать VMF", "Cannot read the VMF"), e.Message)); }
    }

    private static void CheckLimits(CheckReport r, BspFile bsp)
    {
        foreach (var (lump, size, max, name) in Limits)
            r.Items.Add(LimitItem(CatLimits, name, bsp.Lumps[lump].Length / size, max));
        r.Items.Add(LimitItem(CatLimits, L.T("Данные сущностей (байт)", "Entity data (bytes)"), bsp.Lumps[BspFile.LumpEntities].Length, MaxEntString));
    }

    private static CheckItem LimitItem(string cat, string name, double value, double limit)
    {
        double pct = value / limit * 100;
        var sev = pct > 100 ? CheckSeverity.Error : pct >= 80 ? CheckSeverity.Warning : CheckSeverity.Ok;
        return new CheckItem(sev, cat, name, pct >= 80
            ? L.T("Близко к пределу — карта может не скомпилироваться или падать.", "Close to the limit — the map may fail to compile or crash.")
            : "", value, limit);
    }

    private static void CheckCompileStages(CheckReport r, BspFile bsp, string name)
    {
        if (bsp.Lumps[4].Length == 0) // VISIBILITY
            r.Items.Add(new(CheckSeverity.Warning, CatCompile, L.T("VVIS не запускался", "VVIS was not run"),
                L.T("Без vis движок рисует всю карту сразу — сильно падает FPS. Скомпилируйте с vvis.",
                    "Without vis the engine draws the whole map at once — FPS drops a lot. Compile with vvis.")));
        else r.Items.Add(new(CheckSeverity.Ok, CatCompile, L.T("Видимость (vvis) рассчитана", "Visibility (vvis) computed")));

        bool ldr = bsp.Lumps[8].Length > 0, hdr = bsp.Lumps[53].Length > 0;
        if (!ldr && !hdr)
            r.Items.Add(new(CheckSeverity.Error, CatCompile, L.T("Нет освещения (vrad не запускался)", "No lighting (vrad was not run)"),
                L.T("Карта будет полностью яркой (fullbright) или чёрной.", "The map will be fully bright (fullbright) or black.")));
        else
            r.Items.Add(new(ldr && hdr ? CheckSeverity.Ok : CheckSeverity.Info, CatCompile,
                L.T("Освещение: ", "Lighting: ") + $"{(ldr ? "LDR" : "")}{(ldr && hdr ? " + " : "")}{(hdr ? "HDR" : "")}",
                ldr && hdr ? "" : L.T("Для лучшего вида компилируйте с -both.", "Compile with -both for the best look.")));

        var pak = bsp.ListPakfile();
        bool cubemapsBuilt = pak.Any(p => p.StartsWith($"materials/maps/{name}/c", StringComparison.OrdinalIgnoreCase)
                                          && p.EndsWith(".vtf", StringComparison.OrdinalIgnoreCase));
        int cubemapEnts = bsp.ReadEntities().Count(e => e["classname"] == "env_cubemap");
        // env_cubemap после компиляции из лампа сущностей убирается, поэтому смотрим лам кубмапов (42).
        int cubemaps = Math.Max(cubemapEnts, bsp.Lumps[42].Length / 16);
        if (cubemaps == 0)
            r.Items.Add(new(CheckSeverity.Warning, CatCubemaps, L.T("На карте нет env_cubemap", "The map has no env_cubemap"),
                L.T("Отражения (металл, вода, стекло) будут неправильными. Поставьте несколько env_cubemap.",
                    "Reflections (metal, water, glass) will be wrong. Place a few env_cubemap entities.")));
        else if (!cubemapsBuilt)
            r.Items.Add(new(CheckSeverity.Warning, CatCubemaps, L.T($"Кубмапы не собраны ({cubemaps} шт.)", $"Cubemaps are not built ({cubemaps})"),
                L.T("Включите «Собрать кубмапы в игре» в подготовке к релизу.", "Enable “Build cubemaps in the game” on the Release page.")));
        else r.Items.Add(new(CheckSeverity.Ok, CatCubemaps, L.T($"Кубмапы собраны ({cubemaps} шт.)", $"Cubemaps are built ({cubemaps})")));

        var size = new FileInfo(bsp.Path).Length;
        double pakMb = bsp.Lumps[BspFile.LumpPakfile].Length / 1024.0 / 1024.0;
        r.Items.Add(new(size > 250L << 20 ? CheckSeverity.Warning : CheckSeverity.Info, CatSize,
            L.T($"Размер BSP: {size / 1024.0 / 1024.0:F1} МБ", $"BSP size: {size / 1024.0 / 1024.0:F1} MB"),
            L.T($"Встроенный контент: {pakMb:F1} МБ", $"Embedded content: {pakMb:F1} MB") +
            (size > 250L << 20
                ? L.T(". Большие карты долго скачиваются с серверов — подумайте о контенте в отдельном аддоне.",
                    ". Big maps take long to download from servers — consider a separate content addon.")
                : "")));
    }

    private static void CheckEntities(CheckReport r, List<KvNode> ents)
    {
        r.Items.Add(LimitItem(CatEntities, L.T("Количество сущностей", "Entity count"), ents.Count, MaxEntities));

        int spawns = ents.Count(e => e["classname"] is "info_player_start" or "info_player_deathmatch" or "info_player_combine"
            or "info_player_rebel" or "info_player_counterterrorist" or "info_player_terrorist");
        if (spawns == 0)
            r.Items.Add(new(CheckSeverity.Error, CatEntities, L.T("Нет точки появления игрока", "No player spawn point"),
                L.T("Без info_player_start игроки появятся в точке (0 0 0) — часто внутри стены.",
                    "Without info_player_start players spawn at (0 0 0) — often inside a wall.")));
        else r.Items.Add(new(CheckSeverity.Ok, CatEntities, L.T($"Точек появления: {spawns}", $"Spawn points: {spawns}")));

        var named = ents.Where(e => e["classname"] is "light" or "light_spot" && e["targetname"] is { Length: > 0 })
            .Select(e => e["targetname"]!).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        if (named > 0)
            r.Items.Add(LimitItem(CatEntities, L.T("Переключаемые лампы (light с именем)", "Switchable lights (named light)"), named, MaxSwitchableLights) with
            {
                Detail = named > MaxSwitchableLights
                    ? L.T("VRAD поддерживает 32 группы переключаемого света. Объедините лампы под одним именем.",
                        "VRAD supports 32 groups of switchable lights. Merge lights under one name.")
                    : named >= 26 ? L.T("Близко к пределу 32 групп переключаемого света.", "Close to the limit of 32 switchable light groups.") : "",
            });

        int nodes = ents.Count(e => e["classname"]?.StartsWith("info_node", StringComparison.OrdinalIgnoreCase) == true);
        if (nodes > 0) r.Items.Add(LimitItem(CatEntities, L.T("Узлы навигации NPC (info_node)", "NPC navigation nodes (info_node)"), nodes, MaxNodes));
    }

    private void CheckLogic(CheckReport r, string bspPath)
    {
        try
        {
            var fgd = FgdFile.LoadForGame(game);
            var g = LogicGraph.FromBsp(bspPath, fgd);
            int err = g.Issues.Count(i => i.Severity == IssueSeverity.Error);
            int warn = g.Issues.Count(i => i.Severity == IssueSeverity.Warning);
            var detail = string.Join("\n", g.Issues.Where(i => i.Severity != IssueSeverity.Info).Take(8).Select(i => "• " + i));
            if (err > 0)
                r.Items.Add(new(CheckSeverity.Error, CatLogic, L.T($"Ошибок логики: {err}, предупреждений: {warn}", $"Logic errors: {err}, warnings: {warn}"),
                    detail + L.T("\nПодробно — на странице «Логика».", "\nDetails are on the Logic page.")));
            else if (warn > 0)
                r.Items.Add(new(CheckSeverity.Warning, CatLogic, L.T($"Предупреждений логики: {warn}", $"Logic warnings: {warn}"), detail));
            else r.Items.Add(new(CheckSeverity.Ok, CatLogic, L.T($"Связей: {g.Connections.Count}, проблем не найдено", $"Connections: {g.Connections.Count}, no problems")));
        }
        catch (Exception e) { r.Items.Add(new(CheckSeverity.Warning, CatLogic, L.T("Не удалось проверить логику", "Cannot check the logic"), e.Message)); }
    }

    private void CheckContent(CheckReport r, BspFile bsp, string? vmfPath)
    {
        var extra = new List<string>(settings.ExtraContentDirs);
        if (vmfPath is not null)
        {
            var local = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(vmfPath))!, "content");
            if (Directory.Exists(local)) extra.Insert(0, local);
        }
        var idx = ContentIndex.Build(game, extra);
        var rep = new DependencyCollector(idx).Collect(bsp);

        var missing = rep.Of(AssetSource.Missing).ToList();
        if (missing.Count > 0)
            r.Items.Add(new(CheckSeverity.Error, CatContent, L.T($"Не найдено файлов: {missing.Count}", $"Missing files: {missing.Count}"),
                string.Join("\n", missing.Take(10).Select(m => "• " + m.GamePath +
                    (rep.MissingReferencedBy.TryGetValue(m.GamePath, out var by) ? L.T($"  (для: {by})", $"  (for: {by})") : ""))) +
                (missing.Count > 10 ? L.T($"\n… ещё {missing.Count - 10}", $"\n… {missing.Count - 10} more") : "")));
        else r.Items.Add(new(CheckSeverity.Ok, CatContent, L.T("Все файлы найдены", "All files found")));

        var custom = rep.Of(AssetSource.Custom).ToList();
        var packed = rep.Of(AssetSource.Pakfile).ToList();
        if (custom.Count > 0)
            r.Items.Add(new(CheckSeverity.Warning, CatContent, L.T($"Не упаковано своих файлов: {custom.Count}", $"Your files not packed: {custom.Count}"),
                L.T("У игроков этих файлов не будет. Запустите «Релиз» с упаковкой.", "Players won't have these files. Run the Release with packing.")));
        else r.Items.Add(new(CheckSeverity.Ok, CatContent, L.T($"Свой контент упакован ({packed.Count} файлов в BSP)", $"Your content is packed ({packed.Count} files in the BSP)")));

        var upper = custom.Concat(packed).Where(a => a.GamePath.Any(char.IsUpper)).ToList();
        // В pakfile пути могут храниться в исходном регистре — смотрим реальные имена.
        var pakUpper = bsp.ListPakfile().Where(p => p.Any(char.IsUpper)).ToList();
        if (pakUpper.Count + upper.Count > 0)
            r.Items.Add(new(CheckSeverity.Warning, CatContent, L.T($"Пути с заглавными буквами: {pakUpper.Count + upper.Count}",
                    $"Paths with capital letters: {pakUpper.Count + upper.Count}"),
                L.T("На Linux-серверах такие файлы могут не найтись.\n", "Linux servers may fail to find such files.\n") +
                string.Join("\n", pakUpper.Concat(upper.Select(u => u.GamePath)).Take(6).Select(p => "• " + p))));

        var mounted = rep.Of(AssetSource.Mounted).ToList();
        if (mounted.Count > 0)
            r.Items.Add(new(CheckSeverity.Warning, CatContent, L.T($"Файлов из подключённых игр: {mounted.Count}", $"Files from mounted games: {mounted.Count}"),
                L.T("У игроков без этих игр (CS:S и т.п.) будут ERROR-модели и розово-чёрные текстуры.",
                    "Players without those games (CS:S etc.) will see ERROR models and pink-black textures.")));

        var addons = rep.Of(AssetSource.WorkshopAddon).GroupBy(a => a.Location!).ToList();
        if (addons.Count > 0)
            r.Items.Add(new(CheckSeverity.Info, CatContent, L.T($"Нужны аддоны Workshop: {addons.Count}", $"Workshop addons needed: {addons.Count}"),
                string.Join("\n", addons.Select(g => $"• {idx.AddonTitle(g.Key) ?? Path.GetFileName(g.Key)} — {L.T("файлов", "files")}: {g.Count()}")) +
                L.T("\nУкажите их как Required Items при публикации.", "\nList them as Required Items when publishing.")));
    }
}

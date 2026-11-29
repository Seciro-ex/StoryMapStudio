using System.Text;
using System.Text.Json;
using StoryMapStudio.Core.Game;
using StoryMapStudio.Core.Logic;
using StoryMapStudio.Core.Release;
using StoryMapStudio.Core.Tools;

namespace StoryMapStudio.Core.Series;

/// <summary>Серия карт одной истории (part1 → part2 → …): порядок, общий аддон.</summary>
public sealed class MapSeries
{
    public string Name { get; set; } = "my_story";
    /// <summary>VMF или BSP по порядку прохождения.</summary>
    public List<string> Maps { get; set; } = new();
    public string? AddonTitle { get; set; }
    public string Tag { get; set; } = "scenic";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string Dir(AppSettings s) => Path.Combine(s.LibraryDir, "series");
    public string FilePath(AppSettings s) => Path.Combine(Dir(s), Name + ".series.json");

    public static List<MapSeries> LoadAll(AppSettings s)
    {
        var dir = Dir(s);
        if (!Directory.Exists(dir)) return new();
        var list = new List<MapSeries>();
        foreach (var f in Directory.EnumerateFiles(dir, "*.series.json"))
            try { if (JsonSerializer.Deserialize<MapSeries>(File.ReadAllText(f, Encoding.UTF8)) is { } m) list.Add(m); }
            catch (Exception e) { AppLog.Warn("series", $"{f}: {e.Message}"); }
        return list.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public void Save(AppSettings s, string? oldName = null)
    {
        Directory.CreateDirectory(Dir(s));
        if (oldName is not null && oldName != Name)
        {
            var old = Path.Combine(Dir(s), oldName + ".series.json");
            if (File.Exists(old)) File.Delete(old);
        }
        File.WriteAllText(FilePath(s), JsonSerializer.Serialize(this, Json), new UTF8Encoding(true));
        AppLog.Debug("series", L.T("Серия сохранена: ", "Series saved: ") + FilePath(s));
    }

    public void Delete(AppSettings s)
    {
        if (File.Exists(FilePath(s))) File.Delete(FilePath(s));
    }

    public static string MapName(string path) => Path.GetFileNameWithoutExtension(path);
}

public enum LinkKind { ChangeLevel, Command }

/// <summary>Переход между картами, найденный в логике.</summary>
public sealed record SeriesLink(int FromIndex, string FromMap, string ToMap, int ToIndex, LinkKind Kind, string Via, string? Landmark,
    bool LandmarkInFrom, bool LandmarkInTo);

public sealed record SeriesIssue(IssueSeverity Severity, string Map, string Message);

public sealed class SeriesReport
{
    public List<SeriesLink> Links { get; } = new();
    public List<SeriesIssue> Issues { get; } = new();
    public int Errors => Issues.Count(i => i.Severity == IssueSeverity.Error);
    public int Warnings => Issues.Count(i => i.Severity == IssueSeverity.Warning);
}

/// <summary>Проверка переходов серии и общая сборка.</summary>
public static class SeriesTools
{
    private sealed record MapData(string Path, string Name, List<LogicEntity> Entities);

    public static SeriesReport Check(MapSeries series, CancellationToken ct = default)
    {
        using var op = AppLog.Begin("series", L.T("Проверка серии ", "Checking series ") + series.Name);
        var r = new SeriesReport();
        var data = new List<MapData?>();
        for (int i = 0; i < series.Maps.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var p = series.Maps[i];
            var name = MapSeries.MapName(p);
            if (!File.Exists(p))
            {
                r.Issues.Add(new(IssueSeverity.Error, name, L.T("файл карты не найден: ", "map file not found: ") + p));
                data.Add(null);
                continue;
            }
            try { data.Add(new MapData(p, name, LogicGraph.FromFile(p, null).Entities.Where(e => e.Kind == NodeKind.Entity).ToList())); }
            catch (Exception e)
            {
                r.Issues.Add(new(IssueSeverity.Error, name, L.T("не удалось прочитать: ", "cannot read: ") + e.Message));
                data.Add(null);
            }
        }

        var names = series.Maps.Select(MapSeries.MapName).ToList();
        foreach (var dup in names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            r.Issues.Add(new(IssueSeverity.Error, dup.Key, L.T("карта повторяется в серии — имена BSP должны быть разными", "the map repeats in the series — BSP names must differ")));
        int IndexOf(string n) => names.FindIndex(x => x.Equals(n, StringComparison.OrdinalIgnoreCase));
        bool HasLandmark(MapData? d, string name) => d?.Entities.Any(e =>
            e.ClassName.Equals("info_landmark", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(e.TargetName, name, StringComparison.OrdinalIgnoreCase)) == true;

        for (int i = 0; i < data.Count; i++)
        {
            var d = data[i];
            if (d is null) continue;
            if (d.Path.EndsWith(".vmf", StringComparison.OrdinalIgnoreCase) && !File.Exists(Path.ChangeExtension(d.Path, ".bsp")))
                r.Issues.Add(new(IssueSeverity.Info, d.Name, L.T("ещё не скомпилирована — сборка серии скомпилирует её", "not compiled yet — the series build will compile it")));

            foreach (var e in d.Entities.Where(e => e.ClassName.Equals("trigger_changelevel", StringComparison.OrdinalIgnoreCase)))
            {
                var target = e.Key("map") ?? "";
                var landmark = e.Key("landmark");
                if (target.Length == 0)
                {
                    r.Issues.Add(new(IssueSeverity.Error, d.Name, L.T($"trigger_changelevel «{e.Title}» без ключа map", $"trigger_changelevel “{e.Title}” has no map key")));
                    continue;
                }
                int to = IndexOf(target);
                bool inFrom = landmark is { Length: > 0 } && HasLandmark(d, landmark);
                bool inTo = landmark is { Length: > 0 } && to >= 0 && HasLandmark(data[to], landmark);
                r.Links.Add(new SeriesLink(i, d.Name, target, to, LinkKind.ChangeLevel, e.Title, landmark, inFrom, inTo));
                if (to < 0)
                    r.Issues.Add(new(IssueSeverity.Warning, d.Name, L.T($"переход на «{target}», которой нет в серии", $"transition to “{target}”, which is not in the series")));
                if (string.IsNullOrEmpty(landmark))
                    r.Issues.Add(new(IssueSeverity.Warning, d.Name, L.T($"переход на {target} без landmark — игрок появится на info_player_start",
                        $"transition to {target} without a landmark — the player spawns at info_player_start")));
                else
                {
                    if (!inFrom)
                        r.Issues.Add(new(IssueSeverity.Error, d.Name, L.T($"нет info_landmark «{landmark}» на этой карте", $"no info_landmark “{landmark}” on this map")));
                    if (to >= 0 && data[to] is not null && !inTo)
                        r.Issues.Add(new(IssueSeverity.Error, target, L.T($"нет info_landmark «{landmark}» (нужен для перехода из {d.Name})",
                            $"no info_landmark “{landmark}” (needed for the transition from {d.Name})")));
                }
            }

            // Переход командой: point_servercommand / point_clientcommand → Command "changelevel xxx".
            foreach (var c in d.Entities.SelectMany(e => e.Outputs).Where(c => c.Input.Equals("Command", StringComparison.OrdinalIgnoreCase)))
            {
                var parts = c.Parameter.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 || !(parts[0].Equals("changelevel", StringComparison.OrdinalIgnoreCase) || parts[0].Equals("map", StringComparison.OrdinalIgnoreCase)))
                    continue;
                int to = IndexOf(parts[1]);
                r.Links.Add(new SeriesLink(i, d.Name, parts[1], to, LinkKind.Command, $"{c.Source.Title}.{c.Output} → {c.Target}.Command", null, false, false));
                if (to < 0)
                    r.Issues.Add(new(IssueSeverity.Warning, d.Name, L.T($"команда {parts[0]} на «{parts[1]}», которой нет в серии", $"{parts[0]} command to “{parts[1]}”, which is not in the series")));
            }

            if (i < data.Count - 1 && !r.Links.Any(l => l.FromIndex == i && l.ToIndex == i + 1))
                r.Issues.Add(new(IssueSeverity.Warning, d.Name, L.T($"нет перехода на следующую карту ({names[i + 1]})", $"no transition to the next map ({names[i + 1]})")));
        }

        AppLog.Info("series", L.T($"Серия {series.Name}: переходов {r.Links.Count}, ошибок {r.Errors}, предупреждений {r.Warnings}",
            $"Series {series.Name}: {r.Links.Count} transitions, {r.Errors} errors, {r.Warnings} warnings"));
        foreach (var i in r.Issues.Where(i => i.Severity != IssueSeverity.Info))
            AppLog.Write(i.Severity == IssueSeverity.Error ? LogLevel.Warn : LogLevel.Info, "series", $"{i.Map}: {i.Message}");
        return r;
    }

    public sealed record BuildOptions(CompileProfile Profile, bool Cubemaps, bool CopyToGame, bool MakeGma);

    /// <summary>
    /// Сборка всей серии: каждая карта проходит обычный релиз (компиляция, кубмапы, упаковка своего контента в BSP),
    /// затем все карты складываются в один аддон .gma.
    /// </summary>
    public static async Task<string?> BuildAsync(MapSeries series, BuildOptions o, AppSettings settings, GameInstall game,
        Action<string> log, CancellationToken ct = default)
    {
        using var op = AppLog.Begin("series", L.T("Сборка серии ", "Building series ") + series.Name);
        var root = Path.Combine(MapSeries.Dir(settings), series.Name);
        var addon = Path.Combine(root, "addon");
        if (Directory.Exists(addon)) Directory.Delete(addon, recursive: true);
        Directory.CreateDirectory(Path.Combine(addon, "maps"));

        for (int i = 0; i < series.Maps.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var map = series.Maps[i];
            log(L.T($"=== Карта {i + 1} из {series.Maps.Count}: {MapSeries.MapName(map)}", $"=== Map {i + 1} of {series.Maps.Count}: {MapSeries.MapName(map)}"));
            bool isBsp = map.EndsWith(".bsp", StringComparison.OrdinalIgnoreCase);
            var res = await new ReleasePipeline(settings, game, log).RunAsync(new ReleaseOptions
            {
                InputPath = map,
                Profile = isBsp ? CompileProfile.None : o.Profile,
                BuildCubemaps = o.Cubemaps,
                PackAssets = true,
                AssetTarget = AssetTarget.Bsp,
                CopyToGame = o.CopyToGame,
                MakeGma = false,
                OutputDir = Path.Combine(root, "maps", MapSeries.MapName(map)),
            }, ct);
            File.Copy(res.BspPath, Path.Combine(addon, "maps", Path.GetFileName(res.BspPath)), overwrite: true);
            var thumb = Path.ChangeExtension(map, ".png");
            if (File.Exists(thumb))
            {
                Directory.CreateDirectory(Path.Combine(addon, "maps", "thumb"));
                File.Copy(thumb, Path.Combine(addon, "maps", "thumb", MapSeries.MapName(map) + ".png"), overwrite: true);
            }
        }

        if (!o.MakeGma) return null;
        var json = JsonSerializer.Serialize(new
        {
            title = series.AddonTitle ?? series.Name,
            type = "map",
            tags = new[] { series.Tag },
            ignore = new[] { "*.vmf", "*.log" },
        }, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(Path.Combine(addon, "addon.json"), json, ct);
        var gma = Path.Combine(root, series.Name + ".gma");
        if (File.Exists(gma)) File.Delete(gma);
        log("-- GMAD");
        await ProcessRunner.RunCheckedAsync(game.Gmad, $"create -folder \"{addon}\" -out \"{gma}\"", root, log, ct);
        if (!File.Exists(gma)) throw new ToolFailedException(L.T("gmad не создал .gma", "gmad did not create the .gma"));
        log(L.T($"Аддон серии: {gma} ({series.Maps.Count} карт)", $"Series addon: {gma} ({series.Maps.Count} maps)"));
        return gma;
    }
}

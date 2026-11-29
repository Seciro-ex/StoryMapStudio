using System.Text;
using StoryMapStudio.Core.Formats;

namespace StoryMapStudio.Core.Assets;

public sealed class DependencyReport
{
    public string MapName { get; init; } = "";
    public List<ResolvedAsset> Assets { get; } = new();
    /// <summary>Кто ссылается на отсутствующий файл (для понятного отчёта).</summary>
    public Dictionary<string, string> MissingReferencedBy { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IEnumerable<ResolvedAsset> Of(AssetSource s) => Assets.Where(a => a.Source == s);

    public string ToText(ContentIndex? index = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine(L.T("Зависимости карты ", "Map dependencies: ") + MapName);
        sb.AppendLine(L.T("  уже в BSP:         ", "  already in BSP:    ") + Of(AssetSource.Pakfile).Count());
        sb.AppendLine(L.T("  базовая игра:      ", "  base game:         ") + Of(AssetSource.BaseGame).Count());
        sb.AppendLine(L.T("  свой контент:      ", "  custom content:    ") + Of(AssetSource.Custom).Count());
        sb.AppendLine(L.T("  подключённые игры: ", "  mounted games:     ") + Of(AssetSource.Mounted).Count());
        sb.AppendLine(L.T("  аддоны Workshop:   ", "  Workshop addons:   ") + Of(AssetSource.WorkshopAddon).Count());
        sb.AppendLine(L.T("  не найдено:        ", "  missing:           ") + Of(AssetSource.Missing).Count());

        void Section(string title, AssetSource s, bool withLocation)
        {
            var list = Of(s).OrderBy(a => a.GamePath).ToList();
            if (list.Count == 0) return;
            sb.AppendLine().AppendLine(title);
            foreach (var a in list)
            {
                var line = "  " + a.GamePath;
                if (withLocation && a.Location is not null) line += "   <- " + a.Location;
                if (s == AssetSource.Missing && MissingReferencedBy.TryGetValue(a.GamePath, out var by)) line += L.T("   (нужен для: ", "   (needed by: ") + by + ")";
                sb.AppendLine(line);
            }
        }

        var addons = Of(AssetSource.WorkshopAddon).GroupBy(a => a.Location!).ToList();
        if (addons.Count > 0)
        {
            sb.AppendLine().AppendLine(L.T("Нужные аддоны Workshop (укажите их как зависимости или упакуйте контент):",
                "Required Workshop addons (list them as dependencies or pack their content):"));
            foreach (var g in addons)
                sb.AppendLine($"  {index?.AddonTitle(g.Key) ?? "?"}  [{g.Key}]  — {L.T("файлов", "files")}: {g.Count()}");
        }
        Section(L.T("Будет упаковано (свой контент):", "Will be packed (custom content):"), AssetSource.Custom, true);
        Section(L.T("Из подключённых игр (у игроков может не быть):", "From mounted games (players may not have them):"), AssetSource.Mounted, true);
        Section(L.T("НЕ НАЙДЕНО:", "MISSING:"), AssetSource.Missing, false);
        return sb.ToString();
    }
}

/// <summary>
/// Собирает все файлы, которые нужны скомпилированной карте:
/// материалы геометрии, модели пропов и сущностей, текстуры из VMT, звуки, скайбокс,
/// саундскейпы и партиклы. Работает по BSP — так учитываются и func_instance.
/// </summary>
public sealed class DependencyCollector
{
    private static readonly string[] TextureParams =
    {
        "$basetexture", "$basetexture2", "$basetexture3", "$basetexture4", "$bumpmap", "$bumpmap2", "$normalmap",
        "$normalmap2", "$detail", "$detail2", "$envmap", "$envmapmask", "$envmapmask2", "$selfillummask",
        "$selfillumtexture", "$phongexponenttexture", "$phongwarptexture", "$lightwarptexture", "$blendmodulatetexture",
        "$dudvmap", "$refracttexture", "$reflecttexture", "$ambientoccltexture", "$texture2", "$iris", "$corneatexture",
        "$parallaxmap", "$heightmap", "$flowmap", "$flow_noise_texture", "$fleshinteriortexture",
        "$fleshbordertexture1d", "$fleshnormaltexture", "$fleshsubsurfacetexture", "$fleshcubetexture",
        "$emissiveblendtexture", "$emissiveblendbasetexture", "$emissiveblendflowtexture", "$tintmasktexture",
        "$displacementmap", "$hdrbasetexture", "$hdrcompressedtexture", "$hdrcompressedtexture0",
        "$hdrcompressedtexture1", "$hdrcompressedtexture2", "$sheenmap", "$sheenmapmask", "$basenormalmap",
        "$painttexture", "$ramptexture", "$warptexture", "$masktexture", "$mask2texture", "$detail1",
    };

    private static readonly string[] MaterialParams = { "$bottommaterial", "$crackmaterial", "$fallbackmaterial", "$underwateroverlay" };
    private static readonly string[] ModelExtras = { ".vvd", ".dx90.vtx", ".dx80.vtx", ".sw.vtx", ".vtx", ".phy", ".ani" };
    private static readonly string[] SkySides = { "bk", "dn", "ft", "lf", "rt", "up" };
    private const string SoundPrefixChars = "*#@><^)}$!?&~`+%";

    private readonly ContentIndex _index;
    private readonly Action<string>? _log;
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);
    private DependencyReport _report = null!;

    public DependencyCollector(ContentIndex index, Action<string>? log = null)
    {
        _index = index;
        _log = log;
    }

    public DependencyReport Collect(BspFile bsp)
    {
        var mapName = Path.GetFileNameWithoutExtension(bsp.Path);
        _report = new DependencyReport { MapName = mapName };
        _seen.Clear();
        _index.AttachPakfile(bsp);

        // Файлы, уже лежащие в pakfile, тоже обходим: в них могут быть ссылки (patch-материалы кубмапов и т.п.).
        foreach (var f in bsp.ListPakfile())
            if (f.EndsWith(".vmt", StringComparison.OrdinalIgnoreCase)) AddFile(f, "pakfile");

        foreach (var mat in bsp.ReadTexdataStrings()) AddMaterial(mat, L.T("геометрия", "geometry"));
        foreach (var mdl in bsp.ReadStaticPropModels()) AddModel(mdl, "prop_static");

        foreach (var ent in bsp.ReadEntities())
        {
            var cls = ent["classname"] ?? "?";
            var who = ent["targetname"] is { Length: > 0 } tn ? $"{cls} '{tn}'" : cls;
            if (cls == "worldspawn")
            {
                if (ent["skyname"] is { Length: > 0 } sky) AddSkybox(sky);
                if (ent["detailmaterial"] is { Length: > 0 } det) AddMaterial(det, "detail sprites");
            }
            foreach (var kv in ent.Pairs) ScanEntityValue(cls, kv.Name, kv.Value ?? "", who);
        }

        // Скрипты, которые движок ищет по имени карты.
        AddOptional($"scripts/soundscapes_{mapName}.txt", L.T("саундскейпы карты", "map soundscapes"));
        AddOptional($"maps/{mapName}_particles.txt", L.T("манифест партиклов", "particle manifest"));
        AddOptional($"maps/{mapName}_level_sounds.txt", L.T("звуки уровня", "level sounds"));
        AddOptional($"maps/{mapName}.nav", L.T("навигационная сетка NPC/ботов", "NPC/bot navigation mesh"));
        AddOptional($"maps/thumb/{mapName}.png", L.T("иконка карты", "map thumbnail"));

        _log?.Invoke(L.T($"Найдено зависимостей: {_report.Assets.Count}", $"Dependencies found: {_report.Assets.Count}"));
        return _report;
    }

    private void ScanEntityValue(string cls, string key, string value, string who)
    {
        if (value.Length == 0 || value.StartsWith('*')) return; // *N — брашевые модели
        var v = value.Replace('\\', '/').Trim();
        var lower = v.ToLowerInvariant();
        var k = key.ToLowerInvariant();

        if (lower.EndsWith(".mdl")) { AddModel(v, who); return; }
        if (lower.EndsWith(".spr")) { AddMaterial(v[..^4], who); return; }
        if (lower.EndsWith(".vmt")) { AddMaterial(StripMaterials(v)[..^4], who); return; }
        if (lower.EndsWith(".vtf")) { AddFile("materials/" + StripMaterials(v), who); return; }
        if (lower.EndsWith(".wav") || lower.EndsWith(".mp3") || lower.EndsWith(".ogg"))
        {
            // OnTrigger "!player,PlaySound,..." и т.п. — берём только чистые пути.
            if (v.Contains(',') || v.Contains('\u001b')) return;
            AddFile("sound/" + v.TrimStart(SoundPrefixChars.ToCharArray()), who);
            return;
        }
        if (lower.EndsWith(".pcf")) { AddFile(lower.StartsWith("particles/") ? v : "particles/" + v, who); return; }

        // Ключи с материалом без расширения.
        switch (k)
        {
            case "texture" when cls is "infodecal" or "env_beam" or "env_laser":
            case "material" when cls is "info_overlay" or "info_overlay_transition" or "func_dustcloud" or "func_dustmotes" or "env_screenoverlay":
            case "ropematerial":
            case "overlaymaterial":
            case "spritename":
            case "detailmaterial" when cls != "worldspawn":
                AddMaterial(v, who);
                break;
            case "texturename" when cls == "env_projectedtexture":
                AddFile("materials/" + StripMaterials(v) + (lower.EndsWith(".vtf") ? "" : ".vtf"), who);
                break;
        }
    }

    private static string StripMaterials(string p) =>
        p.StartsWith("materials/", StringComparison.OrdinalIgnoreCase) ? p["materials/".Length..] : p;

    private void AddSkybox(string sky)
    {
        foreach (var side in SkySides)
        {
            AddMaterial($"skybox/{sky}{side}", L.T("скайбокс", "skybox"));
            AddOptional($"materials/skybox/{sky}_hdr{side}.vmt", L.T("HDR-скайбокс", "HDR skybox"));
        }
    }

    private void AddMaterial(string name, string who)
    {
        var p = StripMaterials(name.Replace('\\', '/').Trim('/'));
        if (p.EndsWith(".vmt", StringComparison.OrdinalIgnoreCase)) p = p[..^4];
        if (p.Length == 0 || p.StartsWith("_rt_")) return;
        AddFile($"materials/{p}.vmt", who);
    }

    private void AddModel(string path, string who)
    {
        var p = path.Replace('\\', '/').TrimStart('/');
        if (!p.StartsWith("models/", StringComparison.OrdinalIgnoreCase)) p = "models/" + p;
        var res = AddFile(p, who);
        if (res is null || res.Source is AssetSource.BaseGame or AssetSource.Missing) return;

        var stem = p[..^4];
        foreach (var ext in ModelExtras) AddOptional(stem + ext, p);

        var data = _index.ReadBytes(p);
        if (data is null) return;
        MdlInfo info;
        try { info = MdlInfo.Read(data); }
        catch (Exception e) { _log?.Invoke($"  {p}: " + L.T("не удалось прочитать модель", "cannot read the model") + $" ({e.Message})"); return; }

        // Для каждой текстуры модели ищем первую папку $cdmaterials, где материал существует.
        var dirs = info.TextureDirs.Count > 0 ? info.TextureDirs : new List<string> { "" };
        foreach (var tex in info.TextureNames)
        {
            string? found = null;
            foreach (var dir in dirs)
            {
                var cand = "materials/" + (dir + tex).Replace('\\', '/').TrimStart('/') + ".vmt";
                if (_index.Resolve(cand).Source != AssetSource.Missing) { found = cand; break; }
            }
            AddFile(found ?? "materials/" + (dirs[0] + tex).Replace('\\', '/').TrimStart('/') + ".vmt", p);
        }
        foreach (var inc in info.IncludeModels) AddModel(inc, p);
    }

    private void AddOptional(string path, string who)
    {
        if (_index.Resolve(path).Source != AssetSource.Missing) AddFile(path, who);
    }

    private ResolvedAsset? AddFile(string path, string who)
    {
        var p = VpkFile.Normalize(path);
        if (!_seen.Add(p)) return _report.Assets.FirstOrDefault(a => a.GamePath == p);
        var res = _index.Resolve(p);
        _report.Assets.Add(res);
        AppLog.Debug("deps", $"{p} ← {who}: {res.Source}{(res.Location is null ? "" : " (" + res.Location + ")")}");
        if (res.Source == AssetSource.Missing)
        {
            _report.MissingReferencedBy[p] = who;
            return res;
        }
        // Базовый контент дальше не разбираем — его зависимости тоже базовые.
        if (res.Source == AssetSource.BaseGame) return res;

        if (p.EndsWith(".vmt")) ScanVmt(p);
        else if (p.EndsWith(".txt") && p.StartsWith("scripts/soundscapes_")) ScanSoundscape(p);
        else if (p.EndsWith("_particles.txt")) ScanParticleManifest(p);
        return res;
    }

    private KvNode? ReadKv(string p)
    {
        var bytes = _index.ReadBytes(p);
        if (bytes is null) return null;
        try { return KeyValues.Parse(Encoding.UTF8.GetString(bytes)); }
        catch (Exception e) { _log?.Invoke($"  {p}: " + L.T("ошибка разбора", "parse error") + $" ({e.Message})"); return null; }
    }

    private void ScanVmt(string p)
    {
        var root = ReadKv(p);
        var shader = root?.Children.FirstOrDefault(c => c.IsBlock);
        if (shader is null) return;

        if (shader.Name.Equals("patch", StringComparison.OrdinalIgnoreCase))
        {
            if (shader["include"] is { Length: > 0 } inc) AddFile(inc, p);
        }

        foreach (var node in shader.Descendants().Where(n => !n.IsBlock))
        {
            var key = node.Name.ToLowerInvariant();
            var val = (node.Value ?? "").Replace('\\', '/').Trim();
            if (val.Length == 0 || val.StartsWith('_') || val.Equals("env_cubemap", StringComparison.OrdinalIgnoreCase)) continue;
            if (Array.IndexOf(TextureParams, key) >= 0)
            {
                var t = StripMaterials(val);
                if (t.EndsWith(".vtf", StringComparison.OrdinalIgnoreCase)) t = t[..^4];
                AddFile($"materials/{t}.vtf", p);
            }
            else if (Array.IndexOf(MaterialParams, key) >= 0)
            {
                AddMaterial(val, p);
            }
        }
    }

    private void ScanSoundscape(string p)
    {
        var root = ReadKv(p);
        if (root is null) return;
        foreach (var n in root.Descendants().Where(n => !n.IsBlock && n.Name.Equals("wave", StringComparison.OrdinalIgnoreCase)))
            AddFile("sound/" + (n.Value ?? "").Replace('\\', '/').TrimStart(SoundPrefixChars.ToCharArray()), p);
    }

    private void ScanParticleManifest(string p)
    {
        var root = ReadKv(p);
        if (root is null) return;
        foreach (var n in root.Descendants().Where(n => !n.IsBlock && n.Name.Equals("file", StringComparison.OrdinalIgnoreCase)))
        {
            var f = (n.Value ?? "").TrimStart('!').Replace('\\', '/');
            if (f.Length > 0) AddFile(f, p);
        }
    }
}

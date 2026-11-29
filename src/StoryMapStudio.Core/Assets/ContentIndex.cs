using StoryMapStudio.Core.Formats;
using StoryMapStudio.Core.Game;

namespace StoryMapStudio.Core.Assets;

public enum AssetSource
{
    /// <summary>Уже лежит внутри BSP (pakfile).</summary>
    Pakfile,
    /// <summary>Базовый контент GMod/HL2 — есть у всех игроков.</summary>
    BaseGame,
    /// <summary>Свой контент (папки проекта, garrysmod/, папочные аддоны) — нужно упаковать.</summary>
    Custom,
    /// <summary>Подключённая игра из mount.cfg (CS:S, TF2...) — у игроков может не быть.</summary>
    Mounted,
    /// <summary>Найден в .gma аддоне из Workshop — можно указать аддон как зависимость.</summary>
    WorkshopAddon,
    Missing,
}

public sealed record ResolvedAsset(string GamePath, AssetSource Source, string? Location);

/// <summary>
/// Индекс всего контента, видимого игре: позволяет понять, откуда берётся файл
/// и прочитать его байты (из папки, VPK, GMA или pakfile карты).
/// </summary>
public sealed class ContentIndex
{
    private readonly List<VpkFile> _baseVpks = new();
    private readonly List<(string name, VpkFile vpk)> _mountedVpks = new();
    private readonly List<(string name, string dir)> _mountedDirs = new();
    private readonly List<string> _customDirs = new();
    private readonly List<GmaFile> _gmas = new();
    private readonly Dictionary<string, (GmaFile gma, GmaFile.Entry entry)> _gmaFiles = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, System.IO.Compression.ZipArchiveEntry>? _pak;
    private System.IO.Compression.ZipArchive? _pakZip;

    public IReadOnlyList<string> CustomDirs => _customDirs;

    public static ContentIndex Build(GameInstall game, IEnumerable<string> extraContentDirs, Action<string>? log = null,
        bool indexWorkshopAddons = true)
    {
        var idx = new ContentIndex();
        foreach (var d in extraContentDirs)
            if (Directory.Exists(d)) idx._customDirs.Add(d);

        // Папочные аддоны и сам garrysmod/ — свой контент.
        if (Directory.Exists(game.AddonsDir))
            foreach (var d in Directory.EnumerateDirectories(game.AddonsDir))
                idx._customDirs.Add(d);
        idx._customDirs.Add(game.GameDir);
        var download = Path.Combine(game.GameDir, "download");
        if (Directory.Exists(download)) idx._customDirs.Add(download);

        foreach (var vpk in game.BaseVpks())
        {
            try { idx._baseVpks.Add(VpkFile.Open(vpk)); }
            catch (Exception e) { log?.Invoke(L.T($"  не удалось прочитать {vpk}: {e.Message}", $"  cannot read {vpk}: {e.Message}")); }
        }

        // mount.cfg
        var mountCfg = Path.Combine(game.GameDir, "cfg", "mount.cfg");
        if (File.Exists(mountCfg))
        {
            try
            {
                var mounts = KeyValues.ParseFile(mountCfg).Block("mountcfg");
                foreach (var m in mounts?.Pairs ?? Enumerable.Empty<KvNode>())
                {
                    if (!Directory.Exists(m.Value)) continue;
                    idx._mountedDirs.Add((m.Name, m.Value!));
                    foreach (var vpk in Directory.EnumerateFiles(m.Value!, "*_dir.vpk"))
                        try { idx._mountedVpks.Add((m.Name, VpkFile.Open(vpk))); } catch { }
                }
            }
            catch (Exception e) { log?.Invoke($"  mount.cfg: {e.Message}"); }
        }

        if (indexWorkshopAddons)
        {
            var gmaPaths = new List<string>();
            if (Directory.Exists(game.AddonsDir)) gmaPaths.AddRange(Directory.EnumerateFiles(game.AddonsDir, "*.gma"));
            if (Directory.Exists(game.WorkshopContentDir))
                gmaPaths.AddRange(Directory.EnumerateFiles(game.WorkshopContentDir, "*.gma", SearchOption.AllDirectories));
            foreach (var p in gmaPaths)
            {
                try
                {
                    var g = GmaFile.Open(p);
                    idx._gmas.Add(g);
                    foreach (var e in g.Entries) idx._gmaFiles.TryAdd(VpkFile.Normalize(e.Path), (g, e));
                }
                catch { /* битый аддон — пропускаем */ }
            }
        }

        log?.Invoke(L.T($"Индекс контента: {idx._baseVpks.Count} базовых VPK, {idx._customDirs.Count} папок своего контента, " +
                        $"{idx._mountedDirs.Count} подключённых игр, {idx._gmas.Count} аддонов .gma",
            $"Content index: {idx._baseVpks.Count} base VPKs, {idx._customDirs.Count} custom content folders, " +
            $"{idx._mountedDirs.Count} mounted games, {idx._gmas.Count} .gma addons"));
        return idx;
    }

    /// <summary>Подключает pakfile карты: файлы из него считаются уже упакованными.</summary>
    public void AttachPakfile(BspFile bsp)
    {
        _pakZip?.Dispose();
        _pak = new(StringComparer.OrdinalIgnoreCase);
        if (bsp.Lumps[BspFile.LumpPakfile].Length <= 0) return;
        _pakZip = bsp.OpenPakfile();
        foreach (var e in _pakZip.Entries) _pak[VpkFile.Normalize(e.FullName)] = e;
    }

    public ResolvedAsset Resolve(string gamePath)
    {
        var p = VpkFile.Normalize(gamePath);
        if (_pak is not null && _pak.ContainsKey(p)) return new(p, AssetSource.Pakfile, "BSP");
        foreach (var dir in _customDirs)
        {
            var f = Path.GetFullPath(Path.Combine(dir, p));
            if (File.Exists(f)) return new(p, AssetSource.Custom, f);
        }
        foreach (var vpk in _baseVpks)
            if (vpk.Contains(p)) return new(p, AssetSource.BaseGame, Path.GetFileName(vpk.DirPath));
        foreach (var (name, dir) in _mountedDirs)
        {
            var f = Path.Combine(dir, p);
            if (File.Exists(f)) return new(p, AssetSource.Mounted, f);
        }
        foreach (var (name, vpk) in _mountedVpks)
            if (vpk.Contains(p)) return new(p, AssetSource.Mounted, $"{name}:{Path.GetFileName(vpk.DirPath)}");
        if (_gmaFiles.TryGetValue(p, out var g)) return new(p, AssetSource.WorkshopAddon, g.gma.FilePath);
        return new(p, AssetSource.Missing, null);
    }

    /// <summary>Байты файла в порядке приоритета игры. null — файла нет.</summary>
    public byte[]? ReadBytes(string gamePath)
    {
        var p = VpkFile.Normalize(gamePath);
        if (_pak is not null && _pak.TryGetValue(p, out var ze))
        {
            using var s = ze.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }
        foreach (var dir in _customDirs)
        {
            var f = Path.Combine(dir, p);
            if (File.Exists(f)) return File.ReadAllBytes(f);
        }
        foreach (var vpk in _baseVpks)
            if (vpk.Contains(p)) return vpk.Read(p);
        foreach (var (_, dir) in _mountedDirs)
        {
            var f = Path.Combine(dir, p);
            if (File.Exists(f)) return File.ReadAllBytes(f);
        }
        foreach (var (_, vpk) in _mountedVpks)
            if (vpk.Contains(p)) return vpk.Read(p);
        if (_gmaFiles.TryGetValue(p, out var g))
        {
            using var fs = File.OpenRead(g.gma.FilePath);
            fs.Position = g.entry.DataOffset;
            var buf = new byte[g.entry.Size];
            fs.ReadExactly(buf);
            return buf;
        }
        return null;
    }

    /// <summary>
    /// Все файлы указанных типов, видимые игре, в порядке приоритета (первый источник выигрывает).
    /// Для браузера контента.
    /// </summary>
    public List<ResolvedAsset> EnumerateAll(IReadOnlySet<string> extensions, CancellationToken ct = default)
    {
        var result = new Dictionary<string, ResolvedAsset>(StringComparer.OrdinalIgnoreCase);
        bool Want(string p) => extensions.Contains(Path.GetExtension(p).ToLowerInvariant());
        void Add(string p, AssetSource s, string? loc)
        {
            if (Want(p)) result.TryAdd(VpkFile.Normalize(p), new ResolvedAsset(VpkFile.Normalize(p), s, loc));
        }

        string[] roots = { "materials", "models", "sound", "particles" };
        foreach (var dir in _customDirs)
            foreach (var r in roots)
            {
                var sub = Path.Combine(dir, r);
                if (!Directory.Exists(sub)) continue;
                foreach (var f in Directory.EnumerateFiles(sub, "*", SearchOption.AllDirectories))
                {
                    ct.ThrowIfCancellationRequested();
                    Add(Path.GetRelativePath(dir, f).Replace('\\', '/'), AssetSource.Custom, f);
                }
            }
        foreach (var vpk in _baseVpks)
            foreach (var e in vpk.Entries.Keys) Add(e, AssetSource.BaseGame, Path.GetFileName(vpk.DirPath));
        foreach (var (name, dir) in _mountedDirs)
            foreach (var r in roots)
            {
                var sub = Path.Combine(dir, r);
                if (!Directory.Exists(sub)) continue;
                foreach (var f in Directory.EnumerateFiles(sub, "*", SearchOption.AllDirectories))
                    Add(Path.GetRelativePath(dir, f).Replace('\\', '/'), AssetSource.Mounted, name);
            }
        foreach (var (name, vpk) in _mountedVpks)
            foreach (var e in vpk.Entries.Keys) Add(e, AssetSource.Mounted, name);
        foreach (var (p, g) in _gmaFiles) Add(p, AssetSource.WorkshopAddon, g.gma.FilePath);
        return result.Values.ToList();
    }

    /// <summary>Название аддона .gma по пути к файлу.</summary>
    public string? AddonTitle(string gmaPath) =>
        _gmas.FirstOrDefault(g => g.FilePath.Equals(gmaPath, StringComparison.OrdinalIgnoreCase))?.Name;
}

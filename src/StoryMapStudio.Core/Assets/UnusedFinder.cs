using StoryMapStudio.Core.Formats;
using StoryMapStudio.Core.Game;

namespace StoryMapStudio.Core.Assets;

public sealed record UnusedFile(string GamePath, string FullPath, long Bytes);

public sealed class UnusedReport
{
    public List<string> Roots { get; } = new();
    public List<string> Maps { get; } = new();
    public int TotalFiles { get; set; }
    public long TotalBytes { get; set; }
    public List<UnusedFile> Unused { get; } = new();
    public long UnusedBytes => Unused.Sum(u => u.Bytes);
    public List<string> Warnings { get; } = new();
}

/// <summary>
/// Ищет файлы в папках контента проекта, которые не используются ни одной из выбранных карт.
/// Используемое берётся из скомпилированных BSP тем же сборщиком зависимостей, что и в релизе
/// (материалы, текстуры из VMT, модели с их файлами, звуки, скайбокс, саундскейпы…).
/// </summary>
public static class UnusedFinder
{
    private static readonly string[] ContentRoots = { "materials", "models", "sound", "particles" };

    public static UnusedReport Find(GameInstall game, IEnumerable<string> roots, IEnumerable<string> bsps,
        IEnumerable<string> extraContentDirs, Action<string>? log = null, CancellationToken ct = default)
    {
        using var op = AppLog.Begin("unused", L.T("Поиск неиспользуемого контента", "Finding unused content"));
        var report = new UnusedReport();
        report.Roots.AddRange(roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase));
        report.Maps.AddRange(bsps.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase));
        if (report.Maps.Count == 0)
        {
            report.Warnings.Add(L.T("Нет ни одной скомпилированной карты — сравнивать не с чем. Скомпилируйте карту.",
                "There is no compiled map to compare with. Compile the map first."));
            return report;
        }

        // Все пути, которые нужны картам (без учёта источника).
        var idx = ContentIndex.Build(game, report.Roots.Concat(extraContentDirs), log);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var bsp in report.Maps)
        {
            ct.ThrowIfCancellationRequested();
            var rep = new DependencyCollector(idx).Collect(BspFile.Open(bsp));
            foreach (var a in rep.Assets) used.Add(a.GamePath);
            log?.Invoke(L.T($"{Path.GetFileName(bsp)}: используется файлов: {rep.Assets.Count}", $"{Path.GetFileName(bsp)}: files used: {rep.Assets.Count}"));
        }

        var mapNames = report.Maps.Select(m => Path.GetFileNameWithoutExtension(m).ToLowerInvariant()).ToHashSet();
        foreach (var root in report.Roots)
            foreach (var sub in ContentRoots)
            {
                var dir = Path.Combine(root, sub);
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    ct.ThrowIfCancellationRequested();
                    var gp = VpkFile.Normalize(Path.GetRelativePath(root, f));
                    long size = new FileInfo(f).Length;
                    report.TotalFiles++;
                    report.TotalBytes += size;
                    if (!used.Contains(gp) && !IsKeptByConvention(gp, used, mapNames)) report.Unused.Add(new UnusedFile(gp, f, size));
                }
            }

        report.Warnings.Add(L.T("Файлы, которые загружает Lua-код, игровой режим или другие карты не из списка, сюда не попадают — проверьте список перед удалением.",
            "Files loaded by Lua code, a gamemode or maps outside the list are not detected — review the list before deleting."));
        log?.Invoke(L.T($"Не используется: {report.Unused.Count} из {report.TotalFiles} файлов ({report.UnusedBytes / 1024.0 / 1024.0:F1} МБ)",
            $"Unused: {report.Unused.Count} of {report.TotalFiles} files ({report.UnusedBytes / 1024.0 / 1024.0:F1} MB)"));
        return report;
    }

    /// <summary>
    /// Файлы, которые движок подхватывает сам рядом с используемыми: модель (.mdl) тянет .vvd/.vtx/.phy,
    /// материал карты нормалей может называться *_normal — такие считаем используемыми, если используется «хозяин».
    /// </summary>
    private static bool IsKeptByConvention(string gp, HashSet<string> used, HashSet<string> mapNames)
    {
        // materials/maps/<карта>/ — кубмапы и патч-материалы, их создаёт компилятор и грузит движок по имени карты.
        if (gp.StartsWith("materials/maps/"))
        {
            var rest = gp["materials/maps/".Length..];
            var slash = rest.IndexOf('/');
            if (slash > 0 && mapNames.Contains(rest[..slash])) return true;
        }
        if (gp.StartsWith("models/"))
        {
            var stem = gp;
            foreach (var ext in new[] { ".dx90.vtx", ".dx80.vtx", ".sw.vtx", ".vtx", ".vvd", ".phy", ".ani" })
                if (gp.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) { stem = gp[..^ext.Length]; break; }
            return used.Contains(stem + ".mdl");
        }
        return false;
    }

    /// <summary>Переносит файлы в папку «_unused» внутри корня (с сохранением путей) — можно вернуть обратно.</summary>
    public static int MoveToQuarantine(UnusedReport report, IEnumerable<UnusedFile> files, Action<string>? log = null)
    {
        int n = 0;
        foreach (var f in files)
        {
            var root = report.Roots.FirstOrDefault(r => f.FullPath.StartsWith(Path.GetFullPath(r) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
            if (root is null || !File.Exists(f.FullPath)) continue;
            var dest = Path.Combine(root, "_unused", f.GamePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Move(f.FullPath, dest, overwrite: true);
            n++;
        }
        log?.Invoke(L.T($"Перенесено в _unused: {n} файлов", $"Moved to _unused: {n} files"));
        AppLog.Info("unused", L.T($"Перенесено в _unused: {n} файлов", $"Moved to _unused: {n} files"));
        return n;
    }
}

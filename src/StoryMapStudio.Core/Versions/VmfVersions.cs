using System.Security.Cryptography;
using System.Text;
using StoryMapStudio.Core.Formats;

namespace StoryMapStudio.Core.Versions;

public sealed record VmfSnapshot(string Path, DateTime Time, string Note, long Size)
{
    public override string ToString() => $"{Time:dd.MM.yyyy HH:mm:ss}  —  {Note}";
}

/// <summary>
/// История версий VMF: снимки в папке .versions/&lt;карта&gt;/ рядом с картой.
/// Снимок делается перед каждой компиляцией, вставкой шаблона и восстановлением.
/// </summary>
public static class VmfVersions
{
    public const int Keep = 60;

    public static string Dir(string vmf) =>
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(vmf))!, ".versions",
            System.IO.Path.GetFileNameWithoutExtension(vmf));

    public static List<VmfSnapshot> List(string vmf)
    {
        var dir = Dir(vmf);
        if (!Directory.Exists(dir)) return new();
        return Directory.EnumerateFiles(dir, "*.vmf")
            .Select(f =>
            {
                var stamp = System.IO.Path.GetFileNameWithoutExtension(f);
                var time = DateTime.TryParseExact(stamp, "yyyyMMdd-HHmmss-fff", null,
                    System.Globalization.DateTimeStyles.None, out var t) ? t : File.GetLastWriteTime(f);
                var notePath = System.IO.Path.ChangeExtension(f, ".note");
                var note = File.Exists(notePath) ? File.ReadAllText(notePath, Encoding.UTF8).Trim() : "";
                return new VmfSnapshot(f, time, note, new FileInfo(f).Length);
            })
            .OrderByDescending(s => s.Time).ToList();
    }

    /// <summary>Сохраняет снимок. Если карта не изменилась с прошлого снимка — ничего не делает и возвращает null.</summary>
    public static VmfSnapshot? Save(string vmf, string note)
    {
        if (!File.Exists(vmf)) return null;
        var dir = Dir(vmf);
        Directory.CreateDirectory(dir);
        var last = List(vmf).FirstOrDefault();
        if (last is not null && last.Size == new FileInfo(vmf).Length && Hash(last.Path) == Hash(vmf))
        {
            AppLog.Debug("versions", L.T($"Снимок не нужен — {System.IO.Path.GetFileName(vmf)} не менялся с {last.Time:HH:mm:ss}",
                $"No snapshot needed — {System.IO.Path.GetFileName(vmf)} unchanged since {last.Time:HH:mm:ss}"));
            return null;
        }
        var now = DateTime.Now;
        var path = System.IO.Path.Combine(dir, now.ToString("yyyyMMdd-HHmmss-fff") + ".vmf");
        File.Copy(vmf, path, overwrite: true);
        File.WriteAllText(System.IO.Path.ChangeExtension(path, ".note"), note, new UTF8Encoding(true));
        AppLog.Info("versions", L.T("Снимок ", "Snapshot ") + $"{System.IO.Path.GetFileName(vmf)}: {note}");

        foreach (var old in List(vmf).Skip(Keep))
        {
            try
            {
                File.Delete(old.Path);
                File.Delete(System.IO.Path.ChangeExtension(old.Path, ".note"));
            }
            catch (Exception e) { AppLog.Warn("versions", L.T($"Не удалось удалить старый снимок {old.Path}: {e.Message}", $"Cannot delete old snapshot {old.Path}: {e.Message}")); }
        }
        return new VmfSnapshot(path, now, note, new FileInfo(path).Length);
    }

    /// <summary>Возвращает карту к снимку. Текущее состояние перед этим тоже сохраняется.</summary>
    public static void Restore(string vmf, VmfSnapshot s)
    {
        Save(vmf, L.T($"перед восстановлением версии от {s.Time:dd.MM HH:mm:ss}", $"before restoring the version from {s.Time:dd.MM HH:mm:ss}"));
        File.Copy(s.Path, vmf, overwrite: true);
        AppLog.Info("versions", L.T($"{System.IO.Path.GetFileName(vmf)} восстановлен из версии {s.Time:dd.MM.yyyy HH:mm:ss}",
            $"{System.IO.Path.GetFileName(vmf)} restored from the version of {s.Time:dd.MM.yyyy HH:mm:ss}"));
    }

    private static string Hash(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs));
    }
}

/// <summary>Сравнение двух VMF по сущностям, ключам, связям и брашам.</summary>
public sealed class VmfDiff
{
    public sealed record EntityChange(string Id, string ClassName, string? Name, List<string> Details);

    public List<EntityChange> Added { get; } = new();
    public List<EntityChange> Removed { get; } = new();
    public List<EntityChange> Changed { get; } = new();
    public int OldWorldBrushes { get; private set; }
    public int NewWorldBrushes { get; private set; }
    public int BrushesAdded { get; private set; }
    public int BrushesRemoved { get; private set; }

    public bool IsEmpty => Added.Count + Removed.Count + Changed.Count + BrushesAdded + BrushesRemoved == 0;

    public static VmfDiff Compare(string oldVmf, string newVmf)
    {
        using var op = AppLog.Begin("versions", L.T("Сравнение VMF", "Comparing VMF"), $"{oldVmf} ↔ {newVmf}");
        var a = KeyValues.ParseFile(oldVmf);
        var b = KeyValues.ParseFile(newVmf);
        var diff = new VmfDiff();

        var worldA = a.Block("world");
        var worldB = b.Block("world");
        var solidsA = SolidIds(worldA);
        var solidsB = SolidIds(worldB);
        diff.OldWorldBrushes = solidsA.Count;
        diff.NewWorldBrushes = solidsB.Count;
        diff.BrushesAdded = solidsB.Except(solidsA).Count();
        diff.BrushesRemoved = solidsA.Except(solidsB).Count();
        if (worldA is not null && worldB is not null)
        {
            var details = CompareKeys(worldA, worldB);
            if (details.Count > 0) diff.Changed.Add(new EntityChange(worldB["id"] ?? "1", "worldspawn", null, details));
        }

        var ea = Entities(a);
        var eb = Entities(b);
        foreach (var (id, e) in eb.Where(kv => !ea.ContainsKey(kv.Key)))
            diff.Added.Add(new EntityChange(id, e["classname"] ?? "?", e["targetname"], Summary(e)));
        foreach (var (id, e) in ea.Where(kv => !eb.ContainsKey(kv.Key)))
            diff.Removed.Add(new EntityChange(id, e["classname"] ?? "?", e["targetname"], Summary(e)));
        foreach (var (id, e) in eb)
        {
            if (!ea.TryGetValue(id, out var old)) continue;
            var details = CompareKeys(old, e);
            var ca = Connections(old);
            var cb = Connections(e);
            details.AddRange(cb.Except(ca).Select(c => L.T("+ связь ", "+ connection ") + c));
            details.AddRange(ca.Except(cb).Select(c => L.T("− связь ", "− connection ") + c));
            int sa = old.Blocks("solid").Count(), sb = e.Blocks("solid").Count();
            if (sa != sb) details.Add(L.T("брашей: ", "brushes: ") + $"{sa} → {sb}");
            if (details.Count > 0) diff.Changed.Add(new EntityChange(id, e["classname"] ?? "?", e["targetname"], details));
        }
        AppLog.Debug("versions", L.T("Разница: ", "Difference: ") + $"+{diff.Added.Count} −{diff.Removed.Count} ~{diff.Changed.Count}, " +
                                 L.T("браши ", "brushes ") + $"+{diff.BrushesAdded} −{diff.BrushesRemoved}");
        return diff;
    }

    private static HashSet<string> SolidIds(KvNode? world) =>
        world is null ? new() : world.Blocks("solid").Select(s => s["id"] ?? "").ToHashSet();

    private static Dictionary<string, KvNode> Entities(KvNode root)
    {
        var d = new Dictionary<string, KvNode>();
        int anon = 0;
        foreach (var e in root.Blocks("entity")) d[e["id"] ?? $"?{anon++}"] = e;
        return d;
    }

    private static List<string> Connections(KvNode e) =>
        e.Block("connections")?.Pairs.Select(p => $"{p.Name} → {p.Value?.Replace('\u001b', ',')}").ToList() ?? new();

    private static readonly HashSet<string> IgnoredKeys = new(StringComparer.OrdinalIgnoreCase) { "id", "mapversion" };

    private static List<string> CompareKeys(KvNode a, KvNode b)
    {
        var res = new List<string>();
        var ka = a.Pairs.Where(p => !IgnoredKeys.Contains(p.Name)).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Value ?? "", StringComparer.OrdinalIgnoreCase);
        var kb = b.Pairs.Where(p => !IgnoredKeys.Contains(p.Name)).GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Value ?? "", StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in kb)
        {
            if (!ka.TryGetValue(k, out var old)) res.Add($"+ {k} = {v}");
            else if (old != v) res.Add($"{k}: {old} → {v}");
        }
        foreach (var k in ka.Keys.Where(k => !kb.ContainsKey(k))) res.Add($"− {k}");
        return res;
    }

    private static List<string> Summary(KvNode e)
    {
        var res = new List<string>();
        if (e["origin"] is { } o) res.Add(L.T("позиция ", "origin ") + o);
        int conns = e.Block("connections")?.Pairs.Count() ?? 0;
        if (conns > 0) res.Add(L.T("связей: ", "connections: ") + conns);
        int solids = e.Blocks("solid").Count();
        if (solids > 0) res.Add(L.T("брашей: ", "brushes: ") + solids);
        return res;
    }

    public string ToText()
    {
        var sb = new StringBuilder();
        if (IsEmpty) return L.T("Изменений нет.", "No changes.");
        sb.AppendLine(L.T($"Браши мира: {OldWorldBrushes} → {NewWorldBrushes} (добавлено {BrushesAdded}, удалено {BrushesRemoved})",
            $"World brushes: {OldWorldBrushes} → {NewWorldBrushes} ({BrushesAdded} added, {BrushesRemoved} removed)"));
        void Section(string title, List<EntityChange> list)
        {
            if (list.Count == 0) return;
            sb.AppendLine().AppendLine($"{title} ({list.Count}):");
            foreach (var c in list.OrderBy(c => c.ClassName).ThenBy(c => c.Name))
            {
                sb.AppendLine($"  {c.ClassName} «{c.Name ?? L.T("без имени", "unnamed")}» #{c.Id}");
                foreach (var d in c.Details.Take(40)) sb.AppendLine("      " + d);
                if (c.Details.Count > 40) sb.AppendLine(L.T($"      … ещё {c.Details.Count - 40}", $"      … {c.Details.Count - 40} more"));
            }
        }
        Section(L.T("Добавлено", "Added"), Added);
        Section(L.T("Удалено", "Removed"), Removed);
        Section(L.T("Изменено", "Changed"), Changed);
        return sb.ToString();
    }
}

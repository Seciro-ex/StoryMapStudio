using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace StoryMapStudio.Core.Scenes;

public readonly record struct Vec3(double X, double Y, double Z)
{
    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{X:0.##} {Y:0.##} {Z:0.##}");

    public static Vec3 Parse(string s)
    {
        var p = s.Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        if (p.Length != 3) throw new FormatException(L.T("Координаты: три числа через пробел, например «0 0 64».",
            "Coordinates: three numbers separated by spaces, e.g. “0 0 64”."));
        return new Vec3(p[0], p[1], p[2]);
    }
}

/// <summary>Сущность для вставки в VMF.</summary>
public sealed class VmfEntity
{
    public string ClassName { get; }
    public List<KeyValuePair<string, string>> Keys { get; } = new();
    public List<(string output, string target, string input, string param, double delay, int times)> Outputs { get; } = new();
    /// <summary>Браш для брашевых сущностей (trigger_*, func_*): (мин, макс, материал).</summary>
    public (Vec3 min, Vec3 max, string material)? Box { get; set; }

    public VmfEntity(string className, string? name = null, Vec3? origin = null)
    {
        ClassName = className;
        if (name is not null) Set("targetname", name);
        if (origin is { } o) Set("origin", o.ToString());
    }

    public string? Name => Keys.FirstOrDefault(k => k.Key == "targetname").Value;

    public VmfEntity Set(string key, object value)
    {
        Keys.RemoveAll(k => k.Key == key);
        Keys.Add(new(key, Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""));
        return this;
    }

    public VmfEntity Out(string output, string target, string input, string param = "", double delay = 0, int times = -1)
    {
        Outputs.Add((output, target, input, param, delay, times));
        return this;
    }

    public VmfEntity Brush(Vec3 center, Vec3 size, string material)
    {
        var half = new Vec3(size.X / 2, size.Y / 2, size.Z / 2);
        Box = (new Vec3(center.X - half.X, center.Y - half.Y, center.Z - half.Z),
               new Vec3(center.X + half.X, center.Y + half.Y, center.Z + half.Z), material);
        return this;
    }
}

/// <summary>Запись сущностей в VMF: вставка в существующую карту или отдельный префаб.</summary>
public static class VmfBuilder
{
    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Текст сущностей в формате VMF. nextId — счётчик id (сущности, браши, стороны).</summary>
    public static string Serialize(IEnumerable<VmfEntity> entities, ref int nextId)
    {
        var sb = new StringBuilder();
        foreach (var e in entities)
        {
            sb.Append("entity\n{\n");
            sb.Append($"\t\"id\" \"{nextId++}\"\n");
            sb.Append($"\t\"classname\" \"{e.ClassName}\"\n");
            foreach (var (k, v) in e.Keys) sb.Append($"\t\"{k}\" \"{v.Replace("\"", "'")}\"\n");
            if (e.Outputs.Count > 0)
            {
                sb.Append("\tconnections\n\t{\n");
                foreach (var o in e.Outputs)
                {
                    // Если в параметре есть запятая — используем разделитель ESC, как Hammer.
                    var sep = o.param.Contains(',') ? "\u001b" : ",";
                    sb.Append($"\t\t\"{o.output}\" \"{o.target}{sep}{o.input}{sep}{o.param.Replace("\"", "'")}{sep}{F(o.delay)}{sep}{o.times}\"\n");
                }
                sb.Append("\t}\n");
            }
            if (e.Box is { } box) sb.Append(Solid(box.min, box.max, box.material, ref nextId));
            sb.Append("\teditor\n\t{\n\t\t\"color\" \"220 30 220\"\n\t\t\"visgroupshown\" \"1\"\n\t\t\"visgroupautoshown\" \"1\"\n\t\t\"logicalpos\" \"[0 0]\"\n\t}\n");
            sb.Append("}\n");
        }
        return sb.ToString();
    }

    private static string Solid(Vec3 a, Vec3 b, string material, ref int nextId)
    {
        string P(double x, double y, double z) => $"({F(x)} {F(y)} {F(z)})";
        var faces = new (string plane, string u, string v)[]
        {
            (P(a.X, b.Y, b.Z) + " " + P(b.X, b.Y, b.Z) + " " + P(b.X, a.Y, b.Z), "[1 0 0 0] 0.25", "[0 -1 0 0] 0.25"), // верх
            (P(a.X, a.Y, a.Z) + " " + P(b.X, a.Y, a.Z) + " " + P(b.X, b.Y, a.Z), "[1 0 0 0] 0.25", "[0 -1 0 0] 0.25"), // низ
            (P(a.X, b.Y, b.Z) + " " + P(a.X, a.Y, b.Z) + " " + P(a.X, a.Y, a.Z), "[0 1 0 0] 0.25", "[0 0 -1 0] 0.25"), // -X
            (P(b.X, b.Y, a.Z) + " " + P(b.X, a.Y, a.Z) + " " + P(b.X, a.Y, b.Z), "[0 1 0 0] 0.25", "[0 0 -1 0] 0.25"), // +X
            (P(b.X, b.Y, b.Z) + " " + P(a.X, b.Y, b.Z) + " " + P(a.X, b.Y, a.Z), "[1 0 0 0] 0.25", "[0 0 -1 0] 0.25"), // +Y
            (P(b.X, a.Y, a.Z) + " " + P(a.X, a.Y, a.Z) + " " + P(a.X, a.Y, b.Z), "[1 0 0 0] 0.25", "[0 0 -1 0] 0.25"), // -Y
        };
        var sb = new StringBuilder();
        sb.Append("\tsolid\n\t{\n");
        sb.Append($"\t\t\"id\" \"{nextId++}\"\n");
        foreach (var (plane, u, v) in faces)
        {
            sb.Append("\t\tside\n\t\t{\n");
            sb.Append($"\t\t\t\"id\" \"{nextId++}\"\n");
            sb.Append($"\t\t\t\"plane\" \"{plane}\"\n");
            sb.Append($"\t\t\t\"material\" \"{material.ToUpperInvariant()}\"\n");
            sb.Append($"\t\t\t\"uaxis\" \"{u}\"\n\t\t\t\"vaxis\" \"{v}\"\n");
            sb.Append("\t\t\t\"rotation\" \"0\"\n\t\t\t\"lightmapscale\" \"16\"\n\t\t\t\"smoothing_groups\" \"0\"\n");
            sb.Append("\t\t}\n");
        }
        sb.Append("\t\teditor\n\t\t{\n\t\t\t\"color\" \"220 30 220\"\n\t\t\t\"visgroupshown\" \"1\"\n\t\t\t\"visgroupautoshown\" \"1\"\n\t\t}\n");
        sb.Append("\t}\n");
        return sb.ToString();
    }

    /// <summary>Открыт ли сейчас Hammer — вставка в открытую карту будет потеряна при сохранении в Hammer.</summary>
    public static bool IsHammerRunning() =>
        Process.GetProcesses().Any(p =>
        {
            try { return p.ProcessName.StartsWith("hammer", StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        });

    private static readonly Regex IdRegex = new("\"id\"\\s+\"(\\d+)\"", RegexOptions.Compiled);

    /// <summary>
    /// Дописывает сущности в VMF, не переписывая остальной файл. Перед этим делает снимок версии.
    /// Возвращает число добавленных сущностей.
    /// </summary>
    public static int InsertIntoVmf(string vmfPath, IReadOnlyList<VmfEntity> entities, string note)
    {
        Versions.VmfVersions.Save(vmfPath, L.T("перед вставкой: ", "before inserting: ") + note);
        var text = File.ReadAllText(vmfPath, Encoding.UTF8);
        int maxId = IdRegex.Matches(text).Select(m => int.Parse(m.Groups[1].Value)).DefaultIfEmpty(0).Max();
        int next = maxId + 1;
        var block = Serialize(entities, ref next);

        // Сущности идут перед блоком cameras/cordon(s); если их нет — в конец файла.
        var m = Regex.Match(text, @"^(cameras|cordons?)\s*$", RegexOptions.Multiline);
        text = m.Success ? text.Insert(m.Index, block) : text.TrimEnd() + "\n" + block;
        File.WriteAllText(vmfPath, text, new UTF8Encoding(false));
        AppLog.Info("scenes", L.T($"В {Path.GetFileName(vmfPath)} добавлено сущностей: {entities.Count} ({note}), id {maxId + 1}…{next - 1}",
            $"Added {entities.Count} entities to {Path.GetFileName(vmfPath)} ({note}), id {maxId + 1}…{next - 1}"));
        return entities.Count;
    }

    /// <summary>Отдельный VMF-префаб: открыть в Hammer, выделить всё, скопировать и вставить в карту.</summary>
    public static void WritePrefab(string path, IReadOnlyList<VmfEntity> entities)
    {
        int next = 2;
        var sb = new StringBuilder();
        sb.Append("versioninfo\n{\n\t\"editorversion\" \"400\"\n\t\"editorbuild\" \"8000\"\n\t\"mapversion\" \"1\"\n\t\"formatversion\" \"100\"\n\t\"prefab\" \"0\"\n}\n");
        sb.Append("visgroups\n{\n}\n");
        sb.Append("viewsettings\n{\n\t\"bSnapToGrid\" \"1\"\n\t\"bShowGrid\" \"1\"\n\t\"bShowLogicalGrid\" \"0\"\n\t\"nGridSpacing\" \"16\"\n\t\"bShow3DGrid\" \"0\"\n}\n");
        sb.Append("world\n{\n\t\"id\" \"1\"\n\t\"mapversion\" \"1\"\n\t\"classname\" \"worldspawn\"\n\t\"skyname\" \"sky_day01_01\"\n}\n");
        sb.Append(Serialize(entities, ref next));
        sb.Append("cameras\n{\n\t\"activecamera\" \"-1\"\n}\ncordon\n{\n\t\"mins\" \"(-1024 -1024 -1024)\"\n\t\"maxs\" \"(1024 1024 1024)\"\n\t\"active\" \"0\"\n}\n");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        AppLog.Info("scenes", L.T($"Префаб сохранён: {path} ({entities.Count} сущностей)", $"Prefab saved: {path} ({entities.Count} entities)"));
    }
}

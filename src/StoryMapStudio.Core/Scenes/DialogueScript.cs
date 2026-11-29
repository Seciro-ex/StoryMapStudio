using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using StoryMapStudio.Core.Assets;

namespace StoryMapStudio.Core.Scenes;

/// <summary>Одна реплика: кто, что, звук, сколько держать на экране.</summary>
public sealed class DialogueLine : INotifyPropertyChanged
{
    private string _speaker = "", _text = "", _sound = "", _color = "255 255 255";
    private double _pause, _duration = 3;

    /// <summary>Пауза перед репликой (после окончания предыдущей), с.</summary>
    public double Pause { get => _pause; set => SetField(ref _pause, value); }
    public string Speaker { get => _speaker; set => SetField(ref _speaker, value); }
    public string Text { get => _text; set => SetField(ref _text, value); }
    /// <summary>Путь относительно sound/, например vo/npc/male01/hi01.wav.</summary>
    public string Sound { get => _sound; set => SetField(ref _sound, value); }
    /// <summary>Сколько секунд реплика на экране.</summary>
    public double Duration { get => _duration; set => SetField(ref _duration, value); }
    public string Color { get => _color; set => SetField(ref _color, value); }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

public sealed class Dialogue
{
    /// <summary>Префикс имён сущностей, например intro_talk.</summary>
    public string Name { get; set; } = "dialogue1";
    public string Origin { get; set; } = "0 0 0";
    /// <summary>Положение субтитров по вертикали (0 — верх, 1 — низ).</summary>
    public double TextY { get; set; } = 0.85;
    public List<DialogueLine> Lines { get; set; } = new();
}

/// <summary>Сценарий карты: набор диалогов, хранится в &lt;карта&gt;.story.json рядом с VMF.</summary>
public sealed class StoryScript
{
    public List<Dialogue> Dialogues { get; set; } = new();

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string PathFor(string vmf) => Path.ChangeExtension(vmf, ".story.json");

    public static StoryScript Load(string vmf)
    {
        var p = PathFor(vmf);
        if (!File.Exists(p)) return new StoryScript();
        return JsonSerializer.Deserialize<StoryScript>(File.ReadAllText(p, Encoding.UTF8)) ?? new StoryScript();
    }

    public void Save(string vmf)
    {
        File.WriteAllText(PathFor(vmf), JsonSerializer.Serialize(this, Json), new UTF8Encoding(true));
        int lines = Dialogues.Sum(d => d.Lines.Count);
        AppLog.Info("script", L.T($"Сценарий сохранён: {PathFor(vmf)} ({Dialogues.Count} диалогов, {lines} реплик)",
            $"Script saved: {PathFor(vmf)} ({Dialogues.Count} dialogues, {lines} lines)"));
    }

    // ------------------------------------------------------------ CSV для работы в Excel / Google Таблицах

    private static string CsvHeader => L.T("Пауза;Говорящий;Текст;Звук;Длительность;Цвет", "Pause;Speaker;Text;Sound;Duration;Color");

    public static string ToCsv(Dialogue d)
    {
        var sb = new StringBuilder(CsvHeader + "\n");
        foreach (var l in d.Lines)
            sb.Append(string.Join(";", new[]
            {
                l.Pause.ToString(CultureInfo.InvariantCulture), Q(l.Speaker), Q(l.Text), Q(l.Sound),
                l.Duration.ToString(CultureInfo.InvariantCulture), Q(l.Color),
            })).Append('\n');
        return sb.ToString();

        static string Q(string s) => s.Contains(';') || s.Contains('"') || s.Contains('\n') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    public static List<DialogueLine> FromCsv(string csv)
    {
        var rows = ParseCsv(csv);
        var result = new List<DialogueLine>();
        foreach (var r in rows.Skip(rows.Count > 0 && rows[0].Count > 1 && (rows[0][1].Contains("Говорящ") || rows[0][1].Contains("Speaker", StringComparison.OrdinalIgnoreCase)) ? 1 : 0))
        {
            if (r.All(string.IsNullOrWhiteSpace)) continue;
            string C(int i) => i < r.Count ? r[i].Trim() : "";
            double N(int i, double def) => double.TryParse(C(i).Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : def;
            result.Add(new DialogueLine
            {
                Pause = N(0, 0), Speaker = C(1), Text = C(2), Sound = C(3), Duration = N(4, 3),
                Color = C(5).Length > 0 ? C(5) : "255 255 255",
            });
        }
        return result;
    }

    private static List<List<string>> ParseCsv(string s)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        char sep = s.Split('\n')[0].Count(c => c == ';') >= s.Split('\n')[0].Count(c => c == ',') ? ';' : ',';
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < s.Length && s[i + 1] == '"') { cell.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else cell.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == sep) { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n') { row.Add(cell.ToString().TrimEnd('\r')); cell.Clear(); rows.Add(row); row = new(); }
            else cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows;
    }

    // ------------------------------------------------------------ генерация сущностей

    public sealed record ScriptIssue(int Line, string Message);

    /// <summary>Проверка реплик: длина текста, существование звуков, формат цвета.</summary>
    public static List<ScriptIssue> Validate(Dialogue d, ContentIndex? index)
    {
        var issues = new List<ScriptIssue>();
        if (!System.Text.RegularExpressions.Regex.IsMatch(d.Name, "^[A-Za-z0-9_]+$"))
            issues.Add(new(0, L.T("Имя диалога: только латиница, цифры и _ (это префикс имён сущностей)",
                "Dialogue name: latin letters, digits and _ only (it is the entity name prefix)")));
        for (int i = 0; i < d.Lines.Count; i++)
        {
            var l = d.Lines[i];
            var text = FormatText(l);
            if (text.Length == 0 && l.Sound.Length == 0) issues.Add(new(i + 1, L.T("Пустая реплика", "Empty line")));
            if (Encoding.UTF8.GetByteCount(text) > 250)
                issues.Add(new(i + 1, L.T($"Текст длиннее 250 байт ({Encoding.UTF8.GetByteCount(text)}) — game_text обрежет его. Разбейте реплику.",
                    $"Text is longer than 250 bytes ({Encoding.UTF8.GetByteCount(text)}) — game_text will cut it. Split the line.")));
            if (l.Duration <= 0) issues.Add(new(i + 1, L.T("Длительность должна быть больше нуля", "Duration must be greater than zero")));
            if (l.Color.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length != 3)
                issues.Add(new(i + 1, L.T("Цвет: три числа через пробел, например «255 220 120»", "Color: three numbers separated by spaces, e.g. “255 220 120”")));
            if (l.Sound.Length > 0 && index is not null)
            {
                var path = "sound/" + l.Sound.Replace('\\', '/').TrimStart('/');
                var res = index.Resolve(path);
                if (res.Source == AssetSource.Missing) issues.Add(new(i + 1, L.T("Звук не найден: ", "Sound not found: ") + path));
                else if (res.Source == AssetSource.WorkshopAddon) issues.Add(new(i + 1, L.T("Звук из аддона Workshop: ", "Sound from a Workshop addon: ") + path));
            }
        }
        return issues;
    }

    public static string FormatText(DialogueLine l) =>
        l.Speaker.Length > 0 && l.Text.Length > 0 ? $"{l.Speaker}: {l.Text}" : l.Text;

    /// <summary>Длительность WAV в секундах (null, если не WAV или не читается).</summary>
    public static double? WavDuration(byte[] data)
    {
        if (data.Length < 44 || Encoding.ASCII.GetString(data, 0, 4) != "RIFF" || Encoding.ASCII.GetString(data, 8, 4) != "WAVE")
            return null;
        int pos = 12, byteRate = 0;
        while (pos + 8 <= data.Length)
        {
            var id = Encoding.ASCII.GetString(data, pos, 4);
            int size = BitConverter.ToInt32(data, pos + 4);
            if (id == "fmt " && pos + 20 <= data.Length) byteRate = BitConverter.ToInt32(data, pos + 16);
            if (id == "data" && byteRate > 0) return (double)Math.Min(size, data.Length - pos - 8) / byteRate;
            pos += 8 + size + (size & 1);
        }
        return null;
    }

    /// <summary>
    /// Сущности диалога: &lt;имя&gt;_start (logic_relay) запускает реплики по времени,
    /// каждая реплика — game_text (+ ambient_generic со звуком), в конце срабатывает &lt;имя&gt;_end.
    /// </summary>
    public static List<VmfEntity> Build(Dialogue d)
    {
        var o = Vec3.Parse(d.Origin);
        var start = new VmfEntity("logic_relay", $"{d.Name}_start", o);
        var list = new List<VmfEntity> { start };
        double t = 0;
        for (int i = 0; i < d.Lines.Count; i++)
        {
            var l = d.Lines[i];
            t += Math.Max(0, l.Pause);
            var pos = o + new Vec3(32 + 32 * (i % 8), 32 * (i / 8), 0);
            var text = FormatText(l);
            if (text.Length > 0)
            {
                list.Add(new VmfEntity("game_text", $"{d.Name}_line{i + 1}", pos)
                    .Set("message", text).Set("x", -1).Set("y", d.TextY).Set("effect", 0)
                    .Set("color", l.Color).Set("color2", "240 110 0").Set("fadein", 0.2).Set("fadeout", 0.3)
                    .Set("holdtime", Math.Max(0.5, l.Duration - 0.3)).Set("fxtime", 0.25).Set("channel", 3).Set("spawnflags", 1));
                start.Out("OnTrigger", $"{d.Name}_line{i + 1}", "Display", "", t);
            }
            if (l.Sound.Length > 0)
            {
                list.Add(new VmfEntity("ambient_generic", $"{d.Name}_snd{i + 1}", pos + new Vec3(0, 0, 32))
                    .Set("message", l.Sound.Replace('\\', '/')).Set("health", 10).Set("pitch", 100).Set("radius", 1250)
                    .Set("spawnflags", 49)); // слышно везде, не зацикливать, начинать молча
                start.Out("OnTrigger", $"{d.Name}_snd{i + 1}", "PlaySound", "", t);
            }
            t += Math.Max(0.1, l.Duration);
        }
        list.Add(new VmfEntity("logic_relay", $"{d.Name}_end", o + new Vec3(0, -32, 0)));
        start.Out("OnTrigger", $"{d.Name}_end", "Trigger", "", t);
        AppLog.Debug("script", L.T($"Диалог {d.Name}: {d.Lines.Count} реплик, {list.Count} сущностей, длится {t:0.#} с",
            $"Dialogue {d.Name}: {d.Lines.Count} lines, {list.Count} entities, lasts {t:0.#} s"));
        return list;
    }
}

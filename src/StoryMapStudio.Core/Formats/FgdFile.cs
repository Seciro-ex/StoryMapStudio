using System.Text;

namespace StoryMapStudio.Core.Formats;

/// <summary>Класс сущности из FGD: базовые классы, ключи, входы и выходы.</summary>
public sealed class FgdClass
{
    public string Name { get; init; } = "";
    /// <summary>@PointClass, @SolidClass, @BaseClass, @NPCClass, @FilterClass, ...</summary>
    public string Kind { get; init; } = "";
    public string Description { get; set; } = "";
    public List<string> Bases { get; } = new();
    /// <summary>Ключ → тип (string, target_destination, studio, ...).</summary>
    public Dictionary<string, string> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Вход → тип параметра (void, string, float, ...).</summary>
    public Dictionary<string, string> Inputs { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Outputs { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Набор FGD-определений (с учётом @include и наследования base(...)).</summary>
public sealed class FgdFile
{
    /// <summary>Классы сущностей (всё, кроме @BaseClass).</summary>
    public Dictionary<string, FgdClass> Classes { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>@BaseClass хранятся отдельно: у base.fgd есть и класс light, и базовый Light.</summary>
    public Dictionary<string, FgdClass> BaseClasses { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> LoadedFiles { get; } = new();

    public static FgdFile Load(string path)
    {
        var fgd = new FgdFile();
        fgd.LoadInto(Path.GetFullPath(path), new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        return fgd;
    }

    /// <summary>FGD для Garry's Mod из папки bin игры (garrysmod.fgd → halflife2.fgd → base.fgd).</summary>
    public static FgdFile? LoadForGame(Game.GameInstall game)
    {
        foreach (var name in new[] { "garrysmod.fgd", "halflife2.fgd", "base.fgd" })
        {
            var p = Path.Combine(game.Root, "bin", name);
            if (File.Exists(p)) return Load(p);
        }
        return null;
    }

    private void LoadInto(string path, HashSet<string> visited)
    {
        if (!visited.Add(path) || !File.Exists(path)) return;
        LoadedFiles.Add(path);
        var text = File.ReadAllText(path, Encoding.UTF8);
        var t = Tokenize(text);
        int i = 0;
        while (i < t.Count)
        {
            if (t[i] != "@" || i + 1 >= t.Count) { i++; continue; }
            var directive = t[i + 1];
            i += 2;
            if (directive.Equals("include", StringComparison.OrdinalIgnoreCase))
            {
                if (i < t.Count) LoadInto(Path.Combine(Path.GetDirectoryName(path)!, Unquote(t[i])), visited);
                i++;
                continue;
            }
            if (!directive.EndsWith("Class", StringComparison.OrdinalIgnoreCase))
            {
                // @mapsize(...), @MaterialExclusion [...], @AutoVisGroup = "..." [...] — пропускаем.
                i = SkipDirective(t, i);
                continue;
            }
            i = ParseClass(t, i, directive);
        }
    }

    private static int SkipDirective(List<string> t, int i)
    {
        while (i < t.Count && t[i] != "@" && t[i] != "[") i++;
        if (i < t.Count && t[i] == "[") i = SkipBlock(t, i);
        return i;
    }

    private static int SkipBlock(List<string> t, int i)
    {
        int depth = 0;
        for (; i < t.Count; i++)
        {
            if (t[i] == "[") depth++;
            else if (t[i] == "]" && --depth == 0) return i + 1;
        }
        return i;
    }

    private int ParseClass(List<string> t, int i, string kind)
    {
        var bases = new List<string>();
        // Заголовок до "=": base(A, B) size(...) studio("...") ...
        while (i < t.Count && t[i] != "=" && t[i] != "@")
        {
            if (t[i].Equals("base", StringComparison.OrdinalIgnoreCase) && i + 1 < t.Count && t[i + 1] == "(")
            {
                i += 2;
                while (i < t.Count && t[i] != ")")
                {
                    if (t[i] != ",") bases.Add(t[i]);
                    i++;
                }
                i++;
                continue;
            }
            if (t[i] == "(")
            {
                int depth = 0;
                for (; i < t.Count; i++)
                {
                    if (t[i] == "(") depth++;
                    else if (t[i] == ")" && --depth == 0) { i++; break; }
                }
                continue;
            }
            i++;
        }
        if (i >= t.Count || t[i] != "=") return i;
        i++;
        if (i >= t.Count) return i;
        var cls = new FgdClass { Name = t[i], Kind = kind };
        cls.Bases.AddRange(bases);
        i++;
        if (i < t.Count && t[i] == ":")
        {
            i++;
            var (desc, next) = ReadString(t, i);
            cls.Description = desc;
            i = next;
        }
        if (i < t.Count && t[i] == "[")
        {
            int end = FindBlockEnd(t, i);
            ParseBody(t, i + 1, end, cls);
            i = end + 1;
        }
        // Поздние определения перекрывают ранние, как в Hammer.
        if (kind.Equals("BaseClass", StringComparison.OrdinalIgnoreCase)) BaseClasses[cls.Name] = cls;
        else Classes[cls.Name] = cls;
        return i;
    }

    private static int FindBlockEnd(List<string> t, int i)
    {
        int depth = 0;
        for (; i < t.Count; i++)
        {
            if (t[i] == "[") depth++;
            else if (t[i] == "]" && --depth == 0) return i;
        }
        return t.Count - 1;
    }

    private static void ParseBody(List<string> t, int i, int end, FgdClass cls)
    {
        while (i < end)
        {
            if (t[i] == "[") { i = FindBlockEnd(t, i) + 1; continue; }
            bool io = (t[i].Equals("input", StringComparison.OrdinalIgnoreCase) || t[i].Equals("output", StringComparison.OrdinalIgnoreCase))
                      && i + 2 < end && IsIdent(t[i + 1]) && t[i + 2] == "(";
            if (io)
            {
                var name = t[i + 1];
                var type = i + 3 < end ? t[i + 3] : "void";
                if (t[i].Equals("input", StringComparison.OrdinalIgnoreCase)) cls.Inputs[name] = type;
                else cls.Outputs[name] = type;
                i += 4;
                continue;
            }
            // Ключ: name(type) ...
            if (IsIdent(t[i]) && i + 2 < end && t[i + 1] == "(")
            {
                cls.Keys[t[i]] = t[i + 2];
                i += 3;
                continue;
            }
            i++;
        }
    }

    private static (string, int) ReadString(List<string> t, int i)
    {
        var sb = new StringBuilder();
        while (i < t.Count && t[i].StartsWith('"'))
        {
            sb.Append(Unquote(t[i]));
            i++;
            if (i < t.Count && t[i] == "+") i++;
            else break;
        }
        return (sb.ToString(), i);
    }

    private static bool IsIdent(string s) => s.Length > 0 && (char.IsLetter(s[0]) || s[0] == '_');
    private static string Unquote(string s) => s.Length >= 2 && s[0] == '"' ? s[1..^1] : s;

    private static List<string> Tokenize(string s)
    {
        var list = new List<string>();
        int i = 0, n = s.Length;
        while (i < n)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '/' && i + 1 < n && s[i + 1] == '/') { while (i < n && s[i] != '\n') i++; continue; }
            if (c == '"')
            {
                int start = i++;
                while (i < n && s[i] != '"' && s[i] != '\n') i++;
                i++;
                list.Add(s[start..Math.Min(i, n)]);
                continue;
            }
            if ("@()[]=:,+".IndexOf(c) >= 0) { list.Add(c.ToString()); i++; continue; }
            int b = i;
            while (i < n && !char.IsWhiteSpace(s[i]) && "@()[]=:,+\"".IndexOf(s[i]) < 0) i++;
            if (i == b) i++; // неизвестный символ
            else list.Add(s[b..i]);
        }
        return list;
    }

    // ------------------------------------------------------------ запросы с наследованием

    private IEnumerable<FgdClass> Chain(string className)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!Classes.TryGetValue(className, out var start)) yield break;
        var stack = new Stack<FgdClass>();
        stack.Push(start);
        while (stack.Count > 0)
        {
            var c = stack.Pop();
            if (!seen.Add(c.Kind + ":" + c.Name)) continue;
            yield return c;
            // Базу ищем среди @BaseClass, затем среди обычных классов (base(prop_dynamic) тоже бывает).
            foreach (var b in c.Bases)
                if (BaseClasses.TryGetValue(b, out var bc) || Classes.TryGetValue(b, out bc))
                    stack.Push(bc);
        }
    }

    public bool HasClass(string className) => Classes.ContainsKey(className);

    public bool HasInput(string className, string input) => Chain(className).Any(c => c.Inputs.ContainsKey(input));
    public bool HasOutput(string className, string output) => Chain(className).Any(c => c.Outputs.ContainsKey(output));

    public IEnumerable<string> AllInputs(string className) =>
        Chain(className).SelectMany(c => c.Inputs.Keys).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x);

    public IEnumerable<string> AllOutputs(string className) =>
        Chain(className).SelectMany(c => c.Outputs.Keys).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x);

    /// <summary>Тип ключа с учётом базовых классов.</summary>
    public string? KeyType(string className, string key)
    {
        foreach (var c in Chain(className))
            if (c.Keys.TryGetValue(key, out var t)) return t;
        return null;
    }

    /// <summary>Ключи, значение которых — имя другой сущности (target_destination и т.п.).</summary>
    public IEnumerable<string> ReferenceKeys(string className) =>
        Chain(className).SelectMany(c => c.Keys.Where(k => IsReferenceType(k.Value)).Select(k => k.Key))
            .Distinct(StringComparer.OrdinalIgnoreCase);

    public static bool IsReferenceType(string type) =>
        type.Equals("target_destination", StringComparison.OrdinalIgnoreCase) ||
        type.Equals("target_name_or_class", StringComparison.OrdinalIgnoreCase) ||
        type.Equals("filterclass", StringComparison.OrdinalIgnoreCase);
}

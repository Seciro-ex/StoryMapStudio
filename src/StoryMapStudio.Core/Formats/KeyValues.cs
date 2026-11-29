using System.Text;

namespace StoryMapStudio.Core.Formats;

/// <summary>
/// Узел формата KeyValues (VMF, VMT, gameinfo.txt, libraryfolders.vdf, ...).
/// Узел — либо пара ключ/значение, либо блок с дочерними узлами. Ключи могут повторяться.
/// </summary>
public sealed class KvNode
{
    public string Name { get; set; }
    public string? Value { get; set; }
    public List<KvNode> Children { get; } = new();

    public KvNode(string name, string? value = null)
    {
        Name = name;
        Value = value;
    }

    public bool IsBlock => Value is null;

    /// <summary>Значение первого дочернего ключа с таким именем (без учёта регистра).</summary>
    public string? this[string key] =>
        Children.FirstOrDefault(c => !c.IsBlock && c.Name.Equals(key, StringComparison.OrdinalIgnoreCase))?.Value;

    public KvNode? Block(string name) =>
        Children.FirstOrDefault(c => c.IsBlock && c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public IEnumerable<KvNode> Blocks(string name) =>
        Children.Where(c => c.IsBlock && c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public IEnumerable<KvNode> Pairs => Children.Where(c => !c.IsBlock);

    /// <summary>Все узлы поддерева (включая этот).</summary>
    public IEnumerable<KvNode> Descendants()
    {
        yield return this;
        foreach (var child in Children)
            foreach (var d in child.Descendants())
                yield return d;
    }

    public override string ToString() => IsBlock ? $"{Name} {{{Children.Count}}}" : $"\"{Name}\" \"{Value}\"";
}

public static class KeyValues
{
    public static KvNode ParseFile(string path) => Parse(File.ReadAllText(path, Encoding.UTF8));

    /// <summary>Разбирает текст; возвращает корневой узел с именем "" и всеми узлами верхнего уровня.</summary>
    public static KvNode Parse(string text)
    {
        var root = new KvNode("");
        var stack = new Stack<KvNode>();
        stack.Push(root);
        var tokens = Tokenize(text).GetEnumerator();
        string? pendingKey = null;

        while (tokens.MoveNext())
        {
            var (tok, quoted) = tokens.Current;
            if (!quoted && tok == "{")
            {
                var block = new KvNode(pendingKey ?? "");
                stack.Peek().Children.Add(block);
                stack.Push(block);
                pendingKey = null;
            }
            else if (!quoted && tok == "}")
            {
                if (pendingKey is not null)
                {
                    // Ключ без значения перед "}" — сохраняем как пустой.
                    stack.Peek().Children.Add(new KvNode(pendingKey, ""));
                    pendingKey = null;
                }
                if (stack.Count > 1) stack.Pop();
            }
            else if (!quoted && tok.StartsWith('[') && tok.EndsWith(']'))
            {
                // Условия платформы вида [$WIN32] — игнорируем.
            }
            else if (pendingKey is null)
            {
                pendingKey = tok;
            }
            else
            {
                stack.Peek().Children.Add(new KvNode(pendingKey, tok));
                pendingKey = null;
            }
        }
        return root;
    }

    private static IEnumerable<(string token, bool quoted)> Tokenize(string s)
    {
        int i = 0, n = s.Length;
        var sb = new StringBuilder();
        while (i < n)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '/' && i + 1 < n && s[i + 1] == '/')
            {
                while (i < n && s[i] != '\n') i++;
                continue;
            }
            if (c == '{' || c == '}')
            {
                i++;
                yield return (c.ToString(), false);
                continue;
            }
            if (c == '"')
            {
                i++;
                sb.Clear();
                // Как и движок Source по умолчанию, escape-последовательности не обрабатываем:
                // в путях VMT часто встречаются обратные слэши.
                while (i < n && s[i] != '"' && s[i] != '\n')
                    sb.Append(s[i++]);
                i++; // закрывающая кавычка
                yield return (sb.ToString(), true);
                continue;
            }
            sb.Clear();
            while (i < n && !char.IsWhiteSpace(s[i]) && s[i] != '"' && s[i] != '{' && s[i] != '}')
            {
                if (s[i] == '/' && i + 1 < n && s[i + 1] == '/') break;
                sb.Append(s[i++]);
            }
            yield return (sb.ToString(), false);
        }
    }

    public static string Serialize(KvNode root)
    {
        var sb = new StringBuilder();
        foreach (var child in root.Children) Write(sb, child, 0);
        return sb.ToString();
    }

    private static void Write(StringBuilder sb, KvNode node, int depth)
    {
        var indent = new string('\t', depth);
        if (node.IsBlock)
        {
            sb.Append(indent).Append(node.Name).Append('\n');
            sb.Append(indent).Append("{\n");
            foreach (var c in node.Children) Write(sb, c, depth + 1);
            sb.Append(indent).Append("}\n");
        }
        else
        {
            sb.Append(indent).Append('"').Append(node.Name).Append("\" \"").Append(node.Value).Append("\"\n");
        }
    }
}

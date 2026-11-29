using System.Globalization;
using System.Text;
using StoryMapStudio.Core.Formats;

namespace StoryMapStudio.Core.Logic;

public enum NodeKind
{
    /// <summary>Сущность карты.</summary>
    Entity,
    /// <summary>Цель, на которую ссылаются, но которой нет на карте.</summary>
    Missing,
    /// <summary>Особая цель движка: !player, !activator, !self …</summary>
    Special,
}

public sealed class LogicEntity
{
    public NodeKind Kind { get; init; } = NodeKind.Entity;
    /// <summary>id из VMF или hammerid из BSP (0 — нет).</summary>
    public int Id { get; init; }
    public string ClassName { get; init; } = "";
    public string? TargetName { get; init; }
    public string? Origin { get; init; }
    public List<KeyValuePair<string, string>> Keys { get; } = new();
    public List<LogicConnection> Outputs { get; } = new();
    public List<LogicConnection> Incoming { get; } = new();
    public List<LogicReference> References { get; } = new();
    public List<LogicReference> ReferencedBy { get; } = new();
    public List<LogicIssue> Issues { get; } = new();

    public string Title => TargetName is { Length: > 0 } n ? n : Kind == NodeKind.Entity ? $"({ClassName} #{Id})" : ClassName;
    public bool HasLinks => Outputs.Count + Incoming.Count + References.Count + ReferencedBy.Count > 0;

    public string? Key(string k) => Keys.FirstOrDefault(p => p.Key.Equals(k, StringComparison.OrdinalIgnoreCase)).Value;

    public override string ToString() => $"{Title} [{ClassName}]";
}

/// <summary>Связь Output → Input: "OnTrigger" "door,Open,,0.5,-1".</summary>
public sealed class LogicConnection
{
    public required LogicEntity Source { get; init; }
    public required string Output { get; init; }
    public required string Target { get; init; }
    public required string Input { get; init; }
    public string Parameter { get; init; } = "";
    public float Delay { get; init; }
    /// <summary>-1 — без ограничений.</summary>
    public int Times { get; init; } = -1;
    public List<LogicEntity> Targets { get; } = new();

    public string Label
    {
        get
        {
            var sb = new StringBuilder($"{Output} → {Input}");
            if (Parameter.Length > 0) sb.Append($"({Parameter})");
            if (Delay > 0) sb.Append($" +{Delay.ToString("0.##", CultureInfo.InvariantCulture)}{L.T("с", "s")}");
            if (Times > 0) sb.Append($" ×{Times}");
            return sb.ToString();
        }
    }

    public override string ToString() => $"{Source.Title}.{Output} → {Target}.{Input}";
}

/// <summary>Ссылка по имени через ключ: parentname, filtername, target, TemplateNN …</summary>
public sealed class LogicReference
{
    public required LogicEntity Source { get; init; }
    public required string Key { get; init; }
    public required string TargetName { get; init; }
    public List<LogicEntity> Targets { get; } = new();
}

public enum IssueSeverity { Error, Warning, Info }

public sealed record LogicIssue(IssueSeverity Severity, LogicEntity Entity, string Message)
{
    public string SeverityText => Severity switch
    {
        IssueSeverity.Error => L.T("Ошибка", "Error"),
        IssueSeverity.Warning => L.T("Внимание", "Warning"),
        _ => L.T("Инфо", "Info"),
    };

    public override string ToString() => $"{SeverityText}: {Entity.Title} — {Message}";
}

/// <summary>
/// Граф логики карты: сущности, связи Output → Input и ссылки по имени.
/// Строится из VMF (блоки connections) или из BSP (лам сущностей), проверяется по FGD.
/// </summary>
public sealed class LogicGraph
{
    public string SourcePath { get; private init; } = "";
    public bool IsCompiled { get; private init; }
    public List<LogicEntity> Entities { get; } = new();
    public List<LogicConnection> Connections { get; } = new();
    public List<LogicReference> References { get; } = new();
    public List<LogicIssue> Issues { get; } = new();
    public bool ValidatedWithFgd { get; private set; }

    /// <summary>Особые цели движка. Связь на них не ошибка.</summary>
    public static readonly HashSet<string> SpecialTargets = new(StringComparer.OrdinalIgnoreCase)
    {
        "!player", "!activator", "!caller", "!self", "!picker", "!pvsplayer", "!speechtarget", "!friend",
        "!enemy", "!target1", "!target2", "!pplayer", "!localplayer",
    };

    /// <summary>Ключи-ссылки, которые проверяются даже без FGD.</summary>
    private static readonly string[] BuiltinReferenceKeys =
    {
        "parentname", "filtername", "damagefilter", "target", "landmark", "lightingorigin", "measuretarget",
        "template01", "template02", "template03", "template04", "template05", "template06", "template07", "template08",
        "template09", "template10", "template11", "template12", "template13", "template14", "template15", "template16",
    };

    /// <summary>Классы, которые сами ничего не начинают: если их никто не вызывает, цепочка «мертва».</summary>
    private static readonly HashSet<string> PassiveLogic = new(StringComparer.OrdinalIgnoreCase)
    {
        "logic_relay", "logic_branch", "logic_case", "logic_compare", "math_counter", "logic_choreographed_scene",
        "logic_branch_listener", "math_remap", "math_colorblend", "logic_multicompare", "logic_lineto",
        "point_template", "env_entity_maker", "scripted_sequence", "point_clientcommand", "point_servercommand",
        "ambient_generic", "env_fade", "env_shake", "game_text", "env_message", "logic_timer",
    };

    public static LogicGraph FromFile(string path, FgdFile? fgd)
    {
        using var op = AppLog.Begin("logic", L.T("Построение графа логики", "Building the logic graph"), path);
        var g = path.EndsWith(".bsp", StringComparison.OrdinalIgnoreCase) ? FromBsp(path, fgd) : FromVmf(path, fgd);
        int ents = g.Entities.Count(e => e.Kind == NodeKind.Entity);
        int errs = g.Issues.Count(i => i.Severity == IssueSeverity.Error), warns = g.Issues.Count(i => i.Severity == IssueSeverity.Warning);
        AppLog.Info("logic", L.T($"Граф: {ents} сущностей, {g.Connections.Count} связей, {g.References.Count} ссылок; ошибок {errs}, предупреждений {warns}",
                                 $"Graph: {ents} entities, {g.Connections.Count} connections, {g.References.Count} references; {errs} errors, {warns} warnings") +
                             (g.ValidatedWithFgd ? "" : L.T(" (FGD не загружен — входы/выходы не проверялись)", " (no FGD — inputs/outputs not validated)")));
        return g;
    }

    public static LogicGraph FromVmf(string path, FgdFile? fgd)
    {
        var root = KeyValues.ParseFile(path);
        var g = new LogicGraph { SourcePath = path };
        var raw = new List<(LogicEntity ent, List<(string output, string value)> conns)>();
        foreach (var block in root.Children.Where(c => c.IsBlock &&
                     (c.Name.Equals("entity", StringComparison.OrdinalIgnoreCase) || c.Name.Equals("world", StringComparison.OrdinalIgnoreCase))))
        {
            var ent = MakeEntity(block, block["id"]);
            var conns = block.Block("connections")?.Pairs.Select(p => (p.Name, p.Value ?? "")).ToList() ?? new();
            raw.Add((ent, conns));
        }
        g.Build(raw, fgd);
        return g;
    }

    public static LogicGraph FromBsp(string path, FgdFile? fgd)
    {
        var bsp = BspFile.Open(path);
        var g = new LogicGraph { SourcePath = path, IsCompiled = true };
        var raw = new List<(LogicEntity, List<(string, string)>)>();
        foreach (var block in bsp.ReadEntities())
        {
            var ent = MakeEntity(block, block["hammerid"]);
            // В BSP выходы — обычные ключи. Отличаем по формату значения и по FGD.
            var conns = new List<(string, string)>();
            foreach (var kv in block.Pairs)
            {
                var v = kv.Value ?? "";
                if (TryParseConnection(v, out _) && LooksLikeOutput(ent.ClassName, kv.Name, fgd)) conns.Add((kv.Name, v));
            }
            ent.Keys.RemoveAll(k => conns.Any(c => c.Item1 == k.Key && c.Item2 == k.Value));
            raw.Add((ent, conns));
        }
        g.Build(raw, fgd);
        return g;
    }

    private static bool LooksLikeOutput(string cls, string key, FgdFile? fgd)
    {
        if (fgd is not null && fgd.HasClass(cls)) return fgd.HasOutput(cls, key) || key.StartsWith("On", StringComparison.Ordinal);
        return key.StartsWith("On", StringComparison.Ordinal) || key.StartsWith("Out", StringComparison.Ordinal);
    }

    private static LogicEntity MakeEntity(KvNode block, string? id)
    {
        var ent = new LogicEntity
        {
            Id = int.TryParse(id, out var i) ? i : 0,
            ClassName = block["classname"] ?? (block.Name.Equals("world", StringComparison.OrdinalIgnoreCase) ? "worldspawn" : "?"),
            TargetName = block["targetname"] is { Length: > 0 } tn ? tn : null,
            Origin = block["origin"],
        };
        foreach (var p in block.Pairs) ent.Keys.Add(new(p.Name, p.Value ?? ""));
        return ent;
    }

    /// <summary>Разбирает "target,input,param,delay,times" (разделитель — запятая или ESC).</summary>
    public static bool TryParseConnection(string value, out (string target, string input, string param, float delay, int times) c)
    {
        c = default;
        var sep = value.Contains('\u001b') ? '\u001b' : ',';
        var parts = value.Split(sep);
        if (parts.Length < 5) return false;
        if (!float.TryParse(parts[^2], NumberStyles.Float, CultureInfo.InvariantCulture, out var delay)) return false;
        if (!int.TryParse(parts[^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var times)) return false;
        var param = string.Join(sep, parts[2..^2]); // параметр может содержать запятые
        c = (parts[0].Trim(), parts[1].Trim(), param, delay, times);
        return parts[0].Length > 0 && parts[1].Length > 0;
    }

    private void Build(List<(LogicEntity ent, List<(string output, string value)> conns)> raw, FgdFile? fgd)
    {
        foreach (var (e, _) in raw) Entities.Add(e);

        var byName = new Dictionary<string, List<LogicEntity>>(StringComparer.OrdinalIgnoreCase);
        var byClass = new Dictionary<string, List<LogicEntity>>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in Entities)
        {
            if (e.TargetName is { } n) (byName.TryGetValue(n, out var l) ? l : byName[n] = new()).Add(e);
            (byClass.TryGetValue(e.ClassName, out var lc) ? lc : byClass[e.ClassName] = new()).Add(e);
        }
        var pseudo = new Dictionary<string, LogicEntity>(StringComparer.OrdinalIgnoreCase);

        List<LogicEntity> Resolve(string target, LogicEntity self, out bool special)
        {
            special = false;
            if (SpecialTargets.Contains(target))
            {
                special = true;
                if (target.Equals("!self", StringComparison.OrdinalIgnoreCase)) return new() { self };
                return new() { Pseudo(target, NodeKind.Special) };
            }
            if (target.EndsWith('*'))
            {
                var prefix = target[..^1];
                return Entities.Where(e => e.TargetName?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true).ToList();
            }
            if (byName.TryGetValue(target, out var l)) return l;
            // Движок ищет и по имени класса.
            if (byClass.TryGetValue(target, out var lc)) return lc;
            return new();
        }

        LogicEntity Pseudo(string name, NodeKind kind)
        {
            if (!pseudo.TryGetValue(name, out var p))
            {
                p = new LogicEntity { Kind = kind, ClassName = kind == NodeKind.Special ? name : L.T("нет на карте", "not on the map"), TargetName = name };
                pseudo[name] = p;
            }
            return p;
        }

        foreach (var (ent, conns) in raw)
        {
            foreach (var (output, value) in conns)
            {
                if (!TryParseConnection(value, out var c))
                {
                    AddIssue(IssueSeverity.Warning, ent, L.T($"Не удалось разобрать связь {output} = \"{value}\"", $"Cannot parse connection {output} = \"{value}\""));
                    continue;
                }
                var conn = new LogicConnection
                {
                    Source = ent, Output = output, Target = c.target, Input = c.input, Parameter = c.param,
                    Delay = c.delay, Times = c.times,
                };
                var targets = Resolve(c.target, ent, out _);
                if (targets.Count == 0)
                {
                    targets = new() { Pseudo(c.target, NodeKind.Missing) };
                    AddIssue(IssueSeverity.Error, ent, L.T($"{output} → «{c.target}».{c.input}: цели «{c.target}» нет на карте",
                        $"{output} → “{c.target}”.{c.input}: target “{c.target}” is not on the map"));
                }
                conn.Targets.AddRange(targets);
                ent.Outputs.Add(conn);
                foreach (var t in targets) t.Incoming.Add(conn);
                Connections.Add(conn);
            }

            // Ссылки по имени через ключи.
            var refKeys = new HashSet<string>(BuiltinReferenceKeys, StringComparer.OrdinalIgnoreCase);
            if (fgd is not null) refKeys.UnionWith(fgd.ReferenceKeys(ent.ClassName));
            foreach (var (key, value) in ent.Keys)
            {
                if (!refKeys.Contains(key) || value.Length == 0) continue;
                // «target» у некоторых классов — не имя сущности (например, у info_target это не так, но у env_sprite — нет).
                if (key.Equals("target", StringComparison.OrdinalIgnoreCase) && fgd is not null && fgd.HasClass(ent.ClassName)
                    && fgd.KeyType(ent.ClassName, key) is { } kt && !FgdFile.IsReferenceType(kt)) continue;
                var name = key.Equals("parentname", StringComparison.OrdinalIgnoreCase) ? value.Split(',')[0] : value;
                if (name.Length == 0) continue;
                var r = new LogicReference { Source = ent, Key = key, TargetName = name };
                var targets = Resolve(name, ent, out var special);
                if (targets.Count == 0)
                {
                    targets = new() { Pseudo(name, NodeKind.Missing) };
                    AddIssue(IssueSeverity.Error, ent, L.T($"ключ {key} = «{name}»: такой сущности нет на карте",
                        $"key {key} = “{name}”: no such entity on the map"));
                }
                r.Targets.AddRange(targets);
                ent.References.Add(r);
                foreach (var t in targets) t.ReferencedBy.Add(r);
                References.Add(r);
            }
        }
        Entities.AddRange(pseudo.Values);
        Analyze(fgd);
    }

    private void AddIssue(IssueSeverity s, LogicEntity e, string msg)
    {
        var issue = new LogicIssue(s, e, msg);
        e.Issues.Add(issue);
        Issues.Add(issue);
    }

    private void Analyze(FgdFile? fgd)
    {
        ValidatedWithFgd = fgd is not null;
        var real = Entities.Where(e => e.Kind == NodeKind.Entity).ToList();

        if (fgd is not null)
        {
            foreach (var c in Connections)
            {
                if (fgd.HasClass(c.Source.ClassName) && !fgd.HasOutput(c.Source.ClassName, c.Output))
                    AddIssue(IssueSeverity.Warning, c.Source, L.T($"у {c.Source.ClassName} нет выхода {c.Output} (по FGD)",
                        $"{c.Source.ClassName} has no output {c.Output} (per FGD)"));

                var known = c.Targets.Where(t => t.Kind == NodeKind.Entity && fgd.HasClass(t.ClassName)).ToList();
                if (known.Count > 0 && known.All(t => !fgd.HasInput(t.ClassName, c.Input)))
                {
                    var classes = string.Join(", ", known.Select(t => t.ClassName).Distinct());
                    AddIssue(IssueSeverity.Error, c.Source,
                        L.T($"{c.Output} → «{c.Target}».{c.Input}: у {classes} нет входа {c.Input} (по FGD)",
                            $"{c.Output} → “{c.Target}”.{c.Input}: {classes} has no input {c.Input} (per FGD)"));
                }
            }
        }

        foreach (var e in real)
        {
            if (e.TargetName is not null && PassiveLogic.Contains(e.ClassName) && e.Incoming.Count == 0 && e.ReferencedBy.Count == 0)
            {
                bool selfStarting = e.ClassName.Equals("logic_timer", StringComparison.OrdinalIgnoreCase) && e.Key("StartDisabled") != "1"
                                    || e.ClassName.Equals("ambient_generic", StringComparison.OrdinalIgnoreCase)
                                    || e.ClassName.Equals("scripted_sequence", StringComparison.OrdinalIgnoreCase) && e.Key("m_iszIdle") is { Length: > 0 };
                if (!selfStarting && e.Outputs.Count > 0)
                    AddIssue(IssueSeverity.Warning, e, L.T($"{e.ClassName} никто не вызывает — его выходы никогда не сработают",
                        $"nothing calls this {e.ClassName} — its outputs will never fire"));
                else if (!selfStarting && e.ClassName is "logic_relay" or "logic_branch" or "math_counter" or "logic_case")
                    AddIssue(IssueSeverity.Info, e, L.T($"{e.ClassName} ни с чем не связан", $"{e.ClassName} is not connected to anything"));
            }
            if (e.ClassName.StartsWith("trigger_", StringComparison.OrdinalIgnoreCase) && e.Outputs.Count == 0 &&
                e.TargetName is null && e.ClassName is "trigger_once" or "trigger_multiple")
                AddIssue(IssueSeverity.Info, e, L.T($"{e.ClassName} без выходов и без имени — ничего не делает",
                    $"{e.ClassName} without outputs or a name — does nothing"));
            if (e.ClassName.Equals("func_instance", StringComparison.OrdinalIgnoreCase))
                AddIssue(IssueSeverity.Info, e, L.T($"инстанс {e.Key("file")}: его логика не видна в VMF — откройте скомпилированный BSP",
                    $"instance {e.Key("file")}: its logic is not visible in the VMF — open the compiled BSP"));
        }

        FindZeroDelayLoops();
    }

    /// <summary>Циклы из связей без задержки и без лимита — риск зависания игры.</summary>
    private void FindZeroDelayLoops()
    {
        var state = new Dictionary<LogicEntity, int>(); // 0 — не посещён, 1 — в стеке, 2 — готов
        var stack = new List<LogicEntity>();
        var reported = new HashSet<string>();

        void Dfs(LogicEntity e)
        {
            state[e] = 1;
            stack.Add(e);
            foreach (var c in e.Outputs.Where(c => c.Delay <= 0 && c.Times < 0))
                foreach (var t in c.Targets.Where(t => t.Kind == NodeKind.Entity))
                {
                    // Связь на себя (OnPressed → !self.Lock) — не цикл, если вход не перезапускает тот же выход.
                    if (t == e && !(c.Input.Equals("Trigger", StringComparison.OrdinalIgnoreCase) ||
                                    c.Input.StartsWith("FireUser", StringComparison.OrdinalIgnoreCase)))
                        continue;
                    var s = state.GetValueOrDefault(t);
                    if (s == 0) Dfs(t);
                    else if (s == 1)
                    {
                        var cycle = stack.Skip(stack.IndexOf(t)).ToList();
                        var key = string.Join("|", cycle.Select(x => x.GetHashCode()).OrderBy(x => x));
                        if (reported.Add(key))
                            AddIssue(IssueSeverity.Warning, t, L.T("цикл без задержки: ", "zero-delay loop: ") +
                                string.Join(" → ", cycle.Select(x => x.Title)) + " → " + t.Title + L.T(" (может повесить игру)", " (can freeze the game)"));
                    }
                }
            stack.RemoveAt(stack.Count - 1);
            state[e] = 2;
        }

        foreach (var e in Entities.Where(e => e.Kind == NodeKind.Entity && e.Outputs.Count > 0))
            if (state.GetValueOrDefault(e) == 0) Dfs(e);
    }

    public string ReportText()
    {
        var sb = new StringBuilder();
        sb.AppendLine(L.T("Логика карты: ", "Map logic: ") + SourcePath);
        int ents = Entities.Count(e => e.Kind == NodeKind.Entity);
        sb.AppendLine(L.T($"Сущностей: {ents}, связей: {Connections.Count}, ссылок: {References.Count}",
            $"Entities: {ents}, connections: {Connections.Count}, references: {References.Count}"));
        if (!ValidatedWithFgd) sb.AppendLine(L.T("FGD не загружен — входы и выходы не проверялись.", "No FGD — inputs and outputs were not validated."));
        foreach (var grp in Issues.GroupBy(i => i.Severity).OrderBy(g => g.Key))
        {
            sb.AppendLine().AppendLine($"{grp.First().SeverityText} ({grp.Count()}):");
            foreach (var i in grp)
                sb.AppendLine($"  {i.Entity.Title} [{i.Entity.ClassName}{(i.Entity.Id > 0 ? " #" + i.Entity.Id : "")}] — {i.Message}");
        }
        if (Issues.Count == 0) sb.AppendLine().AppendLine(L.T("Проблем не найдено.", "No problems found."));
        return sb.ToString();
    }
}

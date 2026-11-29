using System.Globalization;

namespace StoryMapStudio.Core.Logic;

public enum SimKind { Output, Input, Effect, Warning }

/// <summary>Событие симуляции: время (с), что произошло и с какой сущностью.</summary>
public sealed record SimEvent(double Time, SimKind Kind, LogicEntity? Entity, string Text);

/// <summary>Точка запуска: «игрок вошёл в триггер», «карта загрузилась», «нажата кнопка»…</summary>
public sealed record SimStarter(LogicEntity Entity, string Label, string? Input, string[] Outputs);

/// <summary>
/// Симулятор логики Source: прогоняет цепочку Output → Input по времени с учётом задержек,
/// ограничений по числу срабатываний, Enable/Disable/Kill и поведения основных логических сущностей
/// (relay, branch, counter, compare, case, timer, кнопки, двери, шаблоны, AddOutput).
/// Игровая физика, NPC и сцены не моделируются — для них пишется пометка.
/// </summary>
public sealed class LogicSimulator
{
    private sealed class State
    {
        public bool Enabled = true;
        public bool Killed;
        public bool Locked;
        public double Value;
        public double CompareValue;
        public bool Branch;
        public double TimerRefire;
        public int TimerGeneration;
    }

    private readonly LogicGraph _g;
    private readonly Dictionary<LogicEntity, State> _state = new();
    private readonly Dictionary<LogicConnection, int> _remaining = new();
    private readonly Dictionary<LogicEntity, List<LogicConnection>> _extraOutputs = new();
    private readonly PriorityQueue<(double t, long seq, LogicEntity? from, Action run), (double, long)> _queue = new();
    private readonly List<SimEvent> _events = new();
    private long _seq;
    private double _now;

    /// <summary>Сколько секунд игрового времени моделировать.</summary>
    public double Horizon { get; init; } = 120;
    public int MaxEvents { get; init; } = 3000;
    public bool StoppedByLimit { get; private set; }

    public LogicSimulator(LogicGraph g) => _g = g;

    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    private static bool Eq(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private State S(LogicEntity e)
    {
        if (_state.TryGetValue(e, out var s)) return s;
        s = new State { Enabled = e.Key("StartDisabled") != "1" };
        if (double.TryParse(e.Key("startvalue"), NumberStyles.Float, CultureInfo.InvariantCulture, out var sv)) s.Value = sv;
        if (double.TryParse(e.Key("InitialValue"), NumberStyles.Float, CultureInfo.InvariantCulture, out var iv)) { s.Value = iv; s.Branch = iv != 0; }
        if (double.TryParse(e.Key("CompareValue"), NumberStyles.Float, CultureInfo.InvariantCulture, out var cv)) s.CompareValue = cv;
        if (double.TryParse(e.Key("RefireTime"), NumberStyles.Float, CultureInfo.InvariantCulture, out var rt)) s.TimerRefire = rt;
        if (e.Key("locked") == "1" || (int.TryParse(e.Key("spawnflags"), out var sf) && e.ClassName.StartsWith("func_button") && (sf & 2048) != 0))
            s.Locked = true;
        _state[e] = s;
        return s;
    }

    private void Log(SimKind k, LogicEntity? e, string text) => _events.Add(new SimEvent(_now, k, e, text));

    private void Schedule(double t, LogicEntity? from, Action a) => _queue.Enqueue((t, _seq, from, a), (t, _seq++));

    // ------------------------------------------------------------ точки запуска

    /// <summary>Естественные точки запуска карты.</summary>
    public static List<SimStarter> Starters(LogicGraph g)
    {
        var list = new List<SimStarter>();
        foreach (var e in g.Entities.Where(e => e.Kind == NodeKind.Entity))
        {
            var outs = e.Outputs.Select(o => o.Output).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var c = e.ClassName.ToLowerInvariant();
            if (c == "logic_auto")
                foreach (var o in outs)
                    list.Add(new SimStarter(e, L.T($"Карта загрузилась ({o})", $"Map loaded ({o})") + $" — {e.Title}", null, new[] { o }));
            else if (c.StartsWith("trigger_") && outs.Count > 0)
                list.Add(new SimStarter(e, L.T("Игрок входит в ", "Player enters ") + e.Title, null,
                    new[] { "OnStartTouch", "OnStartTouchAll", "OnTrigger" }));
            else if (c.StartsWith("func_button") || c == "func_rot_button" || c == "momentary_rot_button")
                list.Add(new SimStarter(e, L.T("Нажата кнопка ", "Button pressed: ") + e.Title, "Press", Array.Empty<string>()));
            else if (c is "logic_relay" && e.TargetName is not null)
                list.Add(new SimStarter(e, L.T("Вызвать ", "Trigger ") + e.Title, "Trigger", Array.Empty<string>()));
        }
        return list.OrderBy(s => s.Entity.ClassName switch { "logic_auto" => 0, var c when c.StartsWith("trigger_") => 1, "logic_relay" => 3, _ => 2 }).ThenBy(s => s.Label, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public List<SimEvent> Run(SimStarter start) => Run(start.Entity, start.Input, "", start.Outputs);

    /// <summary>Запуск: подать вход input на сущность и/или «выстрелить» её выходами outputs.</summary>
    public List<SimEvent> Run(LogicEntity entity, string? input, string param, IEnumerable<string>? outputs = null)
    {
        using var op = AppLog.Begin("simulator", L.T("Симуляция логики", "Logic simulation"), $"{entity.Title} {input} {string.Join(",", outputs ?? [])}");
        _events.Clear();
        _now = 0;
        if (input is not null) Schedule(0, null, () => Deliver(entity, input, param, null));
        foreach (var o in outputs ?? [])
        {
            var name = o;
            Schedule(0, null, () => FireOutput(entity, name, null));
        }
        // trigger_once после срабатывания удаляется.
        if (input is null && entity.ClassName.Equals("trigger_once", StringComparison.OrdinalIgnoreCase))
            Schedule(0, null, () => { S(entity).Killed = true; Log(SimKind.Effect, entity, L.T("trigger_once сработал и удалён", "trigger_once fired and removed")); });

        while (_queue.TryDequeue(out var item, out _))
        {
            if (item.t > Horizon)
            {
                Log(SimKind.Warning, null, L.T($"Остановлено на {F(Horizon)} с — дальше события не моделируются ({_queue.Count + 1} ещё в очереди).",
                    $"Stopped at {F(Horizon)} s — later events are not simulated ({_queue.Count + 1} still queued)."));
                StoppedByLimit = true;
                break;
            }
            if (_events.Count >= MaxEvents)
            {
                Log(SimKind.Warning, null, L.T($"Слишком много событий ({MaxEvents}) — похоже на бесконечный цикл.",
                    $"Too many events ({MaxEvents}) — looks like an infinite loop."));
                StoppedByLimit = true;
                break;
            }
            _now = item.t;
            item.run();
        }
        AppLog.Info("simulator", L.T($"Симуляция: {_events.Count} событий, {F(_events.LastOrDefault()?.Time ?? 0)} с",
            $"Simulation: {_events.Count} events, {F(_events.LastOrDefault()?.Time ?? 0)} s"));
        return _events.ToList();
    }

    // ------------------------------------------------------------ выходы

    private IEnumerable<LogicConnection> OutputsOf(LogicEntity e) =>
        _extraOutputs.TryGetValue(e, out var extra) ? e.Outputs.Concat(extra) : e.Outputs;

    private void FireOutput(LogicEntity e, string output, string? value)
    {
        var st = S(e);
        if (st.Killed && !e.ClassName.Equals("trigger_once", StringComparison.OrdinalIgnoreCase)) return;
        var conns = OutputsOf(e).Where(c => Eq(c.Output, output)).ToList();
        if (conns.Count == 0) return;
        Log(SimKind.Output, e, $"{e.Title}.{output}" + (value is null ? "" : $" ({value})"));
        foreach (var c in conns)
        {
            int left = _remaining.TryGetValue(c, out var r) ? r : c.Times;
            if (left == 0) continue;
            if (left > 0) _remaining[c] = left - 1;
            var param = c.Parameter.Length > 0 ? c.Parameter : value ?? "";
            foreach (var t in c.Targets)
            {
                var target = t;
                var input = c.Input;
                Schedule(_now + c.Delay, e, () => Deliver(target, input, param, e));
            }
        }
    }

    // ------------------------------------------------------------ входы

    private void Deliver(LogicEntity t, string input, string param, LogicEntity? caller)
    {
        var p = param.Length > 0 ? $"({param})" : "";
        if (t.Kind == NodeKind.Missing)
        {
            Log(SimKind.Warning, t, L.T($"{t.TargetName}.{input}{p}: такой сущности нет на карте — вход потерян",
                $"{t.TargetName}.{input}{p}: no such entity on the map — the input is lost"));
            return;
        }
        if (t.Kind == NodeKind.Special)
        {
            Log(SimKind.Effect, t, $"{t.TargetName}.{input}{p}");
            return;
        }
        var st = S(t);
        if (st.Killed)
        {
            Log(SimKind.Warning, t, L.T($"{t.Title}.{input}{p}: сущность уже удалена (Kill) — вход проигнорирован",
                $"{t.Title}.{input}{p}: the entity was already removed (Kill) — the input is ignored"));
            return;
        }
        Log(SimKind.Input, t, $"{t.Title}.{input}{p}");
        var cls = t.ClassName.ToLowerInvariant();

        // Общие входы всех сущностей.
        if (Eq(input, "Kill") || Eq(input, "KillHierarchy"))
        {
            st.Killed = true;
            CancelFrom(t);
            Log(SimKind.Effect, t, L.T("удалена", "removed"));
            return;
        }
        if (input.StartsWith("FireUser", StringComparison.OrdinalIgnoreCase) && input.Length == 9)
        {
            FireOutput(t, "OnUser" + input[^1], null);
            return;
        }
        if (Eq(input, "AddOutput")) { AddOutput(t, param); return; }
        if (Eq(input, "Enable") && !cls.StartsWith("func_door") && cls != "point_viewcontrol") { st.Enabled = true; if (cls == "logic_timer") StartTimer(t); return; }
        if (Eq(input, "Disable") && cls != "point_viewcontrol") { st.Enabled = false; st.TimerGeneration++; return; }
        if (Eq(input, "Toggle") && cls is "logic_relay" or "logic_timer" || Eq(input, "Toggle") && cls.StartsWith("trigger_"))
        {
            st.Enabled = !st.Enabled;
            if (cls == "logic_timer") { if (st.Enabled) StartTimer(t); else st.TimerGeneration++; }
            return;
        }

        switch (cls)
        {
            case "logic_relay":
                if (Eq(input, "Trigger"))
                {
                    if (!st.Enabled) { Log(SimKind.Effect, t, L.T("выключен — не сработал", "disabled — did not fire")); return; }
                    FireOutput(t, "OnTrigger", null);
                    if (int.TryParse(t.Key("spawnflags"), out var sf) && (sf & 1) != 0)
                    {
                        st.Killed = true;
                        Log(SimKind.Effect, t, L.T("одноразовый relay — удалён после срабатывания", "single-use relay — removed after firing"));
                    }
                }
                else if (Eq(input, "CancelPending"))
                {
                    int n = CancelFrom(t);
                    Log(SimKind.Effect, t, L.T($"отменено отложенных событий: {n}", $"pending events cancelled: {n}"));
                }
                else if (Eq(input, "EnableRefire")) { }
                return;

            case "logic_branch":
                if (Eq(input, "SetValue") || Eq(input, "SetValueTest"))
                {
                    st.Branch = param.Trim() is not ("" or "0");
                    if (Eq(input, "SetValueTest")) FireOutput(t, st.Branch ? "OnTrue" : "OnFalse", null);
                }
                else if (Eq(input, "Toggle") || Eq(input, "ToggleTest"))
                {
                    st.Branch = !st.Branch;
                    if (Eq(input, "ToggleTest")) FireOutput(t, st.Branch ? "OnTrue" : "OnFalse", null);
                }
                else if (Eq(input, "Test")) FireOutput(t, st.Branch ? "OnTrue" : "OnFalse", null);
                return;

            case "math_counter":
                Counter(t, st, input, param);
                return;

            case "logic_compare":
                double.TryParse(param, NumberStyles.Float, CultureInfo.InvariantCulture, out var cmpv);
                if (Eq(input, "SetValue")) st.Value = cmpv;
                else if (Eq(input, "SetCompareValue")) st.CompareValue = cmpv;
                if (Eq(input, "SetValueCompare")) st.Value = cmpv;
                if (Eq(input, "Compare") || Eq(input, "SetValueCompare"))
                {
                    var r = st.Value.CompareTo(st.CompareValue);
                    FireOutput(t, r == 0 ? "OnEqualTo" : r < 0 ? "OnLessThan" : "OnGreaterThan", F(st.Value));
                    if (r != 0) FireOutput(t, "OnNotEqualTo", F(st.Value));
                }
                return;

            case "logic_case":
                if (Eq(input, "InValue"))
                {
                    for (int i = 1; i <= 16; i++)
                        if (t.Key($"Case{i:D2}") is { } cv2 && cv2 == param)
                        {
                            FireOutput(t, $"OnCase{i:D2}", null);
                            return;
                        }
                    FireOutput(t, "OnDefault", param);
                }
                else if (input.StartsWith("PickRandom", StringComparison.OrdinalIgnoreCase))
                {
                    Log(SimKind.Effect, t, L.T("случайный выбор — симулятор берёт первый вариант", "random pick — the simulator takes the first case"));
                    FireOutput(t, "OnCase01", null);
                }
                return;

            case "logic_timer":
                if (Eq(input, "FireTimer")) FireOutput(t, "OnTimer", null);
                else if (Eq(input, "RefireTime") && double.TryParse(param, NumberStyles.Float, CultureInfo.InvariantCulture, out var rt)) st.TimerRefire = rt;
                else if (Eq(input, "ResetTimer") && st.Enabled) { st.TimerGeneration++; StartTimer(t); }
                return;

            case "point_template":
            case "env_entity_maker":
                if (Eq(input, "ForceSpawn")) FireOutput(t, "OnEntitySpawned", null);
                return;

            case "ambient_generic":
                if (Eq(input, "PlaySound")) Log(SimKind.Effect, t, L.T("звук: ", "sound: ") + (t.Key("message") ?? "?"));
                return;

            case "game_text":
                if (Eq(input, "Display")) Log(SimKind.Effect, t, L.T("текст на экране: «", "on-screen text: “") + (t.Key("message") ?? "") + L.T("»", "”"));
                return;

            case "point_viewcontrol":
                Log(SimKind.Effect, t, Eq(input, "Enable") ? L.T("камера включена", "camera on") : Eq(input, "Disable") ? L.T("камера выключена", "camera off") : input);
                return;

            case "env_fade":
                if (Eq(input, "Fade")) Log(SimKind.Effect, t, L.T("затемнение экрана", "screen fade"));
                return;
        }

        if (cls.StartsWith("func_button") || cls is "func_rot_button" or "momentary_rot_button")
        {
            if (Eq(input, "Lock")) st.Locked = true;
            else if (Eq(input, "Unlock")) st.Locked = false;
            else if (Eq(input, "Press") || Eq(input, "Use") || Eq(input, "PressIn"))
            {
                if (st.Locked) { Log(SimKind.Effect, t, L.T("заблокирована — нажатие не сработало", "locked — the press did nothing")); FireOutput(t, "OnUseLocked", null); }
                else { FireOutput(t, "OnPressed", null); FireOutput(t, "OnIn", null); }
            }
            return;
        }
        if (cls.StartsWith("func_door") || cls == "prop_door_rotating" || cls == "func_movelinear" || cls == "func_tracktrain")
        {
            if (Eq(input, "Lock")) st.Locked = true;
            else if (Eq(input, "Unlock")) st.Locked = false;
            else if (Eq(input, "Open") || Eq(input, "Toggle") && !st.Branch)
            {
                st.Branch = true;
                FireOutput(t, "OnOpen", null);
                Schedule(_now + 1, t, () => FireOutput(t, "OnFullyOpen", null));
                Log(SimKind.Effect, t, L.T("открывается (симулятор считает, что за 1 с)", "opening (the simulator assumes 1 s)"));
            }
            else if (Eq(input, "Close") || Eq(input, "Toggle"))
            {
                st.Branch = false;
                FireOutput(t, "OnClose", null);
                Schedule(_now + 1, t, () => FireOutput(t, "OnFullyClosed", null));
            }
            return;
        }
        if (cls is "scripted_sequence" or "logic_choreographed_scene" || cls.StartsWith("npc_"))
        {
            if (Eq(input, "BeginSequence")) FireOutput(t, "OnBeginSequence", null);
            if (Eq(input, "Start")) FireOutput(t, "OnStart", null);
            Log(SimKind.Effect, t, L.T("сцены и NPC не моделируются — их окончание (OnEndSequence, OnCompletion) не наступит",
                "scenes and NPCs are not simulated — their end (OnEndSequence, OnCompletion) will not happen"));
        }
    }

    private void Counter(LogicEntity t, State st, string input, string param)
    {
        double.TryParse(param, NumberStyles.Float, CultureInfo.InvariantCulture, out var v);
        double min = double.TryParse(t.Key("min"), NumberStyles.Float, CultureInfo.InvariantCulture, out var mn) ? mn : 0;
        double max = double.TryParse(t.Key("max"), NumberStyles.Float, CultureInfo.InvariantCulture, out var mx) ? mx : 0;
        if (!st.Enabled) { Log(SimKind.Effect, t, L.T("счётчик выключен", "counter disabled")); return; }
        var old = st.Value;
        if (Eq(input, "Add")) st.Value += v;
        else if (Eq(input, "Subtract")) st.Value -= v;
        else if (Eq(input, "Multiply")) st.Value *= v;
        else if (Eq(input, "Divide") && v != 0) st.Value /= v;
        else if (Eq(input, "SetValue") || Eq(input, "SetValueNoFire")) st.Value = v;
        else if (Eq(input, "GetValue")) { FireOutput(t, "OnGetValue", F(st.Value)); return; }
        else return;
        if (max > min || max != 0) st.Value = Math.Clamp(st.Value, min, Math.Max(min, max));
        Log(SimKind.Effect, t, L.T($"значение {F(old)} → {F(st.Value)}", $"value {F(old)} → {F(st.Value)}"));
        if (Eq(input, "SetValueNoFire")) return;
        FireOutput(t, "OutValue", F(st.Value));
        if (max != 0 && st.Value >= max && old < max) FireOutput(t, "OnHitMax", null);
        if (st.Value <= min && old > min) FireOutput(t, "OnHitMin", null);
    }

    private void StartTimer(LogicEntity t)
    {
        var st = S(t);
        if (st.TimerRefire <= 0) st.TimerRefire = 1;
        int gen = ++st.TimerGeneration;
        void Tick()
        {
            if (st.TimerGeneration != gen || !st.Enabled || st.Killed) return;
            FireOutput(t, "OnTimer", null);
            Schedule(_now + st.TimerRefire, t, Tick);
        }
        Schedule(_now + st.TimerRefire, t, Tick);
    }

    /// <summary>Отменяет отложенные события, которые запланировала эта сущность.</summary>
    private int CancelFrom(LogicEntity e)
    {
        var keep = new List<(double t, long seq, LogicEntity? from, Action run)>();
        int removed = 0;
        while (_queue.TryDequeue(out var it, out _))
            if (it.from == e && it.t > _now) removed++;
            else keep.Add(it);
        foreach (var k in keep) _queue.Enqueue(k, (k.t, k.seq));
        return removed;
    }

    /// <summary>AddOutput: «OnTrigger target:Input:param:delay:times» добавляет связь, «key value» — меняет ключ.</summary>
    private void AddOutput(LogicEntity e, string param)
    {
        var sp = param.IndexOf(' ');
        if (sp < 0) return;
        var key = param[..sp];
        var rest = param[(sp + 1)..];
        var parts = rest.Split(':');
        if (parts.Length >= 2 && (key.StartsWith("On", StringComparison.OrdinalIgnoreCase) || key.StartsWith("Out", StringComparison.OrdinalIgnoreCase)))
        {
            double.TryParse(parts.ElementAtOrDefault(3), NumberStyles.Float, CultureInfo.InvariantCulture, out var delay);
            int times = int.TryParse(parts.ElementAtOrDefault(4), out var tm) ? tm : -1;
            var conn = new LogicConnection
            {
                Source = e, Output = key, Target = parts[0], Input = parts[1], Parameter = parts.ElementAtOrDefault(2) ?? "",
                Delay = (float)delay, Times = times,
            };
            var targets = parts[0].Equals("!self", StringComparison.OrdinalIgnoreCase) ? new List<LogicEntity> { e }
                : _g.Entities.Where(x => x.TargetName is not null && x.TargetName.Equals(parts[0], StringComparison.OrdinalIgnoreCase)).ToList();
            if (targets.Count == 0)
                Log(SimKind.Warning, e, L.T($"AddOutput: цели «{parts[0]}» нет на карте", $"AddOutput: target “{parts[0]}” is not on the map"));
            conn.Targets.AddRange(targets);
            (_extraOutputs.TryGetValue(e, out var l) ? l : _extraOutputs[e] = new()).Add(conn);
            Log(SimKind.Effect, e, L.T("добавлен выход: ", "output added: ") + conn);
        }
        else Log(SimKind.Effect, e, L.T($"ключ {key} = {rest}", $"key {key} = {rest}"));
    }
}

namespace StoryMapStudio.Core.Logic;

/// <summary>
/// Послойная раскладка графа слева направо: источники (триггеры, logic_auto) слева,
/// получатели правее. Несвязанные группы идут друг под другом, крупные — первыми.
/// </summary>
public static class LogicLayout
{
    public const double NodeWidth = 210, NodeHeight = 48, ColumnGap = 150, RowGap = 18, GroupGap = 60;

    public readonly record struct Point(double X, double Y);

    public sealed class Result
    {
        public Dictionary<LogicEntity, Point> Positions { get; } = new();
        /// <summary>Номер слоя для каждого узла (обратные рёбра рисуются дугой).</summary>
        public Dictionary<LogicEntity, int> Layers { get; } = new();
        public double Width { get; set; }
        public double Height { get; set; }
    }

    public static IEnumerable<LogicEntity> Successors(LogicEntity e, bool withRefs)
    {
        foreach (var c in e.Outputs)
            foreach (var t in c.Targets) yield return t;
        if (withRefs)
            foreach (var r in e.References)
                foreach (var t in r.Targets) yield return t;
    }

    public static Result Compute(IReadOnlyCollection<LogicEntity> nodes, bool withRefs)
    {
        var set = new HashSet<LogicEntity>(nodes);
        var succ = nodes.ToDictionary(n => n, n => Successors(n, withRefs).Where(set.Contains).Where(t => t != n).Distinct().ToList());
        var pred = nodes.ToDictionary(n => n, _ => new List<LogicEntity>());
        foreach (var (n, list) in succ)
            foreach (var t in list) pred[t].Add(n);

        // Компоненты связности (без учёта направления).
        var comp = new Dictionary<LogicEntity, int>();
        var components = new List<List<LogicEntity>>();
        foreach (var n in nodes)
        {
            if (comp.ContainsKey(n)) continue;
            var list = new List<LogicEntity>();
            var q = new Queue<LogicEntity>();
            q.Enqueue(n);
            comp[n] = components.Count;
            while (q.Count > 0)
            {
                var x = q.Dequeue();
                list.Add(x);
                foreach (var y in succ[x].Concat(pred[x]))
                    if (comp.TryAdd(y, components.Count)) q.Enqueue(y);
            }
            components.Add(list);
        }

        var result = new Result();
        double y0 = 0, maxW = 0;
        foreach (var c in components.OrderByDescending(c => c.Count).ThenBy(c => c[0].Title, StringComparer.OrdinalIgnoreCase))
        {
            var (w, h) = LayoutComponent(c, succ, pred, y0, result);
            maxW = Math.Max(maxW, w);
            y0 += h + GroupGap;
        }
        result.Width = maxW;
        result.Height = Math.Max(0, y0 - GroupGap);
        return result;
    }

    private static (double w, double h) LayoutComponent(List<LogicEntity> nodes,
        Dictionary<LogicEntity, List<LogicEntity>> succ, Dictionary<LogicEntity, List<LogicEntity>> pred,
        double y0, Result result)
    {
        // 1. Убираем циклы: рёбра, ведущие назад по DFS, не участвуют в расчёте слоёв.
        var back = new HashSet<(LogicEntity, LogicEntity)>();
        var state = new Dictionary<LogicEntity, int>();
        var roots = nodes.Where(n => pred[n].Count == 0).ToList();
        if (roots.Count == 0) roots.Add(nodes[0]);
        foreach (var r in roots.Concat(nodes))
        {
            if (state.GetValueOrDefault(r) != 0) continue;
            // Итеративный DFS — большие карты не переполнят стек.
            var stack = new Stack<(LogicEntity node, int idx)>();
            stack.Push((r, 0));
            state[r] = 1;
            while (stack.Count > 0)
            {
                var (n, idx) = stack.Pop();
                if (idx < succ[n].Count)
                {
                    stack.Push((n, idx + 1));
                    var t = succ[n][idx];
                    var s = state.GetValueOrDefault(t);
                    if (s == 1) back.Add((n, t));
                    else if (s == 0)
                    {
                        state[t] = 1;
                        stack.Push((t, 0));
                    }
                }
                else state[n] = 2;
            }
        }

        // 2. Слой = длина самого длинного пути от источника (топологический порядок).
        var indeg = nodes.ToDictionary(n => n, n => pred[n].Count(p => !back.Contains((p, n))));
        var layer = nodes.ToDictionary(n => n, _ => 0);
        var queue = new Queue<LogicEntity>(nodes.Where(n => indeg[n] == 0));
        while (queue.Count > 0)
        {
            var n = queue.Dequeue();
            foreach (var t in succ[n])
            {
                if (back.Contains((n, t))) continue;
                layer[t] = Math.Max(layer[t], layer[n] + 1);
                if (--indeg[t] == 0) queue.Enqueue(t);
            }
        }

        // 3. Порядок внутри слоя: несколько проходов по барицентрам соседей.
        int maxLayer = layer.Values.Max();
        var columns = Enumerable.Range(0, maxLayer + 1).Select(_ => new List<LogicEntity>()).ToList();
        foreach (var n in nodes.OrderBy(n => n.Title, StringComparer.OrdinalIgnoreCase)) columns[layer[n]].Add(n);
        var order = new Dictionary<LogicEntity, double>();
        void Index() { foreach (var col in columns) for (int i = 0; i < col.Count; i++) order[col[i]] = i; }
        Index();
        for (int pass = 0; pass < 6; pass++)
        {
            bool forward = pass % 2 == 0;
            var range = forward ? Enumerable.Range(1, maxLayer) : Enumerable.Range(0, maxLayer).Reverse();
            foreach (var li in range)
            {
                var col = columns[li];
                var bary = col.ToDictionary(n => n, n =>
                {
                    var nb = (forward ? pred[n] : succ[n]).Where(order.ContainsKey).ToList();
                    return nb.Count == 0 ? order[n] : nb.Average(x => order[x]);
                });
                col.Sort((a, b) => bary[a].CompareTo(bary[b]));
                for (int i = 0; i < col.Count; i++) order[col[i]] = i;
            }
        }

        // 4. Координаты: колонки слоёв, внутри колонки — по центру относительно самой высокой.
        int tallest = columns.Max(c => c.Count);
        double fullH = tallest * (NodeHeight + RowGap) - RowGap;
        for (int li = 0; li <= maxLayer; li++)
        {
            var col = columns[li];
            double colH = col.Count * (NodeHeight + RowGap) - RowGap;
            double top = y0 + (fullH - colH) / 2;
            for (int i = 0; i < col.Count; i++)
            {
                result.Positions[col[i]] = new Point(li * (NodeWidth + ColumnGap), top + i * (NodeHeight + RowGap));
                result.Layers[col[i]] = li;
            }
        }
        return ((maxLayer + 1) * (NodeWidth + ColumnGap) - ColumnGap, fullH);
    }
}

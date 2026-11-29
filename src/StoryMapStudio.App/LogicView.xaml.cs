using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Formats;
using StoryMapStudio.Core.Game;
using StoryMapStudio.Core.Logic;
using WpfPath = System.Windows.Shapes.Path;
using IOPath = System.IO.Path;

namespace StoryMapStudio.App;

/// <summary>Страница «Логика»: визуализация Output → Input и список проблем.</summary>
public partial class LogicView : UserControl, IStudioPage
{
    private readonly Studio _s = Studio.Current;
    private LogicGraph? _graph;
    private FgdFile? _fgd;
    private string? _loadedPath;
    private LogicLayout.Result? _layout;
    private readonly Dictionary<LogicEntity, Border> _nodeViews = new();
    private readonly List<(WpfPath path, LogicEntity from, LogicEntity to, List<string> labels, bool isRef)> _edges = new();
    private LogicEntity? _selected;
    private Point? _panStart;
    private Point _panOrigin;
    private bool _panMoved;
    private int _searchIndex;

    public LogicView() => InitializeComponent();

    public void OnShown()
    {
        if (_s.CurrentMap is { } m && !string.Equals(m, _loadedPath, StringComparison.OrdinalIgnoreCase)) _ = LoadAsync();
    }

    // ------------------------------------------------------------ загрузка

    private void Load_Click(object sender, RoutedEventArgs e) => _ = LoadAsync();

    public async Task LoadAsync()
    {
        var path = _s.CurrentMap;
        if (path is null || !File.Exists(path))
        {
            PathText.Text = L.T("Выберите карту вверху окна.", "Choose a map at the top of the window.");
            return;
        }
        _loadedPath = path;
        LoadBtn.IsEnabled = false;
        Stats.Text = L.T("Строю граф…", "Building the graph…");
        PathText.Text = IOPath.GetFileName(path) + L.T(" — связи Output → Input и ссылки по имени, проверка по FGD игры.",
            " — Output → Input connections and name references, validated against the game FGD.");
        AppLog.Info("logic", L.T("Граф логики: ", "Logic graph: ") + path);
        try
        {
            var graph = await Task.Run(() =>
            {
                if (_fgd is null)
                {
                    using var op = AppLog.Begin("logic", L.T("Загрузка FGD", "Loading FGD"));
                    _fgd = _s.GetFgd();
                    if (_fgd is not null)
                        AppLog.Info("logic", $"FGD: {_fgd.Classes.Count} {L.T("классов", "classes")} ({string.Join(", ", _fgd.LoadedFiles.Select(IOPath.GetFileName))})");
                    else AppLog.Warn("logic", L.T("FGD не найден в папке bin игры — входы и выходы проверяться не будут",
                        "No FGD in the game bin folder — inputs and outputs will not be validated"));
                }
                return LogicGraph.FromFile(path, _fgd);
            });
            _graph = graph;
            foreach (var i in graph.Issues.Where(i => i.Severity != IssueSeverity.Info))
                AppLog.Write(i.Severity == IssueSeverity.Error ? LogLevel.Warn : LogLevel.Info, "logic", i.ToString());
            Render();
            Fit();
            if (_pendingSelect is { } ps) { _pendingSelect = null; SelectByName(ps); }
        }
        catch (Exception ex)
        {
            AppLog.Error("logic", L.T("Не удалось построить граф: ", "Cannot build the graph: ") + ex.Message, ex);
            MessageBox.Show(Window.GetWindow(this), ex.Message, L.T("Граф логики", "Logic graph"), MessageBoxButton.OK, MessageBoxImage.Error);
            Stats.Text = "";
        }
        finally
        {
            LoadBtn.IsEnabled = true;
        }
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (_graph is null) return;
        Render();
        Fit();
    }

    // ------------------------------------------------------------ отрисовка

    /// <summary>Тёмная заливка узла и цвет полосы категории.</summary>
    private static (Color fill, Color stroke) Palette(LogicEntity e)
    {
        var fill = Color.FromRgb(0x2B, 0x2B, 0x2B);
        if (e.Kind == NodeKind.Missing) return (Color.FromRgb(0x3A, 0x22, 0x22), Color.FromRgb(0xE0, 0x57, 0x4F));
        var c = e.ClassName.ToLowerInvariant();
        if (c.StartsWith("trigger_") || c.StartsWith("func_button") || c == "logic_auto" || c.StartsWith("func_rot_button")
            || c == "momentary_rot_button" || c == "game_ui")
            return (fill, Color.FromRgb(0xD9, 0x82, 0x2B));
        if (c.StartsWith("logic_") || c.StartsWith("math_") || c.StartsWith("filter_") || c == "point_template"
            || c == "env_entity_maker" || c.StartsWith("game_") || c.StartsWith("point_"))
            return (fill, Color.FromRgb(0x3A, 0x79, 0xBB));
        if (c.StartsWith("npc_") || c.StartsWith("scripted_") || c.StartsWith("ai_") || c.StartsWith("aiscripted")
            || c.Contains("choreo") || c.StartsWith("monster_"))
            return (fill, Color.FromRgb(0x3F, 0xA4, 0x6A));
        if (c.StartsWith("ambient_") || c.Contains("sound") || c.StartsWith("env_microphone"))
            return (fill, Color.FromRgb(0x8E, 0x63, 0xCE));
        if (c.StartsWith("prop_")) return (fill, Color.FromRgb(0xC9, 0x5B, 0x92));
        return (fill, Color.FromRgb(0x6E, 0x6E, 0x6E));
    }

    private static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static readonly SolidColorBrush EdgeBrush = Brush(Color.FromRgb(0x8A, 0x8F, 0x98));
    private static readonly SolidColorBrush DelayBrush = Brush(Color.FromRgb(0x4A, 0x8B, 0xD0));
    private static readonly SolidColorBrush MissingBrush = Brush(Color.FromRgb(0xE0, 0x57, 0x4F));
    private static readonly SolidColorBrush RefBrush = Brush(Color.FromRgb(0x6E, 0x6E, 0x6E));
    private static readonly SolidColorBrush ErrorBorder = Brush(Color.FromRgb(0xE0, 0x57, 0x4F));
    private static readonly SolidColorBrush WarnBorder = Brush(Color.FromRgb(0xE8, 0xB3, 0x39));
    private static readonly SolidColorBrush SelectBorder = Brush(Color.FromRgb(0xF0, 0xF0, 0xF0));
    private static readonly SolidColorBrush NodeBorder = Brush(Color.FromRgb(0x3C, 0x3C, 0x3C));
    private static readonly SolidColorBrush NodeText = Brush(Color.FromRgb(0xE6, 0xE6, 0xE6));
    private static readonly SolidColorBrush NodeSubText = Brush(Color.FromRgb(0x95, 0x95, 0x95));

    private static IssueSeverity? WorstIssue(LogicEntity e) => e.Issues.Count == 0 ? null : e.Issues.Min(i => i.Severity);

    private static Brush NodeBorderFor(LogicEntity e) => WorstIssue(e) switch
    {
        IssueSeverity.Error => ErrorBorder,
        IssueSeverity.Warning => WarnBorder,
        _ => e.Kind == NodeKind.Missing ? MissingBrush : NodeBorder,
    };

    private static Thickness NodeThicknessFor(LogicEntity e) =>
        new(WorstIssue(e) is IssueSeverity.Error or IssueSeverity.Warning ? 2 : 1);

    /// <summary>Строка списка проблем.</summary>
    public sealed record IssueRow(LogicIssue Issue)
    {
        public string Entity => $"{Issue.Entity.Title}  ·  {Issue.Entity.ClassName}";
        public string Message => Issue.Message;
        public string Glyph => Issue.Severity switch { IssueSeverity.Error => "", IssueSeverity.Warning => "", _ => "" };
        public Brush Brush => Issue.Severity switch { IssueSeverity.Error => ErrorBorder, IssueSeverity.Warning => WarnBorder, _ => DelayBrush };
    }

    private void Render()
    {
        if (_graph is null) return;
        var g = _graph;
        bool refs = ShowRefs.IsChecked == true;

        bool Linked(LogicEntity e) => e.Outputs.Count + e.Incoming.Count > 0 || refs && e.References.Count + e.ReferencedBy.Count > 0;
        var nodes = g.Entities.Where(e => e.Kind != NodeKind.Special && Linked(e)).ToList();
        // Сущности с проблемами показываем, даже если у них нет связей.
        nodes.AddRange(g.Entities.Where(e => e.Kind == NodeKind.Entity && e.Issues.Count > 0 && !Linked(e)));

        if (OnlyProblems.IsChecked == true)
        {
            var keep = new HashSet<LogicEntity>();
            foreach (var e in nodes.Where(e => e.Issues.Any(i => i.Severity != IssueSeverity.Info) || e.Kind == NodeKind.Missing))
            {
                keep.Add(e);
                foreach (var n in LogicLayout.Successors(e, refs)) keep.Add(n);
                foreach (var c in e.Incoming) keep.Add(c.Source);
                if (refs) foreach (var r in e.ReferencedBy) keep.Add(r.Source);
            }
            nodes = nodes.Where(keep.Contains).ToList();
        }
        nodes = nodes.Distinct().ToList();

        _layout = LogicLayout.Compute(nodes, refs);
        EdgeLayer.Children.Clear();
        NodeLayer.Children.Clear();
        LabelLayer.Children.Clear();
        _nodeViews.Clear();
        _edges.Clear();
        _selected = null;

        // Рёбра: несколько связей между одной парой объединяем в одну линию.
        var pairs = new Dictionary<(LogicEntity, LogicEntity, bool), (List<string> labels, bool delayed, bool missing)>();
        foreach (var c in g.Connections)
            foreach (var t in c.Targets)
            {
                if (!_layout.Positions.ContainsKey(c.Source) || !_layout.Positions.ContainsKey(t)) continue;
                var key = (c.Source, t, false);
                if (!pairs.TryGetValue(key, out var v)) v = (new List<string>(), false, false);
                v.labels.Add(c.Label);
                pairs[key] = (v.labels, v.delayed || c.Delay > 0, v.missing || t.Kind == NodeKind.Missing);
            }
        if (refs)
            foreach (var r in g.References)
                foreach (var t in r.Targets)
                {
                    if (!_layout.Positions.ContainsKey(r.Source) || !_layout.Positions.ContainsKey(t)) continue;
                    var key = (r.Source, t, true);
                    if (!pairs.TryGetValue(key, out var v)) v = (new List<string>(), false, false);
                    v.labels.Add($"{r.Key} = {r.TargetName}");
                    pairs[key] = (v.labels, false, v.missing || t.Kind == NodeKind.Missing);
                }

        foreach (var ((from, to, isRef), (labels, delayed, missing)) in pairs)
        {
            var path = MakeEdge(from, to, isRef);
            path.Stroke = missing ? MissingBrush : isRef ? RefBrush : delayed ? DelayBrush : EdgeBrush;
            path.StrokeThickness = isRef ? 1.2 : 1.6;
            if (isRef) path.StrokeDashArray = new DoubleCollection { 4, 3 };
            path.ToolTip = $"{from.Title} → {to.Title}\n" + string.Join("\n", labels);
            EdgeLayer.Children.Add(path);
            _edges.Add((path, from, to, labels, isRef));
        }

        foreach (var (e, pos) in _layout.Positions)
        {
            var view = MakeNode(e);
            Canvas.SetLeft(view, pos.X);
            Canvas.SetTop(view, pos.Y);
            NodeLayer.Children.Add(view);
            _nodeViews[e] = view;
        }

        int err = g.Issues.Count(i => i.Severity == IssueSeverity.Error);
        int warn = g.Issues.Count(i => i.Severity == IssueSeverity.Warning);
        Stats.Text = L.T($"узлов {nodes.Count}, связей {g.Connections.Count}  •  ошибок {err}, предупреждений {warn}",
                         $"{nodes.Count} nodes, {g.Connections.Count} connections  •  {err} errors, {warn} warnings") +
                     (g.ValidatedWithFgd ? "" : L.T("  •  без FGD", "  •  no FGD"));
        IssuesHeader.Text = L.T($"ПРОБЛЕМЫ ({g.Issues.Count})", $"PROBLEMS ({g.Issues.Count})");
        IssuesList.ItemsSource = g.Issues.OrderBy(i => i.Severity).Select(i => new IssueRow(i)).ToList();
        Placeholder.Visibility = nodes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (nodes.Count == 0)
            Placeholder.Text = g.Connections.Count == 0
                ? L.T("На карте нет связей Output → Input.", "The map has no Output → Input connections.")
                : L.T("Нет узлов для показа с текущими фильтрами.", "No nodes to show with the current filters.");
        Details.Text = L.T("Щёлкните по узлу графа.", "Click a graph node.");
        CopyIdBtn.IsEnabled = false;
        AppLog.Debug("logic", $"Отрисовано: {nodes.Count} узлов, {pairs.Count} линий, холст {_layout.Width:F0}×{_layout.Height:F0}");
    }

    private WpfPath MakeEdge(LogicEntity from, LogicEntity to, bool isRef)
    {
        var a = _layout!.Positions[from];
        var b = _layout.Positions[to];
        const double w = LogicLayout.NodeWidth, h = LogicLayout.NodeHeight;
        var start = new Point(a.X + w, a.Y + h / 2 + (isRef ? 8 : 0));
        var end = new Point(b.X, b.Y + h / 2 + (isRef ? 8 : 0));
        PathFigure fig;
        if (_layout.Layers[to] > _layout.Layers[from])
        {
            double dx = Math.Max(40, (end.X - start.X) / 2);
            fig = new PathFigure { StartPoint = start };
            fig.Segments.Add(new BezierSegment(new Point(start.X + dx, start.Y), new Point(end.X - dx, end.Y), end, true));
        }
        else
        {
            // Обратная связь или связь внутри колонки — дуга снизу.
            double drop = Math.Max(a.Y, b.Y) + h + 40;
            fig = new PathFigure { StartPoint = start };
            fig.Segments.Add(new BezierSegment(new Point(start.X + 80, drop), new Point(end.X - 80, drop), end, true));
        }
        // Стрелка.
        var arrow = new PathFigure { StartPoint = new Point(end.X - 8, end.Y - 4), IsClosed = false };
        arrow.Segments.Add(new LineSegment(end, true));
        arrow.Segments.Add(new LineSegment(new Point(end.X - 8, end.Y + 4), true));
        var geo = new PathGeometry(new[] { fig, arrow });
        geo.Freeze();
        return new WpfPath { Data = geo, Cursor = Cursors.Hand };
    }

    private Border MakeNode(LogicEntity e)
    {
        var (fill, stroke) = Palette(e);
        var sev = e.Issues.Count == 0 ? (IssueSeverity?)null : e.Issues.Min(i => i.Severity);
        var specials = e.Outputs.SelectMany(c => c.Targets).Where(t => t.Kind == NodeKind.Special)
            .GroupBy(t => t.TargetName).Select(gr => gr.Count() > 1 ? $"{gr.Key}×{gr.Count()}" : gr.Key).ToList();

        var title = new TextBlock
        {
            Text = e.Title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = NodeText,
        };
        var sub = new TextBlock
        {
            Text = e.ClassName + (specials.Count > 0 ? "  → " + string.Join(", ", specials) : ""),
            FontSize = 11, Foreground = NodeSubText, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
        stack.Children.Add(title);
        stack.Children.Add(sub);
        // Цветная полоса категории слева, как у узлов в графовых редакторах.
        var stripe = new Border { Width = 4, Background = Brush(stroke), CornerRadius = new CornerRadius(5, 0, 0, 5) };
        var dock = new DockPanel();
        DockPanel.SetDock(stripe, Dock.Left);
        dock.Children.Add(stripe);
        dock.Children.Add(stack);

        var border = new Border
        {
            Width = LogicLayout.NodeWidth, Height = LogicLayout.NodeHeight, CornerRadius = new CornerRadius(6),
            Background = Brush(fill), BorderBrush = NodeBorderFor(e), BorderThickness = NodeThicknessFor(e),
            Child = dock, Tag = e, Cursor = Cursors.Hand,
            ToolTip = e.Issues.Count == 0 ? $"{e.ClassName} {e.Title}" : string.Join("\n", e.Issues.Select(i => "• " + i.Message)),
        };
        return border;
    }

    // ------------------------------------------------------------ выбор

    private void Select(LogicEntity? e, bool center = false)
    {
        if (_selected is not null && _nodeViews.TryGetValue(_selected, out var old))
        {
            old.BorderBrush = NodeBorderFor(_selected);
            old.BorderThickness = NodeThicknessFor(_selected);
        }
        _selected = e;
        LabelLayer.Children.Clear();

        foreach (var (path, from, to, labels, isRef) in _edges)
        {
            bool mine = e is not null && (from == e || to == e);
            path.Opacity = e is null || mine ? 1 : 0.12;
            if (!mine) continue;
            // Подписи только у связей выбранного узла — иначе граф нечитаем.
            var a = _layout!.Positions[from];
            var b = _layout.Positions[to];
            var tb = new TextBlock
            {
                Text = string.Join("\n", labels.Take(4)) + (labels.Count > 4 ? L.T($"\n… ещё {labels.Count - 4}", $"\n… {labels.Count - 4} more") : ""),
                FontSize = 11, Background = Brush(Color.FromArgb(0xE6, 0x14, 0x14, 0x14)), Padding = new Thickness(4, 1, 4, 1),
                Foreground = isRef ? RefBrush : NodeText,
            };
            double mx = (a.X + LogicLayout.NodeWidth + b.X) / 2 - 60;
            double my = _layout.Layers[to] > _layout.Layers[from]
                ? (a.Y + b.Y) / 2 + LogicLayout.NodeHeight / 2 - 8
                : Math.Max(a.Y, b.Y) + LogicLayout.NodeHeight + 22;
            Canvas.SetLeft(tb, mx);
            Canvas.SetTop(tb, my);
            LabelLayer.Children.Add(tb);
        }

        foreach (var (ent, view) in _nodeViews)
            view.Opacity = e is null || ent == e || IsNeighbor(e, ent) ? 1 : 0.35;

        if (e is null)
        {
            Details.Text = L.T("Щёлкните по узлу графа.", "Click a graph node.");
            CopyIdBtn.IsEnabled = false;
            return;
        }
        if (_nodeViews.TryGetValue(e, out var v))
        {
            v.BorderBrush = SelectBorder;
            v.BorderThickness = new Thickness(3);
            if (center) CenterOn(e);
        }
        Details.Text = DescribeEntity(e);
        CopyIdBtn.IsEnabled = e.Id > 0;
        AppLog.Debug("logic", $"Выбрана сущность {e}");
    }

    private static bool IsNeighbor(LogicEntity a, LogicEntity b) =>
        a.Outputs.Any(c => c.Targets.Contains(b)) || a.Incoming.Any(c => c.Source == b) ||
        a.References.Any(r => r.Targets.Contains(b)) || a.ReferencedBy.Any(r => r.Source == b);

    private string DescribeEntity(LogicEntity e)
    {
        var sb = new StringBuilder();
        sb.AppendLine(e.Kind switch
        {
            NodeKind.Missing => L.T($"«{e.TargetName}» — НЕТ НА КАРТЕ", $"“{e.TargetName}” — NOT ON THE MAP"),
            NodeKind.Special => L.T($"{e.TargetName} — особая цель движка", $"{e.TargetName} — special engine target"),
            _ => $"{e.ClassName}  «{e.TargetName ?? L.T("без имени", "unnamed")}»",
        });
        if (e.Id > 0) sb.AppendLine($"ID: {e.Id}");
        if (e.Origin is { Length: > 0 }) sb.AppendLine(L.T("Позиция: ", "Origin: ") + e.Origin);

        if (e.Issues.Count > 0)
        {
            sb.AppendLine().AppendLine(L.T("ПРОБЛЕМЫ:", "PROBLEMS:"));
            foreach (var i in e.Issues) sb.AppendLine($"  [{i.SeverityText}] {i.Message}");
        }
        if (e.Outputs.Count > 0)
        {
            sb.AppendLine().AppendLine(L.T($"Выходы ({e.Outputs.Count}):", $"Outputs ({e.Outputs.Count}):"));
            foreach (var c in e.Outputs) sb.AppendLine($"  {c.Output} → {c.Target}.{c.Input}{Extra(c)}");
        }
        if (e.Incoming.Count > 0)
        {
            sb.AppendLine().AppendLine(L.T($"Кто вызывает ({e.Incoming.Count}):", $"Called by ({e.Incoming.Count}):"));
            foreach (var c in e.Incoming) sb.AppendLine($"  {c.Source.Title}.{c.Output} → {c.Input}{Extra(c)}");
        }
        if (e.References.Count > 0)
        {
            sb.AppendLine().AppendLine(L.T("Ссылается:", "References:"));
            foreach (var r in e.References) sb.AppendLine($"  {r.Key} = {r.TargetName}");
        }
        if (e.ReferencedBy.Count > 0)
        {
            sb.AppendLine().AppendLine(L.T("На неё ссылаются:", "Referenced by:"));
            foreach (var r in e.ReferencedBy) sb.AppendLine($"  {r.Source.Title} ({r.Key})");
        }
        if (_fgd is not null && e.Kind == NodeKind.Entity && _fgd.HasClass(e.ClassName))
        {
            sb.AppendLine().AppendLine(L.T("Доступные входы (FGD):", "Available inputs (FGD):"));
            sb.AppendLine("  " + string.Join(", ", _fgd.AllInputs(e.ClassName)));
            sb.AppendLine(L.T("Доступные выходы (FGD):", "Available outputs (FGD):"));
            sb.AppendLine("  " + string.Join(", ", _fgd.AllOutputs(e.ClassName)));
        }
        if (e.Kind == NodeKind.Entity)
        {
            sb.AppendLine().AppendLine(L.T("Ключи:", "Keys:"));
            foreach (var (k, v) in e.Keys.Where(k => k.Key is not ("classname" or "targetname" or "id" or "hammerid")))
                sb.AppendLine($"  {k} = {v}");
        }
        return sb.ToString();

        static string Extra(LogicConnection c)
        {
            var s = "";
            if (c.Parameter.Length > 0) s += $"  ({c.Parameter})";
            if (c.Delay > 0) s += L.T($"  задержка {c.Delay:0.##}с", $"  delay {c.Delay:0.##}s");
            if (c.Times > 0) s += L.T($"  раз: {c.Times}", $"  times: {c.Times}");
            return s;
        }
    }

    /// <summary>Выбрать узел по имени (для отладки и будущих ссылок из других вкладок).</summary>
    public void SelectByName(string name)
    {
        var e = _layout?.Positions.Keys.FirstOrDefault(n => string.Equals(n.TargetName, name, StringComparison.OrdinalIgnoreCase));
        if (e is not null) Select(e, center: true);
        else _pendingSelect = name; // граф ещё строится — выберем после отрисовки
    }

    private string? _pendingSelect;

    private void CopyId_Click(object sender, RoutedEventArgs e)
    {
        if (_selected is { Id: > 0 } s) Clipboard.SetText(s.Id.ToString());
    }

    private void IssuesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IssuesList.SelectedItem is IssueRow r) Select(r.Issue.Entity, center: true);
    }

    private void IssuesList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (IssuesList.SelectedItem is IssueRow r) Select(r.Issue.Entity, center: true);
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _layout is null) return;
        var q = SearchBox.Text.Trim();
        if (q.Length == 0) return;
        var hits = _layout.Positions.Keys
            .Where(n => (n.TargetName?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                        n.ClassName.Contains(q, StringComparison.OrdinalIgnoreCase) || n.Id.ToString() == q)
            .OrderBy(n => _layout.Positions[n].Y).ThenBy(n => _layout.Positions[n].X).ToList();
        if (hits.Count == 0)
        {
            Stats.Text = L.T($"«{q}» не найдено", $"“{q}” not found");
            return;
        }
        _searchIndex = (_searchIndex + 1) % hits.Count;
        Select(hits[_searchIndex], center: true);
        Stats.Text = L.T($"«{q}»: {_searchIndex + 1} из {hits.Count}", $"“{q}”: {_searchIndex + 1} of {hits.Count}");
    }

    private void SaveReport_Click(object sender, RoutedEventArgs e)
    {
        if (_graph is null) return;
        var dlg = new SaveFileDialog
        {
            Filter = L.T("Текст (*.txt)|*.txt", "Text (*.txt)|*.txt"),
            FileName = IOPath.GetFileNameWithoutExtension(_graph.SourcePath) + "_logic.txt",
            InitialDirectory = IOPath.GetDirectoryName(_graph.SourcePath),
        };
        if (dlg.ShowDialog() != true) return;
        File.WriteAllText(dlg.FileName, _graph.ReportText(), new UTF8Encoding(true));
        AppLog.Info("logic", L.T("Отчёт сохранён: ", "Report saved: ") + dlg.FileName);
    }

    // ------------------------------------------------------------ масштаб и перемещение

    private void Fit_Click(object sender, RoutedEventArgs e) => Fit();

    private void Fit()
    {
        if (_layout is null || _layout.Width <= 0) return;
        double vw = Math.Max(100, Viewport.ActualWidth - 40), vh = Math.Max(100, Viewport.ActualHeight - 40);
        double s = Math.Clamp(Math.Min(vw / _layout.Width, vh / _layout.Height), 0.05, 1);
        // Очень высокий граф: показываем верх в читаемом масштабе, а не всё целиком.
        if (s < 0.25) s = Math.Min(1, vw / _layout.Width);
        s = Math.Clamp(s, 0.05, 1);
        Zoom.ScaleX = Zoom.ScaleY = s;
        Pan.X = 20 + (vw - _layout.Width * s) / 2;
        Pan.Y = _layout.Height * s < vh ? 20 + (vh - _layout.Height * s) / 2 : 20;
    }

    private void CenterOn(LogicEntity e)
    {
        if (_layout is null || !_layout.Positions.TryGetValue(e, out var p)) return;
        double s = Math.Max(Zoom.ScaleX, 0.7);
        Zoom.ScaleX = Zoom.ScaleY = s;
        Pan.X = Viewport.ActualWidth / 2 - (p.X + LogicLayout.NodeWidth / 2) * s;
        Pan.Y = Viewport.ActualHeight / 2 - (p.Y + LogicLayout.NodeHeight / 2) * s;
    }

    private void Viewport_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        var m = e.GetPosition(Viewport);
        double old = Zoom.ScaleX;
        double s = Math.Clamp(old * (e.Delta > 0 ? 1.15 : 1 / 1.15), 0.03, 3);
        // Масштаб вокруг курсора.
        Pan.X = m.X - (m.X - Pan.X) * s / old;
        Pan.Y = m.Y - (m.Y - Pan.Y) * s / old;
        Zoom.ScaleX = Zoom.ScaleY = s;
        e.Handled = true;
    }

    private void Viewport_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _panStart = e.GetPosition(Viewport);
        _panOrigin = new Point(Pan.X, Pan.Y);
        _panMoved = false;
        Viewport.CaptureMouse();
    }

    private void Viewport_MouseMove(object sender, MouseEventArgs e)
    {
        if (_panStart is not { } start) return;
        var p = e.GetPosition(Viewport);
        var d = p - start;
        if (!_panMoved && Math.Abs(d.X) + Math.Abs(d.Y) < 4) return;
        _panMoved = true;
        Pan.X = _panOrigin.X + d.X;
        Pan.Y = _panOrigin.Y + d.Y;
    }

    private void Viewport_MouseUp(object sender, MouseButtonEventArgs e)
    {
        bool wasClick = _panStart is not null && !_panMoved;
        _panStart = null;
        Viewport.ReleaseMouseCapture();
        if (!wasClick) return;
        // Щелчок без перетаскивания: по узлу — выбрать, по пустому месту — снять выбор.
        // Мышь захвачена Viewport'ом, поэтому узел под курсором ищем hit-тестом.
        var hit = VisualTreeHelper.HitTest(Viewport, e.GetPosition(Viewport))?.VisualHit;
        while (hit is not null && hit is not Border { Tag: LogicEntity }) hit = VisualTreeHelper.GetParent(hit);
        Select(hit is Border { Tag: LogicEntity ent } ? ent : null);
    }
}

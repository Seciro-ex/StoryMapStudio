using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Logic;

namespace StoryMapStudio.App;

public partial class SimulatorPage : UserControl, IStudioPage
{
    private readonly Studio _s = Studio.Current;
    private LogicGraph? _graph;
    private string? _graphFor;
    private DateTime _graphTime;

    public sealed class Row
    {
        public required SimEvent Ev { get; init; }
        public string TimeText => Ev.Time.ToString("0.00", CultureInfo.InvariantCulture) + L.T(" с", " s");
        public string Text => Ev.Text;
        public string Glyph => Ev.Kind switch { SimKind.Output => "", SimKind.Input => "", SimKind.Effect => "", _ => "" };
        public Thickness Indent => Ev.Kind is SimKind.Input or SimKind.Effect ? new Thickness(18, 0, 0, 0) : new Thickness(0);
        private static Brush B(string k) => (Brush)Application.Current.Resources[k];
        public Brush Brush => Ev.Kind switch { SimKind.Output => B("Accent"), SimKind.Input => B("TextDim"), SimKind.Effect => B("OkBrush"), _ => B("WarnBrush") };
        public Brush TextBrush => Ev.Kind switch { SimKind.Warning => B("WarnBrush"), SimKind.Output => B("Text"), SimKind.Effect => B("OkBrush"), _ => B("TextDim") };
        public Brush TimeBrush => B("TextFaint");
    }

    public SimulatorPage() => InitializeComponent();

    public async void OnShown()
    {
        var path = _s.CurrentMap;
        if (path is null || !File.Exists(path))
        {
            Subtitle.Text = L.T("Выберите карту вверху окна.", "Choose a map at the top of the window.");
            return;
        }
        // Перестраиваем граф, если карта другая или файл изменился.
        if (path == _graphFor && File.GetLastWriteTime(path) == _graphTime) return;
        LogicGraph? g = null;
        await _s.RunAsync(L.T("Чтение логики карты", "Reading map logic"), "simulator", (log, ct) =>
        {
            g = LogicGraph.FromFile(path, _s.GetFgd());
            return Task.CompletedTask;
        });
        if (g is null) return;
        _graph = g;
        _graphFor = path;
        _graphTime = File.GetLastWriteTime(path);
        Starters.ItemsSource = LogicSimulator.Starters(g);
        Starters.SelectedIndex = 0;
        Target.ItemsSource = g.Entities.Where(e => e.Kind == NodeKind.Entity && e.TargetName is not null)
            .OrderBy(e => e.TargetName, StringComparer.OrdinalIgnoreCase).ToList();
        if (Starters.Items.Count == 0) UseCustom.IsChecked = true;
        Timeline.ItemsSource = null;
        Summary.Visibility = Visibility.Collapsed;
    }

    /// <summary>Отладка: выбрать точку запуска по номеру и запустить.</summary>
    public void RunStarter(int index)
    {
        if (index < Starters.Items.Count) Starters.SelectedIndex = index;
        Run_Click(this, new RoutedEventArgs());
    }

    private void Starters_SelectionChanged(object sender, SelectionChangedEventArgs e) => UseStarter.IsChecked = true;

    private void Target_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UseCustom.IsChecked = true;
        if (Target.SelectedItem is not LogicEntity ent) return;
        var fgd = _s.GetFgd();
        Input.ItemsSource = fgd is not null && fgd.HasClass(ent.ClassName) ? fgd.AllInputs(ent.ClassName).ToList() : new List<string> { "Trigger", "Enable", "Disable" };
        Input.Text = ent.ClassName switch { "logic_relay" => "Trigger", "func_button" => "Press", "logic_timer" => "Enable", _ => "" };
    }

    private void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_graph is null) return;
        double horizon = double.TryParse(Horizon.Text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var h) ? Math.Clamp(h, 1, 3600) : 120;
        var sim = new LogicSimulator(_graph) { Horizon = horizon };
        List<SimEvent> events;
        if (UseCustom.IsChecked == true)
        {
            if (Target.SelectedItem is not LogicEntity ent || string.IsNullOrWhiteSpace(Input.Text))
            {
                MessageBox.Show(Window.GetWindow(this), L.T("Выберите сущность и вход.", "Choose an entity and an input."));
                return;
            }
            events = sim.Run(ent, Input.Text.Trim(), Param.Text.Trim());
        }
        else if (Starters.SelectedItem is SimStarter st) events = sim.Run(st);
        else return;

        Timeline.ItemsSource = events.Select(ev => new Row { Ev = ev }).ToList();
        Summary.Visibility = Visibility.Visible;
        var end = events.Count == 0 ? 0 : events.Max(x => x.Time);
        SumTime.Text = L.T($"Длится {end:0.##} с", $"Lasts {end:0.##} s");
        SumEvents.Text = L.T($"Срабатываний выходов: {events.Count(x => x.Kind == SimKind.Output)}", $"Outputs fired: {events.Count(x => x.Kind == SimKind.Output)}");
        int warns = events.Count(x => x.Kind == SimKind.Warning);
        SumWarn.Text = warns == 0 ? L.T("Проблем нет", "No problems") : L.T($"Предупреждений: {warns}", $"Warnings: {warns}");
        SumWarn.Foreground = (Brush)FindResource(warns == 0 ? "OkBrush" : "WarnBrush");
    }

    private void Timeline_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Timeline.SelectedItem is not Row { Ev.Entity.TargetName: { } name } || Window.GetWindow(this) is not MainWindow w) return;
        w.Show("NavLogic");
        if (w.CurrentPage is LogicView lv) lv.SelectByName(name);
    }
}

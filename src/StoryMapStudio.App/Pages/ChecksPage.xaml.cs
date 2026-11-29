using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Checks;

namespace StoryMapStudio.App;

public partial class ChecksPage : UserControl, IStudioPage
{
    private readonly Studio _s = Studio.Current;
    private CheckReport? _report;
    private string? _reportFor;

    public ChecksPage() => InitializeComponent();

    public void OnShown()
    {
        RunBtn.IsEnabled = _s.CurrentMap is not null;
        if (_s.CurrentMap is not null && _reportFor != _s.CurrentMap) Run_Click(this, new RoutedEventArgs());
    }

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_s.CurrentMap is not { } map || _s.IsBusy) return;
        CheckReport? rep = null;
        var vmf = _s.CurrentVmf;
        var bsp = _s.CurrentBsp;
        await _s.RunAsync(L.T("Проверка перед релизом", "Pre-release checks"), "checks", (log, ct) =>
        {
            rep = new PreReleaseChecker(_s.Settings, _s.RequireGame()).Run(vmf, bsp, ct);
            return Task.CompletedTask;
        });
        if (rep is null) return;
        _report = rep;
        _reportFor = map;
        Render(rep);
    }

    private Brush Res(string key) => (Brush)FindResource(key);

    private void Render(CheckReport r)
    {
        Summary.Visibility = Visibility.Visible;
        ErrCount.Text = r.Errors.ToString();
        WarnCount.Text = r.Warnings.ToString();
        OkCount.Text = r.Items.Count(i => i.Severity == CheckSeverity.Ok).ToString();
        CheckedAt.Text = $"{Path.GetFileName(r.BspPath ?? r.VmfPath)} • {DateTime.Now:HH:mm:ss}";
        Groups.Children.Clear();

        // Группы с проблемами — первыми.
        foreach (var g in r.Items.GroupBy(i => i.Category).OrderBy(g => g.Min(i => (int)i.Severity)))
        {
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = g.Key.ToUpperInvariant(), Style = (Style)FindResource("SectionHeader") });
            foreach (var item in g.OrderBy(i => (int)i.Severity)) panel.Children.Add(Row(item));
            Groups.Children.Add(new Border
            {
                Style = (Style)FindResource("Panel"), Width = 470, Margin = new Thickness(0, 0, 12, 12),
                VerticalAlignment = VerticalAlignment.Top, Child = panel,
            });
        }
    }

    private UIElement Row(CheckItem i)
    {
        var (glyph, brush) = i.Severity switch
        {
            CheckSeverity.Error => ("", Res("ErrorBrush")),
            CheckSeverity.Warning => ("", Res("WarnBrush")),
            CheckSeverity.Info => ("", Res("InfoBrush")),
            _ => ("", Res("OkBrush")),
        };
        var grid = new DockPanel { Margin = new Thickness(0, 4, 0, 6) };
        var icon = new TextBlock { Text = glyph, Style = (Style)FindResource("Icon"), Foreground = brush, Width = 24, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        DockPanel.SetDock(icon, Dock.Left);
        grid.Children.Add(icon);

        var body = new StackPanel();
        var titleRow = new DockPanel();
        if (i.Percent is { } p)
        {
            var val = new TextBlock
            {
                Text = $"{i.Value:N0} / {i.Limit:N0}", Foreground = Res("TextDim"), FontSize = 12, Margin = new Thickness(8, 0, 0, 0),
            };
            DockPanel.SetDock(val, Dock.Right);
            titleRow.Children.Add(val);
        }
        titleRow.Children.Add(new TextBlock { Text = i.Title, TextWrapping = TextWrapping.Wrap });
        body.Children.Add(titleRow);
        if (i.Percent is { } pct)
        {
            body.Children.Add(new ProgressBar
            {
                Value = Math.Min(100, pct), Maximum = 100, Height = 4, Margin = new Thickness(0, 5, 0, 2),
                Foreground = pct > 100 ? Res("ErrorBrush") : pct >= 80 ? Res("WarnBrush") : Res("Accent"),
            });
        }
        if (i.Detail.Length > 0)
            body.Children.Add(new TextBlock { Text = i.Detail, Style = (Style)FindResource("Hint"), Margin = new Thickness(0, 2, 0, 0) });
        grid.Children.Add(body);
        return grid;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_report is null) return;
        var name = Path.GetFileNameWithoutExtension(_report.BspPath ?? _report.VmfPath ?? "map");
        var dlg = new SaveFileDialog { Filter = L.T("Текст (*.txt)|*.txt", "Text (*.txt)|*.txt"), FileName = name + "_check.txt" };
        if (dlg.ShowDialog() == true) File.WriteAllText(dlg.FileName, _report.ToText(), new UTF8Encoding(true));
    }
}

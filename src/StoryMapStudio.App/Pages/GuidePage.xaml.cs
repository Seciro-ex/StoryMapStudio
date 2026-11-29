using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using StoryMapStudio.Core;

namespace StoryMapStudio.App;

/// <summary>Руководство пользователя: темы слева, текст справа, кнопка перехода на нужную страницу.</summary>
public partial class GuidePage : UserControl, IStudioPage
{
    public GuidePage()
    {
        InitializeComponent();
        TopicList.ItemsSource = GuideContent.Topics;
        TopicList.SelectedIndex = 0;
    }

    public void OnShown() { }

    private void Wizard_Click(object sender, RoutedEventArgs e) => SetupWizard.Run(Window.GetWindow(this));

    private Brush R(string key) => (Brush)FindResource(key);

    private void TopicList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TopicList.SelectedItem is not GuideTopic t) return;
        Body.Children.Clear();
        Scroller.ScrollToTop();
        AppLog.Debug("ui", L.T("Руководство: ", "Guide: ") + t.Title);

        var title = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        title.Children.Add(new TextBlock { Text = t.Icon, Style = (Style)FindResource("Icon"), FontSize = 22, Foreground = R("InfoBrush"), Margin = new Thickness(0, 0, 12, 0) });
        title.Children.Add(new TextBlock { Text = t.Title, Style = (Style)FindResource("PageTitle") });
        Body.Children.Add(title);

        foreach (var b in t.Blocks) Body.Children.Add(Render(b));

        if (t.Page is { } page)
        {
            var btn = new Button { Style = (Style)FindResource("AccentButton"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 18, 0, 0) };
            btn.Content = L.T("Открыть страницу «", "Open the “") + t.PageTitle + L.T("» →", "” page →");
            btn.Click += (_, _) => (Window.GetWindow(this) as MainWindow)?.Show(page);
            Body.Children.Add(btn);
        }
    }

    private UIElement Render(GuideBlock b) => b switch
    {
        GuideHeading h => new TextBlock { Text = h.Text, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 6) },
        GuideText p => Para(p.Text),
        GuideSteps s => List(s.Items, numbered: true),
        GuideBullets l => List(l.Items, numbered: false),
        GuideTip tip => Callout(tip.Text, "", "#FF1E2C3A", "InfoBrush"),
        GuideWarn w => Callout(w.Text, "", "#FF3A2F1A", "WarnBrush"),
        _ => new TextBlock(),
    };

    private TextBlock Para(string text) =>
        new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 21, Margin = new Thickness(0, 0, 0, 8), Foreground = R("Text") };

    private UIElement List(string[] items, bool numbered)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 2, 0, 8) };
        for (int i = 0; i < items.Length; i++)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            UIElement marker = numbered
                ? new Border
                {
                    Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = R("Accent"), Margin = new Thickness(0, 0, 10, 0),
                    VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = (i + 1).ToString(), Foreground = Brushes.White, FontSize = 12, FontWeight = FontWeights.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                }
                : new TextBlock { Text = "•", FontSize = 16, Foreground = R("InfoBrush"), Width = 18, Margin = new Thickness(4, -2, 0, 0) };
            DockPanel.SetDock(marker, Dock.Left);
            row.Children.Add(marker);
            row.Children.Add(new TextBlock { Text = items[i], TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 21, Foreground = R("Text") });
            panel.Children.Add(row);
        }
        return panel;
    }

    private UIElement Callout(string text, string glyph, string bg, string brushKey)
    {
        var dock = new DockPanel();
        var icon = new TextBlock { Text = glyph, Style = (Style)FindResource("Icon"), Foreground = R(brushKey), Margin = new Thickness(0, 1, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(icon, Dock.Left);
        dock.Children.Add(icon);
        dock.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 20 });
        return new Border
        {
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(bg)), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 6, 0, 10), Child = dock,
        };
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StoryMapStudio.App;

/// <summary>Тёмный диалог с понятными кнопками (вместо «Да/Нет»). Возвращает индекс нажатой кнопки или -1.</summary>
public sealed class ChoiceDialog : Window
{
    private int _result = -1;

    private ChoiceDialog(string title, string message, string? detail, string glyph, Brush glyphBrush, string[] buttons, int accent)
    {
        Title = title;
        Width = 560;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (Brush)Application.Current.Resources["Bg1"];
        ShowInTaskbar = false;

        var root = new DockPanel { Margin = new Thickness(20, 18, 20, 16) };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        DockPanel.SetDock(bar, Dock.Bottom);
        for (int i = 0; i < buttons.Length; i++)
        {
            int idx = i;
            var b = new Button { Content = buttons[i], Margin = new Thickness(8, 0, 0, 0), MinWidth = 110 };
            if (i == accent) b.Style = (Style)Application.Current.Resources["AccentButton"];
            b.Click += (_, _) => { _result = idx; Close(); };
            bar.Children.Add(b);
        }
        root.Children.Add(bar);

        var icon = new TextBlock
        {
            Text = glyph, FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 26,
            Foreground = glyphBrush, Margin = new Thickness(0, 2, 16, 0), VerticalAlignment = VerticalAlignment.Top,
        };
        DockPanel.SetDock(icon, Dock.Left);
        root.Children.Add(icon);

        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 14 });
        if (!string.IsNullOrEmpty(detail))
            body.Children.Add(new Border
            {
                Background = (Brush)Application.Current.Resources["Bg0"], CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 12, 0, 0),
                Child = new TextBlock
                {
                    Text = detail, TextWrapping = TextWrapping.Wrap, FontSize = 12,
                    FontFamily = (FontFamily)Application.Current.Resources["MonoFont"],
                    Foreground = (Brush)Application.Current.Resources["TextDim"],
                },
            });
        root.Children.Add(body);
        Content = root;
    }

    public static int Show(Window? owner, string title, string message, string? detail, string[] buttons,
        int accent = 0, string glyph = "", string brushKey = "InfoBrush")
    {
        var d = new ChoiceDialog(title, message, detail, glyph, (Brush)Application.Current.Resources[brushKey], buttons, accent);
        if (owner is { IsVisible: true }) d.Owner = owner;
        d.ShowDialog();
        return d._result;
    }
}

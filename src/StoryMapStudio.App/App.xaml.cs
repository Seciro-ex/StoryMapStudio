using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using StoryMapStudio.Core;

namespace StoryMapStudio.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        AppLog.Init("app");
        L.Set(Studio.Current.Settings.Language);
        // --lang en|ru — язык только на этот запуск (для проверки интерфейса).
        var li = Array.IndexOf(e.Args, "--lang");
        if (li >= 0 && li + 1 < e.Args.Length) L.Set(e.Args[li + 1]);
        ConsolePanel.Hook();

        // Любое необработанное исключение попадает в журнал с полным стеком.
        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Error("crash", L.T("Необработанная ошибка в интерфейсе: ", "Unhandled UI error: ") + args.Exception.Message, args.Exception);
            MessageBox.Show(args.Exception.Message + L.T("\n\nПодробности записаны в журнал:\n", "\n\nDetails were written to the log:\n") + AppLog.SessionFile,
                L.T("Story Map Studio — ошибка", "Story Map Studio — error"), MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLog.Error("crash", L.T("Фатальная ошибка: ", "Fatal error: ") + (args.ExceptionObject as Exception)?.Message,
                args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("crash", L.T("Необработанная ошибка в фоновой задаче: ", "Unhandled background task error: ") + args.Exception.Message, args.Exception);
            args.SetObserved();
        };

        base.OnStartup(e);
        ApplyAccent();
    }

    /// <summary>
    /// Тема Fluent берёт акцент из настроек Windows (у многих оранжевый). Заменяем его на синий,
    /// как в редакторах движков: все ресурсы с «Accent» в имени перекрываются на уровне приложения.
    /// </summary>
    private void ApplyAccent()
    {
        var shades = new Dictionary<string, System.Windows.Media.Color>
        {
            ["Light3"] = System.Windows.Media.Color.FromRgb(0x8D, 0xBA, 0xE6),
            ["Light2"] = System.Windows.Media.Color.FromRgb(0x6A, 0xA3, 0xDC),
            ["Light1"] = System.Windows.Media.Color.FromRgb(0x4A, 0x8B, 0xD0),
            ["Dark1"] = System.Windows.Media.Color.FromRgb(0x32, 0x6B, 0xA6),
            ["Dark2"] = System.Windows.Media.Color.FromRgb(0x2A, 0x5B, 0x8E),
            ["Dark3"] = System.Windows.Media.Color.FromRgb(0x22, 0x4A, 0x75),
        };
        var baseColor = System.Windows.Media.Color.FromRgb(0x3A, 0x79, 0xBB);
        System.Windows.Media.Color Pick(string key, byte alpha)
        {
            var c = shades.FirstOrDefault(s => key.Contains(s.Key)).Value;
            if (c == default) c = baseColor;
            c.A = alpha;
            return c;
        }

        var found = new List<(object key, object value)>();
        void Walk(ResourceDictionary d)
        {
            foreach (var k in d.Keys)
            {
                if (k is not string s) continue;
                if (s.Contains("Accent", StringComparison.Ordinal)) found.Add((k, d[k]));
                // Выделение в списках, таблицах и календаре тоже окрашено в системный акцент.
                else if ((s.Contains("Selected") || s.Contains("Checked")) && d[k] is System.Windows.Media.SolidColorBrush sb && IsColorful(sb.Color))
                    found.Add((k, d[k]));
                else if (Environment.GetEnvironmentVariable("SMS_DUMP_THEME") == "1")
                    AppLog.Debug("theme", $"{s} = {d[k]}");
            }
            foreach (var m in d.MergedDictionaries) Walk(m);
        }
        Walk(Resources);
        int n = 0;
        foreach (var (key, value) in found)
        {
            var name = (string)key;
            switch (value)
            {
                case System.Windows.Media.Color c:
                    Resources[key] = Pick(name, c.A);
                    n++;
                    break;
                case System.Windows.Media.SolidColorBrush b when !name.Contains("TextOnAccent"):
                    // Текст на акценте оставляем как есть (белый/чёрный), остальное перекрашиваем.
                    var nb = new System.Windows.Media.SolidColorBrush(Pick(name, b.Color.A)) { Opacity = b.Opacity };
                    nb.Freeze();
                    Resources[key] = nb;
                    n++;
                    break;
            }
        }
        AppLog.Debug("app", $"Акцент темы заменён: {n} ресурсов");
    }

    /// <summary>Насыщенный цвет (не серый/белый/прозрачный) — значит, это системный акцент.</summary>
    private static bool IsColorful(System.Windows.Media.Color c)
    {
        if (c.A < 0x40) return false;
        int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
        return max > 0 && (max - min) / (double)max > 0.4;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        AppLog.Info("app", L.T($"Выход (код {e.ApplicationExitCode})", $"Exit (code {e.ApplicationExitCode})"));
        base.OnExit(e);
    }
}

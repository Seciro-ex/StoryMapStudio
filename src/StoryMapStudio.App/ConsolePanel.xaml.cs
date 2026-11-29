using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using StoryMapStudio.Core;

namespace StoryMapStudio.App;

/// <summary>Строка консоли.</summary>
public sealed class ConsoleItem : INotifyPropertyChanged
{
    private static readonly Brush ErrorB = (Brush)Application.Current.Resources["ErrorBrush"];
    private static readonly Brush WarnB = (Brush)Application.Current.Resources["WarnBrush"];
    private static readonly Brush InfoB = (Brush)Application.Current.Resources["InfoBrush"];
    private static readonly Brush DimB = (Brush)Application.Current.Resources["TextFaint"];
    private static readonly Brush TextB = (Brush)Application.Current.Resources["Text"];

    public LogEntry Entry { get; }
    public ConsoleItem(LogEntry e) => Entry = e;

    public string Time => Entry.Time.ToString("HH:mm:ss");
    public string Category => Entry.Category;
    public string Message => Entry.Message.Replace('\n', ' ');
    public string Glyph => Entry.Level switch { LogLevel.Error => "", LogLevel.Warn => "", LogLevel.Debug => "", _ => "" };
    public Brush Brush => Entry.Level switch { LogLevel.Error => ErrorB, LogLevel.Warn => WarnB, LogLevel.Debug => DimB, _ => InfoB };
    public Brush TextBrush => Entry.Level switch { LogLevel.Error => ErrorB, LogLevel.Warn => WarnB, LogLevel.Debug => DimB, _ => TextB };

    private int _count = 1;
    public int Count
    {
        get => _count;
        set
        {
            _count = value;
            PropertyChanged?.Invoke(this, new(nameof(Count)));
            PropertyChanged?.Invoke(this, new(nameof(CountVisibility)));
        }
    }
    public Visibility CountVisibility => Count > 1 ? Visibility.Visible : Visibility.Collapsed;

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>Консоль в стиле игровых движков: уровни с счётчиками, поиск, свёртка повторов, подробности.</summary>
public partial class ConsolePanel : UserControl
{
    private const int MaxEntries = 20000;
    private readonly ConcurrentQueue<LogEntry> _incoming = new();
    private readonly List<LogEntry> _all = new();
    private readonly ObservableCollection<ConsoleItem> _view = new();
    private int _info, _warn, _error;

    // История живёт дольше окна: при смене языка окно пересоздаётся, а сообщения остаются.
    private static readonly List<LogEntry> History = new();
    private static readonly object HistoryLock = new();
    private static event Action<LogEntry>? Added;
    private static bool _hooked;

    private readonly Action<LogEntry> _onAdded;
    private readonly DispatcherTimer _timer;

    public static void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        if (AppLog.SessionFile is { } f)
            History.Add(new LogEntry(DateTime.Now, LogLevel.Info, "app", L.T("Журнал этого запуска: ", "This session's log: ") + f, null));
        AppLog.Written += e =>
        {
            lock (HistoryLock)
            {
                History.Add(e);
                if (History.Count > MaxEntries) History.RemoveRange(0, History.Count - MaxEntries);
            }
            Added?.Invoke(e);
        };
    }

    public ConsolePanel()
    {
        InitializeComponent();
        List.ItemsSource = _view;
        Hook();
        lock (HistoryLock)
            foreach (var e in History) _incoming.Enqueue(e);
        _onAdded = e => _incoming.Enqueue(e);
        Added += _onAdded;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => Flush(), Dispatcher);
        _timer.Start();
    }

    /// <summary>Отписка при закрытии окна.</summary>
    public void Detach()
    {
        Added -= _onAdded;
        _timer.Stop();
    }

    private void Flush()
    {
        if (_incoming.IsEmpty) return;
        bool atEnd = IsScrolledToEnd();
        while (_incoming.TryDequeue(out var e))
        {
            _all.Add(e);
            switch (e.Level)
            {
                case LogLevel.Error: _error++; break;
                case LogLevel.Warn: _warn++; break;
                case LogLevel.Info: _info++; break;
            }
            if (Passes(e)) AddToView(e);
        }
        if (_all.Count > MaxEntries)
        {
            _all.RemoveRange(0, _all.Count - MaxEntries);
            Rebuild();
        }
        UpdateCounts();
        if (atEnd && _view.Count > 0) List.ScrollIntoView(_view[^1]);
    }

    private bool IsScrolledToEnd()
    {
        if (VisualTreeHelper.GetChildrenCount(List) == 0) return true;
        var sv = FindScroll(List);
        return sv is null || sv.VerticalOffset >= sv.ScrollableHeight - 2;
    }

    private static ScrollViewer? FindScroll(DependencyObject d)
    {
        if (d is ScrollViewer s) return s;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            if (FindScroll(VisualTreeHelper.GetChild(d, i)) is { } r) return r;
        return null;
    }

    private void AddToView(LogEntry e)
    {
        if (Collapse.IsChecked == true)
        {
            if (_collapsed.TryGetValue((e.Level, e.Message), out var same))
            {
                same.Count++;
                return;
            }
            var item = new ConsoleItem(e);
            _collapsed[(e.Level, e.Message)] = item;
            _view.Add(item);
            return;
        }
        _view.Add(new ConsoleItem(e));
    }

    private bool Passes(LogEntry e)
    {
        bool level = e.Level switch
        {
            LogLevel.Error => ShowError.IsChecked == true,
            LogLevel.Warn => ShowWarn.IsChecked == true,
            LogLevel.Info => ShowInfo.IsChecked == true,
            _ => ShowDebug.IsChecked == true,
        };
        if (!level) return false;
        var q = Search.Text.Trim();
        return q.Length == 0 || e.Message.Contains(q, StringComparison.OrdinalIgnoreCase) ||
               e.Category.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    private readonly Dictionary<(LogLevel, string), ConsoleItem> _collapsed = new();

    private void Rebuild()
    {
        _view.Clear();
        _collapsed.Clear();
        foreach (var e in _all.Where(Passes)) AddToView(e);
        if (_view.Count > 0) List.ScrollIntoView(_view[^1]);
    }

    private void UpdateCounts()
    {
        InfoCount.Text = Short(_info);
        WarnCount.Text = Short(_warn);
        ErrorCount.Text = Short(_error);
        static string Short(int n) => n > 999 ? "999+" : n.ToString();
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        Rebuild();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _all.Clear();
        _view.Clear();
        _collapsed.Clear();
        _info = _warn = _error = 0;
        UpdateCounts();
        DetailPane.Visibility = Visibility.Collapsed;
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (List.SelectedItem is not ConsoleItem item)
        {
            DetailPane.Visibility = Visibility.Collapsed;
            return;
        }
        DetailPane.Visibility = Visibility.Visible;
        Detail.Text = item.Entry.Format(withDate: true);
    }

    private void CopyDetail_Click(object sender, RoutedEventArgs e) => Clipboard.SetText(Detail.Text);

    private void Logs_Click(object sender, RoutedEventArgs e) =>
        new LogViewerWindow { Owner = Window.GetWindow(this) }.Show();
}

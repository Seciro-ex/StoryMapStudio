using System.Diagnostics;
using System.Reflection;
using System.Text;

namespace StoryMapStudio.Core;

public enum LogLevel { Debug, Info, Warn, Error }

public sealed record LogEntry(DateTime Time, LogLevel Level, string Category, string Message, Exception? Exception)
{
    public string Format(bool withDate = false)
    {
        var lvl = Level switch { LogLevel.Debug => "DBG", LogLevel.Info => "INF", LogLevel.Warn => "WRN", _ => "ERR" };
        var sb = new StringBuilder();
        sb.Append(Time.ToString(withDate ? "yyyy-MM-dd HH:mm:ss.fff" : "HH:mm:ss")).Append(' ').Append(lvl)
          .Append(" [").Append(Category).Append("] ").Append(Message);
        if (Exception is not null) sb.Append('\n').Append(Exception);
        return sb.ToString();
    }
}

/// <summary>
/// Журнал работы приложения. Пишет всё (включая отладочные строки) в файл сессии
/// %LOCALAPPDATA%\StoryMapStudio\logs\, а также в дополнительные файлы операций
/// (release.log, decompile.log в папке результата). Интерфейс подписывается на <see cref="Written"/>.
/// </summary>
public static class AppLog
{
    private static readonly object Lock = new();
    private static StreamWriter? _session;
    private static readonly List<(string path, StreamWriter writer)> _extra = new();
    private const int KeepSessions = 30;

    public static string Dir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StoryMapStudio", "logs");

    public static string? SessionFile { get; private set; }

    public static event Action<LogEntry>? Written;

    public static string Version =>
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "?";

    /// <summary>Открывает файл сессии и пишет шапку с окружением.</summary>
    public static void Init(string appName)
    {
        lock (Lock)
        {
            if (_session is not null) return;
            try
            {
                Directory.CreateDirectory(Dir);
                SessionFile = Path.Combine(Dir, $"{appName}-{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}.log");
                _session = new StreamWriter(SessionFile, append: true, new UTF8Encoding(true)) { AutoFlush = true };
                CleanupOld(appName);
            }
            catch (Exception e)
            {
                System.Diagnostics.Debug.WriteLine("AppLog: не удалось открыть файл журнала: " + e);
            }
        }
        Info("app", $"{appName} {Version} " + L.T("запущен", "started"));
        Debug("app", $"OS: {Environment.OSVersion}, .NET {Environment.Version}, 64-bit: {Environment.Is64BitProcess}, " +
                     $"culture: {System.Globalization.CultureInfo.CurrentCulture.Name}");
        Debug("app", L.T("Рабочая папка: ", "Working folder: ") + Environment.CurrentDirectory);
        Debug("app", L.T("Журнал: ", "Log: ") + SessionFile);
    }

    private static void CleanupOld(string appName)
    {
        var files = new DirectoryInfo(Dir).GetFiles($"{appName}-*.log").OrderByDescending(f => f.CreationTimeUtc).Skip(KeepSessions);
        foreach (var f in files)
            try { f.Delete(); } catch { }
    }

    public static void Write(LogLevel level, string category, string message, Exception? ex = null)
    {
        var e = new LogEntry(DateTime.Now, level, category, message, ex);
        lock (Lock)
        {
            var line = e.Format(withDate: true);
            try { _session?.WriteLine(line); } catch { }
            foreach (var (_, w) in _extra)
                try { w.WriteLine(line); } catch { }
        }
        try { Written?.Invoke(e); } catch { }
    }

    public static void Debug(string cat, string msg) => Write(LogLevel.Debug, cat, msg);
    public static void Info(string cat, string msg) => Write(LogLevel.Info, cat, msg);
    public static void Warn(string cat, string msg) => Write(LogLevel.Warn, cat, msg);
    public static void Error(string cat, string msg, Exception? ex = null) => Write(LogLevel.Error, cat, msg, ex);

    /// <summary>
    /// Делегат для кода, который пишет простые строки. Строки с "!" в начале считаются предупреждениями,
    /// с "ОШИБКА"/"ERROR" — ошибками.
    /// </summary>
    public static Action<string> For(string category) => line =>
    {
        var t = line.TrimStart();
        if (t.StartsWith('!')) Write(LogLevel.Warn, category, t.TrimStart('!', ' '));
        else if (t.StartsWith("ОШИБКА", StringComparison.OrdinalIgnoreCase) || t.StartsWith("ERROR", StringComparison.OrdinalIgnoreCase)
                 || t.StartsWith("*** Error", StringComparison.OrdinalIgnoreCase))
            Write(LogLevel.Error, category, t);
        else if (t.StartsWith("Warning", StringComparison.OrdinalIgnoreCase) || t.StartsWith("WARNING"))
            Write(LogLevel.Warn, category, t);
        else Write(LogLevel.Info, category, line);
    };

    /// <summary>Дублирует журнал в отдельный файл (например, release.log в папке релиза), пока не вызван Dispose.</summary>
    public static IDisposable AddFile(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var w = new StreamWriter(path, append: false, new UTF8Encoding(true)) { AutoFlush = true };
        lock (Lock) _extra.Add((path, w));
        return new Disposer(() =>
        {
            lock (Lock) _extra.RemoveAll(x => x.writer == w);
            w.Dispose();
        });
    }

    /// <summary>Операция: пишет начало, конец, длительность и исключение, если оно было.</summary>
    public static Operation Begin(string category, string name, string? details = null) => new(category, name, details);

    public sealed class Operation : IDisposable
    {
        private readonly string _cat, _name;
        private readonly Stopwatch _sw = Stopwatch.StartNew();
        private bool _done;

        internal Operation(string cat, string name, string? details)
        {
            _cat = cat;
            _name = name;
            Write(LogLevel.Debug, cat, $"▶ {name}" + (details is null ? "" : $" — {details}"));
        }

        public void Fail(Exception ex)
        {
            if (_done) return;
            _done = true;
            if (ex is OperationCanceledException)
                Write(LogLevel.Warn, _cat, $"■ {_name}: " + L.T("отменено через ", "cancelled after ") + _sw.Elapsed.ToString(@"mm\:ss\.f"));
            else
                Write(LogLevel.Error, _cat, $"✖ {_name}: {ex.Message} ({L.T("через", "after")} {_sw.Elapsed:mm\\:ss\\.f})", ex);
        }

        public void Dispose()
        {
            if (_done) return;
            _done = true;
            Write(LogLevel.Debug, _cat, $"✔ {_name}: {_sw.Elapsed:mm\\:ss\\.f}");
        }
    }

    private sealed class Disposer(Action a) : IDisposable
    {
        private Action? _a = a;
        public void Dispose() { _a?.Invoke(); _a = null; }
    }
}

using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using StoryMapStudio.Core;

namespace StoryMapStudio.App;

/// <summary>
/// Просмотр файлов журнала прямо в программе. Работает и тогда, когда Проводник не видит папку
/// (если программу запустило другое упакованное приложение, Windows перенаправляет AppData).
/// </summary>
public partial class LogViewerWindow : Window
{
    private sealed record FileItem(string Path, string Title, string Sub);
    private string[] _lines = Array.Empty<string>();

    public LogViewerWindow()
    {
        InitializeComponent();
        DirText.Text = AppLog.Dir;
        Load();
    }

    private void Load()
    {
        Files.Items.Clear();
        if (!Directory.Exists(AppLog.Dir)) return;
        foreach (var f in new DirectoryInfo(AppLog.Dir).GetFiles("*.log").OrderByDescending(f => f.LastWriteTime))
        {
            var current = f.FullName.Equals(AppLog.SessionFile, StringComparison.OrdinalIgnoreCase) ? L.T("  • текущий", "  • current") : "";
            Files.Items.Add(new FileItem(f.FullName, f.LastWriteTime.ToString("dd.MM.yyyy HH:mm:ss") + current,
                $"{f.Name} — {f.Length / 1024.0:F0} {L.T("КБ", "KB")}"));
        }
        if (Files.Items.Count > 0) Files.SelectedIndex = 0;
    }

    private void Files_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Files.SelectedItem is not FileItem f) return;
        try
        {
            // Файл текущей сессии открыт на запись — читаем с общим доступом.
            using var fs = new FileStream(f.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            _lines = sr.ReadToEnd().Split('\n');
        }
        catch (Exception ex) { _lines = new[] { L.T("Не удалось прочитать: ", "Cannot read: ") + ex.Message }; }
        Apply();
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) Apply();
    }

    private void Apply()
    {
        var q = Search.Text.Trim();
        int lvl = Level.SelectedIndex;
        var sb = new StringBuilder();
        bool keepContinuation = false;
        foreach (var raw in _lines)
        {
            var line = raw.TrimEnd('\r');
            // Строки стека исключения не начинаются с даты — показываем их вместе с родительской записью.
            bool isEntry = line.Length > 24 && char.IsDigit(line[0]) && line[4] == '-';
            if (!isEntry)
            {
                if (keepContinuation) sb.Append(line).Append('\n');
                continue;
            }
            bool ok = lvl switch
            {
                1 => !line.Contains(" DBG "),
                2 => line.Contains(" WRN ") || line.Contains(" ERR "),
                3 => line.Contains(" ERR "),
                _ => true,
            };
            if (ok && q.Length > 0) ok = line.Contains(q, StringComparison.OrdinalIgnoreCase);
            keepContinuation = ok;
            if (ok) sb.Append(line).Append('\n');
        }
        LogText.Text = sb.ToString();
        LogText.ScrollToEnd();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Load();

    private void OpenFolder_Click(object sender, RoutedEventArgs e) => Studio.OpenInExplorer(
        Files.SelectedItem is FileItem f ? f.Path : AppLog.Dir);

    private void CopyPath_Click(object sender, RoutedEventArgs e) =>
        Clipboard.SetText(Files.SelectedItem is FileItem f ? f.Path : AppLog.Dir);
}

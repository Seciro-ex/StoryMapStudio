using System.Diagnostics;
using System.Text;

namespace StoryMapStudio.Core.Tools;

public static class ProcessRunner
{
    /// <summary>Запускает процесс, построчно передаёт вывод в log. Возвращает код выхода.</summary>
    public static async Task<int> RunAsync(string exe, string args, string? workingDir,
        Action<string> log, CancellationToken ct = default, IDictionary<string, string>? env = null)
    {
        if (!File.Exists(exe)) throw new FileNotFoundException(L.T("Не найден ", "Not found: ") + exe, exe);
        var psi = new ProcessStartInfo(exe, args)
        {
            WorkingDirectory = workingDir ?? Path.GetDirectoryName(exe)!,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        if (env is not null)
            foreach (var (k, v) in env) psi.Environment[k] = v;

        log($"> {Path.GetFileName(exe)} {args}");
        AppLog.Debug("process", L.T("Запуск: ", "Start: ") + $"\"{exe}\" {args} ({L.T("папка", "folder")}: {psi.WorkingDirectory})");
        var sw = Stopwatch.StartNew();
        using var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        p.OutputDataReceived += (_, e) => { if (e.Data is { Length: > 0 }) log(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is { Length: > 0 }) log(e.Data); };
        p.Start();
        p.StandardInput.Close(); // инструменты Valve иногда ждут нажатия клавиши
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        try
        {
            await p.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch { }
            AppLog.Warn("process", L.T($"{Path.GetFileName(exe)} остановлен пользователем через {sw.Elapsed:mm\\:ss}",
                $"{Path.GetFileName(exe)} stopped by the user after {sw.Elapsed:mm\\:ss}"));
            throw;
        }
        p.WaitForExit(); // дочитать буферы вывода
        var level = p.ExitCode == 0 ? LogLevel.Debug : LogLevel.Warn;
        AppLog.Write(level, "process", L.T($"{Path.GetFileName(exe)}: код выхода {p.ExitCode}, время {sw.Elapsed:mm\\:ss\\.f}",
            $"{Path.GetFileName(exe)}: exit code {p.ExitCode}, time {sw.Elapsed:mm\\:ss\\.f}"));
        return p.ExitCode;
    }

    public static async Task RunCheckedAsync(string exe, string args, string? workingDir,
        Action<string> log, CancellationToken ct = default)
    {
        int code = await RunAsync(exe, args, workingDir, log, ct);
        if (code != 0) throw new ToolFailedException(L.T($"{Path.GetFileName(exe)} завершился с кодом {code}", $"{Path.GetFileName(exe)} exited with code {code}"));
    }
}

public sealed class ToolFailedException(string message) : Exception(message);

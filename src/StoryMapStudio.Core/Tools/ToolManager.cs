namespace StoryMapStudio.Core.Tools;

/// <summary>План копирования внешнего инструмента в папку программы.</summary>
public sealed record ToolImportPlan(
    string Tool,
    string SourceFile,
    string SourcePath,
    bool WholeFolder,
    long Bytes,
    int Files,
    string TargetDir,
    string TargetFile,
    string? Warning);

/// <summary>
/// Внешние инструменты (BSPSource, Crowbar, SteamCMD) хранятся в папке программы:
/// %LOCALAPPDATA%\StoryMapStudio\tools\&lt;инструмент&gt;. При добавлении инструмент копируется туда,
/// чтобы не зависеть от «Загрузок»; оригинал можно удалить.
/// </summary>
public static class ToolManager
{
    public const string BspSource = "bspsrc";
    public const string Crowbar = "crowbar";
    public const string SteamCmd = "steamcmd";

    private const long MaxFolderBytes = 2L << 30;
    private const int MaxFolderFiles = 20000;

    public static string ToolsDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StoryMapStudio", "tools");

    public static string DirFor(string tool) => Path.Combine(ToolsDir, tool);

    /// <summary>Файл уже лежит в папке программы.</summary>
    public static bool IsInternal(string? path) =>
        path is not null && Path.GetFullPath(path).StartsWith(Path.GetFullPath(ToolsDir) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);

    /// <summary>Папки, которые нельзя копировать или удалять целиком: корень диска, профиль, «Загрузки», «Рабочий стол»…</summary>
    private static bool IsProtectedFolder(string dir)
    {
        var full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar);
        if (Path.GetPathRoot(full)?.TrimEnd(Path.DirectorySeparatorChar).Equals(full, StringComparison.OrdinalIgnoreCase) == true)
            return true;
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] roots =
        {
            profile,
            Path.Combine(profile, "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        };
        return roots.Any(r => r.Length > 0 && Path.GetFullPath(r).TrimEnd(Path.DirectorySeparatorChar)
            .Equals(full, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Решает, что копировать. Инструментам нужны соседние файлы (bspsrc.bat — его jre и lib,
    /// Crowbar — DLL), поэтому копируется папка инструмента. Если файл лежит прямо в «Загрузках»
    /// или подобной общей папке, папку не трогаем и копируем только сам файл.
    /// </summary>
    public static ToolImportPlan Plan(string tool, string file)
    {
        file = Path.GetFullPath(file);
        if (!File.Exists(file)) throw new FileNotFoundException(L.T("Файл не найден: ", "File not found: ") + file, file);
        var dir = Path.GetDirectoryName(file)!;
        var target = DirFor(tool);
        string? warning = null;
        bool whole = true;
        long bytes = 0;
        int files = 0;

        if (IsProtectedFolder(dir))
        {
            whole = false;
            warning = L.T($"Файл лежит прямо в общей папке ({dir}) — копируется только он сам, без соседних файлов. " +
                          "Если инструменту нужны свои DLL или папки, распакуйте его в отдельную папку и выберите заново.",
                $"The file sits directly in a shared folder ({dir}) — only the file itself is copied, without neighbours. " +
                "If the tool needs its own DLLs or folders, extract it into a separate folder and choose it again.");
        }
        else
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                bytes += new FileInfo(f).Length;
                if (++files > MaxFolderFiles || bytes > MaxFolderBytes) break;
            }
            if (files > MaxFolderFiles || bytes > MaxFolderBytes)
            {
                whole = false;
                warning = L.T($"Папка {dir} слишком большая для инструмента — копируется только сам файл.",
                    $"The folder {dir} is too large for a tool — only the file itself is copied.");
            }
        }
        if (!whole)
        {
            bytes = new FileInfo(file).Length;
            files = 1;
        }
        var targetFile = whole ? Path.Combine(target, Path.GetRelativePath(dir, file)) : Path.Combine(target, Path.GetFileName(file));
        return new ToolImportPlan(tool, file, whole ? dir : file, whole, bytes, files, target, targetFile, warning);
    }

    /// <summary>Копирует инструмент в папку программы (старая копия заменяется). Возвращает новый путь к файлу.</summary>
    public static string Import(ToolImportPlan plan, Action<string> log, CancellationToken ct = default)
    {
        using var op = AppLog.Begin("tools", L.T("Копирование инструмента ", "Copying tool ") + plan.Tool,
            $"{plan.SourcePath} → {plan.TargetDir}");
        if (Directory.Exists(plan.TargetDir))
        {
            // Не удаляем папку, если инструмент выбирают прямо из неё.
            if (IsInternal(plan.SourceFile)) return plan.SourceFile;
            Directory.Delete(plan.TargetDir, recursive: true);
        }
        Directory.CreateDirectory(plan.TargetDir);
        if (plan.WholeFolder)
        {
            int n = 0;
            foreach (var f in Directory.EnumerateFiles(plan.SourcePath, "*", SearchOption.AllDirectories))
            {
                ct.ThrowIfCancellationRequested();
                var dest = Path.Combine(plan.TargetDir, Path.GetRelativePath(plan.SourcePath, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(f, dest, overwrite: true);
                if (++n % 200 == 0) log(L.T($"  скопировано файлов: {n} из {plan.Files}", $"  files copied: {n} of {plan.Files}"));
            }
        }
        else File.Copy(plan.SourceFile, plan.TargetFile, overwrite: true);

        if (!File.Exists(plan.TargetFile)) throw new ToolFailedException(L.T("После копирования файл инструмента не найден.", "The tool file is missing after copying."));
        log(L.T($"{plan.Tool}: скопировано {plan.Files} файлов ({plan.Bytes / 1024.0 / 1024.0:F1} МБ) → {plan.TargetFile}",
            $"{plan.Tool}: copied {plan.Files} files ({plan.Bytes / 1024.0 / 1024.0:F1} MB) → {plan.TargetFile}"));
        return plan.TargetFile;
    }

    /// <summary>Можно ли безопасно удалить оригинал (не общая папка и не сама папка программы).</summary>
    public static bool CanDeleteOriginal(ToolImportPlan plan)
    {
        if (IsInternal(plan.SourceFile)) return false;
        if (plan.WholeFolder) return !IsProtectedFolder(plan.SourcePath) && !IsSystemPath(plan.SourcePath);
        // Отдельный файл можно удалить, только если он не в системной папке (Windows, Program Files).
        return !IsSystemPath(plan.SourceFile);
    }

    private static bool IsSystemPath(string path)
    {
        var full = Path.GetFullPath(path);
        return new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        }.Any(r => r.Length > 0 && full.StartsWith(Path.GetFullPath(r) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }
}

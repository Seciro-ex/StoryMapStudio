using System.Text.Json;

namespace StoryMapStudio.Core;

/// <summary>Настройки приложения, хранятся в %APPDATA%\StoryMapStudio\settings.json.</summary>
public sealed class AppSettings
{
    /// <summary>Папка GarrysMod (…\steamapps\common\GarrysMod).</summary>
    public string? GmodRoot { get; set; }
    /// <summary>BSPSource: bspsrc.bat / bspsrc.exe из релиза или bspsrc.jar.</summary>
    public string? BspSourcePath { get; set; }
    /// <summary>Аргументы BSPSource: {bsp} — карта, {out} — путь к VMF.</summary>
    public string BspSourceArgs { get; set; } = "-o \"{out}\" \"{bsp}\"";
    /// <summary>Java — нужна только если BSPSource указан как .jar.</summary>
    public string? JavaPath { get; set; }
    /// <summary>CrowbarCommandLineDecomp.exe — для декомпиляции моделей.</summary>
    public string? CrowbarPath { get; set; }
    /// <summary>Аргументы Crowbar: {mdl} — путь к модели, {out} — папка вывода.</summary>
    public string CrowbarArgs { get; set; } = "-p \"{mdl}\" -o \"{out}\"";
    /// <summary>steamcmd.exe — для скачивания из Workshop.</summary>
    public string? SteamCmdPath { get; set; }
    /// <summary>Папка библиотеки: сюда скачиваются и декомпилируются карты.</summary>
    public string LibraryDir { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "StoryMapStudio");
    /// <summary>Дополнительные папки с контентом проекта (materials/, models/, sound/ внутри).</summary>
    public List<string> ExtraContentDirs { get; set; } = new();
    /// <summary>Мастер первого запуска пройден.</summary>
    public bool SetupCompleted { get; set; }
    /// <summary>Язык интерфейса: ru / en (null — как в системе).</summary>
    public string? Language { get; set; }
    /// <summary>Недавние карты (VMF/BSP), первая — текущая.</summary>
    public List<string> RecentMaps { get; set; } = new();

    public static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StoryMapStudio", "settings.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
                // Версия 0.1 при сохранении срезала последнюю кавычку у аргументов — чиним.
                var (a, b) = (s.BspSourceArgs, s.CrowbarArgs);
                s.BspSourceArgs = FixQuotes(s.BspSourceArgs, "BspSourceArgs");
                s.CrowbarArgs = FixQuotes(s.CrowbarArgs, "CrowbarArgs");
                if (a != s.BspSourceArgs || b != s.CrowbarArgs) s.Save(); // исправление сохраняем один раз
                return s;
            }
        }
        catch { /* испорченный файл — начинаем с чистых настроек */ }
        return new();
    }

    private static string FixQuotes(string args, string name)
    {
        if (args.Count(c => c == '"') % 2 == 0) return args;
        AppLog.Warn("settings", L.T($"{name}: непарная кавычка в «{args}» — добавлена закрывающая", $"{name}: unbalanced quote in “{args}” — a closing one was added"));
        return args + "\"";
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }
}

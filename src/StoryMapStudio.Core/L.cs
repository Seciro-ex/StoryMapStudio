using System.Globalization;

namespace StoryMapStudio.Core;

/// <summary>
/// Локализация. Переводы пишутся парами прямо в коде: L.T("Русский", "English") —
/// так текст и перевод не расходятся, а новый язык добавляется ещё одним параметром.
/// </summary>
public static class L
{
    public static readonly (string Code, string Name)[] Languages = { ("ru", "Русский"), ("en", "English") };

    public static string Lang { get; private set; } = Default();

    public static bool En => Lang == "en";

    public static event Action? Changed;

    public static string T(string ru, string en) => En ? en : ru;

    public static void Set(string? code)
    {
        var lang = code is "en" or "ru" ? code : Default();
        if (lang == Lang) return;
        Lang = lang;
        var culture = new CultureInfo(lang == "en" ? "en-US" : "ru-RU");
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentUICulture = culture;
        Changed?.Invoke();
    }

    /// <summary>Язык системы: русский для ru/uk/be/kk, иначе английский.</summary>
    public static string Default() =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName is "ru" or "uk" or "be" or "kk" ? "ru" : "en";
}

using System.IO;
using System.Windows;
using Microsoft.VisualBasic.FileIO;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Tools;

namespace StoryMapStudio.App;

/// <summary>
/// Добавление внешнего инструмента: копия в папку программы, затем выбор — оставить оригинал или удалить его в Корзину.
/// </summary>
public static class ToolImport
{
    public static string DisplayName(string tool) => tool switch
    {
        ToolManager.BspSource => "BSPSource",
        ToolManager.Crowbar => "Crowbar",
        ToolManager.SteamCmd => "SteamCMD",
        _ => tool,
    };

    /// <summary>Возвращает путь к копии в папке программы или null, если не получилось.</summary>
    public static async Task<string?> ImportAsync(Window? owner, string tool, string file)
    {
        var s = Studio.Current;
        if (ToolManager.IsInternal(file)) return file;
        ToolImportPlan plan;
        try { plan = ToolManager.Plan(tool, file); }
        catch (Exception e)
        {
            MessageBox.Show(e.Message);
            return null;
        }
        if (plan.Warning is not null) AppLog.Warn("tools", plan.Warning);

        string? result = null;
        await s.RunAsync(L.T("Копирование ", "Copying ") + DisplayName(tool), "tools", (log, ct) =>
        {
            result = ToolManager.Import(plan, log, ct);
            return Task.CompletedTask;
        });
        if (result is null) return null;

        if (!ToolManager.CanDeleteOriginal(plan))
        {
            ChoiceDialog.Show(owner, DisplayName(tool),
                L.T("Инструмент скопирован в папку программы.", "The tool was copied into the program folder."),
                result + (plan.Warning is null ? "" : "\n\n" + plan.Warning), new[] { "OK" });
            return result;
        }

        var what = plan.WholeFolder
            ? L.T($"папка {plan.SourcePath}\n({plan.Files} файлов, {plan.Bytes / 1024.0 / 1024.0:F1} МБ)",
                $"folder {plan.SourcePath}\n({plan.Files} files, {plan.Bytes / 1024.0 / 1024.0:F1} MB)")
            : L.T("файл ", "file ") + plan.SourcePath;
        int choice = ChoiceDialog.Show(owner, DisplayName(tool),
            L.T($"{DisplayName(tool)} скопирован в папку программы и будет запускаться оттуда. Что сделать с оригиналом?",
                $"{DisplayName(tool)} was copied into the program folder and will run from there. What to do with the original?"),
            L.T("Копия: ", "Copy: ") + result + "\n" + L.T("Оригинал: ", "Original: ") + what +
            (plan.Warning is null ? "" : "\n\n" + plan.Warning),
            new[] { L.T("Оставить оригинал", "Keep the original"), L.T("Удалить оригинал (в Корзину)", "Delete the original (to Recycle Bin)") },
            accent: 0, glyph: "");

        if (choice == 1)
        {
            try
            {
                // В Корзину, а не насовсем: если что-то пойдёт не так, оригинал можно вернуть.
                if (plan.WholeFolder)
                    FileSystem.DeleteDirectory(plan.SourcePath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                else
                    FileSystem.DeleteFile(plan.SourcePath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                AppLog.Info("tools", L.T("Оригинал перемещён в Корзину: ", "Original moved to the Recycle Bin: ") + plan.SourcePath);
            }
            catch (Exception e)
            {
                AppLog.Error("tools", L.T("Не удалось удалить оригинал: ", "Cannot delete the original: ") + e.Message, e);
                MessageBox.Show(L.T("Не удалось удалить оригинал: ", "Cannot delete the original: ") + e.Message);
            }
        }
        else AppLog.Info("tools", L.T("Оригинал оставлен: ", "Original kept: ") + plan.SourcePath);
        return result;
    }
}

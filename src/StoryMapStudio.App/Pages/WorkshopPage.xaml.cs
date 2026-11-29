using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Workshop;

namespace StoryMapStudio.App;

public partial class WorkshopPage : UserControl, IStudioPage
{
    private readonly Studio _s = Studio.Current;
    private WorkshopItem? _item;

    private sealed record MapEntry(string Path, string Name, string Source);

    public WorkshopPage() => InitializeComponent();

    public void OnShown() => Refresh();

    private void Refresh()
    {
        Maps.Items.Clear();
        foreach (var sub in new[] { "workshop", "downloads" })
        {
            var dir = Path.Combine(_s.Settings.LibraryDir, sub);
            if (!Directory.Exists(dir)) continue;
            foreach (var bsp in Directory.EnumerateFiles(dir, "*.bsp", SearchOption.AllDirectories))
                Maps.Items.Add(new MapEntry(bsp, Path.GetFileNameWithoutExtension(bsp),
                    Path.GetRelativePath(dir, bsp).Split(Path.DirectorySeparatorChar)[0]));
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => Refresh();

    private void Link_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Info_Click(sender, e);
    }

    private async void Info_Click(object sender, RoutedEventArgs e)
    {
        var id = WorkshopClient.ParseId(Link.Text);
        if (id == 0)
        {
            InfoPanel.Visibility = Visibility.Collapsed;
            return;
        }
        await _s.RunAsync(L.T("Информация о предмете", "Item details"), "workshop", async (log, ct) =>
        {
            var item = await new WorkshopClient(_s.Settings, _s.Game, log).GetDetailsAsync(id, ct);
            _item = item;
            await Dispatcher.InvokeAsync(() => ShowItem(item));
        });
    }

    private void ShowItem(WorkshopItem item)
    {
        InfoPanel.Visibility = Visibility.Visible;
        ItemTitle.Text = item.Title;
        ItemMeta.Text = $"ID {item.Id}   •   {item.FileSize / 1024.0 / 1024.0:F1} {L.T("МБ", "MB")}   •   " +
                        (item.FileUrl is not null ? L.T("старый формат, прямая загрузка", "legacy format, direct download") : L.T("через Steam / SteamCMD", "via Steam / SteamCMD"));
        ItemDesc.Text = Regex.Replace(item.Description ?? "", @"\[/?[^\]]+\]", "").Trim();
        Preview.Source = null;
        if (item.PreviewUrl is { } u && Uri.TryCreate(u, UriKind.Absolute, out var uri))
            try { Preview.Source = new BitmapImage(uri); } catch { }
    }

    private async void Download_Click(object sender, RoutedEventArgs e)
    {
        var link = Link.Text.Trim();
        if (link.Length == 0) return;
        var id = WorkshopClient.ParseId(link);
        DownloadResult? result = null;
        await _s.RunAsync(L.T("Скачивание карты", "Downloading map"), "workshop", async (log, ct) =>
        {
            var client = new WorkshopClient(_s.Settings, _s.Game, log);
            if (id != 0)
            {
                var item = _item?.Id == id ? _item : await client.GetDetailsAsync(id, ct);
                _item = item;
                await Dispatcher.InvokeAsync(() => ShowItem(item));
                result = await client.DownloadAsync(item, ct);
            }
            else result = await client.DownloadDirectAsync(link, ct);
        });
        Refresh();
        if (result is { Maps.Count: > 0 } && DecompileAfter.IsChecked == true)
            await DecompilePage.DecompileAndOpen(result.Maps[0]);
    }

    private void MakeCurrent_Click(object sender, RoutedEventArgs e)
    {
        if (Maps.SelectedItem is MapEntry m) _s.CurrentMap = m.Path;
    }

    private async void Decompile_Click(object sender, RoutedEventArgs e)
    {
        if (Maps.SelectedItem is MapEntry m) await DecompilePage.DecompileAndOpen(m.Path);
    }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (Maps.SelectedItem is MapEntry m) Studio.OpenInExplorer(m.Path);
    }
}

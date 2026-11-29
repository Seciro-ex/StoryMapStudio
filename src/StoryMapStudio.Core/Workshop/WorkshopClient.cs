using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using StoryMapStudio.Core.Formats;
using StoryMapStudio.Core.Game;
using StoryMapStudio.Core.Tools;

namespace StoryMapStudio.Core.Workshop;

public sealed record WorkshopItem(ulong Id, string Title, long FileSize, string? FileUrl, string? PreviewUrl,
    string? Description, int ConsumerAppId);

public sealed class DownloadResult
{
    public string ExtractedDir { get; set; } = "";
    public List<string> Maps { get; } = new();
    public string? Title { get; set; }
}

/// <summary>
/// Скачивание карт: из Steam Workshop по ссылке/ID, а также по прямой ссылке на .bsp/.zip/.gma.
/// Порядок для Workshop: подписка в клиенте Steam → прямой file_url (старые аддоны) → SteamCMD.
/// </summary>
public sealed partial class WorkshopClient(AppSettings settings, GameInstall? game, Action<string> log)
{
    private static readonly HttpClient Http = CreateHttp();
    public const string SteamCmdZipUrl = "https://steamcdn-a.akamaihd.net/client/installer/steamcmd.zip";

    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("StoryMapStudio/0.1");
        return h;
    }

    [GeneratedRegex(@"[?&]id=(\d+)")]
    private static partial Regex IdParam();

    /// <summary>Workshop ID из ссылки (…/filedetails/?id=123) или из числа. 0 — это не ссылка Workshop.</summary>
    public static ulong ParseId(string input)
    {
        input = input.Trim();
        if (ulong.TryParse(input, out var id)) return id;
        if (input.Contains("steamcommunity.com", StringComparison.OrdinalIgnoreCase) && IdParam().Match(input) is { Success: true } m)
            return ulong.Parse(m.Groups[1].Value);
        return 0;
    }

    public static bool IsWorkshopLink(string input) => ParseId(input) != 0;

    public async Task<WorkshopItem> GetDetailsAsync(ulong id, CancellationToken ct = default)
    {
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["itemcount"] = "1",
            ["publishedfileids[0]"] = id.ToString(),
        });
        using var resp = await Http.PostAsync(
            "https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/", form, ct);
        AppLog.Debug("http", $"GetPublishedFileDetails({id}) → {(int)resp.StatusCode}");
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var d = doc.RootElement.GetProperty("response").GetProperty("publishedfiledetails")[0];
        if (d.GetProperty("result").GetInt32() != 1)
            throw new InvalidOperationException(L.T($"Предмет {id} не найден или скрыт", $"Item {id} not found or hidden") + $" (result={d.GetProperty("result")}).");

        string? Str(string k) => d.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        long size = d.TryGetProperty("file_size", out var fs)
            ? fs.ValueKind == JsonValueKind.String ? long.Parse(fs.GetString()!) : fs.GetInt64()
            : 0;
        int app = d.TryGetProperty("consumer_app_id", out var ca) ? ca.GetInt32() : 0;
        var fileUrl = Str("file_url");
        return new WorkshopItem(id, Str("title") ?? id.ToString(), size, string.IsNullOrEmpty(fileUrl) ? null : fileUrl,
            Str("preview_url"), Str("description"), app);
    }

    public async Task<DownloadResult> DownloadAsync(WorkshopItem item, CancellationToken ct = default)
    {
        if (item.ConsumerAppId != 0 && item.ConsumerAppId != GameInstall.AppId)
            throw new InvalidOperationException(L.T($"Это предмет другой игры (appid {item.ConsumerAppId}), а не Garry's Mod.",
                $"This item belongs to another game (appid {item.ConsumerAppId}), not Garry's Mod."));

        var outDir = Path.Combine(settings.LibraryDir, "workshop", $"{item.Id} - {SafeName(item.Title)}");
        var result = new DownloadResult { ExtractedDir = outDir, Title = item.Title };
        log($"== Workshop {item.Id}: {item.Title}");
        AppLog.Debug("workshop", $"Item {item.Id}: size={item.FileSize}, file_url={(item.FileUrl is null ? "no" : "yes")}, " +
                                 $"appid={item.ConsumerAppId}, folder={outDir}");

        string? file = FindInSteamClient(item.Id);
        AppLog.Debug("workshop", file is null ? L.T("В подписках Steam не найдено", "Not found in Steam subscriptions")
            : L.T("Источник: подписка Steam ", "Source: Steam subscription ") + $"({file})");
        if (file is not null) log(L.T("Найдено в подписках Steam: ", "Found in Steam subscriptions: ") + file);

        if (file is null && item.FileUrl is not null)
        {
            var tmp = Path.Combine(settings.LibraryDir, "_downloads", $"{item.Id}.bin");
            await DownloadFileAsync(item.FileUrl, tmp, item.FileSize, ct);
            file = tmp;
        }
        if (file is null)
            file = await DownloadWithSteamCmdAsync(item.Id, ct);

        await ExtractPackageAsync(file, outDir, result, ct);
        return result;
    }

    /// <summary>Скачивание по прямой ссылке (.bsp, .zip, .gma, .bin).</summary>
    public async Task<DownloadResult> DownloadDirectAsync(string url, CancellationToken ct = default)
    {
        var uri = new Uri(url);
        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            throw new InvalidOperationException(L.T("Поддерживаются только ссылки http(s).", "Only http(s) links are supported."));
        var fileName = Path.GetFileName(uri.LocalPath);
        if (string.IsNullOrEmpty(fileName)) fileName = "download.bin";
        var tmp = Path.Combine(settings.LibraryDir, "_downloads", SafeName(fileName));
        await DownloadFileAsync(url, tmp, 0, ct);
        var outDir = Path.Combine(settings.LibraryDir, "downloads", SafeName(Path.GetFileNameWithoutExtension(fileName)));
        var result = new DownloadResult { ExtractedDir = outDir, Title = fileName };
        await ExtractPackageAsync(tmp, outDir, result, ct);
        return result;
    }

    private string? FindInSteamClient(ulong id)
    {
        if (game is null) return null;
        var dir = Path.Combine(game.WorkshopContentDir, id.ToString());
        if (!Directory.Exists(dir)) return null;
        return Directory.EnumerateFiles(dir).FirstOrDefault(f =>
            f.EndsWith(".gma", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".bin", StringComparison.OrdinalIgnoreCase));
    }

    private async Task DownloadFileAsync(string url, string dest, long expectedSize, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        log(L.T("Скачивание ", "Downloading ") + url);
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        AppLog.Debug("http", $"GET {url} → {(int)resp.StatusCode} {resp.ReasonPhrase}, " +
                             $"length={resp.Content.Headers.ContentLength?.ToString() ?? "?"}, type={resp.Content.Headers.ContentType}");
        resp.EnsureSuccessStatusCode();
        long total = resp.Content.Headers.ContentLength ?? expectedSize;
        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = File.Create(dest);
        var buf = new byte[1 << 16];
        long done = 0, lastReport = 0;
        int r;
        while ((r = await src.ReadAsync(buf, ct)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, r), ct);
            done += r;
            if (done - lastReport > 5 << 20)
            {
                lastReport = done;
                log(total > 0 ? $"  {done * 100 / total}% ({done >> 20} / {total >> 20} {L.T("МБ", "MB")})" : $"  {done >> 20} {L.T("МБ", "MB")}");
            }
        }
        log(L.T($"  скачано {done / 1024.0 / 1024.0:F1} МБ", $"  downloaded {done / 1024.0 / 1024.0:F1} MB"));
    }

    private async Task<string> DownloadWithSteamCmdAsync(ulong id, CancellationToken ct)
    {
        var steamcmd = settings.SteamCmdPath;
        if (string.IsNullOrEmpty(steamcmd) || !File.Exists(steamcmd))
            throw new ToolFailedException(
                L.T("Для этого предмета нужен SteamCMD. Нажмите «Установить» у SteamCMD в настройках или подпишитесь на предмет в Steam.",
                    "This item needs SteamCMD. Press “Install” next to SteamCMD in Settings or subscribe to the item in Steam."));
        log(L.T("SteamCMD: скачивание (первый запуск обновляет сам SteamCMD, это может занять пару минут)...",
            "SteamCMD: downloading (the first run updates SteamCMD itself, it may take a couple of minutes)..."));
        await ProcessRunner.RunAsync(steamcmd,
            $"+login anonymous +workshop_download_item {GameInstall.AppId} {id} validate +quit",
            Path.GetDirectoryName(steamcmd), log, ct);
        var dir = Path.Combine(Path.GetDirectoryName(steamcmd)!, "steamapps", "workshop", "content",
            GameInstall.AppId.ToString(), id.ToString());
        var file = Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir).FirstOrDefault(f =>
                f.EndsWith(".gma", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
            : null;
        return file ?? throw new ToolFailedException(L.T("SteamCMD не скачал предмет — смотрите лог выше.", "SteamCMD did not download the item — see the log above."));
    }

    /// <summary>Распознаёт формат по содержимому и распаковывает: GMA, LZMA(GMA), ZIP или BSP.</summary>
    private async Task ExtractPackageAsync(string file, string outDir, DownloadResult result, CancellationToken ct)
    {
        Directory.CreateDirectory(outDir);
        var head = new byte[4];
        await using (var fs = File.OpenRead(file)) _ = await fs.ReadAsync(head, ct);
        var magic = System.Text.Encoding.ASCII.GetString(head);

        if (magic != "GMAD" && magic != "VBSP" && !(head[0] == 'P' && head[1] == 'K') && head[0] < 9 * 5 * 5)
        {
            log(L.T("Распаковка LZMA (старый формат Workshop)...", "Unpacking LZMA (legacy Workshop format)..."));
            var data = Lzma.DecompressAlone(await File.ReadAllBytesAsync(file, ct));
            var gma = Path.ChangeExtension(file, ".gma");
            await File.WriteAllBytesAsync(gma, data, ct);
            file = gma;
            magic = System.Text.Encoding.ASCII.GetString(data, 0, 4);
        }

        switch (magic)
        {
            case "GMAD":
                var g = GmaFile.Open(file);
                log(L.T($"Аддон «{g.Name}»: {g.Entries.Count} файлов", $"Addon “{g.Name}”: {g.Entries.Count} files"));
                g.ExtractAll(outDir, log);
                break;
            case "VBSP":
                Directory.CreateDirectory(Path.Combine(outDir, "maps"));
                File.Copy(file, Path.Combine(outDir, "maps", Path.GetFileNameWithoutExtension(file) + ".bsp"), true);
                break;
            default:
                if (head[0] == 'P' && head[1] == 'K')
                {
                    log(L.T("Распаковка ZIP...", "Unpacking ZIP..."));
                    ZipFile.ExtractToDirectory(file, outDir, overwriteFiles: true);
                    break;
                }
                throw new InvalidDataException(L.T("Неизвестный формат файла.", "Unknown file format."));
        }

        result.Maps.AddRange(Directory.EnumerateFiles(outDir, "*.bsp", SearchOption.AllDirectories));
        // Вложенные .gma в zip-архиве тоже распаковываем.
        foreach (var nested in Directory.EnumerateFiles(outDir, "*.gma", SearchOption.AllDirectories).ToList())
        {
            var sub = Path.Combine(Path.GetDirectoryName(nested)!, Path.GetFileNameWithoutExtension(nested));
            GmaFile.Open(nested).ExtractAll(sub, log);
            result.Maps.AddRange(Directory.EnumerateFiles(sub, "*.bsp", SearchOption.AllDirectories));
        }
        log(result.Maps.Count > 0 ? L.T($"Карт найдено: {result.Maps.Count}", $"Maps found: {result.Maps.Count}")
            : L.T("! В аддоне нет карт (.bsp).", "! The addon has no maps (.bsp)."));
        log(L.T("Папка: ", "Folder: ") + outDir);
    }

    /// <summary>Скачивает и распаковывает официальный SteamCMD от Valve в папку библиотеки.</summary>
    public async Task<string> InstallSteamCmdAsync(CancellationToken ct = default)
    {
        var dir = Tools.ToolManager.DirFor(Tools.ToolManager.SteamCmd); // в папке программы, как и другие инструменты
        var zip = Path.Combine(dir, "steamcmd.zip");
        await DownloadFileAsync(SteamCmdZipUrl, zip, 0, ct);
        ZipFile.ExtractToDirectory(zip, dir, overwriteFiles: true);
        File.Delete(zip);
        var exe = Path.Combine(dir, "steamcmd.exe");
        if (!File.Exists(exe)) throw new ToolFailedException(L.T("В архиве SteamCMD нет steamcmd.exe.", "The SteamCMD archive has no steamcmd.exe."));
        log(L.T("SteamCMD установлен: ", "SteamCMD installed: ") + exe);
        return exe;
    }

    private static string SafeName(string s)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        s = s.Trim().TrimEnd('.');
        return s.Length > 60 ? s[..60] : s;
    }
}

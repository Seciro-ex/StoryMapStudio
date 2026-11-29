using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Assets;
using StoryMapStudio.Core.Formats;

namespace StoryMapStudio.App;

public partial class ContentPage : UserControl, IStudioPage
{
    private const int MaxShown = 3000;
    private static readonly HashSet<string> Extensions = new() { ".vmt", ".mdl", ".wav", ".mp3", ".ogg", ".pcf" };
    private readonly Studio _s = Studio.Current;
    private List<Row> _all = new();
    private readonly DispatcherTimer _searchTimer;
    private Row? _sel;
    private bool _loading;

    public sealed class Row
    {
        public required ResolvedAsset Asset { get; init; }
        public string Path => Asset.GamePath;
        public string Ext => System.IO.Path.GetExtension(Asset.GamePath);
        public string Glyph => Ext switch { ".vmt" => "", ".mdl" => "", ".pcf" => "", _ => "" };
        public Brush Brush => Asset.Source switch
        {
            AssetSource.Custom => (Brush)Application.Current.Resources["OkBrush"],
            AssetSource.WorkshopAddon => (Brush)Application.Current.Resources["WarnBrush"],
            AssetSource.Mounted => (Brush)Application.Current.Resources["ErrorBrush"],
            _ => (Brush)Application.Current.Resources["TextDim"],
        };
        public string SourceText => Asset.Source switch
        {
            AssetSource.Custom => L.T("свой", "yours"),
            AssetSource.BaseGame => L.T("игра", "game"),
            AssetSource.WorkshopAddon => "Workshop",
            AssetSource.Mounted => L.T("подкл. игра: ", "mounted: ") + Asset.Location,
            _ => Asset.Source.ToString(),
        };
    }

    public ContentPage()
    {
        InitializeComponent();
        _searchTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) =>
        {
            _searchTimer!.Stop();
            ApplyFilter();
        }, Dispatcher);
        _searchTimer.Stop();
        Unloaded += (_, _) => AudioPreview.Stop();
    }

    public async void OnShown()
    {
        if (_all.Count == 0 && !_loading) await LoadAsync();
    }

    /// <summary>Открыть страницу с готовым поиском (например, после создания текстуры).</summary>
    public async void ShowPath(string gamePath)
    {
        Search.Text = gamePath;
        _pendingSelect = gamePath;
        if (_loading) return; // выберем после текущей загрузки
        _all.Clear();
        await LoadAsync();
    }

    private string? _pendingSelect;

    private void SelectPending()
    {
        if (_pendingSelect is null) return;
        _searchTimer.Stop();
        ApplyFilter();
        List.SelectedItem = (List.ItemsSource as IEnumerable<Row>)?.FirstOrDefault(r =>
            r.Path.Equals(_pendingSelect, StringComparison.OrdinalIgnoreCase));
        _pendingSelect = null;
    }

    private async Task LoadAsync()
    {
        _loading = true;
        Count.Text = L.T("Индексация контента…", "Indexing content…");
        List<ResolvedAsset>? items = null;
        await _s.RunAsync(L.T("Индексация контента", "Indexing content"), "content", (log, ct) =>
        {
            var idx = _s.GetIndex();
            var sw = Stopwatch.StartNew();
            items = idx.EnumerateAll(Extensions, ct);
            log(L.T($"Контент: {items.Count:N0} файлов за {sw.Elapsed.TotalSeconds:F1} с",
                $"Content: {items.Count:N0} files in {sw.Elapsed.TotalSeconds:F1} s"));
            return Task.CompletedTask;
        });
        _loading = false;
        if (items is null) return;
        _all = items.OrderBy(a => a.GamePath, StringComparer.OrdinalIgnoreCase).Select(a => new Row { Asset = a }).ToList();
        ApplyFilter();
        SelectPending();
    }

    private async void Reindex_Click(object sender, RoutedEventArgs e)
    {
        _s.InvalidateCaches();
        _all.Clear();
        await LoadAsync();
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) ApplyFilter();
    }

    private void ApplyFilter()
    {
        var q = Search.Text.Trim().Replace('\\', '/');
        var terms = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int type = TypeFilter.SelectedIndex, src = SourceFilter.SelectedIndex;
        var res = _all.Where(r =>
        {
            bool t = type switch
            {
                1 => r.Ext == ".vmt",
                2 => r.Ext == ".mdl",
                3 => r.Ext is ".wav" or ".mp3" or ".ogg",
                4 => r.Ext == ".pcf",
                _ => true,
            };
            bool s = src switch
            {
                1 => r.Asset.Source == AssetSource.Custom,
                2 => r.Asset.Source == AssetSource.BaseGame,
                3 => r.Asset.Source == AssetSource.WorkshopAddon,
                4 => r.Asset.Source == AssetSource.Mounted,
                _ => true,
            };
            return t && s && terms.All(term => r.Path.Contains(term, StringComparison.OrdinalIgnoreCase));
        }).ToList();
        List.ItemsSource = res.Take(MaxShown).ToList();
        Count.Text = res.Count > MaxShown
            ? L.T($"Найдено {res.Count:N0} — показаны первые {MaxShown:N0}, уточните поиск",
                $"Found {res.Count:N0} — showing the first {MaxShown:N0}, refine the search")
            : L.T($"Найдено {res.Count:N0} из {_all.Count:N0}", $"Found {res.Count:N0} of {_all.Count:N0}");
    }

    // ------------------------------------------------------------ превью

    private async void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (List.SelectedItem is not Row r) return;
        _sel = r;
        var idx = _s.GetIndex();
        PTitle.Text = r.Path;
        PSource.Text = r.Asset.Source switch
        {
            AssetSource.Custom => L.T("Свой файл: ", "Your file: ") + r.Asset.Location,
            AssetSource.BaseGame => L.T("Базовая игра: ", "Base game: ") + r.Asset.Location,
            AssetSource.WorkshopAddon => L.T("Аддон: ", "Addon: ") + (idx.AddonTitle(r.Asset.Location!) ?? r.Asset.Location),
            AssetSource.Mounted => L.T("Подключённая игра: ", "Mounted game: ") + r.Asset.Location,
            _ => "",
        };
        var (relText, relColor) = r.Asset.Source switch
        {
            AssetSource.Custom => (L.T("Будет упакован в карту при релизе.", "Will be packed into the map on release."), "#FF213021"),
            AssetSource.BaseGame => (L.T("Есть у всех игроков — упаковывать не нужно.", "Every player has it — no need to pack."), "#FF232B33"),
            AssetSource.WorkshopAddon => (L.T("У игроков без этого аддона его не будет: укажите аддон как Required Item или включите упаковку контента аддонов.",
                "Players without this addon won't have it: list the addon as a Required Item or enable packing addon content."), "#FF3A2F1A"),
            AssetSource.Mounted => (L.T("Из другой игры — у многих игроков его не будет (ERROR / розово-чёрная текстура).",
                "From another game — many players won't have it (ERROR / pink-black texture)."), "#FF3A1F1F"),
            _ => ("", "#FF232B33"),
        };
        PRelease.Visibility = relText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        PReleaseText.Text = relText;
        PRelease.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(relColor));
        PImageBox.Visibility = Visibility.Collapsed;
        PImage.Source = null;
        PImageInfo.Text = "";
        PText.Visibility = Visibility.Collapsed;
        bool sound = r.Ext is ".wav" or ".mp3" or ".ogg";
        PlayBtn.Visibility = StopBtn.Visibility = sound ? Visibility.Visible : Visibility.Collapsed;
        HlmvBtn.Visibility = r.Ext == ".mdl" ? Visibility.Visible : Visibility.Collapsed;
        Model3D.Visibility = r.Ext == ".mdl" ? Visibility.Visible : Visibility.Collapsed;
        Model3D.Clear();

        var path = r.Path;
        if (r.Ext == ".mdl") _ = Model3D.LoadAsync(idx, path);
        try
        {
            var (text, img, info) = await Task.Run(() => BuildPreview(path));
            if (_sel != r) return; // пользователь уже выбрал другой файл
            if (text is not null)
            {
                PText.Text = text;
                PText.Visibility = Visibility.Visible;
            }
            if (img is not null)
            {
                PImage.Source = img;
                PImageBox.Visibility = Visibility.Visible;
            }
            PImageInfo.Text = info ?? "";
        }
        catch (Exception ex)
        {
            AppLog.Debug("content", $"Превью {path}: {ex.Message}");
            PImageInfo.Text = L.T("Превью недоступно: ", "No preview: ") + ex.Message;
        }
    }

    /// <summary>Готовит превью в фоне: текст VMT/сведения о модели или звуке и картинку текстуры.</summary>
    private (string? text, BitmapSource? img, string? info) BuildPreview(string path)
    {
        var idx = _s.GetIndex();
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".vmt")
        {
            var bytes = idx.ReadBytes(path);
            if (bytes is null) return (L.T("Файл не прочитан", "Cannot read the file"), null, null);
            var text = Encoding.UTF8.GetString(bytes);
            var (img, info) = TextureFromVmt(idx, text);
            return (text.Trim(), img, info);
        }
        if (ext == ".mdl")
        {
            var bytes = idx.ReadBytes(path);
            if (bytes is null) return (L.T("Файл не прочитан", "Cannot read the file"), null, null);
            var mdl = MdlInfo.Read(bytes);
            var sb = new StringBuilder();
            sb.AppendLine(L.T($"Версия MDL: {mdl.Version}, размер {bytes.Length / 1024.0:F0} КБ", $"MDL version: {mdl.Version}, size {bytes.Length / 1024.0:F0} KB"));
            sb.AppendLine(L.T("Папки материалов ($cdmaterials):", "Material folders ($cdmaterials):"));
            foreach (var d in mdl.TextureDirs) sb.AppendLine("  " + d);
            sb.AppendLine(L.T("Материалы:", "Materials:"));
            foreach (var t in mdl.TextureNames)
            {
                var found = mdl.TextureDirs.Select(d => "materials/" + (d + t).Replace('\\', '/') + ".vmt")
                    .FirstOrDefault(c => idx.Resolve(c).Source != AssetSource.Missing);
                sb.AppendLine($"  {t}  {(found is null ? L.T("— НЕ НАЙДЕН", "— NOT FOUND") : "")}");
            }
            if (mdl.IncludeModels.Count > 0) sb.AppendLine(L.T("Включает: ", "Includes: ") + string.Join(", ", mdl.IncludeModels));
            return (sb.ToString(), null, null);
        }
        if (ext == ".wav")
        {
            var bytes = idx.ReadBytes(path);
            var info = bytes is null ? null : WavDecoder.ReadInfo(bytes);
            return (null, null, info is null ? "WAV" :
                L.T($"WAV {info.FormatName}, {info.SampleRate} Гц, каналов {info.Channels}, {info.Duration:F2} с",
                    $"WAV {info.FormatName}, {info.SampleRate} Hz, {info.Channels} ch, {info.Duration:F2} s"));
        }
        return (null, null, null);
    }

    private static (BitmapSource? img, string? info) TextureFromVmt(ContentIndex idx, string vmtText)
    {
        var root = KeyValues.Parse(vmtText);
        var shader = root.Children.FirstOrDefault(c => c.IsBlock);
        if (shader is null) return (null, null);
        if (shader.Name.Equals("patch", StringComparison.OrdinalIgnoreCase) && shader["include"] is { } inc &&
            idx.ReadBytes(inc) is { } incBytes)
            return TextureFromVmt(idx, Encoding.UTF8.GetString(incBytes));
        var tex = shader.Descendants().FirstOrDefault(n => !n.IsBlock &&
            (n.Name.Equals("$basetexture", StringComparison.OrdinalIgnoreCase) || n.Name.Equals("$hdrcompressedtexture", StringComparison.OrdinalIgnoreCase)
             || n.Name.Equals("$iris", StringComparison.OrdinalIgnoreCase)))?.Value;
        if (string.IsNullOrEmpty(tex)) return (null, L.T($"Шейдер {shader.Name}, без $basetexture", $"Shader {shader.Name}, no $basetexture"));
        var vtfPath = "materials/" + tex.Replace('\\', '/').TrimStart('/');
        if (!vtfPath.EndsWith(".vtf", StringComparison.OrdinalIgnoreCase)) vtfPath += ".vtf";
        var data = idx.ReadBytes(vtfPath);
        if (data is null) return (null, L.T("Текстура не найдена: ", "Texture not found: ") + vtfPath);
        var vtf = VtfImage.Decode(data, 512);
        var bmp = BitmapSource.Create(vtf.Width, vtf.Height, 96, 96, PixelFormats.Bgra32, null, vtf.Pixels, vtf.Width * 4);
        bmp.Freeze();
        return (bmp, $"{shader.Name} • {vtfPath} • {vtf.FullWidth}×{vtf.FullHeight} {vtf.Format}" +
                     (vtf.Frames > 1 ? L.T($", кадров {vtf.Frames}", $", {vtf.Frames} frames") : ""));
    }

    // ------------------------------------------------------------ действия

    private string? ExtractToTemp(Row r, bool withCompanions = false)
    {
        var idx = _s.GetIndex();
        var root = Path.Combine(Path.GetTempPath(), "sms_content");
        var dest = Path.Combine(root, r.Path);
        var data = idx.ReadBytes(r.Path);
        if (data is null) return null;
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.WriteAllBytes(dest, data);
        if (withCompanions)
            foreach (var ext in new[] { ".vvd", ".dx90.vtx", ".dx80.vtx", ".sw.vtx", ".phy", ".ani" })
            {
                var p = r.Path[..^4] + ext;
                if (idx.ReadBytes(p) is { } b) File.WriteAllBytes(Path.Combine(root, p), b);
            }
        return dest;
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_sel is null) return;
        var data = _s.GetIndex().ReadBytes(_sel.Path);
        if (data is null)
        {
            AppLog.Warn("audio", L.T("Файл не найден: ", "File not found: ") + _sel.Path);
            return;
        }
        AudioPreview.Play(_sel.Path, data);
    }

    private void Stop_Click(object sender, RoutedEventArgs e) => AudioPreview.Stop();

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (_sel is null) return;
        // Hammer ждёт материалы без materials/ и расширения, звуки — без sound/.
        var p = _sel.Path;
        var text = _sel.Ext switch
        {
            ".vmt" => p["materials/".Length..^4],
            ".wav" or ".mp3" or ".ogg" when p.StartsWith("sound/") => p["sound/".Length..],
            _ => p,
        };
        Clipboard.SetText(text);
        AppLog.Info("content", L.T("Скопировано: ", "Copied: ") + text);
    }

    private void Extract_Click(object sender, RoutedEventArgs e)
    {
        if (_sel is null) return;
        var dlg = new SaveFileDialog { FileName = Path.GetFileName(_sel.Path), Filter = L.T("Все файлы|*.*", "All files|*.*") };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        var data = _s.GetIndex().ReadBytes(_sel.Path);
        if (data is null) return;
        File.WriteAllBytes(dlg.FileName, data);
        AppLog.Info("content", L.T($"Извлечено: {_sel.Path} → {dlg.FileName}", $"Extracted: {_sel.Path} → {dlg.FileName}"));
    }

    private void Hlmv_Click(object sender, RoutedEventArgs e)
    {
        if (_sel is null || _s.Game is not { } g) return;
        var hlmv = new[] { Path.Combine(g.BinDir, "hlmvplusplus.exe"), Path.Combine(g.BinDir, "hlmv.exe"), Path.Combine(g.Root, "bin", "hlmv.exe") }
            .FirstOrDefault(File.Exists);
        if (hlmv is null) { MessageBox.Show(Window.GetWindow(this), L.T("HLMV не найден в папке игры.", "HLMV not found in the game folder.")); return; }
        var mdl = ExtractToTemp(_sel, withCompanions: true);
        if (mdl is null) return;
        AppLog.Info("content", $"HLMV: {mdl}");
        Process.Start(new ProcessStartInfo(hlmv, $"-game \"{g.GameDir}\" \"{mdl}\"")
        {
            WorkingDirectory = Path.GetDirectoryName(hlmv)!, UseShellExecute = false,
        });
    }
}

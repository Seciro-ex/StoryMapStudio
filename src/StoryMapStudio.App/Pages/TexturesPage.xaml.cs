using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Formats;
using StoryMapStudio.Core.Textures;

namespace StoryMapStudio.App;

public partial class TexturesPage : UserControl, IStudioPage
{
    private readonly Studio _s = Studio.Current;
    private Bgra? _image;
    private Bgra? _normal;
    private string _sourceName = "texture";
    private TextureResult? _last;

    public TexturesPage()
    {
        InitializeComponent();
        foreach (var sp in TextureMaker.SurfaceProps) Surface.Items.Add(sp);
        Surface.SelectedIndex = 0;
    }

    public void OnShown()
    {
        if (OutRoot.Text.Length == 0) OutRoot.Text = DefaultRoot();
        if (MatName.Text.Length == 0) MatName.Text = DefaultName();
        RefreshCreated();
    }

    private string MapName() => _s.CurrentMap is { } m ? SafeName(Path.GetFileNameWithoutExtension(m)) : "mymap";

    private string DefaultRoot() =>
        _s.Game is { } g ? Path.Combine(g.AddonsDir, "sms_" + MapName()) : Path.Combine(_s.Settings.LibraryDir, "textures");

    private string DefaultName() => $"{MapName()}/custom/{SafeName(_sourceName)}";

    private static string SafeName(string s)
    {
        var chars = s.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '_').ToArray();
        var r = new string(chars).Trim('_');
        return r.Length == 0 ? "texture" : r;
    }

    // ------------------------------------------------------------ загрузка картинок

    private static Bgra ToBgra(BitmapSource src)
    {
        var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        int w = conv.PixelWidth, h = conv.PixelHeight;
        var px = new byte[w * h * 4];
        conv.CopyPixels(px, w * 4, 0);
        return new Bgra(w, h, px);
    }

    private static BitmapSource ToBitmap(Bgra img)
    {
        var bmp = BitmapSource.Create(img.Width, img.Height, 96, 96, PixelFormats.Bgra32, null, img.Pixels, img.Width * 4);
        bmp.Freeze();
        return bmp;
    }

    private static BitmapSource LoadFile(string path)
    {
        using var fs = File.OpenRead(path);
        var frame = BitmapFrame.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }

    private void SetImage(BitmapSource src, string name)
    {
        _image = ToBgra(src);
        _sourceName = name;
        SrcImage.Source = src;
        DropHint.Visibility = Visibility.Collapsed;
        int w = Bgra.NearestPow2(_image.Width, MaxSizeValue()), h = Bgra.NearestPow2(_image.Height, MaxSizeValue());
        SrcInfo.Text = L.T($"{_image.Width}×{_image.Height}{(_image.HasAlpha() ? ", с прозрачностью" : "")} → будет {w}×{h}",
            $"{_image.Width}×{_image.Height}{(_image.HasAlpha() ? ", with transparency" : "")} → will be {w}×{h}");
        if (_image.HasAlpha() && Alpha.SelectedIndex == 0) Alpha.SelectedIndex = 1;
        MatName.Text = DefaultName();
        AppLog.Info("textures", L.T($"Изображение: {name} ({_image.Width}×{_image.Height})", $"Image: {name} ({_image.Width}×{_image.Height})"));
    }

    private int MaxSizeValue() => int.Parse(((ComboBoxItem)MaxSize.SelectedItem).Content.ToString()!);

    private const string ImageFilter = "PNG, JPG, BMP, GIF, TIFF|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff";

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = ImageFilter };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        TryLoad(dlg.FileName);
    }

    private void TryLoad(string file)
    {
        try { SetImage(LoadFile(file), Path.GetFileNameWithoutExtension(file)); }
        catch (Exception ex)
        {
            AppLog.Error("textures", L.T("Не удалось открыть картинку: ", "Cannot open the image: ") + ex.Message, ex);
            MessageBox.Show(Window.GetWindow(this), L.T("Не удалось открыть картинку. Поддерживаются PNG, JPG, BMP, GIF, TIFF (TGA и PSD — нет).",
                "Cannot open the image. PNG, JPG, BMP, GIF and TIFF are supported (TGA and PSD are not)."));
        }
    }

    private void Paste_Click(object sender, RoutedEventArgs e)
    {
        if (!Clipboard.ContainsImage())
        {
            MessageBox.Show(Window.GetWindow(this), L.T("В буфере обмена нет картинки.", "There is no image in the clipboard."));
            return;
        }
        SetImage(Clipboard.GetImage()!, "clipboard_" + DateTime.Now.ToString("HHmmss"));
    }

    private void DropZone_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void DropZone_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files) TryLoad(files[0]);
    }

    private void Normal_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = ImageFilter };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            _normal = ToBgra(LoadFile(dlg.FileName));
            NormalInfo.Text = L.T($"Карта нормалей: {Path.GetFileName(dlg.FileName)} ({_normal.Width}×{_normal.Height})",
                $"Normal map: {Path.GetFileName(dlg.FileName)} ({_normal.Width}×{_normal.Height})");
            NormalClearBtn.Visibility = Visibility.Visible;
        }
        catch (Exception ex) { MessageBox.Show(Window.GetWindow(this), ex.Message); }
    }

    private void NormalClear_Click(object sender, RoutedEventArgs e)
    {
        _normal = null;
        NormalInfo.Text = "";
        NormalClearBtn.Visibility = Visibility.Collapsed;
    }

    private void BrowseOut_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { InitialDirectory = _s.Game?.AddonsDir };
        if (dlg.ShowDialog(Window.GetWindow(this)) == true)
        {
            OutRoot.Text = dlg.FolderName;
            RefreshCreated();
        }
    }

    // ------------------------------------------------------------ создание

    private async void Create_Click(object sender, RoutedEventArgs e)
    {
        if (_image is null)
        {
            MessageBox.Show(Window.GetWindow(this), L.T("Сначала выберите картинку.", "Choose an image first."));
            return;
        }
        string name;
        try { name = TextureMaker.Validate(MatName.Text); }
        catch (FormatException ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message);
            return;
        }
        var root = OutRoot.Text.Trim();
        if (root.Length == 0) root = OutRoot.Text = DefaultRoot();
        var target = Path.Combine(root, "materials", name.Replace('/', Path.DirectorySeparatorChar) + ".vmt");
        if (File.Exists(target) && MessageBox.Show(Window.GetWindow(this),
                L.T($"Материал {name} уже есть. Заменить?", $"Material {name} already exists. Replace it?"),
                L.T("Текстуры", "Textures"), MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;

        var o = new TextureOptions
        {
            Name = name, Image = _image, NormalMap = _normal, OutputRoot = root,
            Kind = (MaterialKind)Kind.SelectedIndex, Alpha = (AlphaMode)Alpha.SelectedIndex,
            SurfaceProp = Surface.SelectedItem?.ToString() ?? "default", MaxSize = MaxSizeValue(),
            Uncompressed = Uncompressed.IsChecked == true, Clamp = Clamp.IsChecked == true,
        };
        TextureResult? res = null;
        Bgra? back = null;
        await _s.RunAsync(L.T("Создание текстуры", "Creating texture"), "textures", (log, ct) =>
        {
            res = TextureMaker.Create(o);
            var img = VtfImage.Decode(File.ReadAllBytes(res.VtfPath), 1024);
            back = new Bgra(img.Width, img.Height, img.Pixels);
            return Task.CompletedTask;
        });
        if (res is null || back is null) return;
        _last = res;
        _s.InvalidateCaches(); // новый файл должен появиться в индексе контента
        ResultImage.Source = ToBitmap(back);
        ResultHint.Visibility = Visibility.Collapsed;
        ResultInfo.Text = L.T($"{res.HammerName} • {res.Width}×{res.Height} {res.Format} • {res.Bytes / 1024.0:F0} КБ",
            $"{res.HammerName} • {res.Width}×{res.Height} {res.Format} • {res.Bytes / 1024.0:F0} KB");
        VmtText.Text = File.ReadAllText(res.VmtPath);
        VmtText.Visibility = Visibility.Visible;
        ResultButtons.IsEnabled = true;
        Clipboard.SetText(res.HammerName);
        AppLog.Info("textures", L.T($"Имя для Hammer скопировано: {res.HammerName}", $"Hammer name copied: {res.HammerName}"));
        RefreshCreated();
    }

    private void RefreshCreated()
    {
        Created.Items.Clear();
        var dir = Path.Combine(OutRoot.Text.Trim(), "materials");
        if (OutRoot.Text.Trim().Length == 0 || !Directory.Exists(dir)) return;
        foreach (var vmt in Directory.EnumerateFiles(dir, "*.vmt", SearchOption.AllDirectories).OrderBy(f => f))
            Created.Items.Add(Path.GetRelativePath(dir, vmt)[..^4].Replace('\\', '/'));
    }

    private void Created_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Created.SelectedItem is not string name) return;
        var vtf = Path.Combine(OutRoot.Text.Trim(), "materials", name.Replace('/', Path.DirectorySeparatorChar) + ".vtf");
        var vmt = Path.ChangeExtension(vtf, ".vmt");
        try
        {
            if (File.Exists(vtf))
            {
                var img = VtfImage.Decode(File.ReadAllBytes(vtf), 1024);
                ResultImage.Source = ToBitmap(new Bgra(img.Width, img.Height, img.Pixels));
                ResultHint.Visibility = Visibility.Collapsed;
                ResultInfo.Text = $"{name} • {img.FullWidth}×{img.FullHeight} {img.Format}";
            }
            VmtText.Text = File.Exists(vmt) ? File.ReadAllText(vmt) : "";
            VmtText.Visibility = Visibility.Visible;
            _last = new TextureResult(vmt, vtf, null, 0, 0, VtfFormat.DXT1, 0, name);
            ResultButtons.IsEnabled = true;
        }
        catch (Exception ex) { ResultInfo.Text = ex.Message; }
    }

    private void CopyName_Click(object sender, RoutedEventArgs e)
    {
        if (_last is null) return;
        Clipboard.SetText(_last.HammerName);
        AppLog.Info("textures", L.T("Скопировано: ", "Copied: ") + _last.HammerName);
    }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (_last is not null) Studio.OpenInExplorer(_last.VmtPath);
    }

    private void OpenContent_Click(object sender, RoutedEventArgs e)
    {
        if (_last is null || Window.GetWindow(this) is not MainWindow w) return;
        w.Show("NavContent");
        if (w.CurrentPage is ContentPage cp) cp.ShowPath("materials/" + _last.HammerName + ".vmt");
    }
}

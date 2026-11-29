using System.IO;
using System.Windows;
using System.Windows.Controls;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Release;

namespace StoryMapStudio.App;

public partial class ReleasePage : UserControl, IStudioPage
{
    private readonly Studio _s = Studio.Current;
    private string? _lastDir;

    public ReleasePage() => InitializeComponent();

    public void OnShown()
    {
        var m = _s.CurrentMap;
        bool isBsp = m?.EndsWith(".bsp", StringComparison.OrdinalIgnoreCase) == true;
        CompileGroup.IsEnabled = !isBsp;
        Subtitle.Text = m is null
            ? L.T("Выберите карту вверху окна.", "Choose a map at the top of the window.")
            : isBsp ? Path.GetFileName(m) + L.T(" — готовый BSP: компиляция пропускается, только кубмапы, упаковка и аддон.", " — compiled BSP: compiling is skipped, only cubemaps, packing and the addon.")
                    : Path.GetFileName(m) + L.T(" — компиляция, кубмапы, упаковка контента, копия в игру и аддон .gma.", " — compile, cubemaps, content packing, copy to the game and a .gma addon.");
        if (m is not null && AddonTitle.Text.Length == 0) AddonTitle.Text = Path.GetFileNameWithoutExtension(m);
        RunBtn.IsEnabled = m is not null;
    }

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        if (_s.CurrentMap is not { } input) return;
        bool isBsp = input.EndsWith(".bsp", StringComparison.OrdinalIgnoreCase);
        var target = IntoGma.IsChecked == true ? AssetTarget.Gma : AssetTarget.Bsp;
        var o = new ReleaseOptions
        {
            InputPath = input,
            Profile = isBsp || None.IsChecked == true ? CompileProfile.None
                : Fast.IsChecked == true ? CompileProfile.Fast : Final.IsChecked == true ? CompileProfile.Final : CompileProfile.Normal,
            BuildCubemaps = Cubemaps.IsChecked == true,
            PackAssets = Pack.IsChecked == true, AssetTarget = target,
            IncludeMountedContent = Mounted.IsChecked == true, IncludeWorkshopAddonContent = Addons.IsChecked == true,
            FailOnMissing = FailMissing.IsChecked == true, CopyToGame = Install.IsChecked == true,
            MakeGma = Gma.IsChecked == true || (Pack.IsChecked == true && target == AssetTarget.Gma),
            AddonTitle = string.IsNullOrWhiteSpace(AddonTitle.Text) ? null : AddonTitle.Text.Trim(),
            AddonTags = new[] { (AddonTag.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "scenic" },
        };
        ReleaseResult? res = null;
        await _s.RunAsync(L.T("Сборка релиза", "Building release"), "release", async (log, ct) =>
            res = await new ReleasePipeline(_s.Settings, _s.RequireGame(), log).RunAsync(o, ct));
        if (res is null) return;
        _lastDir = Path.GetDirectoryName(res.BspPath);
        ResultPanel.Visibility = Visibility.Visible;
        ResultText.Text = L.T($"Карта: {res.BspPath}\nУпаковано файлов: {res.PackedFiles}", $"Map: {res.BspPath}\nPacked files: {res.PackedFiles}") +
                          (res.GmaPath is null ? "" : L.T("\nАддон: ", "\nAddon: ") + res.GmaPath) +
                          (res.Warnings.Count == 0 ? L.T("\n\nЗамечаний нет.", "\n\nNo remarks.")
                              : L.T("\n\nВнимание:\n• ", "\n\nAttention:\n• ") + string.Join("\n• ", res.Warnings));
    }

    private async void CubemapsOnly_Click(object sender, RoutedEventArgs e)
    {
        if (_s.CurrentBsp is not { } bsp)
        {
            MessageBox.Show(Window.GetWindow(this), L.T("Нет скомпилированного BSP для текущей карты.", "The current map has no compiled BSP."));
            return;
        }
        await _s.RunAsync(L.T("Сборка кубмапов", "Building cubemaps"), "cubemaps", async (log, ct) =>
            await new CubemapBuilder(_s.RequireGame(), log).BuildAsync(bsp, ct));
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var dir = _lastDir ?? (_s.CurrentMap is { } m
            ? Path.Combine(_s.Settings.LibraryDir, "releases", Path.GetFileNameWithoutExtension(m))
            : Path.Combine(_s.Settings.LibraryDir, "releases"));
        Studio.OpenInExplorer(dir);
    }
}

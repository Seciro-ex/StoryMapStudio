using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Decompile;

namespace StoryMapStudio.App;

public partial class DecompilePage : UserControl, IStudioPage
{
    private static readonly Studio S = Studio.Current;

    public DecompilePage() => InitializeComponent();

    public void OnShown()
    {
        if (Bsp.Text.Length == 0 && S.CurrentBsp is { } b) Bsp.Text = b;
    }

    private static string DefaultOut(string bsp) =>
        Path.Combine(S.Settings.LibraryDir, "decompiled", Path.GetFileNameWithoutExtension(bsp));

    private void Bsp_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (Bsp.Text.EndsWith(".bsp", StringComparison.OrdinalIgnoreCase)) Out.Text = DefaultOut(Bsp.Text.Trim());
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = L.T("Карты Source (*.bsp)|*.bsp", "Source maps (*.bsp)|*.bsp"), InitialDirectory = S.Game?.MapsDir };
        if (dlg.ShowDialog() == true) Bsp.Text = dlg.FileName;
    }

    private void BrowseOut_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog();
        if (dlg.ShowDialog() == true) Out.Text = dlg.FolderName;
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e) => Studio.OpenInExplorer(Out.Text.Trim());

    private async void Run_Click(object sender, RoutedEventArgs e)
    {
        var bsp = Bsp.Text.Trim();
        if (!File.Exists(bsp)) { MessageBox.Show(Window.GetWindow(this), L.T("Выберите файл .bsp", "Choose a .bsp file")); return; }
        await Run(new DecompileOptions
        {
            BspPath = bsp, OutputDir = Out.Text.Trim(),
            MakeVmf = Vmf.IsChecked == true, ExtractPakfile = Pak.IsChecked == true, SkipCubemapPatches = SkipCube.IsChecked == true,
            DecompileModels = Models.IsChecked == true, MountForHammer = Mount.IsChecked == true, WriteDependencyReport = Report.IsChecked == true,
        });
    }

    private static async Task Run(DecompileOptions o)
    {
        DecompileResult? res = null;
        await S.RunAsync(L.T("Декомпиляция", "Decompiling"), "decompile", async (log, ct) =>
            res = await new MapDecompiler(S.Settings, S.RequireGame(), log).RunAsync(o, ct));
        if (res?.VmfPath is { } vmf) S.CurrentMap = vmf;
    }

    /// <summary>Декомпиляция с настройками по умолчанию и переход к карте (для страницы скачивания).</summary>
    public static Task DecompileAndOpen(string bsp) =>
        Run(new DecompileOptions { BspPath = bsp, OutputDir = DefaultOut(bsp) });
}

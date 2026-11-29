using Microsoft.Win32;
using StoryMapStudio.Core.Formats;

namespace StoryMapStudio.Core.Game;

/// <summary>Установка Garry's Mod: пути к игре, инструментам компиляции и Workshop.</summary>
public sealed class GameInstall
{
    public const int AppId = 4000;

    /// <summary>...\steamapps\common\GarrysMod</summary>
    public string Root { get; }
    /// <summary>...\GarrysMod\garrysmod (папка с gameinfo.txt)</summary>
    public string GameDir => Path.Combine(Root, "garrysmod");
    public string MapsDir => Path.Combine(GameDir, "maps");
    public string AddonsDir => Path.Combine(GameDir, "addons");
    /// <summary>Папка с vbsp/vvis/vrad: bin\win64 у 64-битной ветки, иначе bin.</summary>
    public string BinDir { get; }

    public string Vbsp => Path.Combine(BinDir, "vbsp.exe");
    public string Vvis => Path.Combine(BinDir, "vvis.exe");
    public string Vrad => Path.Combine(BinDir, "vrad.exe");
    public string BspZip => Path.Combine(BinDir, "bspzip.exe");
    public string Gmad => Path.Combine(BinDir, "gmad.exe");

    /// <summary>Hammer++ если установлен, иначе обычный Hammer.</summary>
    public string? Hammer
    {
        get
        {
            foreach (var dir in new[] { Path.Combine(Root, "bin", "win64"), Path.Combine(Root, "bin") })
                foreach (var exe in new[] { "hammerplusplus.exe", "hammer.exe" })
                {
                    var p = Path.Combine(dir, exe);
                    if (File.Exists(p)) return p;
                }
            return null;
        }
    }

    /// <summary>Папка, куда клиент Steam скачивает подписки Workshop этой игры.</summary>
    public string WorkshopContentDir =>
        Path.GetFullPath(Path.Combine(Root, "..", "..", "workshop", "content", AppId.ToString()));

    public GameInstall(string root)
    {
        Root = Path.GetFullPath(root);
        var win64 = Path.Combine(Root, "bin", "win64");
        BinDir = File.Exists(Path.Combine(win64, "vbsp.exe")) ? win64 : Path.Combine(Root, "bin");
    }

    public bool IsValid => File.Exists(Path.Combine(GameDir, "gameinfo.txt"));

    /// <summary>VPK-архивы базового контента игры: их содержимое есть у всех игроков, упаковывать не нужно.</summary>
    public IEnumerable<string> BaseVpks()
    {
        foreach (var dir in new[] { GameDir, Path.Combine(Root, "sourceengine") })
            if (Directory.Exists(dir))
                foreach (var f in Directory.EnumerateFiles(dir, "*_dir.vpk"))
                    yield return f;
    }

    public static string? FindSteam()
    {
        if (OperatingSystem.IsWindows()) try
        {
            var p = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) return Path.GetFullPath(p);
        }
        catch { /* не Windows или нет доступа к реестру */ }
        var def = @"C:\Program Files (x86)\Steam";
        return Directory.Exists(def) ? def : null;
    }

    public static IEnumerable<string> SteamLibraries(string steamRoot)
    {
        yield return steamRoot;
        var vdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf)) yield break;
        KvNode root;
        try { root = KeyValues.ParseFile(vdf); }
        catch { yield break; }
        var folders = root.Block("libraryfolders");
        if (folders is null) yield break;
        foreach (var lib in folders.Children)
        {
            var path = lib.IsBlock ? lib["path"] : lib.Value; // новый и старый формат
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path) &&
                !Path.GetFullPath(path).Equals(Path.GetFullPath(steamRoot), StringComparison.OrdinalIgnoreCase))
                yield return path;
        }
    }

    public static GameInstall? Detect()
    {
        var steam = FindSteam();
        if (steam is null) return null;
        foreach (var lib in SteamLibraries(steam))
        {
            var gi = new GameInstall(Path.Combine(lib, "steamapps", "common", "GarrysMod"));
            if (gi.IsValid) return gi;
        }
        return null;
    }
}

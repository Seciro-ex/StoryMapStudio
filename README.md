# Story Map Studio

A companion studio for Hammer / Hammer++ built for **story maps in Garry's Mod**.
You edit the map in Hammer — the studio handles everything around it: other people's maps, logic,
ready-made scenes and dialogues, textures, checks and the release build.

Dark, game-engine-style interface: navigation on the left, the current map at the top, a console at the bottom.
The UI is available in **English and Russian**.

## Download

Grab the latest `StoryMapStudio-<version>-win-x64.zip` from the
[Releases](https://github.com/Seciro-ex/StoryMapStudio/releases) page, unzip it and run `StoryMapStudio.exe`.
.NET is bundled — nothing else to install.

**Requirements:** Windows 10/11 x64 and an installed Garry's Mod. A setup wizard opens on the first start.

## Features

**Map**

| Page | What it does |
|---|---|
| **Logic** | A graph of Output → Input connections and name references (parentname, filtername, target, TemplateNN…) from a VMF or BSP. Validated against the game FGD: missing targets, typos in inputs and outputs, relays nothing calls, zero-delay loops. Entity inspector, search, entity ID for Hammer (Ctrl+Shift+G). |
| **Simulation** | A timeline of what fires and when after "map loaded", "player enters a trigger", "button pressed" or any custom input — with delays, Times, Enable/Disable, Kill, AddOutput, counters, branches and timers. No need to start the game. |
| **Scenes & script** | Templates: cutscene, code door, light switch, level change, timed event — inserted into the VMF or saved as a prefab. Script: a table of lines (pause, speaker, text, sound, duration, colour) → timed `game_text` + `ambient_generic`; CSV import/export for Excel, duration from WAV, playback, sound checks. Stored in `<map>.story.json`. |
| **Content** | Every material, model and sound from the game, your folders, addons and mounted games: search, texture preview (VTF: DXT1/3/5, RGBA…), **3D model preview** with textures, sound playback (own WAV decoder incl. ADPCM), "will players have it", path for Hammer, extraction, open in HLMV. |
| **Textures** | Your own texture from an image (file, drag & drop, clipboard): VTF with DXT1/DXT5 compression and mipmaps + VMT (brushes, models, decals, unlit; transparency, `$surfaceprop`, normal map). Saved into an addon folder — Hammer sees it right away and the release packs it. |
| **Versions** | VMF snapshots before every compile, insertion and restore (the last 60, in `.versions`). Diff: added / removed / changed entities, keys, connections, brushes. Restore. |

**Build**

| Page | What it does |
|---|---|
| **Checks** | Engine limits (brushes, planes, texdata, overlays, entity data…), vis and lighting, cubemaps, spawn points, the 32 switchable light groups, info_node, leaks, logic, missing and unpacked content, capital letters for Linux servers, content from mounted games and addons. |
| **Release** | vbsp → vvis → vrad → **cubemaps in the game** (`-buildcubemaps`, LDR and HDR) → dependency collection → packing into the BSP (bspzip) or a .gma → verification → copy to `garrysmod/maps` → addon (gmad). |
| **Map series** | Several maps of one story: trigger_changelevel / info_landmark checks, building all maps and one shared .gma addon. |
| **Cleanup** | Unused materials, models and sounds in your project folders; move them to `_unused` or the Recycle Bin. |

The **▶ Test** button at the top: a fast compile (if the VMF is newer than the BSP), GMod starts windowed with the map,
and the game console is streamed into the studio console.

**Import**

| Page | What it does |
|---|---|
| **Download map** | A Workshop link, an ID or a direct .bsp/.zip/.gma link: Steam subscriptions → direct download (legacy LZMA) → SteamCMD. |
| **Decompile** | BSP → VMF (BSPSource), embedded content, model sources (Crowbar), mounting content for Hammer, dependency report. |

## First start and user guide

On the first start a setup wizard asks for the language, finds Garry's Mod, adds the external tools and sets up folders.
It can be reopened from **Settings**. The **User guide** page explains the whole workflow.

## External tools

| Tool | Needed for | Where to get it |
|---|---|---|
| **BSPSource** | BSP → VMF decompiling | [ata4/bspsrc releases](https://github.com/ata4/bspsrc/releases) — `bspsrc-windows.zip`, choose `bspsrc.bat` (no Java needed) |
| **Crowbar CLI** (optional) | Model sources (QC/SMD) | [UltraTechX/Crowbar-Command-Line](https://github.com/UltraTechX/Crowbar-Command-Line) — `CrowbarCommandLineDecomp.exe` (the windowed `Crowbar.exe` will not work) |
| **SteamCMD** (optional) | Workshop items you are not subscribed to | The **Install** button downloads the official build from Valve |

When added, a tool is copied together with its folder into `%LOCALAPPDATA%\StoryMapStudio\tools\<tool>`;
afterwards you can keep the original or move it to the Recycle Bin. From shared folders (Downloads, Desktop)
only the file itself is copied, and system files are never offered for deletion.

vbsp, vvis, vrad, bspzip, gmad, the FGD, HLMV and Hammer++ are taken from the Garry's Mod folder automatically.

## Console and logs

- The console at the bottom: message / warning / error filters with counters, search, collapsing of repeats,
  **Verbose** for debug lines; click a line for the full text and stack trace.
- Every session writes a full log to `%LOCALAPPDATA%\StoryMapStudio\logs\` (the last 30 sessions);
  operations also write a log next to their result (`release.log`, `decompile.log`).
- **Logs** opens a viewer inside the program. If the program was started by another packaged (MSIX) app,
  Windows redirects AppData and Explorer cannot see the folder — the built-in viewer still works.

## Building from source

Requires the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0).

```powershell
git clone https://github.com/Seciro-ex/StoryMapStudio.git
cd StoryMapStudio
dotnet run --project src/StoryMapStudio.App
```

The UI uses the WPF .NET 9 Fluent theme (`ThemeMode="Dark"`) with a blue accent.

### Making a release

```powershell
powershell -ExecutionPolicy Bypass -File scripts\publish.ps1
```

This produces `dist\StoryMapStudio-<version>-win-x64.zip` with a single self-contained `StoryMapStudio.exe` (~55 MB).
With `-FrameworkDependent` the archive is ~2 MB, but the user needs the .NET 9 Desktop Runtime.

GitHub Actions ([`.github/workflows/build.yml`](.github/workflows/build.yml)) builds every push; pushing a tag like
`v0.6.0` builds the zip and attaches it to a GitHub Release automatically:

```powershell
git tag v0.6.0
git push origin v0.6.0
```

The version lives in `src/StoryMapStudio.App/StoryMapStudio.App.csproj` (`<Version>`).

### Command line

The app accepts a map to open plus debugging switches:

```
StoryMapStudio.exe map.vmf [--page Logic|Simulator|Scenes|Content|Versions|Textures|Checks|Release|Series|Unused|Workshop|Decompile|Guide|Settings]
                           [--tab N] [--select path|name] [--lang ru|en] [--snapshot out.png] [--wizard N out.png] [--switch-lang en|ru]
```

`--snapshot` saves a screenshot of the window and exits (for UI testing).

The console tool `src/StoryMapStudio.Cli` exposes the core: `info`, `deps`, `pak`, `decompile`, `release`, `logic`, `checks`,
`simulate`, `unused`, `series`, `vtf`, `model`, `mktex`, `wavscan`, `importtool`, `extract`, `template`, `insert`, `diff`,
`gma`, `unlzma`, `workshop`; `-v` for verbose output.

### Translations

Strings are written as pairs right in the code: `L.T("Русский", "English")` in C# and `{l:T 'Русский', 'English'}` in XAML
(`src/StoryMapStudio.Core/L.cs`, `src/StoryMapStudio.App/Loc.cs`). Adding a language means adding one more parameter.

## Project layout

| Path | Contents |
|---|---|
| `Core/Formats` | KeyValues (VMF/VMT), BSP, GMA, VPK, MDL + model geometry, VTF (read and write with DXT), WAV, FGD, LZMA |
| `Core/Assets` | Content index, dependency collector, unused content finder |
| `Core/Logic` | Logic graph, checks, layout, simulator |
| `Core/Scenes` | Scene templates, dialogue script, writing entities into a VMF |
| `Core/Checks` | Pre-release checks |
| `Core/Release` | Compiling, cubemaps, packing, test run |
| `Core/Series` | Map series |
| `Core/Textures` | Texture creation |
| `Core/Versions` | VMF snapshots and diff |
| `Core/Decompile`, `Core/Workshop` | Decompiling, Workshop download |
| `Core/Tools` | Process runner, copying tools into the program folder |
| `Core/AppLog.cs` | Logging |
| `App` | Shell (`MainWindow`, `Studio` — shared state), console, log viewer, setup wizard, pages in `Pages/`, theme in `Theme.xaml` |

## License

MIT — see [LICENSE](LICENSE). Garry's Mod, Hammer, Source and related tools belong to their owners
(Facepunch Studios, Valve); BSPSource and Crowbar are distributed separately by their authors.

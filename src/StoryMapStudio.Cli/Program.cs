using System.Text;
using StoryMapStudio.Core;
using StoryMapStudio.Core.Assets;
using StoryMapStudio.Core.Decompile;
using StoryMapStudio.Core.Formats;
using StoryMapStudio.Core.Game;
using StoryMapStudio.Core.Release;
using StoryMapStudio.Core.Workshop;

Console.OutputEncoding = Encoding.UTF8;
bool verbose = args.Contains("-v");
args = args.Where(a => a != "-v").ToArray();
AppLog.Init("cli");
AppLog.Written += e =>
{
    if (e.Level == LogLevel.Debug && !verbose) return;
    var text = e.Level switch { LogLevel.Info => e.Message, LogLevel.Warn => "! " + e.Message, _ => e.Format() };
    (e.Level >= LogLevel.Warn ? Console.Error : Console.Out).WriteLine(text);
};
var Log = AppLog.For("cli");

if (args.Length == 0)
{
    Console.WriteLine("""
        Story Map Studio — консольные команды
          info <map.bsp>                     сведения о карте
          deps <map.bsp>                     отчёт о зависимостях
          pak <map.bsp> <папка>              распаковать pakfile
          decompile <map.bsp> [папка] [--no-vmf] [--models] [--mount]
          release <map.vmf|map.bsp> [fast|normal|final|none] [gma] [assets-in-gma] [--install] [--out папка]
          logic <map.vmf|map.bsp>            проверка логики (Output → Input)
          gma <addon.gma> <папка>            распаковать .gma
          -v                                 подробный вывод (отладочные строки)
          unlzma <in> <out>                  распаковать LZMA (legacy .bin из Workshop)
          workshop <ссылка|id>               скачать карту из Workshop
        """);
    return 0;
}

var settings = AppSettings.Load();
GameInstall Game()
{
    var g = settings.GmodRoot is { } r ? new GameInstall(r) : GameInstall.Detect();
    if (g is null || !g.IsValid) throw new Exception("Garry's Mod не найден — укажите путь в настройках приложения.");
    return g;
}

try
{
    switch (args[0])
    {
        case "info":
        {
            var bsp = BspFile.Open(args[1]);
            Log($"VBSP v{bsp.Version}, ревизия {bsp.MapRevision}");
            var ents = bsp.ReadEntities();
            Log($"Сущностей: {ents.Count}");
            foreach (var g in ents.GroupBy(e => e["classname"]).OrderByDescending(g => g.Count()).Take(15))
                Log($"  {g.Key,-30} {g.Count()}");
            Log($"Материалов геометрии: {bsp.ReadTexdataStrings().Count}");
            Log($"Моделей prop_static: {bsp.ReadStaticPropModels().Count}");
            Log($"Файлов в pakfile: {bsp.ListPakfile().Count}");
            break;
        }
        case "deps":
        {
            var game = Game();
            var idx = ContentIndex.Build(game, settings.ExtraContentDirs, Log);
            var report = new DependencyCollector(idx, Log).Collect(BspFile.Open(args[1]));
            Console.WriteLine(report.ToText(idx));
            break;
        }
        case "pak":
            Log($"Распаковано файлов: {BspFile.Open(args[1]).ExtractPakfile(args[2], Log)}");
            break;
        case "decompile":
        {
            var opts = new DecompileOptions
            {
                BspPath = args[1],
                OutputDir = args.Length > 2 && !args[2].StartsWith("--") ? args[2] : Path.Combine(settings.LibraryDir,
                    "decompiled", Path.GetFileNameWithoutExtension(args[1])),
                MakeVmf = !args.Contains("--no-vmf"),
                DecompileModels = args.Contains("--models"),
                MountForHammer = args.Contains("--mount"),
            };
            await new MapDecompiler(settings, Game(), Log).RunAsync(opts);
            break;
        }
        case "release":
        {
            var input = args[1];
            var profile = args.Length > 2 && Enum.TryParse<CompileProfile>(args[2], true, out var pr) ? pr : CompileProfile.Normal;
            int outIdx = Array.IndexOf(args, "--out");
            var opts = new ReleaseOptions
            {
                InputPath = input,
                Profile = input.EndsWith(".bsp", StringComparison.OrdinalIgnoreCase) ? CompileProfile.None : profile,
                MakeGma = args.Contains("gma"),
                AssetTarget = args.Contains("assets-in-gma") ? AssetTarget.Gma : AssetTarget.Bsp,
                CopyToGame = args.Contains("--install"),
                OutputDir = outIdx > 0 ? args[outIdx + 1] : null,
            };
            await new ReleasePipeline(settings, Game(), Log).RunAsync(opts);
            break;
        }
        case "logic":
        {
            var fgd = GameInstall.Detect() is { } gi ? FgdFile.LoadForGame(gi) : null;
            if (fgd is not null) Log($"FGD: {fgd.Classes.Count} классов из {fgd.LoadedFiles.Count} файлов");
            var graph = StoryMapStudio.Core.Logic.LogicGraph.FromFile(args[1], fgd);
            var nodes = graph.Entities.Where(e => e.HasLinks && e.Kind != StoryMapStudio.Core.Logic.NodeKind.Special).ToList();
            var layout = StoryMapStudio.Core.Logic.LogicLayout.Compute(nodes, withRefs: true);
            Log($"Раскладка: {nodes.Count} узлов, {layout.Width:F0}×{layout.Height:F0}");
            Console.WriteLine(graph.ReportText());
            break;
        }
        case "checks":
        {
            var p = args[1];
            var vmf = p.EndsWith(".vmf", StringComparison.OrdinalIgnoreCase) ? p : null;
            var bsp = vmf is null ? p : Path.ChangeExtension(p, ".bsp");
            var rep = new StoryMapStudio.Core.Checks.PreReleaseChecker(settings, Game()).Run(vmf, File.Exists(bsp) ? bsp : null);
            Console.WriteLine(rep.ToText());
            break;
        }
        case "vtf":
        {
            // vtf <файл.vtf | путь в игре materials/...vtf>
            byte[] data;
            if (File.Exists(args[1])) data = File.ReadAllBytes(args[1]);
            else
            {
                var idx = ContentIndex.Build(Game(), settings.ExtraContentDirs, indexWorkshopAddons: false);
                data = idx.ReadBytes(args[1]) ?? throw new FileNotFoundException(args[1]);
            }
            var img = VtfImage.Decode(data);
            double r = 0, g = 0, b = 0;
            for (int i = 0; i < img.Pixels.Length; i += 4) { b += img.Pixels[i]; g += img.Pixels[i + 1]; r += img.Pixels[i + 2]; }
            int n = img.Pixels.Length / 4;
            Log($"VTF {img.Version} {img.Format} {img.FullWidth}×{img.FullHeight}, превью {img.Width}×{img.Height}, кадров {img.Frames}; " +
                $"средний цвет {r / n:F0} {g / n:F0} {b / n:F0}");
            if (args.Length > 2)
            {
                // PPM — простейший формат для проверки глазами.
                using var fs = File.Create(args[2]);
                var head = Encoding.ASCII.GetBytes($"P6\n{img.Width} {img.Height}\n255\n");
                fs.Write(head);
                for (int i = 0; i < img.Pixels.Length; i += 4) { fs.WriteByte(img.Pixels[i + 2]); fs.WriteByte(img.Pixels[i + 1]); fs.WriteByte(img.Pixels[i]); }
            }
            break;
        }
        case "insert":
        {
            // insert <map.vmf> <id шаблона> [x y z]
            var t = StoryMapStudio.Core.Scenes.SceneTemplates.All.First(x => x.Id == args[2]);
            var o = args.Length > 5 ? StoryMapStudio.Core.Scenes.Vec3.Parse($"{args[3]} {args[4]} {args[5]}") : new(0, 0, 0);
            var ents = t.Build(t.Id, o, t.Params.ToDictionary(p => p.Key, p => p.Default));
            StoryMapStudio.Core.Scenes.VmfBuilder.InsertIntoVmf(args[1], ents, t.Title);
            foreach (var v in StoryMapStudio.Core.Versions.VmfVersions.List(args[1]).Take(3)) Log("версия: " + v);
            break;
        }
        case "model":
        {
            var idx = ContentIndex.Build(Game(), settings.ExtraContentDirs);
            foreach (var path in args.Skip(1))
            {
                try
                {
                    var g = ModelGeometry.Load(idx, path);
                    Log($"{path}: мешей {g.Meshes.Count}, треугольников {g.Triangles}, вершин {g.Vertices}, " +
                        $"размер {g.Max.x - g.Min.x:F0}×{g.Max.y - g.Min.y:F0}×{g.Max.z - g.Min.z:F0}");
                    foreach (var m in g.Meshes) Log($"   {m.Material} {(m.MaterialFound ? "" : "(не найден)")} — {m.Indices.Count / 3} треуг.");
                }
                catch (Exception e) { Log($"! {path}: {e.Message}"); }
            }
            break;
        }
        case "mktex":
        {
            // mktex <картинка.ppm|вход.vtf> <имя материала> <папка-корень>: проверка записи VTF без WPF —
            // берём существующий VTF игры как источник пикселей.
            var idx = ContentIndex.Build(Game(), settings.ExtraContentDirs, indexWorkshopAddons: false);
            var src = VtfImage.Decode(idx.ReadBytes(args[1]) ?? File.ReadAllBytes(args[1]), 4096);
            var res = StoryMapStudio.Core.Textures.TextureMaker.Create(new StoryMapStudio.Core.Textures.TextureOptions
            {
                Name = args[2], Image = new Bgra(src.Width, src.Height, src.Pixels), OutputRoot = args[3],
                Alpha = args.Contains("alpha") ? StoryMapStudio.Core.Textures.AlphaMode.Translucent : StoryMapStudio.Core.Textures.AlphaMode.None,
            });
            var back = VtfImage.Decode(File.ReadAllBytes(res.VtfPath), 4096);
            double err = 0;
            var orig = new Bgra(src.Width, src.Height, src.Pixels).Resize(back.Width, back.Height);
            for (int i = 0; i < back.Pixels.Length; i++) err += Math.Abs(back.Pixels[i] - orig.Pixels[i]);
            Log($"Обратное чтение: {back.Format} {back.FullWidth}×{back.FullHeight}, средняя ошибка {err / back.Pixels.Length:F2} из 255");
            Console.WriteLine(File.ReadAllText(res.VmtPath));
            break;
        }
        case "wavscan":
        {
            // wavscan [N] — проверить декодер WAV на первых N звуках игры каждого формата.
            int limit = args.Length > 1 ? int.Parse(args[1]) : 4000;
            var idx = ContentIndex.Build(Game(), settings.ExtraContentDirs, indexWorkshopAddons: false);
            var wavs = idx.EnumerateAll(new HashSet<string> { ".wav" }).Take(limit).ToList();
            var byFormat = new Dictionary<string, (int count, int ok, string example)>();
            foreach (var w in wavs)
            {
                var data = idx.ReadBytes(w.GamePath);
                if (data is null) continue;
                var info = WavDecoder.ReadInfo(data);
                var key = info?.FormatName ?? "?";
                bool ok;
                try
                {
                    var pcm = WavDecoder.ToPcm16Wav(data);
                    var back = WavDecoder.ReadInfo(pcm);
                    // Длительность после декодирования должна совпадать с исходной (±5%).
                    ok = back is not null && info is not null && (info.Duration == 0 || Math.Abs(back.Duration - info.Duration) / info.Duration < 0.05);
                }
                catch { ok = false; }
                var cur = byFormat.TryGetValue(key, out var c0) ? c0 : (count: 0, ok: 0, example: w.GamePath);
                byFormat[key] = (cur.count + 1, cur.ok + (ok ? 1 : 0), cur.example);
            }
            foreach (var (k, v) in byFormat) Log($"{k}: {v.ok}/{v.count} декодировано верно (пример: {v.example})");
            break;
        }
        case "importtool":
        {
            // importtool <bspsrc|crowbar|steamcmd> <файл> — проверка копирования инструмента в папку программы.
            var plan = StoryMapStudio.Core.Tools.ToolManager.Plan(args[1], args[2]);
            Log($"План: {(plan.WholeFolder ? "папка" : "файл")} {plan.SourcePath}, файлов {plan.Files}, {plan.Bytes} байт → {plan.TargetFile}");
            if (plan.Warning is not null) Log("! " + plan.Warning);
            var res = StoryMapStudio.Core.Tools.ToolManager.Import(plan, Log);
            Log($"Готово: {res}, существует: {File.Exists(res)}, внутренний: {StoryMapStudio.Core.Tools.ToolManager.IsInternal(res)}, можно удалить оригинал: {StoryMapStudio.Core.Tools.ToolManager.CanDeleteOriginal(plan)}");
            break;
        }
        case "series":
        {
            // series <карта1> <карта2> … — проверка переходов
            var s = new StoryMapStudio.Core.Series.MapSeries { Name = "test", Maps = args.Skip(1).Select(Path.GetFullPath).ToList() };
            var rep = StoryMapStudio.Core.Series.SeriesTools.Check(s);
            foreach (var l in rep.Links)
                Log($"  {l.FromMap} → {l.ToMap} [{l.Kind}] через {l.Via}, landmark={l.Landmark ?? "—"} (тут {l.LandmarkInFrom}, там {l.LandmarkInTo})");
            foreach (var i in rep.Issues) Log($"  {i.Severity}: {i.Map}: {i.Message}");
            break;
        }
        case "unused":
        {
            // unused <папка контента> <map.bsp> [ещё bsp…]
            var rep = UnusedFinder.Find(Game(), new[] { args[1] }, args.Skip(2), settings.ExtraContentDirs, Log);
            foreach (var u in rep.Unused.Take(25)) Log($"  {u.GamePath}  ({u.Bytes / 1024.0:F0} КБ)");
            foreach (var w in rep.Warnings) Log("! " + w);
            break;
        }
        case "simulate":
        {
            // simulate <map.vmf|bsp> [номер точки запуска]
            var fgd = GameInstall.Detect() is { } gi2 ? FgdFile.LoadForGame(gi2) : null;
            var graph = StoryMapStudio.Core.Logic.LogicGraph.FromFile(args[1], fgd);
            var starters = StoryMapStudio.Core.Logic.LogicSimulator.Starters(graph);
            for (int i = 0; i < starters.Count; i++) Log($"[{i}] {starters[i].Label}");
            int pick = args.Length > 2 ? int.Parse(args[2]) : 0;
            if (starters.Count == 0) break;
            Log($"--- {starters[pick].Label}");
            foreach (var ev in new StoryMapStudio.Core.Logic.LogicSimulator(graph).Run(starters[pick]))
                Log($"{ev.Time,7:0.00}  {ev.Kind,-7} {ev.Text}");
            break;
        }
        case "extract":
        {
            // extract <путь в игре> <файл>
            var idx = ContentIndex.Build(Game(), settings.ExtraContentDirs, indexWorkshopAddons: false);
            var data = idx.ReadBytes(args[1]) ?? throw new FileNotFoundException(args[1]);
            File.WriteAllBytes(args[2], data);
            Log($"{args[1]}: {data.Length} байт");
            break;
        }
        case "diff":
            Console.WriteLine(StoryMapStudio.Core.Versions.VmfDiff.Compare(args[1], args[2]).ToText());
            break;
        case "template":
        {
            // template <id|dialogue> <out.vmf>
            List<StoryMapStudio.Core.Scenes.VmfEntity> ents;
            if (args[1] == "dialogue")
            {
                var d = new StoryMapStudio.Core.Scenes.Dialogue { Name = "intro_talk" };
                d.Lines.Add(new() { Speaker = "Барни", Text = "Эй, Гордон! Сюда!", Sound = "vo/npc/barney/ba_hey.wav", Duration = 2.5 });
                d.Lines.Add(new() { Pause = 0.5, Speaker = "Барни", Text = "Дверь заперта, ищи кнопки.", Duration = 3 });
                var idx = ContentIndex.Build(Game(), settings.ExtraContentDirs, indexWorkshopAddons: false);
                foreach (var i in StoryMapStudio.Core.Scenes.StoryScript.Validate(d, idx)) Log($"! строка {i.Line}: {i.Message}");
                ents = StoryMapStudio.Core.Scenes.StoryScript.Build(d);
            }
            else
            {
                var t = StoryMapStudio.Core.Scenes.SceneTemplates.All.First(x => x.Id == args[1]);
                ents = t.Build("test", new StoryMapStudio.Core.Scenes.Vec3(0, 0, 0),
                    t.Params.ToDictionary(p => p.Key, p => p.Default));
            }
            StoryMapStudio.Core.Scenes.VmfBuilder.WritePrefab(args[2], ents);
            break;
        }
        case "gma":
        {
            var gma = GmaFile.Open(args[1]);
            Log($"{gma.Name} ({gma.Entries.Count} файлов)");
            gma.ExtractAll(args[2], Log);
            break;
        }
        case "unlzma":
            File.WriteAllBytes(args[2], Lzma.DecompressAlone(File.ReadAllBytes(args[1])));
            Log("Готово");
            break;
        case "workshop":
        {
            var client = new WorkshopClient(settings, GameInstall.Detect(), Log);
            var item = await client.GetDetailsAsync(WorkshopClient.ParseId(args[1]));
            Log($"{item.Title} — {item.FileSize / 1024.0 / 1024.0:F1} МБ");
            var result = await client.DownloadAsync(item);
            Log($"Готово: {result.ExtractedDir}");
            foreach (var m in result.Maps) Log($"  карта: {m}");
            break;
        }
        default:
            Console.Error.WriteLine($"Неизвестная команда {args[0]}");
            return 2;
    }
    return 0;
}
catch (Exception e)
{
    AppLog.Error("cli", "Ошибка: " + e.Message, verbose ? e : null);
    if (!verbose) AppLog.Debug("cli", e.ToString());
    Console.Error.WriteLine($"Журнал: {AppLog.SessionFile}");
    return 1;
}

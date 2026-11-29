namespace StoryMapStudio.Core.Scenes;

/// <summary>Параметр шаблона: подпись, значение по умолчанию и подсказка.</summary>
public sealed record TemplateParam(string Key, string Label, string Default, string Hint = "");

public sealed class SceneTemplate
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required string Icon { get; init; }
    public List<TemplateParam> Params { get; init; } = new();
    /// <summary>Строит сущности по префиксу имён, точке вставки и параметрам.</summary>
    public required Func<string, Vec3, IReadOnlyDictionary<string, string>, List<VmfEntity>> Build { get; init; }

    /// <summary>Как пользоваться результатом — показывается после вставки.</summary>
    public string Usage { get; init; } = "";
}

/// <summary>Готовые блоки логики для сюжетных карт.</summary>
public static class SceneTemplates
{
    private static double D(IReadOnlyDictionary<string, string> p, string k, double def) =>
        double.TryParse(p.GetValueOrDefault(k)?.Replace(',', '.'), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : def;

    private static int I(IReadOnlyDictionary<string, string> p, string k, int def) =>
        int.TryParse(p.GetValueOrDefault(k), out var v) ? v : def;

    /// <summary>Список строится при каждом обращении — так тексты всегда на текущем языке.</summary>
    public static IReadOnlyList<SceneTemplate> All => new List<SceneTemplate>
    {
        new()
        {
            Id = "cutscene", Title = L.T("Катсцена", "Cutscene"), Icon = "",
            Description = L.T("Триггер → затемнение → камера смотрит на цель → по окончании камера выключается и экран проявляется. " +
                              "Игрок на время сцены заморожен.",
                "Trigger → fade out → the camera looks at a target → afterwards the camera switches off and the screen fades in. " +
                "The player is frozen during the scene."),
            Params =
            {
                new("duration", L.T("Длительность, с", "Duration, s"), "6", L.T("Сколько секунд работает камера", "How many seconds the camera runs")),
                new("cam_offset", L.T("Камера относительно точки", "Camera offset"), "-256 0 96",
                    L.T("Смещение камеры от точки вставки", "Camera offset from the insertion point")),
                new("trigger_size", L.T("Размер триггера", "Trigger size"), "128 128 128", ""),
            },
            Usage = L.T("Сдвиньте камеру (_cam) и цель (_look) в Hammer. Свои события вешайте на _start (OnTrigger) и _end.",
                "Move the camera (_cam) and the target (_look) in Hammer. Hook your events to _start (OnTrigger) and _end."),
            Build = (n, o, p) =>
            {
                double dur = D(p, "duration", 6);
                var cam = o + Vec3.Parse(p.GetValueOrDefault("cam_offset") ?? "-256 0 96");
                return new List<VmfEntity>
                {
                    new VmfEntity("trigger_once", $"{n}_trigger").Set("spawnflags", 1).Set("StartDisabled", 0)
                        .Brush(o + new Vec3(0, 0, 64), Vec3.Parse(p.GetValueOrDefault("trigger_size") ?? "128 128 128"), "tools/toolstrigger")
                        .Out("OnTrigger", $"{n}_start", "Trigger"),
                    new VmfEntity("logic_relay", $"{n}_start", o + new Vec3(0, 32, 16))
                        .Out("OnTrigger", $"{n}_fadeout", "Fade")
                        .Out("OnTrigger", $"{n}_cam", "Enable", "", 1)
                        .Out("OnTrigger", $"{n}_fadein", "Fade", "", 1)
                        .Out("OnTrigger", $"{n}_end", "Trigger", "", 1 + dur),
                    new VmfEntity("logic_relay", $"{n}_end", o + new Vec3(0, 64, 16))
                        .Out("OnTrigger", $"{n}_fadeout", "Fade")
                        .Out("OnTrigger", $"{n}_cam", "Disable", "", 1)
                        .Out("OnTrigger", $"{n}_fadein", "Fade", "", 1),
                    new VmfEntity("env_fade", $"{n}_fadeout", o + new Vec3(32, 32, 16))
                        .Set("duration", 1).Set("holdtime", 0.2).Set("renderamt", 255).Set("rendercolor", "0 0 0").Set("spawnflags", 8),
                    new VmfEntity("env_fade", $"{n}_fadein", o + new Vec3(32, 64, 16))
                        .Set("duration", 1).Set("holdtime", 0).Set("renderamt", 255).Set("rendercolor", "0 0 0").Set("spawnflags", 1),
                    // spawnflags: 4 — заморозить игрока, 8 — бесконечно (до Disable).
                    new VmfEntity("point_viewcontrol", $"{n}_cam", cam)
                        .Set("target", $"{n}_look").Set("spawnflags", 12).Set("wait", 10).Set("speed", 0).Set("acceleration", 500)
                        .Set("deceleration", 500).Set("angles", "0 0 0"),
                    new VmfEntity("info_target", $"{n}_look", o + new Vec3(0, 0, 64)),
                };
            },
        },
        new()
        {
            Id = "codedoor", Title = L.T("Кодовая дверь", "Code door"), Icon = "",
            Description = L.T("Несколько кнопок: когда нажаты все, дверь открывается и звучит сигнал. Каждая кнопка срабатывает один раз.",
                "Several buttons: when all are pressed, the door opens and a chime plays. Each button works once."),
            Params =
            {
                new("buttons", L.T("Кнопок", "Buttons"), "3", L.T("От 1 до 8", "From 1 to 8")),
                new("spacing", L.T("Шаг между кнопками", "Button spacing"), "48", ""),
            },
            Usage = L.T("Расставьте кнопки (_btn1…) и дверь (_door) в Hammer, задайте двери материал и направление (movedir).",
                "Place the buttons (_btn1…) and the door (_door) in Hammer, set the door material and direction (movedir)."),
            Build = (n, o, p) =>
            {
                int count = Math.Clamp(I(p, "buttons", 3), 1, 8);
                double step = D(p, "spacing", 48);
                var list = new List<VmfEntity>
                {
                    new VmfEntity("func_door", $"{n}_door").Set("movedir", "0 90 0").Set("speed", 100).Set("wait", -1)
                        .Set("lip", 4).Set("spawnflags", 0).Set("locked_sound", 0).Set("noise1", "doors/door_metal_large_open1.wav")
                        .Brush(o + new Vec3(0, -128, 64), new Vec3(8, 128, 128), "dev/dev_measuregeneric01"),
                    new VmfEntity("math_counter", $"{n}_counter", o + new Vec3(-32, 0, 16)).Set("min", 0).Set("max", count)
                        .Out("OnHitMax", $"{n}_door", "Open")
                        .Out("OnHitMax", $"{n}_ok", "PlaySound"),
                    new VmfEntity("ambient_generic", $"{n}_ok", o + new Vec3(-32, 32, 16))
                        .Set("message", "buttons/button14.wav").Set("health", 10).Set("radius", 1250).Set("spawnflags", 49),
                };
                for (int i = 1; i <= count; i++)
                    list.Add(new VmfEntity("func_button", $"{n}_btn{i}").Set("spawnflags", 1025).Set("wait", -1).Set("speed", 5)
                        .Set("sounds", 14)
                        .Brush(o + new Vec3(0, (i - 1) * step, 48), new Vec3(4, 16, 16), "dev/dev_measuregeneric01")
                        .Out("OnPressed", $"{n}_counter", "Add", "1")
                        .Out("OnPressed", "!self", "Lock"));
                return list;
            },
        },
        new()
        {
            Id = "lightswitch", Title = L.T("Рубильник света", "Light switch"), Icon = "",
            Description = L.T("Кнопка переключает именованную лампу со щелчком. Лампы с одним именем переключаются вместе.",
                "A button toggles a named light with a click. Lights with the same name toggle together."),
            Params = { new("brightness", L.T("Яркость", "Brightness"), "255 230 200 300",
                L.T("Цвет и яркость лампы (R G B яркость)", "Light color and brightness (R G B brightness)")) },
            Usage = L.T("Добавьте другие light с тем же именем (_light) — они будут включаться вместе. Помните про лимит 32 групп.",
                "Add more lights with the same name (_light) — they switch together. Mind the 32 group limit."),
            Build = (n, o, p) => new List<VmfEntity>
            {
                new VmfEntity("func_button", $"{n}_switch").Set("spawnflags", 1025).Set("wait", 0.5).Set("speed", 5)
                    .Brush(o + new Vec3(0, 0, 48), new Vec3(4, 8, 12), "dev/dev_measuregeneric01")
                    .Out("OnPressed", $"{n}_light", "Toggle")
                    .Out("OnPressed", $"{n}_click", "PlaySound"),
                new VmfEntity("light", $"{n}_light", o + new Vec3(64, 0, 128))
                    .Set("_light", p.GetValueOrDefault("brightness") ?? "255 230 200 300").Set("style", 0).Set("spawnflags", 0),
                new VmfEntity("ambient_generic", $"{n}_click", o + new Vec3(0, 16, 48))
                    .Set("message", "buttons/lightswitch2.wav").Set("health", 10).Set("radius", 600).Set("spawnflags", 48)
                    .Set("SourceEntityName", $"{n}_switch"),
            },
        },
        new()
        {
            Id = "changelevel", Title = L.T("Смена уровня", "Level change"), Icon = "",
            Description = L.T("Переход на следующую карту с сохранением положения игрока относительно landmark. " +
                              "В GMod работает в одиночной игре; на сервере используйте point_servercommand с changelevel.",
                "Moves to the next map keeping the player position relative to the landmark. " +
                "In GMod this works in single player; on a server use point_servercommand with changelevel."),
            Params =
            {
                new("map", L.T("Следующая карта", "Next map"), "my_story_part2", L.T("Имя BSP без .bsp", "BSP name without .bsp")),
                new("trigger_size", L.T("Размер триггера", "Trigger size"), "64 256 128", ""),
            },
            Usage = L.T("На следующей карте поставьте info_landmark с тем же именем (_landmark) в той же точке геометрии.",
                "On the next map place an info_landmark with the same name (_landmark) at the same spot of the geometry."),
            Build = (n, o, p) => new List<VmfEntity>
            {
                new VmfEntity("trigger_changelevel", $"{n}_change").Set("map", p.GetValueOrDefault("map") ?? "")
                    .Set("landmark", $"{n}_landmark").Set("spawnflags", 0)
                    .Brush(o + new Vec3(0, 0, 64), Vec3.Parse(p.GetValueOrDefault("trigger_size") ?? "64 256 128"), "tools/toolstrigger"),
                new VmfEntity("info_landmark", $"{n}_landmark", o + new Vec3(0, 0, 16)),
            },
        },
        new()
        {
            Id = "timedevent", Title = L.T("Событие по таймеру", "Timed event"), Icon = "",
            Description = L.T("Триггер запускает обратный отсчёт с текстом на экране; по окончании срабатывает _done. " +
                              "Подходит для «у вас 30 секунд, чтобы выбраться».",
                "A trigger starts a countdown with on-screen text; when it ends, _done fires. " +
                "Good for “you have 30 seconds to escape”."),
            Params =
            {
                new("seconds", L.T("Секунд", "Seconds"), "30", ""),
                new("text", L.T("Текст", "Text"), L.T("Успейте выбраться!", "Get out in time!"), ""),
            },
            Usage = L.T("Повесьте последствия (взрыв, проигрыш) на _done (OnTrigger). Остановить отсчёт: _timer → Disable.",
                "Hook the consequences (explosion, failure) to _done (OnTrigger). To stop the countdown: _timer → Disable."),
            Build = (n, o, p) =>
            {
                double sec = D(p, "seconds", 30);
                return new List<VmfEntity>
                {
                    new VmfEntity("trigger_once", $"{n}_trigger").Set("spawnflags", 1)
                        .Brush(o + new Vec3(0, 0, 64), new Vec3(128, 128, 128), "tools/toolstrigger")
                        .Out("OnTrigger", $"{n}_text", "Display")
                        .Out("OnTrigger", $"{n}_timer", "Enable"),
                    new VmfEntity("game_text", $"{n}_text", o + new Vec3(0, 32, 16))
                        .Set("message", p.GetValueOrDefault("text") ?? "").Set("x", -1).Set("y", 0.2).Set("holdtime", 4)
                        .Set("fadein", 0.5).Set("fadeout", 0.5).Set("color", "255 80 80").Set("channel", 2).Set("spawnflags", 1),
                    new VmfEntity("logic_timer", $"{n}_timer", o + new Vec3(32, 32, 16)).Set("RefireTime", sec).Set("StartDisabled", 1)
                        .Out("OnTimer", $"{n}_done", "Trigger")
                        .Out("OnTimer", "!self", "Disable"),
                    new VmfEntity("logic_relay", $"{n}_done", o + new Vec3(64, 32, 16)),
                };
            },
        },
    };
}

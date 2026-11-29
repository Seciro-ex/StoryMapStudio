using StoryMapStudio.Core;

namespace StoryMapStudio.App;

/// <summary>Блок текста руководства.</summary>
public abstract record GuideBlock;
public sealed record GuideText(string Text) : GuideBlock;
public sealed record GuideSteps(params string[] Items) : GuideBlock;
public sealed record GuideBullets(params string[] Items) : GuideBlock;
public sealed record GuideTip(string Text) : GuideBlock;
public sealed record GuideWarn(string Text) : GuideBlock;
public sealed record GuideHeading(string Text) : GuideBlock;

/// <summary>Тема руководства. Page — страница программы, на которую ведёт кнопка «Открыть».</summary>
public sealed record GuideTopic(string Icon, string Title, string? Page, string? PageTitle, GuideBlock[] Blocks);

/// <summary>Руководство пользователя (русский и английский).</summary>
public static class GuideContent
{
    public static GuideTopic[] Topics =>
    [
        new("", L.T("С чего начать", "Getting started"), null, null,
        [
            new GuideText(L.T(
                "Story Map Studio не заменяет Hammer, а работает рядом с ним. Геометрию, свет и расстановку вы делаете в Hammer++, а студия берёт на себя всё остальное: чужие карты, логику, готовые сцены и диалоги, текстуры, проверку и сборку релиза.",
                "Story Map Studio does not replace Hammer, it works next to it. You build geometry, lighting and placement in Hammer++, and the studio handles the rest: other people's maps, logic, ready-made scenes and dialogues, textures, checks and the release build.")),
            new GuideHeading(L.T("Как устроено окно", "The window layout")),
            new GuideBullets(
                L.T("Вверху — текущая карта (VMF или BSP). С ней работают все страницы. «Открыть» — выбрать другую, список хранит недавние.",
                    "Top — the current map (VMF or BSP). All pages work with it. “Open” picks another one; the list keeps recent maps."),
                L.T("Кнопка Hammer++ открывает текущий VMF в редакторе.", "The Hammer++ button opens the current VMF in the editor."),
                L.T("Слева — разделы: «Карта» (работа над картой), «Сборка» (проверка и релиз), «Импорт» (чужие карты).",
                    "Left — sections: Map (working on the map), Build (checks and release), Import (other people's maps)."),
                L.T("Внизу — консоль: всё, что делает программа. Фильтры по уровням, поиск, щелчок по строке — полный текст ошибки.",
                    "Bottom — the console: everything the program does. Level filters, search, click a line for the full error text."),
                L.T("Строка состояния показывает текущую операцию и кнопку «Отмена».", "The status bar shows the current operation and a Cancel button.")),
            new GuideHeading(L.T("Типичный путь сюжетной карты", "A typical story map workflow")),
            new GuideSteps(
                L.T("Откройте VMF вверху окна (или скачайте и декомпилируйте чужую карту как основу).", "Open a VMF at the top (or download and decompile someone's map as a base)."),
                L.T("Стройте в Hammer, сцены и диалоги добавляйте на странице «Сцены и сценарий».", "Build in Hammer; add scenes and dialogues on the Scenes & script page."),
                L.T("Следите за логикой на странице «Логика» — ошибки видны сразу.", "Watch the logic on the Logic page — errors show up right away."),
                L.T("Перед выпуском запустите «Проверку», затем «Релиз».", "Before shipping run Checks, then Release.")),
            new GuideTip(L.T("Мастер настройки можно открыть снова: «Настройки» → «Мастер настройки…».",
                "You can reopen the setup wizard: Settings → Setup wizard…")),
        ]),

        new("", L.T("Скачать и декомпилировать карту", "Download and decompile a map"), "NavWorkshop", L.T("Скачать карту", "Download map"),
        [
            new GuideSteps(
                L.T("Вставьте ссылку Steam Workshop, ID или прямую ссылку на .bsp/.zip/.gma и нажмите «Проверить» — появится название и картинка.",
                    "Paste a Steam Workshop link, an ID or a direct .bsp/.zip/.gma link and press “Look up” — the title and image appear."),
                L.T("«Скачать». Программа сначала ищет предмет в ваших подписках Steam, затем скачивает напрямую (старые аддоны) или через SteamCMD.",
                    "“Download”. The program first looks in your Steam subscriptions, then downloads directly (legacy addons) or via SteamCMD."),
                L.T("С галочкой «Сразу декомпилировать» карта превратится в VMF и станет текущей.",
                    "With “Decompile right away” checked the map becomes a VMF and the current map.")),
            new GuideHeading(L.T("Что делает декомпиляция", "What decompiling does")),
            new GuideBullets(
                L.T("BSP → VMF через BSPSource.", "BSP → VMF via BSPSource."),
                L.T("Извлекает встроенные модели, текстуры и звуки в папку content.", "Extracts embedded models, textures and sounds into the content folder."),
                L.T("Копирует контент в garrysmod/addons/sms_<карта>, чтобы Hammer видел модели и текстуры.", "Copies content into garrysmod/addons/sms_<map> so Hammer sees the models and textures."),
                L.T("Пишет dependencies.txt: каких файлов не хватает и какие аддоны Workshop нужны.", "Writes dependencies.txt: which files are missing and which Workshop addons are needed.")),
            new GuideWarn(L.T("Уважайте авторов: используйте чужие карты для изучения или с разрешения.",
                "Respect authors: use other people's maps for learning or with permission.")),
        ]),

        new("", L.T("Логика", "Logic"), "NavLogic", L.T("Логика", "Logic"),
        [
            new GuideText(L.T("Граф показывает все связи Output → Input и ссылки по имени (parentname, filtername, target…). Слева — то, что запускает события (триггеры, logic_auto), правее — то, что они вызывают.",
                "The graph shows all Output → Input connections and name references (parentname, filtername, target…). On the left are event sources (triggers, logic_auto), to the right — what they call.")),
            new GuideHeading(L.T("Управление", "Controls")),
            new GuideBullets(
                L.T("Колесо — масштаб, перетаскивание — перемещение, «Вписать» — показать всё.", "Wheel — zoom, drag — pan, “Fit” — show everything."),
                L.T("Щелчок по узлу — подсветка его связей с подписями и подробности в инспекторе (выходы, кто вызывает, доступные входы из FGD).",
                    "Click a node — its connections are highlighted with labels and the inspector shows details (outputs, callers, available FGD inputs)."),
                L.T("Поиск — по имени, классу или ID; Enter — следующее совпадение.", "Search — by name, class or ID; Enter — next match."),
                L.T("«ID» копирует номер сущности; в Hammer: Map → Go to Brush Number (Ctrl+Shift+G).", "“ID” copies the entity number; in Hammer: Map → Go to Brush Number (Ctrl+Shift+G).")),
            new GuideHeading(L.T("Что проверяется", "What is checked")),
            new GuideBullets(
                L.T("Цели, которых нет на карте (красные узлы).", "Targets that are not on the map (red nodes)."),
                L.T("Опечатки во входах и выходах — по FGD игры (например, Opne вместо Open).", "Typos in inputs and outputs — against the game FGD (e.g. Opne instead of Open)."),
                L.T("Битые parentname / filtername / TemplateNN.", "Broken parentname / filtername / TemplateNN."),
                L.T("logic_relay и подобные, которые никто не вызывает.", "logic_relay and similar entities that nothing calls."),
                L.T("Циклы без задержки, которые могут повесить игру.", "Zero-delay loops that can freeze the game.")),
            new GuideTip(L.T("Логика внутри func_instance не видна в VMF — откройте скомпилированный BSP.",
                "Logic inside func_instance is not visible in the VMF — open the compiled BSP.")),
        ]),

        new("", L.T("Симуляция логики", "Logic simulation"), "NavSimulator", L.T("Симуляция", "Simulation"),
        [
            new GuideText(L.T("Показывает по шкале времени, что произойдёт на карте после события — без запуска игры. Удобно проверять катсцены, двери, счётчики и таймеры.",
                "Shows on a timeline what happens on the map after an event — without starting the game. Handy for checking cutscenes, doors, counters and timers.")),
            new GuideSteps(
                L.T("Выберите событие: «Карта загрузилась», «Игрок входит в …», «Нажата кнопка …», «Вызвать …» — или подайте свой вход на любую сущность.",
                    "Choose an event: “Map loaded”, “Player enters …”, “Button pressed …”, “Trigger …” — or send your own input to any entity."),
                L.T("«Запустить». Каждая строка — время, выход (синий), вход (серый), последствие (зелёный) или проблема (жёлтый).",
                    "“Run”. Each row is a time and an output (blue), input (grey), effect (green) or problem (yellow)."),
                L.T("Двойной щелчок по строке покажет сущность на графе логики.", "Double-click a row to show the entity on the logic graph.")),
            new GuideBullets(
                L.T("Учитываются задержки, лимит срабатываний (Times), Enable/Disable, Kill, CancelPending, FireUser, AddOutput.",
                    "Delays, fire limits (Times), Enable/Disable, Kill, CancelPending, FireUser and AddOutput are taken into account."),
                L.T("Моделируются logic_relay, logic_branch, math_counter, logic_compare, logic_case, logic_timer, кнопки, двери, point_template.",
                    "logic_relay, logic_branch, math_counter, logic_compare, logic_case, logic_timer, buttons, doors and point_template are simulated."),
                L.T("Бесконечные циклы останавливаются и помечаются.", "Infinite loops are stopped and flagged.")),
            new GuideWarn(L.T("NPC, сцены (choreo), физика и время открытия дверей не моделируются — их окончание симулятор не знает.",
                "NPCs, choreo scenes, physics and door travel time are not simulated — the simulator does not know when they end.")),
        ]),

        new("", L.T("Шаблоны сцен", "Scene templates"), "NavScenes", L.T("Сцены и сценарий", "Scenes & script"),
        [
            new GuideText(L.T("Готовые блоки логики: катсцена, кодовая дверь, рубильник света, смена уровня, событие по таймеру.",
                "Ready-made logic blocks: cutscene, code door, light switch, level change, timed event.")),
            new GuideSteps(
                L.T("Выберите шаблон слева и задайте префикс имён (например intro) и точку вставки.", "Pick a template on the left and set a name prefix (e.g. intro) and the insertion point."),
                L.T("Точку возьмите в Hammer: наведите курсор в 2D-окне — координаты внизу справа.", "Take the point from Hammer: hover over a 2D view — coordinates are at the bottom right."),
                L.T("«Создать» → «Вставить в текущий VMF» или «Сохранить префаб».", "“Create” → “Insert into the current VMF” or “Save as a prefab”."),
                L.T("Откройте карту в Hammer и передвиньте сущности, как нужно.", "Open the map in Hammer and move the entities where needed.")),
            new GuideWarn(L.T("Перед вставкой в VMF закройте эту карту в Hammer, иначе Hammer при сохранении затрёт вставку. Программа предупредит, если Hammer открыт.",
                "Close this map in Hammer before inserting into the VMF, otherwise Hammer overwrites the insertion when saving. The program warns if Hammer is running.")),
            new GuideTip(L.T("Перед каждой вставкой сохраняется версия VMF — откат на странице «Версии».",
                "A VMF version is saved before every insertion — roll back on the Versions page.")),
        ]),

        new("", L.T("Сценарий и диалоги", "Script and dialogues"), "NavScenes", L.T("Сцены и сценарий", "Scenes & script"),
        [
            new GuideText(L.T("Вкладка «Сценарий (диалоги)» — таблица реплик. Из неё собираются game_text (субтитры) и ambient_generic (звук), которые запускаются по времени.",
                "The Script (dialogues) tab is a table of lines. It builds game_text (subtitles) and ambient_generic (sound) entities that fire on a timeline.")),
            new GuideBullets(
                L.T("Пауза — сколько ждать после предыдущей реплики, длительность — сколько реплика на экране.", "Pause — wait after the previous line; duration — how long the line stays on screen."),
                L.T("Звук — путь без sound/, например vo/npc/male01/hi01.wav. «▶ Звук» — прослушать.", "Sound — a path without sound/, e.g. vo/npc/male01/hi01.wav. “▶ Sound” — preview."),
                L.T("«Длительность из звука» подставит длину WAV-файлов автоматически.", "“Duration from sound” fills in WAV lengths automatically."),
                L.T("«Экспорт/Импорт CSV» — писать сценарий в Excel или Google Таблицах.", "“Export/Import CSV” — write the script in Excel or Google Sheets."),
                L.T("«Проверить» найдёт слишком длинный текст, неверный цвет и отсутствующие звуки.", "“Validate” finds text that is too long, a wrong color and missing sounds.")),
            new GuideTip(L.T("Чтобы запустить диалог, вызовите <имя>_start → Trigger (например, из триггера). Когда диалог кончится, сработает <имя>_end.",
                "To start a dialogue, call <name>_start → Trigger (e.g. from a trigger). When it ends, <name>_end fires.")),
            new GuideText(L.T("Сценарий хранится рядом с картой в файле <карта>.story.json.", "The script is stored next to the map in <map>.story.json.")),
        ]),

        new("", L.T("Контент", "Content"), "NavContent", L.T("Контент", "Content"),
        [
            new GuideText(L.T("Все материалы, модели и звуки, которые видит игра: базовые VPK, ваши папки, аддоны и подключённые игры.",
                "All materials, models and sounds the game sees: base VPKs, your folders, addons and mounted games.")),
            new GuideBullets(
                L.T("Поиск по пути, фильтры по типу и источнику.", "Search by path, filter by type and source."),
                L.T("Материалы — превью текстуры; модели — 3D-просмотр (перетаскивание — вращать, колесо — масштаб, двойной щелчок — сброс, правая кнопка — каркас); звуки — прослушивание.",
                    "Materials — texture preview; models — a 3D view (drag to rotate, wheel to zoom, double-click to reset, right-click for wireframe); sounds — playback."),
                L.T("Цветная плашка говорит, попадёт ли файл к игрокам: свой — упакуется, базовый — есть у всех, из аддона или другой игры — может не быть.",
                    "The coloured note tells whether players will have the file: yours — gets packed, base — everyone has it, from an addon or another game — may be missing."),
                L.T("«Копировать путь для Hammer» — вставьте в браузер текстур или в поле модели.", "“Copy path for Hammer” — paste into the texture browser or a model field.")),
        ]),

        new("", L.T("Свои текстуры", "Your own textures"), "NavTextures", L.T("Текстуры", "Textures"),
        [
            new GuideSteps(
                L.T("Перетащите картинку, выберите файл или вставьте из буфера обмена (PNG, JPG, BMP, GIF, TIFF).", "Drop an image, choose a file or paste from the clipboard (PNG, JPG, BMP, GIF, TIFF)."),
                L.T("Задайте имя материала латиницей с папкой, например mymap/walls/brick01.", "Set a material name in latin with a folder, e.g. mymap/walls/brick01."),
                L.T("Выберите назначение: стены, модели, декаль или без освещения; при необходимости — прозрачность и карту нормалей.",
                    "Choose the use: walls, models, decal or unlit; add transparency and a normal map if needed."),
                L.T("«Создать текстуру». Имя для Hammer сразу копируется в буфер обмена.", "“Create texture”. The Hammer name is copied to the clipboard right away.")),
            new GuideBullets(
                L.T("Размер приводится к степени двойки (256, 512, 1024…), как требует движок.", "The size is brought to a power of two (256, 512, 1024…), as the engine requires."),
                L.T("Сжатие DXT1, с прозрачностью — DXT5. «Без сжатия» — чётче, но файл в 4–8 раз больше.", "DXT1 compression, DXT5 with transparency. “Uncompressed” is sharper but 4–8× larger."),
                L.T("Файлы ложатся в папку-аддон garrysmod/addons/sms_<карта> — Hammer видит их, а «Релиз» упакует в карту.",
                    "Files go into the addon folder garrysmod/addons/sms_<map> — Hammer sees them and Release packs them into the map.")),
            new GuideTip(L.T("Если Hammer не показывает новую текстуру, переоткройте браузер текстур или перезапустите Hammer.",
                "If Hammer does not show the new texture, reopen the texture browser or restart Hammer.")),
        ]),

        new("", L.T("Версии карты", "Map versions"), "NavVersions", L.T("Версии", "Versions"),
        [
            new GuideText(L.T("Перед каждой компиляцией, вставкой шаблона и восстановлением программа сохраняет копию VMF (последние 60, папка .versions рядом с картой). Можно сохранить версию и вручную, с заметкой.",
                "Before every compile, template insertion and restore the program saves a VMF copy (the last 60, in the .versions folder next to the map). You can also save a version manually with a note.")),
            new GuideBullets(
                L.T("Щелчок по версии — разница с текущим файлом: добавленные, удалённые и изменённые сущности, ключи, связи, браши.",
                    "Click a version — the difference with the current file: added, removed and changed entities, keys, connections, brushes."),
                L.T("«С предыдущей» — что изменилось между двумя снимками.", "“With previous” — what changed between two snapshots."),
                L.T("«Восстановить» вернёт карту к версии; текущее состояние тоже сохранится.", "“Restore” returns the map to the version; the current state is saved too.")),
        ]),

        new("", L.T("Проверка перед релизом", "Pre-release checks"), "NavChecks", L.T("Проверка", "Checks"),
        [
            new GuideText(L.T("Проверка запускается сама при открытии страницы. Красное — исправить обязательно, жёлтое — желательно.",
                "The checks run automatically when the page opens. Red must be fixed, yellow should be.")),
            new GuideBullets(
                L.T("Лимиты движка: браши, плоскости, материалы, оверлеи, данные сущностей — с полосками заполнения.", "Engine limits: brushes, planes, materials, overlays, entity data — with fill bars."),
                L.T("Утечка (leak), запускались ли vvis и vrad, собраны ли кубмапы.", "Leaks, whether vvis and vrad ran, whether cubemaps are built."),
                L.T("Точки появления, 32 группы переключаемого света, узлы NPC.", "Spawn points, 32 switchable light groups, NPC nodes."),
                L.T("Ошибки логики, отсутствующий и неупакованный контент, заглавные буквы в путях (Linux-серверы).",
                    "Logic errors, missing and unpacked content, capital letters in paths (Linux servers).")),
            new GuideTip(L.T("Проверка работает по скомпилированному BSP. Если VMF новее BSP, программа предупредит.",
                "Checks use the compiled BSP. If the VMF is newer than the BSP, the program warns you.")),
        ]),

        new("", L.T("Релиз", "Release"), "NavRelease", L.T("Релиз", "Release"),
        [
            new GuideSteps(
                L.T("Компиляция: «Быстрая» для проверки геймплея, «Обычная» (HDR + LDR) или «Финальная» для выпуска.",
                    "Compile: “Fast” to test gameplay, “Normal” (HDR + LDR) or “Final” for shipping."),
                L.T("«Собрать кубмапы в игре»: GMod запустится в окне, построит кубмапы и закроется сам. Steam должен быть запущен, GMod — закрыт.",
                    "“Build cubemaps in the game”: GMod starts windowed, builds cubemaps and closes by itself. Steam must be running and GMod closed."),
                L.T("Упаковка: свои модели, текстуры и звуки — внутрь BSP или в аддон .gma.", "Packing: your models, textures and sounds — into the BSP or into a .gma addon."),
                L.T("Копия в garrysmod/maps и аддон .gma с названием и тегом для Workshop.", "A copy into garrysmod/maps and a .gma addon with a title and tag for Workshop.")),
            new GuideBullets(
                L.T("Иконка карты: положите <карта>.png рядом с VMF.", "Map icon: put <map>.png next to the VMF."),
                L.T("Всё о релизе пишется в release.log в папке релиза.", "Everything about the release is written to release.log in the release folder."),
                L.T("Публикация в Workshop: gmpublish.exe create -addon <аддон.gma> -icon <картинка 512×512.jpg>.", "Workshop publishing: gmpublish.exe create -addon <addon.gma> -icon <512×512 image.jpg>.")),
            new GuideWarn(L.T("Если карта протекает (leak), компиляция остановится. В Hammer: Map → Load Pointfile — линия приведёт к дыре.",
                "If the map leaks, compiling stops. In Hammer: Map → Load Pointfile — the line leads to the hole.")),
        ]),

        new("", L.T("Тестовый запуск", "Test run"), null, null,
        [
            new GuideText(L.T("Кнопка «▶ Тест» вверху окна: проверить карту в игре одним щелчком.", "The “▶ Test” button at the top: test the map in the game with one click.")),
            new GuideSteps(
                L.T("Если VMF изменён позже BSP, карта быстро компилируется (vvis -fast, vrad -fast). Shift+щелчок — перекомпилировать всегда.",
                    "If the VMF changed after the BSP, the map is compiled fast (vvis -fast, vrad -fast). Shift+click always recompiles."),
                L.T("BSP копируется в garrysmod/maps, Garry's Mod запускается в окне с developer 1 и сразу загружает карту.",
                    "The BSP is copied to garrysmod/maps, Garry's Mod starts windowed with developer 1 and loads the map."),
                L.T("Консоль игры идёт в консоль студии (категория game): ошибки Lua, отсутствующие модели и материалы подсвечиваются.",
                    "The game console flows into the studio console (category game): Lua errors and missing models and materials are highlighted."),
                L.T("Когда закроете игру, в строке состояния появится итог: сколько было предупреждений и ошибок.",
                    "When you close the game, the status bar shows a summary of warnings and errors.")),
            new GuideTip(L.T("Перед тестом закройте GMod, если он открыт, и запустите Steam.", "Close GMod if it is open and start Steam before testing.")),
        ]),

        new("", L.T("Серия карт", "Map series"), "NavSeries", L.T("Серия карт", "Map series"),
        [
            new GuideText(L.T("Для истории из нескольких карт (part1 → part2 → …).", "For a story made of several maps (part1 → part2 → …).")),
            new GuideSteps(
                L.T("«+ Серия», затем добавьте карты по порядку прохождения («+ Текущая карта» или «+ Файл…»).", "“+ Series”, then add the maps in play order (“+ Current map” or “+ File…”)."),
                L.T("«Проверить переходы»: для каждого trigger_changelevel проверяется, что карта есть в серии и info_landmark с тем же именем стоит на обеих картах. Переходы командой changelevel тоже находятся.",
                    "“Check transitions”: each trigger_changelevel is checked to point to a map in the series and to have an info_landmark with the same name on both maps. changelevel commands are found too."),
                L.T("«Собрать серию»: каждая карта проходит обычный релиз (компиляция, кубмапы, упаковка), затем все складываются в один аддон .gma.",
                    "“Build the series”: each map goes through the normal release (compile, cubemaps, packing), then all go into one .gma addon.")),
            new GuideTip(L.T("Переход удобно делать шаблоном «Смена уровня»: он ставит trigger_changelevel и info_landmark. На следующей карте поставьте info_landmark с тем же именем в той же точке геометрии.",
                "Use the “Level change” template for transitions: it places a trigger_changelevel and an info_landmark. On the next map put an info_landmark with the same name at the same spot of the geometry.")),
        ]),

        new("", L.T("Очистка контента", "Content cleanup"), "NavUnused", L.T("Очистка", "Cleanup"),
        [
            new GuideText(L.T("Находит в папках проекта файлы, которые не использует ни одна из выбранных карт.", "Finds files in your project folders that none of the chosen maps uses.")),
            new GuideBullets(
                L.T("Папки по умолчанию: аддон карты sms_<карта>, папка content рядом с VMF и дополнительные папки из настроек.",
                    "Default folders: the map addon sms_<map>, the content folder next to the VMF and extra folders from Settings."),
                L.T("Карты по умолчанию: текущая и все карты серий, в которые она входит. Нужны скомпилированные BSP.",
                    "Default maps: the current one and all maps of series it belongs to. Compiled BSPs are required."),
                L.T("«Перенести в _unused» — безопасный вариант, файлы легко вернуть. «Удалить в Корзину» — тоже обратимо.",
                    "“Move to _unused” is the safe option, files are easy to restore. “Delete to Recycle Bin” is reversible too.")),
            new GuideWarn(L.T("Файлы, которые загружает Lua-код или игровой режим, программа не видит — проверьте список перед удалением.",
                "The program cannot see files loaded by Lua code or a gamemode — review the list before deleting.")),
        ]),

        new("", L.T("Инструменты и настройки", "Tools and settings"), "NavSettings", L.T("Настройки", "Settings"),
        [
            new GuideBullets(
                L.T("Garry's Mod находится автоматически; из его папки берутся vbsp, vvis, vrad, bspzip, gmad, FGD и Hammer++.",
                    "Garry's Mod is found automatically; vbsp, vvis, vrad, bspzip, gmad, the FGD and Hammer++ come from its folder."),
                L.T("BSPSource, Crowbar и SteamCMD при добавлении копируются в папку программы — потом можно удалить оригинал (в Корзину) или оставить.",
                    "BSPSource, Crowbar and SteamCMD are copied into the program folder when added — then you can delete the original (to the Recycle Bin) or keep it."),
                L.T("Если инструмент указан по внешнему пути, под ним появится кнопка «Скопировать в программу».", "If a tool uses an external path, a “Copy into the program” button appears under it."),
                L.T("Папка инструментов: ", "Tools folder: ") + Core.Tools.ToolManager.ToolsDir,
                L.T("Язык меняется сразу, без перезапуска.", "The language changes instantly, without a restart.")),
        ]),

        new("", L.T("Проблемы и их решение", "Troubleshooting"), null, null,
        [
            new GuideHeading(L.T("Где искать подробности", "Where to find details")),
            new GuideText(L.T("Консоль внизу показывает всё; «Подробно» включает отладочные строки. «Журналы» открывают файлы всех запусков прямо в программе.",
                "The console at the bottom shows everything; “Verbose” enables debug lines. “Logs” opens the files of all sessions right in the program.")),
            new GuideHeading(L.T("Частые вопросы", "Common questions")),
            new GuideBullets(
                L.T("Декомпиляция пишет «Не указан BSPSource» — добавьте bspsrc.bat в «Настройках».", "Decompiling says “BSPSource is not set” — add bspsrc.bat in Settings."),
                L.T("Модели не декомпилируются — нужен CrowbarCommandLineDecomp.exe, а не Crowbar.exe.", "Models are not decompiled — you need CrowbarCommandLineDecomp.exe, not Crowbar.exe."),
                L.T("Розово-чёрные текстуры или ERROR в игре — запустите «Проверку»: она покажет отсутствующий и неупакованный контент.",
                    "Pink-black textures or ERROR in game — run Checks: they show missing and unpacked content."),
                L.T("Кубмапы не собрались — закройте GMod, запустите Steam и повторите «Только кубмапы» на странице «Релиз».",
                    "Cubemaps were not built — close GMod, start Steam and repeat “Cubemaps only” on the Release page."),
                L.T("Звук не играет — посмотрите консоль: там будет причина (например, нет кодека для OGG).", "A sound does not play — check the console: it shows the reason (e.g. no OGG codec)."),
                L.T("Hammer не видит контент декомпилированной карты — он лежит в garrysmod/addons/sms_<карта>; перезапустите Hammer.",
                    "Hammer does not see a decompiled map's content — it is in garrysmod/addons/sms_<map>; restart Hammer.")),
        ]),
    ];
}

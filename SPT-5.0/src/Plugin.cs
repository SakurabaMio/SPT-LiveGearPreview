using System;
using System.Collections.Generic;
using System.Threading;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Configuration;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using static UnityEngine.Object;
using BepInEx.Configuration;
using BepInEx.Logging;
using EFT.UI;
using HarmonyLib;
using UnityEngine;

[assembly: System.Reflection.AssemblyVersion("1.5.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.5.0.0")]
[assembly: System.Reflection.AssemblyTitle("Live Gear Preview")]
[assembly: System.Reflection.AssemblyCompany("SakurabaMio")]

namespace LiveGearPreview
{
    [Flags]
    internal enum PreviewChange
    {
        None = 0, Context = 1, Language = 2, Layout = 4, Transform = 8,
        Yaw = 16, Animation = 32, Speed = 64, Camera = 128, Showcase = 512, Distance = 1024,
        X = 2048, Y = 4096, Z = 8192, Memory = 16384, PresetBar = 32768
    }

    [BepInPlugin(Id, "Live Gear Preview", "1.5.0")]
    [BepInProcess("EscapeFromTarkov.exe")]
    public sealed class Plugin : BasePlugin
    {
        internal const string Id = "com.mio.spt.livegearpreview";

        internal const string LayoutPerimeterHorizontal = "Perimeter (Horizontal)";
        internal const string LayoutPerimeterVertical = "Perimeter (Vertical)";
        internal const string LayoutVanilla = "Vanilla";
        internal static readonly string[] CustomLayouts = { "Custom 1", "Custom 2", "Custom 3" };

        internal const string FacingMuzzleUp = "Muzzle Up";
        internal const string FacingMuzzleDown = "Muzzle Down";

        internal static ConfigEntry<string> Language;
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> LayoutMode;
        internal static ConfigEntry<string> VerticalWeaponFacing;
        internal static ConfigEntry<bool> ShowInMenu;
        internal static ConfigEntry<bool> ShowInRaid;
        internal static ConfigEntry<bool> CacheInRaid;
        internal static ConfigEntry<bool> ShowInScavTransfer;
        internal static ConfigEntry<bool> AnimateWeapon;
        internal static ConfigEntry<bool> EnableWheelCameraControl;
        internal static ConfigEntry<float> CameraDistance;
        internal static ConfigEntry<bool> RememberRotation;
        internal static ConfigEntry<float> RotationSpeedMultiplier;
        internal static ConfigEntry<float> DefaultYawOffset;
        internal static ConfigEntry<bool> SmoothZoom, RememberCamera, ShowEye;
        internal static ConfigEntry<KeyboardShortcut> ShowcaseKey;
        internal static ConfigEntry<bool> HoldShowcase;
        internal static ConfigEntry<string> LastView;
        internal static ConfigEntry<float> PositionX;
        internal static ConfigEntry<float> PositionY;
        internal static ConfigEntry<float> PositionZ;
        internal static ConfigEntry<bool> EnableLayoutEditor;

        internal static float BaseRotationSpeed = 0.45f;
        internal static Light[] OverallLightsTemplate;
        internal static bool OverallUsesCameraImage;
        internal static CameraImage OverallCameraImageTemplate;

        private PreviewRuntime _runtime;
        private static ManualLogSource _logger;
        private static GameObject _templateHolder;
        private static PlayerModelView _modelViewTemplate;
        private static readonly List<GearPreviewHost> Controllers = new List<GearPreviewHost>(2);

        private Harmony _harmony;
        private int _pendingChanges;
#if PREVIEW_DIAGNOSTICS
        private ConfigEntry<bool> _diagnostics;
        internal static int Loads, Hits, Layouts, Syncs, Fallbacks;
        private int _settings, _context;
        private float _nextReport;
        private string _lastReport;

        private void Report()
        {
            if (!_diagnostics.Value || Time.realtimeSinceStartup < _nextReport) return;
            _nextReport = Time.realtimeSinceStartup + 2f;
            string report = "[LGP-Test] Loads=" + Loads + " Hits=" + Hits + " Layouts=" + Layouts +
                " Settings=" + _settings + " Context=" + _context + " Sync=" + Syncs +
                " Fallback=" + Fallbacks + " " + SlotLayoutManager.CacheSummary;
            if (report != _lastReport) Log.LogInfo(report);
            _lastReport = report;
        }
#endif
        private string _lastLanguage;

        public override void Load()
        {
            _logger = Log;

            Configure();

            ClassInjector.RegisterTypeInIl2Cpp<GearPreviewHost>();
            ClassInjector.RegisterTypeInIl2Cpp<PreviewClick>();
            ClassInjector.RegisterTypeInIl2Cpp<EyeButton>();
            _harmony = new Harmony(Id);
            try
            {
                Patches.Install(_harmony);
                _runtime = AddComponent<PreviewRuntime>();
                _runtime.Owner = this;
                Config.SettingChanged += OnSettingChanged;
                Log.LogInfo("Live Gear Preview loaded.");
            }
            catch (Exception ex)
            {
                _harmony.UnpatchSelf();
                _harmony = null;
                Log.LogError("Failed to install patches: " + ex);
                throw;
            }
        }

        private void Configure()
        {
            Localization.Clear();
#if PREVIEW_DIAGNOSTICS
            _diagnostics = BindSetting("Diagnostics", "PreviewDiagnostics", false,
                "Log cumulative preview counters.", null, -20,
                "开发测试", "Diagnostics", "Диагностика",
                "预览诊断日志", "Preview Diagnostics", "Журнал предпросмотра",
                "向 BepInEx 日志写入预览加载、缓存、布局与刷新计数。",
                "Log preview loads, cache hits, layouts and refreshes to BepInEx.",
                "Записывать в BepInEx счётчики загрузки, кэша, макета и обновлений.");
#endif

            Language = BindSetting(
                "General",
                "Language",
                Localization.LangEn,
                "Select F12 configuration menu display language.",
                new AcceptableValueList<string>(Localization.LangEn, Localization.LangZh, Localization.LangRu),
                100,
                "常规", "General", "Основные",
                "语言 / Language", "Language / 语言 / Язык", "Язык / Language",
                "切换 F12 配置菜单的语言（English / 中文 / Русский）。",
                "Switch F12 configuration menu language (English / 中文 / Русский).",
                "Переключить язык меню настроек F12 (English / 中文 / Русский).");

            _lastLanguage = Language.Value;
            Localization.ApplyAll();

            Enabled = BindSetting(
                "General",
                "Enabled",
                true,
                "Display the live 3D character model behind the equipment slots on the GEAR tab. Applies immediately.",
                null,
                95,
                "常规", "General", "Основные",
                "启用 GEAR 3D 角色预览", "Enable 3D Gear Preview", "Включить 3D-превью персонажа",
                "在背包 GEAR（装备）页面显示实时 3D 角色模型。修改后立即生效。",
                "Display the live 3D character model behind the equipment slots on the GEAR tab. Applies immediately.",
                "Отображать живую 3D-модель персонажа за слотами экипировки на вкладке СНАРЯЖЕНИЕ. Применяется сразу.");

            LayoutMode = BindSetting(
                "General",
                "LayoutMode",
                LayoutPerimeterHorizontal,
                "Select a built-in layout or one of three saved layouts.",
                new AcceptableValueList<string>(LayoutPerimeterHorizontal, LayoutPerimeterVertical, LayoutVanilla,
                    CustomLayouts[0], CustomLayouts[1], CustomLayouts[2]),
                90,
                "常规", "General", "Основные",
                "装备槽位布局", "Equipment Slot Layout", "Макет слотов экипировки",
                "选择横向环绕、竖向环绕、原版或编辑器保存的 Custom 1–3。重启后自动恢复所选布局。",
                "Choose Horizontal, Vertical, Vanilla or Custom 1–3. Save custom layouts in the editor. The selected layout loads on startup.",
                "Выберите горизонтальный или вертикальный макет, стандартный макет игры или один из сохранённых макетов Custom 1–3. При следующем запуске загрузится выбранный макет.");

            VerticalWeaponFacing = BindSetting(
                "General",
                "VerticalWeaponFacing",
                FacingMuzzleUp,
                "Weapon muzzle direction when weapon slots are rotated vertically.",
                new AcceptableValueList<string>(FacingMuzzleUp, FacingMuzzleDown),
                88,
                "常规", "General", "Основные",
                "竖向武器枪口朝向", "Vertical Weapon Orientation", "Направление ствола в вертикальных слотах",
                "在竖向武器槽位中调整枪口方向：Muzzle Up = 枪口朝上（默认）；Muzzle Down = 枪口朝下。",
                "Choose weapon muzzle orientation for vertical weapon slots: Muzzle Up (default) or Muzzle Down.",
                "Направление ствола в вертикальных слотах оружия: Muzzle Up = вверх (по умолчанию) или Muzzle Down = вниз.");

            ShowInMenu = BindSetting(
                "Visibility",
                "ShowInMenu",
                true,
                "Show the 3D character model on the GEAR tab in the main menu, stash, and hideout.",
                null,
                80,
                "显示范围", "Visibility", "Видимость",
                "在仓库 / 主菜单显示", "Show in Stash / Menu", "Показывать в схроне / меню",
                "在主菜单、仓库及藏身处打开背包 GEAR 页面时显示 3D 角色模型。",
                "Show the 3D character model on the GEAR tab in the main menu, stash, and hideout.",
                "Показывать 3D-модель персонажа на вкладке СНАРЯЖЕНИЕ в главном меню, схроне и убежище.");

            ShowInRaid = BindSetting(
                "Visibility",
                "ShowInRaid",
                true,
                "Show the 3D character model on the GEAR tab while in raid.",
                null,
                70,
                "显示范围", "Visibility", "Видимость",
                "在战局内背包显示", "Show in Raid Inventory", "Показывать в рейде",
                "在战局内打开背包 GEAR 页面时显示 3D 角色模型。",
                "Show the 3D character model on the GEAR tab while in raid.",
                "Показывать 3D-модель персонажа на вкладке СНАРЯЖЕНИЕ во время рейда.");

            CacheInRaid = BindSetting(
                "Visibility",
                "CacheInRaid",
                true,
                "Cache the preview between inventory visits during a raid.",
                null,
                65,
                "显示范围", "Visibility", "Видимость",
                "战局内缓存角色预览", "Cache Preview During Raid", "Кэшировать модель в рейде",
                "战局内关闭背包时缓存预览，加快下次打开的速度。战局结束时释放缓存。关闭此选项后，每次关闭背包都会释放预览。",
                "Keep the preview in memory to reopen the inventory faster during a raid. Release it at raid end, or on every inventory close if disabled.",
                "Сохранять модель в памяти для быстрого открытия инвентаря в рейде. Модель выгружается в конце рейда, а при отключённой настройке — при каждом закрытии инвентаря.");

            ShowInScavTransfer = BindSetting(
                "Visibility",
                "ShowInScavTransfer",
                true,
                "Show the Scav 3D character model on the post-raid Scav loot transfer screen.",
                null,
                60,
                "显示范围", "Visibility", "Видимость",
                "在 Scav 战利品转移界面显示", "Show in Scav Loot Transfer", "Показывать при переносе добычи Дикого",
                "在 Scav 撤离后的战利品转移界面显示 Scav 角色 3D 模型。",
                "Show the Scav 3D character model on the post-raid Scav loot transfer screen.",
                "Показывать 3D-модель Дикого на экране переноса добычи после рейда.");

            AnimateWeapon = BindSetting(
                "Appearance",
                "AnimateWeapon",
                false,
                "Play random weapon inspect, reload, and gesture animations on the GEAR character model (default: off).",
                null,
                45,
                "外观与交互", "Appearance & Controls", "Внешний вид и управление",
                "播放角色检查动画", "Play Weapon Inspect Animations", "Анимации осмотра оружия",
                "开启后角色持枪时会随机播放检视武器、换弹及手势动画；关闭时仅保持站立持枪和自然呼吸起伏（默认关闭）。",
                "Play random weapon inspections, reloads and gestures. When disabled, the character stands idle and breathes normally. Disabled by default.",
                "Проигрывать случайные анимации осмотра оружия, перезарядки и жестов. Если настройка отключена, персонаж стоит с оружием в руках и спокойно дышит. По умолчанию отключено.");

            EnableWheelCameraControl = BindSetting(
                "Appearance",
                "EnableWheelCameraControl",
                false,
                "Use mouse wheel to zoom and middle-mouse drag to pan horizontally and vertically on the GEAR screen (matching OVERALL).",
                null,
                42,
                "外观与交互", "Appearance & Controls", "Внешний вид и управление",
                "角色模型滚轮操作", "Mouse Wheel Camera Control", "Управление камерой колесом",
                "开启后在 GEAR 页面滚动滚轮可放大/缩小角色模型，按住滚轮键（中键）拖动可自由平移镜头，与 OVERALL 界面一致（默认关闭）。",
                "On the GEAR tab, scroll to zoom or hold the middle mouse button and drag to pan, just like on the OVERALL tab. Disabled by default.",
                "На вкладке «Снаряжение» вращайте колёсико мыши, чтобы изменить масштаб. Удерживайте среднюю кнопку мыши и перемещайте мышь, чтобы сдвинуть камеру. По умолчанию отключено.");

            CameraDistance = BindSetting(
                "Appearance",
                "CameraDistance",
                0f,
                "Camera distance relative to the default view. Negative zooms in, positive zooms out.",
                new AcceptableValueRange<float>(-100f, 100f),
                41,
                "外观与交互", "Appearance & Controls", "Внешний вид и управление",
                "摄像机距离 (%)", "Camera Distance (%)", "Расстояние до камеры (%)",
                "设置默认距离。负值拉近，正值拉远。双击角色空白处恢复构图。",
                "Default distance. Negative zooms in, positive zooms out. Double-click the preview to reset.",
                "Отрицательные значения приближают камеру, положительные — отдаляют. Дважды щёлкните левой кнопкой мыши по модели, чтобы сбросить вид.");

            RememberRotation = BindSetting(
                "Appearance",
                "RememberRotation",
                true,
                "Keep the character facing the direction you chose when switching tabs or changing weapons.",
                null,
                40,
                "外观与交互", "Appearance & Controls", "Внешний вид и управление",
                "记住旋转角度", "Remember Rotation Angle", "Запоминать угол поворота",
                "切换标签页或更换武器后保留拖拽旋转后的朝向角度。",
                "Keep the character facing the direction you chose when switching tabs or changing weapons.",
                "Сохранять угол поворота модели при переключении вкладок и смене оружия.");

            RotationSpeedMultiplier = BindSetting(
                "Appearance",
                "RotationSpeedMultiplier",
                1.0f,
                "Speed multiplier when left-click dragging on the empty character area to rotate the model.",
                new AcceptableValueRange<float>(0.2f, 3.0f),
                30,
                "外观与交互", "Appearance & Controls", "Внешний вид и управление",
                "拖拽旋转灵敏度", "Drag Rotation Sensitivity", "Чувствительность вращения",
                "左键拖拽空白区域旋转角色的速度倍率。",
                "Speed multiplier when left-click dragging on the empty character area to rotate the model.",
                "Множитель скорости вращения модели при перетаскивании левой кнопкой мыши.");

            DefaultYawOffset = BindSetting(
                "Appearance",
                "DefaultYawOffset",
                0.0f,
                "Initial horizontal rotation offset (in degrees) when the character model loads.",
                new AcceptableValueRange<float>(-180f, 180f),
                20,
                "外观与交互", "Appearance & Controls", "Внешний вид и управление",
                "初始朝向偏移", "Initial Yaw Offset", "Начальный угол поворота",
                "角色初始朝向的水平旋转偏移（度）。",
                "Initial horizontal rotation offset (in degrees) when the character model loads.",
                "Начальное горизонтальное смещение угла поворота модели (в градусах).");

            SmoothZoom = BindSetting("Appearance", "SmoothZoom", true, "Smooth wheel zoom.", null, 39,
                "外观与交互", "Appearance & Controls", "Внешний вид и управление",
                "平滑缩放", "Smooth Zoom", "Плавное масштабирование",
                "滚轮缩放时平滑移动镜头。双击左键重置视角，双击中键仅重置镜头。",
                "Smooth mouse wheel zoom. Double-click the left mouse button to reset the view or the middle button to reset only the camera.",
                "Плавное масштабирование колёсиком мыши. Двойной щелчок левой кнопкой сбрасывает весь вид, а средней — только положение камеры.");
            RememberCamera = BindSetting("Appearance", "RememberCamera", true, "Remember zoom and pan.", null, 38,
                "外观与交互", "Appearance & Controls", "Внешний вид и управление",
                "记住镜头距离和平移", "Remember Zoom and Pan", "Запоминать положение камеры",
                "记住滚轮缩放与中键平移。载入带构图的布局时优先使用该构图。",
                "Remember wheel zoom and pan. Loading a layout with its own framing takes priority.",
                "Запоминать масштаб и смещение камеры. Если в макете сохранены настройки камеры, они имеют приоритет.");
            LastView = Config.Bind("Appearance", "LastCameraView", "",
                new ConfigDescription("Last camera offsets.", null, new ConfigurationManagerAttributes { Browsable = false }));
            ShowcaseKey = BindSetting("Showcase", "ToggleSlots", KeyboardShortcut.Empty,
                "Toggle equipment slots on the GEAR tab. Unbound by default.", null, 10,
                "展示模式", "Showcase", "Режим просмотра",
                "显示或隐藏装备槽", "Toggle Equipment Slots", "Скрыть или показать слоты",
                "默认未绑定。设置快捷键后可在装备页面隐藏或显示槽位，离开页面时自动恢复。",
                "Assign a shortcut to hide or show equipment slots on the GEAR tab. Leaving the tab restores them. Unbound by default.",
                "По умолчанию клавиша не назначена. Назначьте клавишу, чтобы скрывать и показывать слоты на вкладке «Снаряжение». При выходе с вкладки их видимость восстанавливается.");
            HoldShowcase = BindSetting("Showcase", "HoldShowcase", false, "Hold the shortcut to hide slots.", null, 11,
                "展示模式", "Showcase", "Режим просмотра",
                "按住快捷键隐藏", "Hold to Hide", "Скрывать при удержании",
                "松开快捷键恢复槽位。眼睛按钮仍为点击切换。", "Release the key to restore slots. The eye still toggles with a click.",
                "Отпустите клавишу, чтобы вернуть слоты. Щелчок по значку глаза по-прежнему переключает видимость слотов.");
            ShowEye = BindSetting("Showcase", "ShowEye", false, "Show the eye button.", null, 9,
                "展示模式", "Showcase", "Режим просмотра",
                "显示眼睛按钮", "Show Eye Button", "Показывать значок глаза",
                "点击眼睛按钮切换装备槽位显隐。", "Click the eye to hide or restore equipment slots.",
                "Нажмите на глаз, чтобы скрыть или вернуть слоты.");
            LayoutControl.Shown[LayoutControl.Eye] = ShowEye;
            LayoutControl.Shown[LayoutControl.List] = BindControlSwitch("List", 8, "套装列表", "Preset List", "список комплектов");
            LayoutControl.Shown[LayoutControl.Name] = BindControlSwitch("Name", 7, "套装名称", "Preset Name", "название комплекта");
            LayoutControl.Shown[LayoutControl.Save] = BindControlSwitch("Save", 6, "套装保存按钮", "Preset Save Button", "кнопку сохранения комплекта");
            LayoutControl.ReadLegacy(Config);

            PositionX = BindSetting(
                "Transform",
                "PositionX",
                0.20f,
                "Horizontal offset relative to the center of the equipment panel (default: 0.20).",
                new AcceptableValueRange<float>(-1.5f, 1.5f),
                10,
                "角色模型位置调整", "Character Model Position", "Положение модели персонажа",
                "水平偏移 X", "Horizontal Offset (X)", "Смещение по горизонтали (X)",
                "3D 模型相对装备栏中心的水平偏移（默认为 0.20）。",
                "Horizontal offset relative to the center of the equipment panel (default: 0.20).",
                "Горизонтальное смещение модели относительно центра панели экипировки (по умолчанию: 0.20).");

            PositionY = BindSetting(
                "Transform",
                "PositionY",
                -1.30f,
                "Vertical offset relative to the equipment panel center (default: -1.30).",
                new AcceptableValueRange<float>(-2.5f, 1.0f),
                5,
                "角色模型位置调整", "Character Model Position", "Положение модели персонажа",
                "垂直偏移 Y", "Vertical Offset (Y)", "Смещение по вертикали (Y)",
                "3D 模型相对装备栏中心的垂直偏移（默认为 -1.30）。",
                "Vertical offset relative to the equipment panel center (default: -1.30).",
                "Вертикальное смещение модели относительно центра панели экипировки (по умолчанию: -1.30).");

            PositionZ = BindSetting(
                "Transform",
                "PositionZ",
                5.00f,
                "Higher values move the model farther from the camera and make it appear smaller. The default is 5.00.",
                new AcceptableValueRange<float>(2.0f, 10.0f),
                0,
                "角色模型位置调整", "Character Model Position", "Положение модели персонажа",
                "纵深偏移 Z", "Depth Offset (Z)", "Смещение по глубине (Z)",
                "3D 模型相对预览相机的纵深距离（越大越靠后、视觉越小，默认为 5.00）。",
                "Higher values move the model farther from the camera and make it appear smaller. The default is 5.00.",
                "Чем больше значение, тем дальше модель от камеры и тем меньше она выглядит. По умолчанию — 5,00.");

            EnableLayoutEditor = BindSetting(
                "Layout Editor",
                "EnableLayoutEditor",
                false,
                "Open the Layout Editor on the GEAR tab.",
                null,
                -10,
                "布局编辑器", "Layout Editor", "Редактор макета",
                "打开布局编辑器（GUI）", "Open Layout Editor (GUI)", "Открыть редактор макета (GUI)",
                "在装备页面调整槽位和控件的位置、大小与不透明度，保存布局或导入导出 JSON。",
                "Adjust the position, size and opacity of slots and controls on the GEAR tab. Save layouts or import and export JSON.",
                "На вкладке «Снаряжение» настройте положение, размеры и непрозрачность слотов и элементов интерфейса. Макеты можно сохранять, импортировать и экспортировать в формате JSON.");
        }

        private ConfigEntry<bool> BindControlSwitch(string key, int order, string zh, string en, string ru)
        {
            return BindSetting("Preset Bar", "Show" + key, true, "Show " + en, null, order,
                "展示模式", "Showcase", "Режим просмотра",
                "显示" + zh, "Show " + en, "Показывать " + ru,
                "位置、大小和不透明度可在布局编辑器中调整。",
                "Adjust position, size and opacity in the Layout Editor.",
                "Положение, размер и непрозрачность настраиваются в редакторе макета.");
        }

        private ConfigEntry<T> BindSetting<T>(
            string section,
            string key,
            T defaultValue,
            string baseDescription,
            AcceptableValueBase acceptableValues,
            int order,
            string categoryZh, string categoryEn, string categoryRu,
            string nameZh, string nameEn, string nameRu,
            string descZh, string descEn, string descRu)
        {
            ConfigurationManagerAttributes attr = Localization.Register(
                order,
                categoryZh, categoryEn, categoryRu,
                nameZh, nameEn, nameRu,
                descZh, descEn, descRu);

            ConfigEntry<T> entry = Config.Bind(
                section,
                key,
                defaultValue,
                new ConfigDescription(baseDescription, acceptableValues, attr));

            Localization.BindEntry(entry, attr);
            return entry;
        }

        private static PreviewChange ChangeFor(ConfigEntryBase entry)
        {
            if (entry != null && entry.Definition.Section == "Preset Bar") return PreviewChange.PresetBar;
            if (entry == Language) return PreviewChange.Language;
            if (entry == LayoutMode || entry == VerticalWeaponFacing) return PreviewChange.Layout;
            if (entry == PositionX) return PreviewChange.X | PreviewChange.Transform;
            if (entry == PositionY) return PreviewChange.Y | PreviewChange.Transform;
            if (entry == PositionZ) return PreviewChange.Z | PreviewChange.Transform | PreviewChange.Camera;
            if (entry == CameraDistance) return PreviewChange.Distance | PreviewChange.Camera;
            if (entry == RememberCamera) return PreviewChange.Memory;
            if (entry == LastView) return PreviewChange.None;
            if (entry == ShowEye ||
                entry == ShowcaseKey || entry == HoldShowcase || entry == EnableLayoutEditor) return PreviewChange.Showcase;
            if (entry == DefaultYawOffset) return PreviewChange.Yaw;
            if (entry == AnimateWeapon) return PreviewChange.Animation;
            if (entry == RotationSpeedMultiplier) return PreviewChange.Speed;
            if (entry == EnableWheelCameraControl || entry == SmoothZoom) return PreviewChange.Camera;
            if (entry == RememberRotation) return PreviewChange.None;
            return PreviewChange.Context;
        }

        private void OnSettingChanged(object sender, SettingChangedEventArgs e)
        {
            ConfigEntryBase entry = e == null ? null : e.ChangedSetting;
#if PREVIEW_DIAGNOSTICS
            if (entry == _diagnostics) return;
#endif
            int changes = (int)ChangeFor(entry);
            if (changes == 0) return;
            int previous;
            do
            {
                previous = _pendingChanges;
            } while (Interlocked.CompareExchange(ref _pendingChanges, previous | changes, previous) != previous);
        }

        internal void Update()
        {
#if PREVIEW_DIAGNOSTICS
            Report();
#endif
            PreviewChange changes = (PreviewChange)Interlocked.Exchange(ref _pendingChanges, 0);
            if (changes == PreviewChange.None) return;
            if ((changes & PreviewChange.Memory) != 0 && !RememberCamera.Value) LastView.Value = string.Empty;
#if PREVIEW_DIAGNOSTICS
            _settings++;
            if ((changes & PreviewChange.Context) != 0) _context++;
#endif
            if ((changes & PreviewChange.Language) != 0)
            {
                string currentLang = Language != null ? Language.Value : Localization.LangEn;
                if (!string.Equals(currentLang, _lastLanguage, StringComparison.Ordinal))
                {
                    _lastLanguage = currentLang;
                    Localization.ApplyAll();
                    Localization.RefreshConfigurationManager();
                }
            }

            if (changes == PreviewChange.Language) return;

            for (int i = Controllers.Count - 1; i >= 0; i--)
            {
                GearPreviewHost host = Controllers[i];
                if (host == null)
                {
                    Controllers.RemoveAt(i);
                    continue;
                }
                host.Controller.ApplySettingsLive(changes);
            }
        }

        public override bool Unload()
        {
            Config.SettingChanged -= OnSettingChanged;

            if (_harmony != null)
            {
                _harmony.UnpatchSelf();
                _harmony = null;
            }

            for (int i = Controllers.Count - 1; i >= 0; i--)
            {
                if (Controllers[i] == null) continue;
                Controllers[i].Controller.RestoreForUnload();
                Destroy(Controllers[i]);
            }
            Controllers.Clear();

            if (_templateHolder != null)
            {
                Destroy(_templateHolder);
                _templateHolder = null;
                _modelViewTemplate = null;
                OverallLightsTemplate = null;
                OverallCameraImageTemplate = null;
                OverallUsesCameraImage = false;
            }

            Localization.Clear();

            if (_runtime != null) _runtime.Owner = null;
            return true;
        }

        internal static void CaptureTemplate(InventoryScreen screen)
        {
            if (_modelViewTemplate != null || screen == null || screen._overallScreen == null)
                return;

            InventoryPlayerModelWithStatsWindow statsWindow = screen._overallScreen.PlayerModelWithStatsWindow;
            if (statsWindow == null || statsWindow._playerModelView == null)
                return;

            if (statsWindow._rotator != null && statsWindow._rotator._rotationSpeed > 0f)
                BaseRotationSpeed = statsWindow._rotator._rotationSpeed;

            _templateHolder = new GameObject("LiveGearPreview_TemplateHolder");
            _templateHolder.SetActive(false);
            DontDestroyOnLoad(_templateHolder);

            GameObject cloned = Instantiate(statsWindow._playerModelView.gameObject, _templateHolder.transform, false);
            cloned.name = "PlayerModelViewTemplate";
            _modelViewTemplate = cloned.GetComponent<PlayerModelView>();

            Camera origCam = statsWindow._playerModelView.GetComponentInChildren<Camera>(true);
            var windowCamImages = statsWindow.GetComponentsInChildren<CameraImage>(true);
            if (origCam != null && windowCamImages != null)
            {
                for (int i = 0; i < windowCamImages.Length; i++)
                {
                    if (windowCamImages[i] != null && windowCamImages[i].targetCamera == origCam)
                    {
                        OverallUsesCameraImage = true;
                        OverallCameraImageTemplate = windowCamImages[i];
                        break;
                    }
                }
            }

            var lights = screen._overallScreen.GetComponentsInChildren<Light>(true);
            if (lights != null && lights.Length > 0)
            {
                List<Light> captured = new List<Light>(lights.Length);
                for (int i = 0; i < lights.Length; i++)
                {
                    if (lights[i] == null) continue;
                    GameObject lightCopy = Instantiate(lights[i].gameObject, _templateHolder.transform, false);
                    Light l = lightCopy.GetComponent<Light>();
                    if (l != null) captured.Add(l);
                }
                if (captured.Count > 0)
                    OverallLightsTemplate = captured.ToArray();
            }
        }

        internal static PlayerModelView GetPlayerModelViewTemplate(ItemsPanel panel)
        {
            if (_modelViewTemplate != null)
                return _modelViewTemplate;

            if (panel != null)
            {
                InventoryScreen parentInv = panel.GetComponentInParent<InventoryScreen>();
                if (parentInv != null)
                    CaptureTemplate(parentInv);
            }

            if (_modelViewTemplate == null && CommonUI.Instance != null && CommonUI.Instance.InventoryScreen != null)
                CaptureTemplate(CommonUI.Instance.InventoryScreen);

            return _modelViewTemplate;
        }

        internal static void ShowGearModel(ItemsPanel panel, EquipmentTab tab, bool inRaid, bool isScavScreen)
        {
            if (panel == null || tab == null)
                return;

            GearPreviewHost host = GearPreviewHost.Find(tab);
            if (host == null)
            {
                host = tab.gameObject.AddComponent(Il2CppType.Of<GearPreviewHost>()).Cast<GearPreviewHost>();
                host.Controller.BindContext(panel, tab);
                Controllers.Add(host);
            }

            host.Controller.ShowForGear(panel, tab, inRaid, isScavScreen);
        }

        internal static void Forget(GearPreviewHost host)
        {
            Controllers.Remove(host);
        }

        internal static void HideForEquipmentTab(EquipmentTab tab)
        {
            if (tab != null) GearPreviewHost.Find(tab)?.Controller.HideView();
        }

        internal static void CleanupForItemsPanel(ItemsPanel panel, bool isRaidClose, bool forceFullCleanup)
        {
            if (panel == null || panel._equipmentPanel == null)
                return;

            GearModelController controller = GearPreviewHost.Find(panel._equipmentPanel)?.Controller;
            if (controller == null)
                return;

            if (forceFullCleanup || controller.LastIsScavScreen)
            {
                controller.Cleanup();
                return;
            }

            if (isRaidClose || controller.LastInRaid)
            {
                if (CacheInRaid != null && CacheInRaid.Value)
                    controller.SuspendForClose();
                else
                    controller.Cleanup();
                return;
            }

            controller.SuspendForClose();
        }

        internal static void CleanupRaidControllers()
        {
            for (int i = Controllers.Count - 1; i >= 0; i--)
            {
                GearPreviewHost host = Controllers[i];
                if (host == null)
                {
                    Controllers.RemoveAt(i);
                    continue;
                }

                if (host.Controller.LastInRaid || host.Controller.LastIsScavScreen)
                    host.Controller.Cleanup();
            }
        }

        internal static void LogWarning(string msg)
        {
            if (_logger != null) _logger.LogWarning(msg);
        }

        internal static void LogError(string msg)
        {
            if (_logger != null) _logger.LogError(msg);
        }
    }
}

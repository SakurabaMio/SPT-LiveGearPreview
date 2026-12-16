using System;
using System.Collections.Generic;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using EFT.UI;
using HarmonyLib;
using UnityEngine;

[assembly: System.Reflection.AssemblyVersion("1.4.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.4.0.0")]
[assembly: System.Reflection.AssemblyTitle("Live Gear Preview")]
[assembly: System.Reflection.AssemblyCompany("SakurabaMio")]

namespace LiveGearPreview
{
    [Flags]
    internal enum PreviewChange
    {
        None = 0, Context = 1, Language = 2, Layout = 4, Transform = 8,
        Yaw = 16, Animation = 32, Speed = 64, Camera = 128, Silhouette = 256
    }

    [BepInPlugin(Id, "Live Gear Preview", "1.4.0")]
    [BepInProcess("EscapeFromTarkov.exe")]
    public sealed class Plugin : BaseUnityPlugin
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
        internal static ConfigEntry<bool> HideSilhouette;
        internal static ConfigEntry<bool> AnimateWeapon;
        internal static ConfigEntry<bool> EnableWheelCameraControl;
        internal static ConfigEntry<bool> RememberRotation;
        internal static ConfigEntry<float> RotationSpeedMultiplier;
        internal static ConfigEntry<float> DefaultYawOffset;
        internal static ConfigEntry<float> ModelScale;
        internal static ConfigEntry<float> PositionX;
        internal static ConfigEntry<float> PositionY;
        internal static ConfigEntry<float> PositionZ;
        internal static ConfigEntry<bool> EnableLayoutEditor;

        internal static float BaseRotationSpeed = 0.45f;
        internal static Light[] OverallLightsTemplate;
        internal static bool OverallUsesCameraImage;
        internal static CameraImage OverallCameraImageTemplate;

        private static Plugin _instance;
        private static ManualLogSource _logger;
        private static GameObject _templateHolder;
        private static PlayerModelView _modelViewTemplate;
        private static readonly List<GearModelController> Controllers = new List<GearModelController>(2);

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
            if (report != _lastReport) Logger.LogInfo(report);
            _lastReport = report;
        }
#endif
        private string _lastLanguage;

        private void Awake()
        {
            _instance = this;
            _logger = Logger;

            Configure();

            if (!ReflectionCache.Initialize(Logger))
                return;

            _harmony = new Harmony(Id);
            try
            {
                Patches.Install(_harmony);
                Config.SettingChanged += OnSettingChanged;
                Logger.LogInfo("Live Gear Preview loaded.");
            }
            catch (Exception ex)
            {
                _harmony.UnpatchSelf();
                _harmony = null;
                Logger.LogError("Failed to install patches: " + ex);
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
                "Выберите горизонтальный, вертикальный, стандартный макет или Custom 1–3. Сохраните макет в редакторе для загрузки при запуске.");

            VerticalWeaponFacing = BindSetting(
                "General",
                "VerticalWeaponFacing",
                FacingMuzzleUp,
                "Weapon muzzle direction when weapon slots are rotated vertically.",
                new AcceptableValueList<string>(FacingMuzzleUp, FacingMuzzleDown),
                88,
                "常规", "General", "Основные",
                "竖向武器枪口朝向", "Vertical Weapon Orientation", "Ориентация верт. оружия",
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
                "Keep the 3D character preview cached while hidden between Tab presses during a raid (0 FPS impact when closed, freed automatically at raid end).",
                null,
                65,
                "显示范围", "Visibility", "Видимость",
                "战局内缓存角色预览", "Cache Preview During Raid", "Кэшировать модель в рейде",
                "开启后同局内关闭背包仅隐藏模型而不销毁，战局后期重开背包也能秒开（战局结束时自动释放）；关闭则每次关背包立即释放。",
                "Keep the 3D preview cached (hidden with 0 FPS cost) between Tab presses during a raid for instant reopen, releasing automatically at raid end.",
                "Сохранять 3D-модель скрытой (0 нагрузки на FPS) при закрытии инвентаря в рейде для мгновенного открытия и выгружать по завершении рейда.");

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

            HideSilhouette = BindSetting(
                "Appearance",
                "HideSilhouette",
                true,
                "Automatically hide the vanilla character_pmc silhouette image behind equipment slots while 3D preview is active.",
                null,
                50,
                "外观与交互", "Appearance & Controls", "Внешний вид и управление",
                "自动隐藏原版剪影", "Auto-Hide PMC Silhouette", "Скрывать силуэт ЧВК",
                "显示 3D 模型时自动隐藏装备栏背后的 character_pmc 纯色人物剪影。",
                "Automatically hide the vanilla character_pmc silhouette image behind equipment slots while 3D preview is active.",
                "Автоматически скрывать стандартный силуэт character_pmc за слотами экипировки при активном 3D-превью.");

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
                "Play random weapon inspect, reload, and gesture animations. When off, the character keeps a calm breathing idle stance (default: off).",
                "Проигрывать случайные анимации осмотра оружия, перезарядки и жестов. При выключении персонаж спокойно стоит с дыханием (по умолчанию: выкл).");

            EnableWheelCameraControl = BindSetting(
                "Appearance",
                "EnableWheelCameraControl",
                false,
                "Use mouse wheel to zoom and middle-mouse drag to pan vertically on the GEAR screen (matching OVERALL).",
                null,
                42,
                "外观与交互", "Appearance & Controls", "Внешний вид и управление",
                "角色模型滚轮操作", "Mouse Wheel Camera Control", "Управление камерой колесом",
                "开启后在 GEAR 页面滚动滚轮可放大/缩小角色模型，按住滚轮键（中键）上下拖动可上下平移镜头，与 OVERALL 界面一致（默认关闭）。",
                "When enabled, scroll mouse wheel to zoom and middle-click drag to pan vertically on the GEAR tab, matching OVERALL (default: off).",
                "При включении колесо мыши приближает/отдаляет модель, а перетаскивание средней кнопкой смещает камеру вверх и вниз как во вкладке ОБЩЕЕ (по умолчанию: выкл).");

            RememberRotation = BindSetting(
                "Appearance",
                "RememberRotation",
                true,
                "Keep the character's dragged rotation angle across tab switches and weapon updates.",
                null,
                40,
                "外观与交互", "Appearance & Controls", "Внешний вид и управление",
                "记住旋转角度", "Remember Rotation Angle", "Запоминать угол поворота",
                "切换标签页或更换武器后保留拖拽旋转后的朝向角度。",
                "Keep the character's dragged rotation angle across tab switches and weapon updates.",
                "Сохранять повернутый мышью угол модели при переключении вкладок и смене оружия.");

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

            ModelScale = BindSetting(
                "Transform",
                "ModelScale",
                1.10f,
                "Overall scale multiplier for the 3D character model on the GEAR page (default: 1.10).",
                new AcceptableValueRange<float>(0.6f, 1.5f),
                15,
                "位置与缩放", "Transform", "Позиция и масштаб",
                "模型缩放", "Model Scale", "Масштаб модели",
                "GEAR 页面中 3D 角色模型的整体缩放比例（默认为 1.10）。",
                "Overall scale multiplier for the 3D character model on the GEAR page (default: 1.10).",
                "Общий масштаб 3D-модели персонажа на вкладке СНАРЯЖЕНИЕ (по умолчанию: 1.10).");

            PositionX = BindSetting(
                "Transform",
                "PositionX",
                0.20f,
                "Horizontal offset relative to the center of the equipment panel (default: 0.20).",
                new AcceptableValueRange<float>(-1.5f, 1.5f),
                10,
                "位置与缩放", "Transform", "Позиция и масштаб",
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
                "位置与缩放", "Transform", "Позиция и масштаб",
                "垂直偏移 Y", "Vertical Offset (Y)", "Смещение по вертикали (Y)",
                "3D 模型相对装备栏中心的垂直偏移（默认为 -1.30）。",
                "Vertical offset relative to the equipment panel center (default: -1.30).",
                "Вертикальное смещение модели относительно центра панели экипировки (по умолчанию: -1.30).");

            PositionZ = BindSetting(
                "Transform",
                "PositionZ",
                5.00f,
                "Depth distance from the preview camera (larger moves further back; default: 5.00).",
                new AcceptableValueRange<float>(2.0f, 10.0f),
                0,
                "位置与缩放", "Transform", "Позиция и масштаб",
                "纵深偏移 Z", "Depth Offset (Z)", "Смещение по глубине (Z)",
                "3D 模型相对预览相机的纵深距离（越大越靠后、视觉越小，默认为 5.00）。",
                "Depth distance from the preview camera (larger moves further back; default: 5.00).",
                "Дистанция до камеры предпросмотра (чем больше, тем дальше модель; по умолчанию: 5.00).");

            EnableLayoutEditor = BindSetting(
                "Layout Editor",
                "EnableLayoutEditor",
                false,
                "Open the in-game GUI Slot Layout Editor when viewing the GEAR tab.",
                null,
                -10,
                "布局编辑器", "Layout Editor", "Редактор макета",
                "打开槽位布局编辑器 (GUI)", "Open Slot Layout Editor (GUI)", "Открыть редактор слотов (GUI)",
                "打开 GEAR 页面时显示悬浮 GUI 布局编辑器，支持拖拽调整装备槽位位置与尺寸并导出 JSON。",
                "Show the floating GUI slot layout editor on the GEAR tab to drag, resize, and export slot coordinates as JSON.",
                "Показать плавающий GUI-редактор макета на вкладке СНАРЯЖЕНИЕ для перемещения, изменения размера и экспорта координат слотов в JSON.");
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
            if (entry == Language) return PreviewChange.Language;
            if (entry == LayoutMode || entry == VerticalWeaponFacing) return PreviewChange.Layout;
            if (entry == PositionX || entry == PositionY || entry == PositionZ || entry == ModelScale)
                return PreviewChange.Transform;
            if (entry == DefaultYawOffset) return PreviewChange.Yaw;
            if (entry == AnimateWeapon) return PreviewChange.Animation;
            if (entry == RotationSpeedMultiplier) return PreviewChange.Speed;
            if (entry == EnableWheelCameraControl) return PreviewChange.Camera;
            if (entry == HideSilhouette) return PreviewChange.Silhouette;
            if (entry == EnableLayoutEditor || entry == RememberRotation) return PreviewChange.None;
            return PreviewChange.Context;
        }

        private void OnSettingChanged(object sender, SettingChangedEventArgs e)
        {
            ConfigEntryBase entry = e == null ? null : e.ChangedSetting;
#if PREVIEW_DIAGNOSTICS
            if (entry == _diagnostics) return;
#endif
            int changes = (int)ChangeFor(entry);
            int previous;
            do
            {
                previous = _pendingChanges;
            } while (Interlocked.CompareExchange(ref _pendingChanges, previous | changes, previous) != previous);
        }

        private void Update()
        {
#if PREVIEW_DIAGNOSTICS
            Report();
#endif
            PreviewChange changes = (PreviewChange)Interlocked.Exchange(ref _pendingChanges, 0);
            if (changes == PreviewChange.None) return;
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
                GearModelController controller = Controllers[i];
                if (controller == null)
                {
                    Controllers.RemoveAt(i);
                    continue;
                }
                controller.ApplySettingsLive(changes);
            }
        }

        private void OnDestroy()
        {
            Config.SettingChanged -= OnSettingChanged;

            if (_harmony != null)
            {
                _harmony.UnpatchSelf();
                _harmony = null;
            }

            for (int i = Controllers.Count - 1; i >= 0; i--)
            {
                if (Controllers[i] != null)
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

            if (_instance == this)
                _instance = null;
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
            CameraImage[] windowCamImages = statsWindow.GetComponentsInChildren<CameraImage>(true);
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

            Light[] lights = screen._overallScreen.GetComponentsInChildren<Light>(true);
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

            GearModelController controller = tab.GetComponent<GearModelController>();
            if (controller == null)
            {
                controller = tab.gameObject.AddComponent<GearModelController>();
                controller.BindContext(panel, tab);
                Controllers.Add(controller);
            }

            controller.ShowForGear(panel, tab, inRaid, isScavScreen);
        }

        internal static void HideForEquipmentTab(EquipmentTab tab)
        {
            if (tab == null) return;
            GearModelController controller = tab.GetComponent<GearModelController>();
            if (controller != null)
                controller.HideView();
        }

        internal static void CleanupForItemsPanel(ItemsPanel panel, bool isRaidClose, bool forceFullCleanup)
        {
            if (panel == null || panel._equipmentPanel == null)
                return;

            GearModelController controller = panel._equipmentPanel.GetComponent<GearModelController>();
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
                GearModelController controller = Controllers[i];
                if (controller == null)
                {
                    Controllers.RemoveAt(i);
                    continue;
                }

                if (controller.LastInRaid || controller.LastIsScavScreen)
                    controller.Cleanup();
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

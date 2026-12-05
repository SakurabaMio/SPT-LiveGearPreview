using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using EFT.UI;
using HarmonyLib;
using UnityEngine;

[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]
[assembly: AssemblyTitle("Live Gear Preview")]
[assembly: AssemblyCompany("SakurabaMio")]

namespace LiveGearPreview
{
    [BepInPlugin(Id, "Live Gear Preview", "1.0.0")]
    [BepInProcess("EscapeFromTarkov.exe")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal const string Id = "com.mio.spt.livegearpreview";

        internal static ConfigEntry<string> Language;
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> ShowInMenu;
        internal static ConfigEntry<bool> ShowInRaid;
        internal static ConfigEntry<bool> ShowInScavTransfer;
        internal static ConfigEntry<bool> HideSilhouette;
        internal static ConfigEntry<bool> RememberRotation;
        internal static ConfigEntry<float> RotationSpeedMultiplier;
        internal static ConfigEntry<float> DefaultYawOffset;
        internal static ConfigEntry<float> ModelScale;
        internal static ConfigEntry<float> PositionX;
        internal static ConfigEntry<float> PositionY;
        internal static ConfigEntry<float> PositionZ;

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
        private int _settingsDirty;
        private int _languageDirty;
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

            Language = BindSetting(
                "General",
                "Language",
                Localization.LangEn,
                "Select F12 configuration menu display language / 选择 F12 配置界面显示语言。",
                null,
                new AcceptableValueList<string>(Localization.LangEn, Localization.LangZh),
                100,
                "常规", "General",
                "语言 / Language", "Language / 语言",
                "切换 F12 配置菜单的中英文显示。",
                "Switch F12 configuration menu display language between English and Chinese.");

            _lastLanguage = Language.Value;
            Localization.ApplyAll();

            Enabled = BindSetting(
                "General",
                "Enabled",
                true,
                "Display the live 3D character model behind the left equipment slots on the GEAR tab. Applies immediately.",
                null,
                null,
                90,
                "常规", "General",
                "启用 GEAR 3D 角色预览", "Enable 3D Gear Preview",
                "在背包 GEAR（装备）页面左侧装备栏后方显示实时 3D 角色模型。修改后立即生效。",
                "Display the live 3D character model behind the left equipment slots on the GEAR tab. Applies immediately.");

            ShowInMenu = BindSetting(
                "Visibility",
                "ShowInMenu",
                true,
                "Show the 3D character model on the GEAR tab in the main menu, stash, and hideout.",
                null,
                null,
                80,
                "显示范围", "Visibility",
                "在仓库 / 主菜单显示", "Show in Stash / Menu",
                "在主菜单、仓库及藏身处打开背包 GEAR 页面时显示 3D 角色模型。",
                "Show the 3D character model on the GEAR tab in the main menu, stash, and hideout.");

            ShowInRaid = BindSetting(
                "Visibility",
                "ShowInRaid",
                true,
                "Show the 3D character model on the GEAR tab while in raid (automatically released when closing inventory).",
                null,
                null,
                70,
                "显示范围", "Visibility",
                "在战局内背包显示", "Show in Raid Inventory",
                "在战局内打开背包 GEAR 页面时显示 3D 角色模型（关闭背包即释放，不影响战局帧率）。",
                "Show the 3D character model on the GEAR tab while in raid (automatically released when closing inventory).");

            ShowInScavTransfer = BindSetting(
                "Visibility",
                "ShowInScavTransfer",
                true,
                "Show the Scav 3D character model on the post-raid Scav loot transfer screen.",
                null,
                null,
                60,
                "显示范围", "Visibility",
                "在 Scav 战利品转移界面显示", "Show in Scav Loot Transfer",
                "在 Scav 撤离后的战利品转移界面显示 Scav 角色 3D 模型。",
                "Show the Scav 3D character model on the post-raid Scav loot transfer screen.");

            HideSilhouette = BindSetting(
                "Appearance",
                "HideSilhouette",
                true,
                "Automatically hide the vanilla character_pmc silhouette image behind equipment slots while 3D preview is active.",
                null,
                null,
                50,
                "外观与交互", "Appearance & Controls",
                "自动隐藏原版剪影", "Auto-Hide PMC Silhouette",
                "显示 3D 模型时自动隐藏装备栏背后的 character_pmc 纯色人物剪影。",
                "Automatically hide the vanilla character_pmc silhouette image behind equipment slots while 3D preview is active.");

            RememberRotation = BindSetting(
                "Appearance",
                "RememberRotation",
                true,
                "Keep the character's dragged rotation angle across tab switches and weapon updates.",
                null,
                null,
                40,
                "外观与交互", "Appearance & Controls",
                "记住旋转角度", "Remember Rotation Angle",
                "切换标签页或更换武器后保留拖拽旋转后的朝向角度。",
                "Keep the character's dragged rotation angle across tab switches and weapon updates.");

            RotationSpeedMultiplier = BindSetting(
                "Appearance",
                "RotationSpeedMultiplier",
                1.0f,
                "Speed multiplier when left-click dragging on the empty character area to rotate the model.",
                null,
                new AcceptableValueRange<float>(0.2f, 3.0f),
                30,
                "外观与交互", "Appearance & Controls",
                "拖拽旋转灵敏度", "Drag Rotation Sensitivity",
                "左键拖拽空白区域旋转角色的速度倍率。",
                "Speed multiplier when left-click dragging on the empty character area to rotate the model.");

            DefaultYawOffset = BindSetting(
                "Appearance",
                "DefaultYawOffset",
                0.0f,
                "Initial horizontal rotation offset (in degrees) when the character model loads.",
                null,
                new AcceptableValueRange<float>(-180f, 180f),
                20,
                "外观与交互", "Appearance & Controls",
                "初始朝向偏移", "Initial Yaw Offset",
                "角色初始朝向的水平旋转偏移（度）。",
                "Initial horizontal rotation offset (in degrees) when the character model loads.");

            ModelScale = BindSetting(
                "Transform",
                "ModelScale",
                1.0f,
                "Overall scale multiplier for the 3D character model on the GEAR page.",
                null,
                new AcceptableValueRange<float>(0.6f, 1.5f),
                15,
                "位置与缩放", "Transform",
                "模型缩放", "Model Scale",
                "GEAR 页面中 3D 角色模型的整体缩放比例。",
                "Overall scale multiplier for the 3D character model on the GEAR page.");

            PositionX = BindSetting(
                "Transform",
                "PositionX",
                0.0f,
                "Horizontal offset relative to the center of the equipment panel.",
                null,
                new AcceptableValueRange<float>(-1.5f, 1.5f),
                10,
                "位置与缩放", "Transform",
                "水平偏移 X", "Horizontal Offset (X)",
                "3D 模型相对装备栏中心的水平偏移。",
                "Horizontal offset relative to the center of the equipment panel.");

            PositionY = BindSetting(
                "Transform",
                "PositionY",
                -1.0f,
                "Vertical offset relative to the equipment panel center (vanilla default: -1.0).",
                null,
                new AcceptableValueRange<float>(-2.5f, 1.0f),
                5,
                "位置与缩放", "Transform",
                "垂直偏移 Y", "Vertical Offset (Y)",
                "3D 模型相对装备栏中心的垂直偏移（原版默认为 -1.0）。",
                "Vertical offset relative to the equipment panel center (vanilla default: -1.0).");

            PositionZ = BindSetting(
                "Transform",
                "PositionZ",
                5.0f,
                "Depth distance from the preview camera (larger moves further back; vanilla default: 5.0).",
                null,
                new AcceptableValueRange<float>(2.0f, 10.0f),
                0,
                "位置与缩放", "Transform",
                "纵深偏移 Z", "Depth Offset (Z)",
                "3D 模型相对预览相机的纵深距离（越大越靠后、视觉越小，原版默认为 5.0）。",
                "Depth distance from the preview camera (larger moves further back; vanilla default: 5.0).");
        }

        private ConfigEntry<T> BindSetting<T>(
            string section,
            string key,
            T defaultValue,
            string baseDescription,
            object unused,
            AcceptableValueBase acceptableValues,
            int order,
            string categoryZh, string categoryEn,
            string nameZh, string nameEn,
            string descZh, string descEn)
        {
            ConfigurationManagerAttributes attr = Localization.Register(
                order,
                categoryZh, categoryEn,
                nameZh, nameEn,
                descZh, descEn);

            ConfigEntry<T> entry = Config.Bind(
                section,
                key,
                defaultValue,
                new ConfigDescription(baseDescription, acceptableValues, attr));

            Localization.BindEntry(entry, attr);
            return entry;
        }

        private void OnSettingChanged(object sender, SettingChangedEventArgs e)
        {
            if (e != null && e.ChangedSetting == Language)
                Interlocked.Exchange(ref _languageDirty, 1);

            Interlocked.Exchange(ref _settingsDirty, 1);
        }

        private void Update()
        {
            if (Interlocked.Exchange(ref _languageDirty, 0) != 0)
            {
                string currentLang = Language != null ? Language.Value : Localization.LangEn;
                if (!string.Equals(currentLang, _lastLanguage, StringComparison.Ordinal))
                {
                    _lastLanguage = currentLang;
                    Localization.ApplyAll();
                    Localization.RefreshConfigurationManager();
                }
            }

            if (Interlocked.Exchange(ref _settingsDirty, 0) == 0)
                return;

            for (int i = Controllers.Count - 1; i >= 0; i--)
            {
                GearModelController controller = Controllers[i];
                if (controller == null)
                {
                    Controllers.RemoveAt(i);
                    continue;
                }
                controller.ApplySettingsLive();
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

        internal static void CleanupForItemsPanel(ItemsPanel panel)
        {
            if (panel == null || panel._equipmentPanel == null)
                return;

            GearModelController controller = panel._equipmentPanel.GetComponent<GearModelController>();
            if (controller != null)
                controller.Cleanup();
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

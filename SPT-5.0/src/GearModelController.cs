using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using CancellationToken = Il2CppSystem.Threading.CancellationToken;
using Task = Il2CppSystem.Threading.Tasks.Task;
using WeaponTask = Il2CppSystem.Threading.Tasks.Task<UnityEngine.GameObject>;
using AnimationSystem;
using Comfort.Common;
using Diz.Binding;
using Diz.DependencyManager;
using Diz.Jobs;
using Diz.Resources;
using EFT;
using EFT.AssetsManager;
using EFT.CameraControl;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.Utilities;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static UnityEngine.Object;

namespace LiveGearPreview
{
    // Only expose Unity messages to the injector. Layout DTOs and callbacks stay managed.
    internal sealed class GearPreviewHost : MonoBehaviour
    {
        public GearPreviewHost(IntPtr pointer) : base(pointer) { }

        internal readonly GearModelController Controller = new();

        internal static GearPreviewHost Find(EquipmentTab tab)
        {
            return tab.GetComponent(Il2CppType.Of<GearPreviewHost>())?.Cast<GearPreviewHost>();
        }

        private void OnGUI() => Controller.OnGUI();
        private void LateUpdate() => Controller.LateUpdate();
        private void OnDisable() => Controller.OnDisable();
        private void OnDestroy()
        {
            Plugin.Forget(this);
            Controller.OnDestroy();
        }
    }

    internal sealed partial class GearModelController
    {
        private static readonly EquipmentSlot[] WeaponSlots = new[]
        {
            EquipmentSlot.FirstPrimaryWeapon,
            EquipmentSlot.SecondPrimaryWeapon,
            EquipmentSlot.Holster,
            EquipmentSlot.Scabbard
        };

        private const float ZoomStep = 0.12f;
        private const float ZoomOutRange = 1.5f;
        private const float ZoomMinGapToModel = 0.45f;
        private const float PanScaleBase = 0.6048f;
        private const float PanRange = 1.2f;

        private EquipmentTab _equipmentTab;
        private ItemsPanel _itemsPanel;
        private Image _silhouetteImage;
        private bool _silhouetteSearched;
        private bool _silhouetteOriginalEnabled = true;

        private GameObject _container;
        private PlayerModelView _modelView;
        private XCoordRotation _rotator;
        private DragTrigger _dragTrigger;
        private ScrollTrigger _scrollTrigger;
        private Camera _modelCamera;
        private CameraImage _cameraImage;
        private RectTransform _previewSurface;
        private Vector3 _defaultCameraLocalPos;
        private float _defaultCameraNearClip = 0.01f;
        private bool _hasCameraDefaults;

        private PlayerVisualRepresentation _loadedVisual;
        private InventoryController _loadedController;
        private InventoryEquipment _loadedEquipment;
        private string _loadedProfileId;
        private bool _loadedInRaid;
        private bool _hasLoadedModel;
        private int _loadGeneration;

        private MongoID _custBody;
        private MongoID _custFeet;
        private MongoID _custHead;
        private MongoID _custHands;

        private Item _displayedWeapon;
        private string _displayedWeaponVisualHash;
        private Il2CppSystem.Action _weaponChildrenUnsub;
        private Il2CppSystem.Action<RefreshItemEventArgs> _refreshItem;
        private Il2CppSystem.Action<PointerEventData> _dragModel, _scrollModel;
        private readonly List<Il2CppSystem.Action> _slotUnsubs = new List<Il2CppSystem.Action>(4);
        private InventoryController _subscribedEventController;

        private volatile bool _weaponDirty;
        private int _modRefreshDelayFrames;
        private bool _forceWeaponRefresh;
        private int _weaponSwapGen;
        private Task _pendingBundleTask;
        private DependencyGraph<IEasyBundle>.Token _pendingBundleToken;
        private DependencyGraph<IEasyBundle>.Token _heldWeaponBundleToken;
        private WeaponTask _pendingWeaponTask;
        private Item _pendingWeaponItem;
        private int _pendingWeaponGen;

        private bool _lastIsScavScreen;
        private bool _lastInRaid;
        private readonly SlotLayoutManager _layoutManager = new SlotLayoutManager();
        private readonly LayoutEditorWindow _editorWindow = new LayoutEditorWindow();

        internal bool LastInRaid { get { return _lastInRaid; } }
        internal bool LastIsScavScreen { get { return _lastIsScavScreen; } }

        internal void BindContext(ItemsPanel panel, EquipmentTab tab)
        {
            _itemsPanel = panel;
            _equipmentTab = tab;
            _layoutManager.CaptureFrame = delegate { return _frame; };
            _layoutManager.FrameLoaded = LoadFrame;
            _layoutManager.FrameSaved = OnFrameSaved;
        }

        internal void BeforeEquipmentShow()
        {
            RestoreSlots();
        }

        internal void ShowForGear(ItemsPanel panel, EquipmentTab tab, bool inRaid, bool isScavScreen)
        {
            _itemsPanel = panel;
            _equipmentTab = tab;
            _lastInRaid = inRaid;
            _lastIsScavScreen = isScavScreen;

            if (!Plugin.Enabled.Value ||
                (isScavScreen && !Plugin.ShowInScavTransfer.Value) ||
                (!isScavScreen && inRaid && !Plugin.ShowInRaid.Value) ||
                (!isScavScreen && !inRaid && !Plugin.ShowInMenu.Value))
            {
                if (inRaid)
                    Cleanup();
                else
                    HideView();
                _layoutManager.RestoreVanilla(false);
                return;
            }

            Profile profile = ResolveProfile(panel, isScavScreen);
            InventoryController controller = panel._inventoryController;
            InventoryEquipment equipment = tab._equipment;
            if (profile == null || equipment == null)
            {
                HideView();
                _layoutManager.RestoreVanilla(false);
                return;
            }

            if (!EnsureViewCreated())
            {
                RestoreAfterLoadFailure("Missing preview template");
                return;
            }
            HideSilhouette();

            RestoreSlots();
            _layoutManager.Attach(tab);
            _layoutManager.ApplyConfiguredLayout();

            if (!_viewInitialized) LoadFrame(null);
            if (!Plugin.RememberCamera.Value)
            {
                _frame.Pan = _baseline.Pan;
                _frame.Distance = _baseline.Distance;
            }
            if (!Plugin.RememberRotation.Value)
            {
                _frame.Yaw = _baseline.Yaw;
                ApplyYawLive();
            }
            _container.SetActive(true);
            RefreshControls();
            _modelView.gameObject.SetActive(true);
            if (_modelCamera != null)
                _modelCamera.enabled = true;
            ApplyRotationSpeed();
            ApplyWheelCameraSettings();
            ExpandPreviewRight();

            PlayerVisualRepresentation visual = CreateVisual(profile, equipment);
            bool sameContext =
                _hasLoadedModel &&
                _loadedEquipment == equipment &&
                string.Equals(_loadedProfileId, profile.Id, StringComparison.Ordinal) &&
                _loadedInRaid == inRaid &&
                !HasCustomizationChanged(profile.Customization);

            if (sameContext && (_modelView.LoadingComplete || _modelView.ModelPlayerPoser != null))
            {
#if PREVIEW_DIAGNOSTICS
                Plugin.Hits++;
#endif
                _loadedVisual = visual;
                _loadedController = controller;
                ApplyLiveTransformSettings();
                EnsureAnimatorsKeepState();
                SubscribeEquipmentEvents(equipment, controller);

                Item desiredWeapon = ResolveDesiredWeapon();
                PlayerModelLoader existingLoader = _modelView._playerModelLoader;
                bool missingPrefab = desiredWeapon != null && desiredWeapon.TryCast<EmptyHands>() == null &&
                    (existingLoader == null || existingLoader._weaponPrefab == null);

                // Hidden views can miss child events. Compare the current signature once in LateUpdate.
                if (missingPrefab) _forceWeaponRefresh = true;
                _weaponDirty = true;
                return;
            }

            StartModelLoad(profile, visual, controller, equipment, inRaid);
        }

        internal void HideView()
        {
            EndPreviewInput();
            _layoutManager.FlushAutoSave();
            if (_modelCamera != null)
                _modelCamera.enabled = false;

            if (_container != null && _container.activeSelf)
                _container.SetActive(false);

            RestoreSilhouette();
        }

        internal void SuspendForClose()
        {
            _weaponSwapGen++;
            _weaponDirty = false;
            _modRefreshDelayFrames = 0;
            _forceWeaponRefresh = false;
            CancelPendingWeaponOps();

            UnsubscribeEquipmentEvents();
            HideView();
        }

        internal void Cleanup()
        {
            EndPreviewInput();
            RestoreSilhouette();
            _layoutManager.FlushAutoSave();
            _loadGeneration++;
            _weaponSwapGen++;
            _weaponDirty = false;
            _modRefreshDelayFrames = 0;
            _forceWeaponRefresh = false;
            CancelPendingWeaponOps();
            ReleaseHeldWeaponBundleToken();

            _hasLoadedModel = false;
            _loadedEquipment = null;
            _loadedController = null;
            _loadedVisual = null;
            _loadedProfileId = null;
            _displayedWeapon = null;
            _displayedWeaponVisualHash = null;

            UnsubscribeEquipmentEvents();

            if (_modelView != null)
            {
                try
                {
                    _modelView.Close();
                }
                catch (Exception ex)
                {
                    Plugin.LogWarning("Error closing Live Gear Preview PlayerModelView: " + ex.Message);
                }
            }

            if (_container != null)
                _container.SetActive(false);
        }

        internal void ApplySettingsLive(PreviewChange changes)
        {
            if (_equipmentTab == null || _itemsPanel == null)
                return;

            if (_viewInitialized) ApplyFrameChanges(changes);
            if ((changes & PreviewChange.Context) != 0)
                RefreshContext();
            else if (_container != null && _container.activeInHierarchy)
            {
                if ((changes & (PreviewChange.Layout | PreviewChange.Showcase)) != 0)
                {
                    _editorWindow.CancelDrag();
                    RestoreSlots();
                    if ((changes & PreviewChange.Layout) != 0) _layoutManager.ApplyConfiguredLayout();
                }
                if ((changes & (PreviewChange.Layout | PreviewChange.Showcase | PreviewChange.PresetBar)) != 0)
                    RefreshControls();
                if ((changes & PreviewChange.Transform) != 0) ApplyLiveTransformSettings();
                if ((changes & PreviewChange.Speed) != 0) ApplyRotationSpeed();
                if ((changes & PreviewChange.Camera) != 0) ApplyWheelCameraSettings();
            }

            if ((changes & PreviewChange.Animation) != 0) ApplyAnimateLive();
            if ((changes & PreviewChange.Yaw) != 0) ApplyYawLive();
        }

        private void RefreshContext()
        {
            if (!Plugin.Enabled.Value)
            {
                HideView();
                _layoutManager.RestoreVanilla(false);
                return;
            }

            if (_hasLoadedModel && _loadedInRaid && !Plugin.CacheInRaid.Value &&
                (_container == null || !_container.activeInHierarchy))
            {
                Cleanup();
                return;
            }

            if (_equipmentTab.gameObject.activeInHierarchy &&
                _itemsPanel._currentTab == ItemsPanel.EItemsTab.Gear)
            {
                ShowForGear(_itemsPanel, _equipmentTab, _lastInRaid, _lastIsScavScreen);
            }
        }

        internal void ApplyAnimateLive()
        {
            if (_modelView == null || _modelView.ModelPlayerPoser == null)
                return;

            bool animate = _frame.Animate;
            MenuPlayerPoser poser = _modelView.ModelPlayerPoser;
            poser._animate = animate;

            if (!animate)
            {
                Animator bodyAnim = poser.PlayerAnimatorController;
                if (bodyAnim != null)
                    bodyAnim.SetInteger(PlayerAnimator.UI_RANDOM_TRANSITION, 0);
            }

            if (_modelView.LoadingComplete && _container != null && _container.activeInHierarchy)
            {
                _forceWeaponRefresh = true;
                _weaponDirty = true;
            }
        }

        internal void ApplyYawLive()
        {
            if (_rotator == null || _modelView == null || _modelView.ModelPlayerPoser == null)
                return;
            _rotator.SetRotation(180f + _frame.Yaw);
        }

        internal void OnGUI()
        {
            if (!Plugin.EnableLayoutEditor.Value || !_previewInputActive || _equipmentTab == null || !_equipmentTab.gameObject.activeInHierarchy)
                return;

            if (_itemsPanel != null && _itemsPanel._currentTab != ItemsPanel.EItemsTab.Gear)
                return;

            _editorWindow.OnGUI(_layoutManager, this);
        }

        internal void LateUpdate()
        {
            _layoutManager.UpdateAutoSave();
            if (_previewInputActive)
            {
                TickCamera();
                TickShowcase();
            }
            if (_pendingBundleTask != null && _pendingBundleTask.IsCompleted)
            {
                Task completedBundle = _pendingBundleTask;
                DependencyGraph<IEasyBundle>.Token bundleToken = _pendingBundleToken;
                Item item = _pendingWeaponItem;
                int gen = _pendingWeaponGen;
                _pendingBundleTask = null;
                _pendingBundleToken = null;
                _pendingWeaponItem = null;

                if (gen == _weaponSwapGen &&
                    !completedBundle.IsFaulted &&
                    !completedBundle.IsCanceled &&
                    _modelView != null &&
                    _modelView.LoadingComplete &&
                    _modelView.ModelPlayerPoser != null)
                {
                    StartCreateItemForSwap(item, bundleToken, gen);
                }
                else
                {
                    if (completedBundle.IsFaulted && completedBundle.Exception != null)
                        Plugin.LogWarning("Weapon bundle preload failed: " + completedBundle.Exception.Flatten().InnerException);
                    if (bundleToken != null)
                        bundleToken.Release();
                }
            }

            if (_pendingWeaponTask != null && _pendingWeaponTask.IsCompleted)
            {
                WeaponTask completed = _pendingWeaponTask;
                DependencyGraph<IEasyBundle>.Token bundleToken = _pendingBundleToken;
                Item item = _pendingWeaponItem;
                int gen = _pendingWeaponGen;
                _pendingWeaponTask = null;
                _pendingBundleToken = null;
                _pendingWeaponItem = null;

                GameObject preloadedGo = (!completed.IsFaulted && !completed.IsCanceled) ? completed.Result : null;

                if (gen == _weaponSwapGen &&
                    _modelView != null &&
                    _modelView.LoadingComplete &&
                    _modelView.ModelPlayerPoser != null)
                {
                    ApplyWeaponToLoader(item, preloadedGo, bundleToken);
                }
                else
                {
                    if (preloadedGo != null)
                        AssetPoolObject.ReturnToPool(preloadedGo, true);
                    if (bundleToken != null)
                        bundleToken.Release();
                }
            }

            if (!_weaponDirty)
                return;

            if (_modelView == null || !_modelView.LoadingComplete || _modelView.ModelPlayerPoser == null)
                return;

            if (_modRefreshDelayFrames > 0)
            {
                _modRefreshDelayFrames--;
                return;
            }

            if (_loadedInRaid &&
                _loadedController != null &&
                (_loadedController.HasAnyHandsAction() || _loadedController.HasUninterruptibleAction()))
            {
                return;
            }

            _weaponDirty = false;
            bool forceRefresh = _forceWeaponRefresh;
            _forceWeaponRefresh = false;

            if (_loadedVisual == null || _loadedEquipment == null)
                return;

            Item desiredWeapon = ResolveDesiredWeapon();
            string desiredHash = ComputeWeaponVisualSignature(desiredWeapon);
            if (!forceRefresh &&
                desiredWeapon == _displayedWeapon &&
                string.Equals(desiredHash, _displayedWeaponVisualHash, StringComparison.Ordinal))
            {
                return;
            }

#if PREVIEW_DIAGNOSTICS
            Plugin.Syncs++;
#endif
            SwapHeldWeapon(desiredWeapon);
        }

        internal void OnDisable()
        {
            EndPreviewInput();
            _layoutManager.FlushAutoSave();
        }

        internal void RestoreForUnload()
        {
            HideView();
            _layoutManager.RestoreVanilla(false);
            CancelPendingWeaponOps();
        }

        internal void OnDestroy()
        {
            _loadGeneration++;
            EndPreviewInput();
            RestoreSilhouette();
            if (_eye != null) Destroy(_eye.gameObject);
            _layoutManager.ReleaseSnapshots();
            _weaponSwapGen++;
            CancelPendingWeaponOps();
            ReleaseHeldWeaponBundleToken();
            UnsubscribeEquipmentEvents();

            if (_dragTrigger != null)
                _dragTrigger.remove_onDrag(_dragModel);
            if (_scrollTrigger != null)
                _scrollTrigger.remove_OnOnScroll(_scrollModel);

            if (_modelView != null)
            {
                try { _modelView.Close(); }
                catch (Exception ex) { Plugin.LogWarning("Closing gear preview: " + ex.Message); }
            }
            if (_container != null) Destroy(_container);
        }

        private void CancelPendingWeaponOps()
        {
            var token = _pendingBundleToken;
            var weapon = _pendingWeaponTask;
            Task pending = weapon ?? _pendingBundleTask;
            _pendingBundleToken = null;
            _pendingBundleTask = null;
            _pendingWeaponTask = null;
            _pendingWeaponItem = null;

            // Keep the bundle alive until the factory has finished using it.
            if (pending == null) return;
            PreviewRuntime.Watch(pending, () =>
            {
                try
                {
                    if (pending.IsFaulted) Plugin.LogWarning("Discarded preview task: " + pending.Exception);
                    if (weapon != null && !weapon.IsFaulted && !weapon.IsCanceled && weapon.Result != null)
                        AssetPoolObject.ReturnToPool(weapon.Result, true);
                }
                finally { token?.Release(); }
            });
        }

        private void ReleaseHeldWeaponBundleToken()
        {
            if (_heldWeaponBundleToken != null)
            {
                _heldWeaponBundleToken.Release();
                _heldWeaponBundleToken = null;
            }
        }

        private Profile ResolveProfile(ItemsPanel panel, bool isScavScreen)
        {
            Profile profile = panel._profile;
            if (!isScavScreen)
                return profile;

            IEftSession session = panel._session;
            if (session != null && session.AllProfiles != null)
            {
                var all = session.AllProfiles;
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] != null && all[i].Info != null && all[i].Info.Side == EPlayerSide.Savage)
                        return all[i];
                }
            }
            return profile;
        }

        private static PlayerVisualRepresentation CreateVisual(Profile profile, InventoryEquipment equipment)
        {
            PlayerVisualRepresentation baseVisual = profile.GetVisualEquipmentState(false);
            if (baseVisual.Equipment == equipment)
                return baseVisual;
            return new PlayerVisualRepresentation(baseVisual.Info, profile.Customization, equipment);
        }

        private void StartModelLoad(
            Profile profile,
            PlayerVisualRepresentation visual,
            InventoryController controller,
            InventoryEquipment equipment,
            bool inRaid)
        {
            UnsubscribeEquipmentEvents();
            _weaponSwapGen++;
            CancelPendingWeaponOps();
            ReleaseHeldWeaponBundleToken();
            _weaponDirty = false;
            _forceWeaponRefresh = false;
            _displayedWeapon = null;

            _loadedVisual = visual;
            _loadedController = controller;
            _loadedEquipment = equipment;
            _loadedProfileId = profile.Id;
            _loadedInRaid = inRaid;
            _hasLoadedModel = true;
            SnapshotCustomization(profile.Customization);

            int gen = ++_loadGeneration;
            InventoryController weaponResolveController = ResolveWeaponControllerForModelLoad(inRaid, controller, equipment);
            Vector3 position = GetConfiguredPosition();

#if PREVIEW_DIAGNOSTICS
            Plugin.Loads++;
#endif
            try
            {
                bool created = false;
                Exception creationError = null;
                Task showTask = _modelView.Show(visual, weaponResolveController, delegate
                {
                    try
                    {
                        OnModelCreated(gen);
                        created = true;
                    }
                    catch (Exception ex) { creationError = ex; }
                }, 0f, position, _frame.Animate);

                // EFT may finish a cancelled Show successfully without invoking onCreated.
                PreviewRuntime.Watch(showTask, () =>
                {
                    var error = showTask.Exception;
                    if (_equipmentTab == null || gen != _loadGeneration) return;
                    if (creationError != null)
                        RestoreAfterLoadFailure(creationError.ToString());
                    else if (error != null)
                        RestoreAfterLoadFailure(error.GetBaseException().ToString());
                    else if (showTask.IsCanceled || !created || _modelView == null || _modelView.ModelPlayerPoser == null)
                        RestoreAfterLoadFailure("Preview cancelled or missing model");
                });
            }
            catch (Exception ex)
            {
                if (gen == _loadGeneration) RestoreAfterLoadFailure(ex.ToString());
            }
        }

        private void RestoreAfterLoadFailure(string reason)
        {
#if PREVIEW_DIAGNOSTICS
            Plugin.Fallbacks++;
#endif
            Plugin.LogWarning("Restoring GEAR silhouette: " + reason);
            HideView();
            Cleanup();
        }

        private void OnModelCreated(int generation)
        {
            if (_equipmentTab == null || generation != _loadGeneration || _modelView == null)
                return;

            MenuPlayerPoser poser = _modelView.ModelPlayerPoser;
            if (poser == null)
                return;

            _rotator.Init(poser.transform);
            ApplyYawLive();

            ApplyLiveTransformSettings();
            ApplyWheelCameraSettings();

            _displayedWeapon = PlayerModelLoader.GetItemInHands(
                _loadedVisual,
                ResolveWeaponControllerForModelLoad(_loadedInRaid, _loadedController, _loadedEquipment));
            _displayedWeaponVisualHash = ComputeWeaponVisualSignature(_displayedWeapon);

            PlayerModelLoader loader = _modelView._playerModelLoader;
            if (_displayedWeapon != null && _displayedWeapon.TryCast<EmptyHands>() == null &&
                loader != null && loader._weaponPrefab == null)
            {
                _forceWeaponRefresh = true;
            }

            poser._animate = _frame.Animate;
            EnsureAnimatorsKeepState();
            if (_previewInputActive) SubscribeEquipmentEvents(_loadedEquipment, _loadedController);
            _weaponDirty = true;
        }

        private static InventoryController ResolveWeaponControllerForModelLoad(
            bool inRaid,
            InventoryController controller,
            InventoryEquipment equipment)
        {
            if (!inRaid || controller == null || equipment == null)
                return null;

            return IsItemInEquipmentWeaponSlots(controller.ItemInHands, equipment) ? controller : null;
        }

        private Item ResolveDesiredWeapon()
        {
            if (_loadedInRaid && _loadedController != null)
            {
                Item inHands = _loadedController.ItemInHands;
                if (inHands != null && IsItemInEquipmentWeaponSlots(inHands, _loadedEquipment))
                    return inHands;
            }
            return PlayerModelLoader.GetItemInHands(_loadedVisual, null);
        }

        private static bool IsItemInEquipmentWeaponSlots(Item item, InventoryEquipment equipment)
        {
            if (item == null || equipment == null) return false;
            for (int i = 0; i < WeaponSlots.Length; i++)
            {
                Slot slot = equipment.GetSlot(WeaponSlots[i]);
                if (slot != null && slot.ContainedItem == item)
                    return true;
            }
            return false;
        }

        private void SwapHeldWeapon(Item newWeapon)
        {
            PlayerModelLoader loader = _modelView._playerModelLoader;
            MenuPlayerPoser poser = _modelView.ModelPlayerPoser;
            if (loader == null || poser == null)
                return;

            int gen = ++_weaponSwapGen;
            CancelPendingWeaponOps();
            UnsubscribeHeldWeaponChildren();

            _displayedWeapon = newWeapon;
            _displayedWeaponVisualHash = ComputeWeaponVisualSignature(newWeapon);
            SubscribeHeldWeaponChildren(newWeapon);

            if (newWeapon == null || newWeapon.TryCast<EmptyHands>() != null)
            {
                ApplyWeaponToLoader(newWeapon, null, null);
                return;
            }

            IEasyAssets easyAssets = Singleton<IEasyAssets>.Instance;
            var bundlePaths = CollectBundlePaths(newWeapon);
            DependencyGraph<IEasyBundle>.Token bundleToken = null;
            if (easyAssets != null && bundlePaths != null)
            {
                bundleToken = easyAssets.Retain(bundlePaths, null, CancellationToken.None);
                Task bundleTask;
                try { bundleTask = EasyAssetsExtensions.LoadBundles(bundleToken); }
                catch
                {
                    bundleToken?.Release();
                    throw;
                }
                if (bundleTask != null && !bundleTask.IsCompleted)
                {
                    _pendingBundleTask = bundleTask;
                    _pendingBundleToken = bundleToken;
                    _pendingWeaponItem = newWeapon;
                    _pendingWeaponGen = gen;
                    return;
                }

                if (bundleTask != null && (bundleTask.IsFaulted || bundleTask.IsCanceled))
                {
                    if (bundleTask.Exception != null)
                        Plugin.LogWarning("Weapon bundle retain failed: " + bundleTask.Exception.Flatten().InnerException);
                    bundleToken.Release();
                    bundleToken = null;
                }
            }

            StartCreateItemForSwap(newWeapon, bundleToken, gen);
        }

        private static string ComputeWeaponVisualSignature(Item weapon)
        {
            if (weapon == null || weapon.TryCast<EmptyHands>() != null)
                return string.Empty;

            System.Text.StringBuilder sb = new System.Text.StringBuilder(128);
            sb.Append(weapon.Id);
            Weapon w = weapon.TryCast<Weapon>();
            if (w != null)
                sb.Append(w.Folded ? "|F1" : "|F0");

            foreach (Item child in weapon.GetAllVisibleItems())
            {
                if (child == null) continue;
                sb.Append(';');
                sb.Append(child.Id);
            }
            return sb.ToString();
        }

        private void StartCreateItemForSwap(
            Item newWeapon,
            DependencyGraph<IEasyBundle>.Token bundleToken,
            int gen)
        {
            ObjectsFactory factory = Singleton<ObjectsFactory>.Instance;
            if (factory == null)
            {
                ApplyWeaponToLoader(newWeapon, null, bundleToken);
                return;
            }

            WeaponTask preloadTask;
            try
            {
                preloadTask = factory.CreateItemAsync(
                    newWeapon, ECameraType.Default, null, true, JobYieldPriority.Immediate, CancellationToken.None);
            }
            catch
            {
                bundleToken?.Release();
                throw;
            }

            if (preloadTask != null && preloadTask.IsCompleted)
            {
                GameObject preloadedGo = (!preloadTask.IsFaulted && !preloadTask.IsCanceled) ? preloadTask.Result : null;
                ApplyWeaponToLoader(newWeapon, preloadedGo, bundleToken);
                return;
            }

            if (preloadTask != null)
            {
                _pendingBundleToken = bundleToken;
                _pendingWeaponTask = preloadTask;
                _pendingWeaponItem = newWeapon;
                _pendingWeaponGen = gen;
            }
            else
            {
                ApplyWeaponToLoader(newWeapon, null, bundleToken);
            }
        }

        private static Il2CppSystem.Collections.Generic.List<string> CollectBundlePaths(Item root)
        {
            if (root == null) return null;
            var paths = new Il2CppSystem.Collections.Generic.List<string>(16);
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Item child in root.GetAllVisibleItems())
            {
                if (child == null) continue;
                ResourceKey prefab = child.Prefab;
                if (prefab != null && !string.IsNullOrEmpty(prefab.path) && seen.Add(prefab.path))
                    paths.Add(prefab.path);
            }
            return paths.Count > 0 ? paths : null;
        }

        private void ApplyWeaponToLoader(
            Item weapon,
            GameObject preloadedGo,
            DependencyGraph<IEasyBundle>.Token newBundleToken)
        {
            if (_modelView == null)
            {
                if (preloadedGo != null)
                    AssetPoolObject.ReturnToPool(preloadedGo, true);
                if (newBundleToken != null)
                    newBundleToken.Release();
                return;
            }

            PlayerModelLoader loader = _modelView._playerModelLoader;
            MenuPlayerPoser poser = _modelView.ModelPlayerPoser;
            if (loader == null || poser == null)
            {
                if (preloadedGo != null)
                    AssetPoolObject.ReturnToPool(preloadedGo, true);
                if (newBundleToken != null)
                    newBundleToken.Release();
                return;
            }

            if (_modelView.PlayerBody != null)
            {
                BindableState<Item> itemInHandsState = _modelView.PlayerBody._itemInHands;
                if (itemInHandsState != null)
                    itemInHandsState.Value = weapon;
            }

            if (loader._weaponPrefab != null)
            {
                AssetPoolObject.ReturnToPool(loader._weaponPrefab.gameObject, true);
                loader._weaponPrefab = null;
            }

            poser._weaponAnimator = null;

            Animator bodyAnim = poser.GetComponent<Animator>();
            if (bodyAnim != null)
                bodyAnim.Rebind();

            AttachWeaponToLoader(
                loader,
                poser,
                weapon,
                preloadedGo,
                0.2f,
                _frame.Animate,
                LayersMaskController.WeaponPreview);

            DependencyGraph<IEasyBundle>.Token oldToken = _heldWeaponBundleToken;
            _heldWeaponBundleToken = newBundleToken;
            if (oldToken != null && oldToken != newBundleToken)
                oldToken.Release();

            if (_rotator != null)
            {
                _rotator.Init(poser.transform);
                ApplyYawLive();
            }

            _displayedWeapon = weapon;
            _displayedWeaponVisualHash = ComputeWeaponVisualSignature(weapon);

            ApplyLiveTransformSettings();
            EnsureAnimatorsKeepState();
        }

        private static void AttachWeaponToLoader(
            PlayerModelLoader loader,
            MenuPlayerPoser poser,
            Item weapon,
            GameObject preloadedGo,
            float animatorDeltatime,
            bool animateWeapon,
            int layer)
        {
            loader._weaponAnimator = null;
            TransformLinks transformLinks = null;

            if (weapon != null && weapon.TryCast<EmptyHands>() == null)
            {
                GameObject itemGo = preloadedGo;
                if (itemGo == null)
                {
                    ObjectsFactory factory = Singleton<ObjectsFactory>.Instance;
                    if (factory != null)
                        itemGo = factory.CreateItem(weapon, true);
                }

                if (itemGo != null)
                    loader._weaponPrefab = itemGo.GetComponent<WeaponPrefab>();

                if (loader._weaponPrefab != null)
                {
                    Transform weaponTransform = loader._weaponPrefab.transform;
                    weaponTransform.SetParent(poser.PBones.Ribcage.Original, false);
                    weaponTransform.localPosition = Vector3.zero;
                    weaponTransform.localRotation = Quaternion.identity;
                    loader._weaponPrefab.gameObject.SetActive(true);
                    loader._weaponPrefab.Init(null, true);
                    transformLinks = loader._weaponPrefab.Hierarchy;
                    if (transformLinks != null)
                    {
                        Animator weaponAnimComp = transformLinks.GetComponent<Animator>();
                        loader._weaponAnimator = UnityAnimatorWrapper.Create(weaponAnimComp);
                    }
                }
            }

            int weaponType = -1;
            if (weapon != null && weapon.TryCast<EmptyHands>() == null && loader._weaponPrefab != null)
            {
                if (weapon.TryCast<Pistol>() != null)
                    weaponType = 1;
                else if (weapon.TryCast<ThrowWeap>() != null)
                    weaponType = 2;
                else if (weapon.GetItemComponent<KnifeComponent>() != null)
                    weaponType = 3;
                else
                    weaponType = 0;
            }

            Animator bodyAnim = poser.GetComponent<Animator>();
            if (bodyAnim != null)
            {
                // Some preview controllers have fewer layers than the original EFT rig.
                const int weaponLayer = 11;
                if (bodyAnim.layerCount > weaponLayer)
                    bodyAnim.SetLayerWeight(weaponLayer, 1f);
                bodyAnim.SetInteger(PlayerAnimator.WEAPON_TYPE, weaponType);
                bodyAnim.SetFloat(PlayerAnimator.WEAPON_TYPE_FLOAT_HASH, (float)weaponType);
                bodyAnim.SetFloat(PlayerAnimator.UI_WEAPON_TYPE, (float)weaponType);
                bodyAnim.Update(animatorDeltatime * 5f);
            }

            bool canReload = false;
            bool canCheckChamber = false;
            if (loader._weaponAnimator != null)
            {
                loader._weaponAnimator.enabled = true;
                loader._weaponAnimator.Play("PATROL", 1, 0f);

                Weapon w = weapon.TryCast<Weapon>();
                if (w != null)
                {
                    loader.Fold(loader._weaponAnimator, w.Folded);
                    AnimationControllerParametersTable.SetAmmoInMag(loader._weaponAnimator, (float)w.GetMaxMagazineCount());
                    Magazine mag = w.GetCurrentMagazine();
                    AnimationControllerParametersTable.SetMagInWeapon(loader._weaponAnimator, mag != null);
                    canReload = mag != null &&
                        w.ReloadMode != Weapon.EReloadMode.OnlyBarrel &&
                        w.ReloadMode != Weapon.EReloadMode.InternalMagazine &&
                        w.TryCast<RocketLauncher>() == null;
                    AnimationControllerParametersTable.SetAmmoInChamber(loader._weaponAnimator, (float)w.ChamberAmmoCount);
                    canCheckChamber = w.TryCast<RocketLauncher>() == null;
                    if (mag != null)
                    {
                        AnimationControllerParametersTable.SetRelTypeOld(loader._weaponAnimator, (float)mag.magAnimationIndex);
                        AnimationControllerParametersTable.SetRelTypeNew(loader._weaponAnimator, (float)mag.magAnimationIndex);
                    }
                }

                loader._weaponAnimator.Update(3f);
            }

            poser.ChangeWeapon(
                loader._weaponPrefab != null ? loader._weaponPrefab.AnimationEventsEmitter : null,
                loader._weaponAnimator,
                transformLinks,
                canReload,
                canCheckChamber,
                animateWeapon);

            TransformTools.SetLayersRecursively(poser.gameObject, layer);
        }

        private void EnsureAnimatorsKeepState()
        {
            if (_modelView == null)
                return;

            MenuPlayerPoser poser = _modelView.ModelPlayerPoser;
            if (poser != null)
            {
                Animator bodyAnim = poser.GetComponent<Animator>();
                if (bodyAnim != null)
                {
                    bodyAnim.keepAnimatorStateOnDisable = true;
                    bodyAnim.writeDefaultValuesOnDisable = false;
                }
            }

            PlayerModelLoader loader = _modelView._playerModelLoader;
            if (loader != null && loader._weaponPrefab != null && loader._weaponPrefab.Hierarchy != null)
            {
                Animator weaponAnim = loader._weaponPrefab.Hierarchy.GetComponent<Animator>();
                if (weaponAnim != null)
                {
                    weaponAnim.keepAnimatorStateOnDisable = true;
                    weaponAnim.writeDefaultValuesOnDisable = false;
                }
            }
        }

        private void SubscribeEquipmentEvents(InventoryEquipment equipment, InventoryController controller)
        {
            UnsubscribeEquipmentEvents();
            if (equipment == null) return;

            for (int i = 0; i < WeaponSlots.Length; i++)
            {
                Slot slot = equipment.GetSlot(WeaponSlots[i]);
                if (slot == null || slot.ReactiveContainedItem == null) continue;
                var unsub = slot.ReactiveContainedItem.Subscribe(OnWeaponSlotChanged);
                if (unsub != null) _slotUnsubs.Add(unsub);
            }

            SubscribeHeldWeaponChildren(_displayedWeapon);

            if (controller != null)
            {
                _refreshItem ??= new Action<RefreshItemEventArgs>(OnControllerRefreshItem);
                controller.add_RefreshItemEvent(_refreshItem);
                _subscribedEventController = controller;
            }
        }

        private void UnsubscribeEquipmentEvents()
        {
            for (int i = 0; i < _slotUnsubs.Count; i++)
            {
                try { _slotUnsubs[i].Invoke(); }
                catch { }
            }
            _slotUnsubs.Clear();

            UnsubscribeHeldWeaponChildren();

            if (_subscribedEventController != null)
            {
                _subscribedEventController.remove_RefreshItemEvent(_refreshItem);
                _subscribedEventController = null;
            }
        }

        private void SubscribeHeldWeaponChildren(Item weapon)
        {
            UnsubscribeHeldWeaponChildren();
            if (weapon != null && weapon.ChildrenChanged != null)
            {
                _weaponChildrenUnsub = weapon.ChildrenChanged.Subscribe(OnHeldWeaponChildrenChanged);
            }
        }

        private void UnsubscribeHeldWeaponChildren()
        {
            if (_weaponChildrenUnsub != null)
            {
                try { _weaponChildrenUnsub.Invoke(); }
                catch { }
                _weaponChildrenUnsub = null;
            }
        }

        private void OnWeaponSlotChanged(Item _)
        {
            _modRefreshDelayFrames = 0;
            _weaponDirty = true;
        }

        private void OnHeldWeaponChildrenChanged(Item _)
        {
            if (_container == null || !_container.activeInHierarchy)
                return;

            _modRefreshDelayFrames = 1;
            _weaponDirty = true;
        }

        private void OnControllerRefreshItem(RefreshItemEventArgs args)
        {
            if (args == null || args.Item == null || _displayedWeapon == null)
                return;

            if (_container == null || !_container.activeInHierarchy)
                return;

            if (args.Item == _displayedWeapon || IsChildOfItem(args.Item, _displayedWeapon))
            {
                if (_modRefreshDelayFrames < 1)
                    _modRefreshDelayFrames = 1;
                _weaponDirty = true;
            }
        }

        private static bool IsChildOfItem(Item candidate, Item root)
        {
            if (candidate == null || root == null) return false;
            Item current = candidate;
            int guard = 0;
            while (current != null && guard++ < 16)
            {
                if (current == root) return true;
                // Removal events can arrive after detachment, when Item.Parent throws.
                ItemAddress parent = current.CurrentAddress;
                if (parent == null || parent.Container == null) break;
                current = parent.Container.ParentItem;
            }
            return false;
        }

        private bool EnsureViewCreated()
        {
            if (_container != null && _modelView != null)
                return true;

            PlayerModelView template = Plugin.GetPlayerModelViewTemplate(_itemsPanel);
            if (template == null)
            {
                return false;
            }

            FindSilhouetteImage();

            _container = new GameObject(
                "LiveGearPreviewContainer",
                Il2CppType.Of<RectTransform>(),
                Il2CppType.Of<LayoutElement>(),
                Il2CppType.Of<Image>(),
                Il2CppType.Of<DragTrigger>(),
                Il2CppType.Of<ScrollTrigger>(),
                Il2CppType.Of<XCoordRotation>());

            RectTransform containerRect = _container.GetComponent<RectTransform>();
            LayoutElement layout = _container.GetComponent<LayoutElement>();
            layout.ignoreLayout = true;

            if (_silhouetteImage != null && _silhouetteImage.transform != _equipmentTab.transform)
            {
                RectTransform silRect = _silhouetteImage.rectTransform;
                _container.transform.SetParent(_silhouetteImage.transform.parent, false);
                _container.transform.SetSiblingIndex(_silhouetteImage.transform.GetSiblingIndex());

                containerRect.anchorMin = silRect.anchorMin;
                containerRect.anchorMax = silRect.anchorMax;
                containerRect.pivot = silRect.pivot;
                containerRect.anchoredPosition = silRect.anchoredPosition;
                containerRect.sizeDelta = silRect.sizeDelta;
                containerRect.localRotation = Quaternion.identity;
                containerRect.localScale = Vector3.one;
            }
            else
            {
                _container.transform.SetParent(_equipmentTab.transform, false);
                _container.transform.SetAsFirstSibling();

                containerRect.anchorMin = Vector2.zero;
                containerRect.anchorMax = Vector2.one;
                containerRect.pivot = new Vector2(0.5f, 0.5f);
                containerRect.offsetMin = Vector2.zero;
                containerRect.offsetMax = Vector2.zero;
                containerRect.localRotation = Quaternion.identity;
                containerRect.localScale = Vector3.one;
            }

            Image dragSurface = _container.GetComponent<Image>();
            dragSurface.color = new Color(0f, 0f, 0f, 0f);
            dragSurface.raycastTarget = true;

            _rotator = _container.GetComponent<XCoordRotation>();
            ApplyRotationSpeed();

            _container.AddComponent(Il2CppType.Of<PreviewClick>()).Cast<PreviewClick>().Owner = this;
            _dragTrigger = _container.GetComponent<DragTrigger>();
            _dragModel ??= new Action<PointerEventData>(OnDragModel);
            _dragTrigger.add_onDrag(_dragModel);

            _scrollTrigger = _container.GetComponent<ScrollTrigger>();
            _scrollModel ??= new Action<PointerEventData>(OnScrollModel);
            _scrollTrigger.add_OnOnScroll(_scrollModel);

            GameObject modelGo = Instantiate(template.gameObject, _container.transform, false);
            modelGo.name = "LiveGearPreviewModelView";
            _modelView = modelGo.GetComponent<PlayerModelView>();

            RectTransform modelRect = modelGo.GetComponent<RectTransform>();
            RectTransform templateRect = template.GetComponent<RectTransform>();
            if (modelRect != null)
            {
                modelRect.anchorMin = Vector2.zero;
                modelRect.anchorMax = Vector2.one;
                modelRect.pivot = new Vector2(0.5f, 0.5f);
                modelRect.offsetMin = Vector2.zero;
                modelRect.offsetMax = Vector2.zero;
                float z = templateRect != null ? templateRect.localPosition.z : 0f;
                modelRect.localPosition = new Vector3(0f, 0f, z);
                modelRect.localRotation = Quaternion.identity;
                modelRect.localScale = Vector3.one;
            }

            _modelCamera = modelGo.GetComponentInChildren<Camera>(true);
            if (_modelCamera != null)
            {
                _modelCamera.gameObject.SetActive(true);
                _modelCamera.enabled = true;
                _defaultCameraLocalPos = _modelCamera.transform.localPosition;
                _defaultCameraNearClip = _modelCamera.nearClipPlane;
                _hasCameraDefaults = true;
                ApplyWheelCameraSettings();
            }

            _previewSurface = null;
            CameraImage existingCamImg = modelGo.GetComponentInChildren<CameraImage>(true);
            if (existingCamImg != null)
            {
                _cameraImage = existingCamImg;
            }
            else if (Plugin.OverallUsesCameraImage && _modelCamera != null)
            {
                GameObject rawGo = new GameObject("LiveGearPreviewCameraImage",
                    Il2CppType.Of<RectTransform>(), Il2CppType.Of<RawImage>(), Il2CppType.Of<CameraImage>());
                rawGo.transform.SetParent(_container.transform, false);
                rawGo.transform.SetAsFirstSibling();
                RectTransform rawRect = rawGo.GetComponent<RectTransform>();
                rawRect.anchorMin = Vector2.zero;
                rawRect.anchorMax = Vector2.one;
                rawRect.pivot = new Vector2(0.5f, 0.5f);
                rawRect.offsetMin = Vector2.zero;
                rawRect.offsetMax = Vector2.zero;
                if (_silhouetteImage != null && containerRect.parent == _equipmentTab.transform &&
                    containerRect.anchorMin.x == 0f && containerRect.anchorMax.x == 0f && containerRect.pivot.x == 0f)
                {
                    _previewSurface = rawRect;
                    ExpandPreviewRight();
                }

                RawImage rawImg = rawGo.GetComponent<RawImage>();
                rawImg.raycastTarget = false;
                rawImg.color = Color.white;

                _cameraImage = rawGo.GetComponent<CameraImage>();
                if (Plugin.OverallCameraImageTemplate != null)
                {
                    _cameraImage.TextureDepth = Plugin.OverallCameraImageTemplate.TextureDepth;
                    _cameraImage.TextureFormat = Plugin.OverallCameraImageTemplate.TextureFormat;
                    _cameraImage.RenderTextureReadWrite = Plugin.OverallCameraImageTemplate.RenderTextureReadWrite;
                    _cameraImage.Antialiasing = Plugin.OverallCameraImageTemplate.Antialiasing;
                }
                _cameraImage.InitCamera(_modelCamera);
            }

            if (Plugin.OverallLightsTemplate != null)
            {
                for (int i = 0; i < Plugin.OverallLightsTemplate.Length; i++)
                {
                    Light lightTemplate = Plugin.OverallLightsTemplate[i];
                    if (lightTemplate == null) continue;
                    GameObject lightCopy = Instantiate(lightTemplate.gameObject, _container.transform, false);
                    lightCopy.name = "LiveGearPreviewLight_" + i;
                }
            }

            return true;
        }

        private void OnDragModel(PointerEventData pointerData)
        {
            if (pointerData == null || !CanControlPreview())
                return;

            if (pointerData.button == PointerEventData.InputButton.Left)
            {
                if (_rotator == null) return;
                _rotator.Rotate(pointerData.delta.x);
                _frame.Yaw = Mathf.DeltaAngle(180f, _rotator.CurrentYaw);
                _layoutManager.FrameEdited();
                return;
            }

            if (pointerData.button == PointerEventData.InputButton.Middle &&
                Plugin.EnableWheelCameraControl.Value &&
                _modelCamera != null)
            {
                Transform camTransform = _modelCamera.transform;
                Vector3 localPos = camTransform.localPosition;
                float dist = Mathf.Max(ZoomMinGapToModel, Mathf.Abs(_frame.Position.z - localPos.z));
                float scale = (PanScaleBase / Mathf.Max(1, Screen.height)) * dist;
                _frame.Pan.x = Mathf.Clamp(_frame.Pan.x - pointerData.delta.x * scale, -PanRange, PanRange);
                _frame.Pan.y = Mathf.Clamp(_frame.Pan.y - pointerData.delta.y * scale, -PanRange, PanRange);
                localPos.x = _defaultCameraLocalPos.x + _frame.Pan.x;
                localPos.y = _defaultCameraLocalPos.y + _frame.Pan.y;
                camTransform.localPosition = localPos;
                CameraEdited();
            }
        }

        private void OnScrollModel(PointerEventData pointerData)
        {
            if (pointerData == null || !Plugin.EnableWheelCameraControl.Value)
                return;
            if (_modelCamera == null || !CanControlPreview())
                return;

            // Accumulate from the target, even while the camera is still moving.
            float offset = CameraOffset() + pointerData.scrollDelta.y * ZoomStep;
            float range = offset > 0f ? ZoomInRange() : ZoomOutRange;
            _frame.Distance = Mathf.Clamp(-100f * offset / range, -100f, 100f);
            if (Plugin.SmoothZoom.Value) _zoomMoving = true;
            else ApplyWheelCameraSettings();
            CameraEdited();
        }

        private float ZoomInRange()
        {
            return Mathf.Max(0.5f, _frame.Position.z - ZoomMinGapToModel - _defaultCameraLocalPos.z);
        }

        private float CameraOffset()
        {
            float distance = _frame.Distance;
            return -distance * 0.01f * (distance < 0f ? ZoomInRange() : ZoomOutRange);
        }

        private void ApplyWheelCameraSettings()
        {
            if (_modelCamera == null || !_hasCameraDefaults)
                return;

            bool wheel = Plugin.EnableWheelCameraControl.Value;
            _zoomMoving = false;
            Vector3 position = _defaultCameraLocalPos;
            position.x += _frame.Pan.x;
            position.y += _frame.Pan.y;
            position.z = _defaultCameraLocalPos.z + CameraOffset();
            _modelCamera.transform.localPosition = position;

            float nearClip = wheel || _frame.Distance != 0f ? 0.01f : _defaultCameraNearClip;
            if (_modelCamera.nearClipPlane != nearClip)
            {
                _modelCamera.nearClipPlane = nearClip;
                ExpandPreviewRight();
            }
        }

        private void ExpandPreviewRight()
        {
            if (_previewSurface == null || _modelCamera == null || _modelCamera.orthographic) return;

            RectTransform frame = _previewSurface.parent.Cast<RectTransform>();
            RectTransform panel = frame.parent.Cast<RectTransform>();
            float width = frame.rect.width;
            float height = frame.rect.height;
            if (width <= 0f || height <= 0f) return;

            // CharacterGear starts 70 units left of the panel. Mirror that margin on the right.
            // The inventory ContentSizeFitter may still report zero on the first Show.
            float panelWidth = panel.rect.width > 0f ? panel.rect.width : 494f;
            float extra = Mathf.Max(0f, panelWidth - 2f * frame.anchoredPosition.x - width);
            _previewSurface.offsetMax = new Vector2(extra, 0f);
            _modelCamera.aspect = (width + extra) / height;
            _modelCamera.ResetProjectionMatrix();
            Matrix4x4 projection = _modelCamera.projectionMatrix;
            // Keep the optical center at the old pixel coordinate as the texture grows.
            projection.m02 += extra / (width + extra);
            _modelCamera.projectionMatrix = projection;
        }

        private void FindSilhouetteImage()
        {
            if (_silhouetteSearched || _equipmentTab == null)
                return;
            _silhouetteSearched = true;

            var tabImages = _equipmentTab.GetComponentsInChildren<Image>(true);
            for (int i = 0; i < tabImages.Length; i++)
            {
                if (IsSilhouetteImage(tabImages[i]))
                {
                    _silhouetteImage = tabImages[i];
                    _silhouetteOriginalEnabled = _silhouetteImage.enabled;
                    return;
                }
            }

            if (_itemsPanel == null)
                return;

            Transform healthRoot = _itemsPanel._healthPanel != null ? _itemsPanel._healthPanel.transform : null;
            for (Transform node = _equipmentTab.transform.parent; node != null; node = node.parent)
            {
                for (int i = 0; i < node.childCount; i++)
                {
                    Transform child = node.GetChild(i);
                    if (healthRoot != null && (child == healthRoot || child.IsChildOf(healthRoot)))
                        continue;

                    Image img = child.GetComponent<Image>();
                    if (IsSilhouetteImage(img))
                    {
                        _silhouetteImage = img;
                        _silhouetteOriginalEnabled = _silhouetteImage.enabled;
                        return;
                    }
                }

                if (node == _itemsPanel.transform)
                    break;
            }
        }

        private static bool IsSilhouetteImage(Image image)
        {
            if (image == null) return false;
            Sprite sprite = image.overrideSprite;
            return sprite != null && string.Equals(sprite.name, "character_pmc", StringComparison.Ordinal);
        }

        private void HideSilhouette()
        {
            FindSilhouetteImage();
            if (_silhouetteImage != null && _silhouetteImage.enabled)
                _silhouetteImage.enabled = false;
        }

        private void RestoreSilhouette()
        {
            if (_silhouetteImage != null)
                _silhouetteImage.enabled = _silhouetteOriginalEnabled;
        }

        private void ApplyRotationSpeed()
        {
            if (_rotator != null)
                _rotator._rotationSpeed = Plugin.BaseRotationSpeed * Plugin.RotationSpeedMultiplier.Value;
        }

        private void ApplyLiveTransformSettings()
        {
            if (_modelView == null || _modelView.ModelPlayerPoser == null)
                return;

            Transform modelTransform = _modelView.ModelPlayerPoser.transform;
            modelTransform.localPosition = GetConfiguredPosition();
        }

        private Vector3 GetConfiguredPosition()
        {
            return _frame.Position;
        }

        private void SnapshotCustomization(BodyCustomization customization)
        {
            if (customization == null)
            {
                _custBody = default(MongoID);
                _custFeet = default(MongoID);
                _custHead = default(MongoID);
                _custHands = default(MongoID);
                return;
            }

            customization.TryGetValue(EBodyModelPart.Body, out _custBody);
            customization.TryGetValue(EBodyModelPart.Feet, out _custFeet);
            customization.TryGetValue(EBodyModelPart.Head, out _custHead);
            customization.TryGetValue(EBodyModelPart.Hands, out _custHands);
        }

        private bool HasCustomizationChanged(BodyCustomization customization)
        {
            if (customization == null)
                return false;

            MongoID body, feet, head, hands;
            customization.TryGetValue(EBodyModelPart.Body, out body);
            customization.TryGetValue(EBodyModelPart.Feet, out feet);
            customization.TryGetValue(EBodyModelPart.Head, out head);
            customization.TryGetValue(EBodyModelPart.Hands, out hands);

            return body != _custBody || feet != _custFeet || head != _custHead || hands != _custHands;
        }
    }
}

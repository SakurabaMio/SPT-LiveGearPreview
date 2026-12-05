using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Comfort.Common;
using Diz.Binding;
using Diz.Jobs;
using EFT;
using EFT.AssetsManager;
using EFT.CameraControl;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.Utilities;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LiveGearPreview
{
    internal sealed class GearModelController : MonoBehaviour
    {
        private static readonly EquipmentSlot[] WeaponSlots = new[]
        {
            EquipmentSlot.FirstPrimaryWeapon,
            EquipmentSlot.SecondPrimaryWeapon,
            EquipmentSlot.Holster,
            EquipmentSlot.Scabbard
        };

        private EquipmentTab _equipmentTab;
        private ItemsPanel _itemsPanel;
        private Image _silhouetteImage;
        private bool _silhouetteSearched;
        private bool _silhouetteOriginalEnabled = true;

        private GameObject _container;
        private PlayerModelView _modelView;
        private XCoordRotation _rotator;
        private DragTrigger _dragTrigger;
        private Camera _modelCamera;
        private CameraImage _cameraImage;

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
        private Action _weaponChildrenUnsub;
        private readonly List<Action> _slotUnsubs = new List<Action>(4);
        private InventoryController _subscribedEventController;

        private volatile bool _weaponDirty;
        private volatile bool _weaponModsDirty;
        private bool _forceWeaponRefresh;
        private int _weaponSwapGen;
        private Task<GameObject> _pendingWeaponTask;
        private Item _pendingWeaponItem;
        private int _pendingWeaponGen;

        private bool _hasSavedYaw;
        private float _savedYaw = 180f;
        private bool _lastIsScavScreen;
        private bool _lastInRaid;

        internal void BindContext(ItemsPanel panel, EquipmentTab tab)
        {
            _itemsPanel = panel;
            _equipmentTab = tab;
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
                HideView();
                RestoreSilhouette();
                return;
            }

            Profile profile = ResolveProfile(panel, isScavScreen);
            InventoryController controller = ReflectionCache.GetItemsPanelController(panel);
            InventoryEquipment equipment = ReflectionCache.GetEquipmentTabEquipment(tab);
            if (profile == null || equipment == null)
            {
                HideView();
                RestoreSilhouette();
                return;
            }

            if (Plugin.HideSilhouette.Value)
                HideSilhouette();
            else
                RestoreSilhouette();

            if (!EnsureViewCreated())
                return;

            bool wasInactive = !_container.activeSelf;
            _container.SetActive(true);
            _modelView.gameObject.SetActive(true);
            if (_modelCamera != null)
                _modelCamera.enabled = true;
            ApplyRotationSpeed();

            PlayerVisualRepresentation visual = CreateVisual(profile, equipment);
            bool sameContext =
                _hasLoadedModel &&
                _loadedEquipment == equipment &&
                string.Equals(_loadedProfileId, profile.Id, StringComparison.Ordinal) &&
                _loadedInRaid == inRaid &&
                !HasCustomizationChanged(profile.Customization);

            if (sameContext && (_modelView.LoadingComplete || _modelView.ModelPlayerPoser != null))
            {
                _loadedVisual = visual;
                _loadedController = controller;
                ApplyLiveTransformSettings();
                EnsureAnimatorsKeepState();
                SubscribeEquipmentEvents(equipment, controller);
                if (wasInactive)
                    _forceWeaponRefresh = true;
                _weaponDirty = true;
                return;
            }

            StartModelLoad(profile, visual, controller, equipment, inRaid);
        }

        internal void HideView()
        {
            if (_container != null && _container.activeSelf)
                _container.SetActive(false);

            if (!Plugin.Enabled.Value || !Plugin.HideSilhouette.Value)
                RestoreSilhouette();
        }

        internal void Cleanup()
        {
            _loadGeneration++;
            _weaponSwapGen++;
            _weaponDirty = false;
            _weaponModsDirty = false;
            _forceWeaponRefresh = false;
            CancelPendingWeaponTask();

            _hasLoadedModel = false;
            _loadedEquipment = null;
            _loadedController = null;
            _loadedVisual = null;
            _loadedProfileId = null;
            _displayedWeapon = null;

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

        internal void ApplySettingsLive()
        {
            if (_equipmentTab == null || _itemsPanel == null)
                return;

            if (!Plugin.Enabled.Value)
            {
                HideView();
                RestoreSilhouette();
                return;
            }

            if (_equipmentTab.gameObject.activeInHierarchy &&
                ReflectionCache.GetItemsPanelTab(_itemsPanel) == ItemsPanel.EItemsTab.Gear)
            {
                ShowForGear(_itemsPanel, _equipmentTab, _lastInRaid, _lastIsScavScreen);
                return;
            }

            if (Plugin.HideSilhouette.Value)
                HideSilhouette();
            else
                RestoreSilhouette();

            ApplyRotationSpeed();
            ApplyLiveTransformSettings();
        }

        private void LateUpdate()
        {
            if (_pendingWeaponTask != null && _pendingWeaponTask.IsCompleted)
            {
                Task<GameObject> completed = _pendingWeaponTask;
                Item item = _pendingWeaponItem;
                int gen = _pendingWeaponGen;
                _pendingWeaponTask = null;
                _pendingWeaponItem = null;

                if (!completed.IsFaulted && !completed.IsCanceled && completed.Result != null)
                    AssetPoolObject.ReturnToPool(completed.Result, true);

                if (gen == _weaponSwapGen &&
                    _modelView != null &&
                    _modelView.LoadingComplete &&
                    _modelView.ModelPlayerPoser != null)
                {
                    ApplyWeaponToLoader(item);
                }
            }

            if (!_weaponDirty)
                return;

            if (_modelView == null || !_modelView.LoadingComplete || _modelView.ModelPlayerPoser == null)
                return;

            _weaponDirty = false;
            bool modsDirty = _weaponModsDirty;
            bool forceRefresh = _forceWeaponRefresh;
            _weaponModsDirty = false;
            _forceWeaponRefresh = false;

            if (_loadedVisual == null || _loadedEquipment == null)
                return;

            Item desiredWeapon = ResolveDesiredWeapon();
            if (desiredWeapon == _displayedWeapon && !modsDirty && !forceRefresh)
                return;

            SwapHeldWeapon(desiredWeapon);
        }

        private void OnDestroy()
        {
            _weaponSwapGen++;
            CancelPendingWeaponTask();
            UnsubscribeEquipmentEvents();

            if (_dragTrigger != null)
                _dragTrigger.onDrag -= OnDragModel;

            if (_modelView != null)
            {
                try { _modelView.Close(); }
                catch { }
            }
        }

        private void CancelPendingWeaponTask()
        {
            if (_pendingWeaponTask == null)
                return;

            Task<GameObject> pending = _pendingWeaponTask;
            _pendingWeaponTask = null;
            _pendingWeaponItem = null;

            if (pending.IsCompleted)
            {
                if (!pending.IsFaulted && !pending.IsCanceled && pending.Result != null)
                    AssetPoolObject.ReturnToPool(pending.Result, true);
                return;
            }

            TaskScheduler mainScheduler = SynchronizationContext.Current != null
                ? TaskScheduler.FromCurrentSynchronizationContext()
                : TaskScheduler.Default;

            pending.ContinueWith(
                delegate(Task<GameObject> t)
                {
                    if (!t.IsFaulted && !t.IsCanceled && t.Result != null)
                        AssetPoolObject.ReturnToPool(t.Result, true);
                },
                CancellationToken.None,
                TaskContinuationOptions.None,
                mainScheduler);
        }

        private Profile ResolveProfile(ItemsPanel panel, bool isScavScreen)
        {
            Profile profile = ReflectionCache.GetItemsPanelProfile(panel);
            if (!isScavScreen)
                return profile;

            IEftSession session = ReflectionCache.GetItemsPanelSession(panel);
            if (session != null && session.AllProfiles != null)
            {
                Profile[] all = session.AllProfiles;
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
            CancelPendingWeaponTask();
            _weaponDirty = false;
            _weaponModsDirty = false;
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
            InventoryController weaponResolveController = inRaid ? controller : null;
            Vector3 position = GetConfiguredPosition();

            Task showTask = _modelView.Show(
                visual,
                weaponResolveController,
                delegate
                {
                    OnModelCreated(gen);
                },
                0f,
                position,
                true
            );
            ObserveTaskExceptions(showTask);
        }

        private static void ObserveTaskExceptions(Task task)
        {
            if (task == null) return;
            task.ContinueWith(
                delegate(Task t)
                {
                    if (t.Exception != null)
                        Plugin.LogError("PlayerModelView.Show failed: " + t.Exception.Flatten().InnerException);
                },
                TaskContinuationOptions.OnlyOnFaulted);
        }

        private void OnModelCreated(int generation)
        {
            if (this == null || generation != _loadGeneration || _modelView == null)
                return;

            MenuPlayerPoser poser = _modelView.ModelPlayerPoser;
            if (poser == null)
                return;

            _rotator.Init(poser.transform);
            if (Plugin.RememberRotation.Value && _hasSavedYaw)
            {
                _rotator.SetRotation(_savedYaw);
            }
            else
            {
                float initialYaw = 180f + Plugin.DefaultYawOffset.Value;
                _rotator.SetRotation(initialYaw);
                _savedYaw = _rotator.CurrentYaw;
            }

            ApplyLiveTransformSettings();

            _displayedWeapon = PlayerModelLoader.GetItemInHands(
                _loadedVisual,
                _loadedInRaid ? _loadedController : null);

            EnsureAnimatorsKeepState();
            SubscribeEquipmentEvents(_loadedEquipment, _loadedController);
            _weaponDirty = true;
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
            PlayerModelLoader loader = ReflectionCache.GetPlayerModelLoader(_modelView);
            MenuPlayerPoser poser = _modelView.ModelPlayerPoser;
            if (loader == null || poser == null)
                return;

            int gen = ++_weaponSwapGen;
            CancelPendingWeaponTask();
            UnsubscribeHeldWeaponChildren();

            if (loader._weaponPrefab != null)
            {
                AssetPoolObject.ReturnToPool(loader._weaponPrefab.gameObject, true);
                loader._weaponPrefab = null;
            }

            ReflectionCache.ClearMenuPlayerPoserWeaponAnimator(poser);

            if (_modelView.PlayerBody != null)
            {
                BindableState<Item> itemInHandsState = ReflectionCache.GetPlayerBodyItemInHands(_modelView.PlayerBody);
                if (itemInHandsState != null)
                    itemInHandsState.Value = newWeapon;
            }

            _displayedWeapon = newWeapon;
            SubscribeHeldWeaponChildren(newWeapon);

            if (newWeapon == null || newWeapon is EmptyHands)
            {
                ApplyWeaponToLoader(newWeapon);
                return;
            }

            ObjectsFactory factory = Singleton<ObjectsFactory>.Instance;
            if (factory == null)
            {
                ApplyWeaponToLoader(newWeapon);
                return;
            }

            Task<GameObject> preloadTask = factory.CreateItemAsync(
                newWeapon,
                ECameraType.Default,
                null,
                true,
                JobYieldPriority.Immediate,
                CancellationToken.None);

            if (preloadTask != null && preloadTask.IsCompleted)
            {
                if (!preloadTask.IsFaulted && !preloadTask.IsCanceled && preloadTask.Result != null)
                    AssetPoolObject.ReturnToPool(preloadTask.Result, true);
                ApplyWeaponToLoader(newWeapon);
                return;
            }

            if (preloadTask != null)
            {
                _pendingWeaponTask = preloadTask;
                _pendingWeaponItem = newWeapon;
                _pendingWeaponGen = gen;
            }
            else
            {
                ApplyWeaponToLoader(newWeapon);
            }
        }

        private void ApplyWeaponToLoader(Item weapon)
        {
            if (_modelView == null)
                return;

            PlayerModelLoader loader = ReflectionCache.GetPlayerModelLoader(_modelView);
            MenuPlayerPoser poser = _modelView.ModelPlayerPoser;
            if (loader == null || poser == null)
                return;

            if (loader._weaponPrefab != null)
            {
                AssetPoolObject.ReturnToPool(loader._weaponPrefab.gameObject, true);
                loader._weaponPrefab = null;
            }

            if (weapon == null || weapon is EmptyHands)
                ReflectionCache.ClearMenuPlayerPoserWeaponAnimator(poser);

            Animator bodyAnim = poser.GetComponent<Animator>();
            if (bodyAnim != null)
                bodyAnim.Rebind();

            float yaw = _rotator != null ? _rotator.CurrentYaw : _savedYaw;
            loader.CreateWeapon(0.2f, true, weapon, LayersMaskController.WeaponPreview);

            if (_rotator != null)
            {
                _rotator.Init(poser.transform);
                _rotator.SetRotation(yaw);
                _savedYaw = _rotator.CurrentYaw;
            }

            ApplyLiveTransformSettings();
            EnsureAnimatorsKeepState();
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

            PlayerModelLoader loader = ReflectionCache.GetPlayerModelLoader(_modelView);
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
                Action unsub = slot.ReactiveContainedItem.Subscribe(OnWeaponSlotChanged);
                if (unsub != null) _slotUnsubs.Add(unsub);
            }

            SubscribeHeldWeaponChildren(_displayedWeapon);

            if (controller != null)
            {
                controller.RefreshItemEvent += OnControllerRefreshItem;
                _subscribedEventController = controller;
            }
        }

        private void UnsubscribeEquipmentEvents()
        {
            for (int i = 0; i < _slotUnsubs.Count; i++)
            {
                try { _slotUnsubs[i](); }
                catch { }
            }
            _slotUnsubs.Clear();

            UnsubscribeHeldWeaponChildren();

            if (_subscribedEventController != null)
            {
                _subscribedEventController.RefreshItemEvent -= OnControllerRefreshItem;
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
                try { _weaponChildrenUnsub(); }
                catch { }
                _weaponChildrenUnsub = null;
            }
        }

        private void OnWeaponSlotChanged(Item _)
        {
            _weaponDirty = true;
        }

        private void OnHeldWeaponChildrenChanged(Item _)
        {
            _weaponModsDirty = true;
            _weaponDirty = true;
        }

        private void OnControllerRefreshItem(RefreshItemEventArgs args)
        {
            if (args == null || args.Item == null || _displayedWeapon == null)
                return;

            if (args.Item == _displayedWeapon || IsChildOfItem(args.Item, _displayedWeapon))
            {
                _weaponModsDirty = true;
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
                ItemAddress parent = current.Parent;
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
                Plugin.LogWarning("Could not find PlayerModelView template for GEAR page.");
                return false;
            }

            FindSilhouetteImage();

            _container = new GameObject(
                "LiveGearPreviewContainer",
                typeof(RectTransform),
                typeof(LayoutElement),
                typeof(Image),
                typeof(DragTrigger),
                typeof(XCoordRotation));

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

            _dragTrigger = _container.GetComponent<DragTrigger>();
            _dragTrigger.onDrag += OnDragModel;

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
            }

            CameraImage existingCamImg = modelGo.GetComponentInChildren<CameraImage>(true);
            if (existingCamImg != null)
            {
                _cameraImage = existingCamImg;
            }
            else if (Plugin.OverallUsesCameraImage && _modelCamera != null)
            {
                GameObject rawGo = new GameObject("LiveGearPreviewCameraImage", typeof(RectTransform), typeof(RawImage), typeof(CameraImage));
                rawGo.transform.SetParent(_container.transform, false);
                rawGo.transform.SetAsFirstSibling();
                RectTransform rawRect = rawGo.GetComponent<RectTransform>();
                rawRect.anchorMin = Vector2.zero;
                rawRect.anchorMax = Vector2.one;
                rawRect.pivot = new Vector2(0.5f, 0.5f);
                rawRect.offsetMin = Vector2.zero;
                rawRect.offsetMax = Vector2.zero;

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
            if (pointerData == null || pointerData.button != PointerEventData.InputButton.Left)
                return;
            if (_rotator == null || _modelView == null || !_modelView.LoadingComplete)
                return;

            _rotator.Rotate(pointerData.delta.x);
            _savedYaw = _rotator.CurrentYaw;
            _hasSavedYaw = true;
        }

        private void FindSilhouetteImage()
        {
            if (_silhouetteSearched || _equipmentTab == null)
                return;
            _silhouetteSearched = true;

            Image[] tabImages = _equipmentTab.GetComponentsInChildren<Image>(true);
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
            float scale = Plugin.ModelScale.Value;
            modelTransform.localScale = new Vector3(scale, scale, scale);
        }

        private static Vector3 GetConfiguredPosition()
        {
            return new Vector3(Plugin.PositionX.Value, Plugin.PositionY.Value, Plugin.PositionZ.Value);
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

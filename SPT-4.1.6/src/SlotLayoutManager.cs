using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using UnityEngine;
using UnityEngine.UI;

namespace LiveGearPreview
{
    internal sealed class SlotRectData
    {
        internal EquipmentSlot Slot;
        internal float X;
        internal float Y;
        internal float Width;
        internal float Height;
        internal float Opacity = 100f;
        internal bool Visible = true;
        internal bool Rotated;

        internal SlotRectData Clone()
        {
            return new SlotRectData
            {
                Slot = Slot,
                X = X,
                Y = Y,
                Width = Width,
                Height = Height,
                Opacity = Opacity,
                Visible = Visible,
                Rotated = Rotated
            };
        }
    }

    internal sealed class SlotLayoutManager
    {
        // DualHolster 1.3 appends this slot without extending EFT's enum.
        internal const EquipmentSlot LeftHolster = (EquipmentSlot)15;
        internal const string LeftHolsterName = "HolsterLeft";

        internal static readonly EquipmentSlot[] OrderedSlots = new[]
        {
            EquipmentSlot.Headwear,
            EquipmentSlot.Earpiece,
            EquipmentSlot.FaceCover,
            EquipmentSlot.Eyewear,
            EquipmentSlot.ArmBand,
            EquipmentSlot.ArmorVest,
            EquipmentSlot.Dogtag,
            EquipmentSlot.FirstPrimaryWeapon,
            EquipmentSlot.SecondPrimaryWeapon,
            EquipmentSlot.Holster,
            EquipmentSlot.Scabbard,
            LeftHolster
        };

        private sealed class OriginalSlotState
        {
            internal int ViewId;
            internal SlotView View;
            internal RectTransform Rect;
            internal Transform Parent;
            internal int SiblingIndex;
            internal Vector2 AnchorMin;
            internal Vector2 AnchorMax;
            internal Vector2 Pivot;
            internal Vector2 AnchoredPosition;
            internal Vector2 SizeDelta;
            internal Vector3 LocalScale;
            internal bool HadLayoutElement;
            internal bool OrigIgnoreLayout;
            internal bool OrigPreserveAspect;
            internal bool BackCaptured;
            internal Vector2 BackAnchorMin;
            internal Vector2 BackAnchorMax;
            internal Vector2 BackPivot;
            internal Vector2 BackAnchoredPosition;
            internal Vector2 BackSizeDelta;
            internal Quaternion BackLocalRotation;
            internal Vector3 BackLocalScale;
            internal Vector2 VanillaCenter;
            internal Vector2 VanillaSize;
            private CanvasGroup _opacityGroup;
            private float _originalAlpha;
            private bool _originalBlocksRaycasts;

            internal void ApplyOpacity(float percent)
            {
                if (percent >= 100f)
                {
                    RestoreOpacity();
                    return;
                }
                if (_opacityGroup == null)
                {
                    _opacityGroup = View.GetComponent<CanvasGroup>();
                    if (_opacityGroup == null) _opacityGroup = View.gameObject.AddComponent<CanvasGroup>();
                    _originalAlpha = _opacityGroup.alpha;
                    _originalBlocksRaycasts = _opacityGroup.blocksRaycasts;
                }
                _opacityGroup.alpha = _originalAlpha * (percent * 0.01f);
                _opacityGroup.blocksRaycasts = _originalBlocksRaycasts && percent > 0f;
            }

            internal void RestoreOpacity()
            {
                if (_opacityGroup == null) return;
                _opacityGroup.alpha = _originalAlpha;
                _opacityGroup.blocksRaycasts = _originalBlocksRaycasts;
                _opacityGroup = null;
            }
        }

        private sealed class BackImageSnapshot
        {
            internal bool PreserveAspect;
            internal Vector2 AnchorMin;
            internal Vector2 AnchorMax;
            internal Vector2 Pivot;
            internal Vector2 AnchoredPosition;
            internal Vector2 SizeDelta;
            internal Quaternion LocalRotation;
            internal Vector3 LocalScale;
        }

        private static readonly HashSet<int> CustomSlotIds = new HashSet<int>();
        private static readonly HashSet<int> RotatedSlotIds = new HashSet<int>();
        private static readonly Dictionary<int, BackImageSnapshot> BackSnapshots =
            new Dictionary<int, BackImageSnapshot>(16);
#if PREVIEW_DIAGNOSTICS
        internal static string CacheSummary
        {
            get { return "Snapshots=" + BackSnapshots.Count + " Custom=" + CustomSlotIds.Count + " Rotated=" + RotatedSlotIds.Count; }
        }
#endif

        private readonly Dictionary<EquipmentSlot, OriginalSlotState> _originals =
            new Dictionary<EquipmentSlot, OriginalSlotState>(12);

        private readonly Dictionary<EquipmentSlot, SlotRectData> _working =
            new Dictionary<EquipmentSlot, SlotRectData>(12);

        private const float PerimeterRefWidth = 494f;
        private const float PerimeterRefHeight = 650f;

        private EquipmentTab _tab;
        private RectTransform _tabRect;
        private bool _captured;
        private bool _isCustomApplied;
        private bool _layoutDirty = true;
        private string _appliedLayoutMode;
        private string _lastConfigLayoutMode;
        private string _lastConfigFacing;
        private Vector2 _tabRefSize;

        internal static bool IsSlotViewCustom(SlotView view)
        {
            return view != null && CustomSlotIds.Contains(view.GetInstanceID());
        }

        internal static bool IsSlotViewRotated(SlotView view)
        {
            return view != null && RotatedSlotIds.Contains(view.GetInstanceID());
        }

        internal static Quaternion GetVerticalRotationQuaternion()
        {
            string facing = Plugin.VerticalWeaponFacing != null ? Plugin.VerticalWeaponFacing.Value : Plugin.FacingMuzzleUp;
            bool muzzleDown = string.Equals(facing, Plugin.FacingMuzzleDown, StringComparison.OrdinalIgnoreCase);
            return Quaternion.Euler(0f, 0f, muzzleDown ? 90f : -90f);
        }
        internal static bool IsWeaponSlot(EquipmentSlot slot)
        {
            return slot == EquipmentSlot.FirstPrimaryWeapon ||
                   slot == EquipmentSlot.SecondPrimaryWeapon ||
                   slot == EquipmentSlot.Holster ||
                   slot == LeftHolster ||
                   slot == EquipmentSlot.Scabbard;
        }

        private static void SetSlotViewState(SlotView view, bool custom, bool rotated)
        {
            if (view == null) return;
            int id = view.GetInstanceID();
            if (custom)
                CustomSlotIds.Add(id);
            else
                CustomSlotIds.Remove(id);

            if (rotated)
                RotatedSlotIds.Add(id);
            else
                RotatedSlotIds.Remove(id);
        }

        internal bool HasCaptured { get { return _captured; } }
        internal bool IsCustomApplied { get { return _isCustomApplied; } }
        internal Vector2 TabRefSize { get { return _tabRefSize; } }

        private static bool HasLeftHolster(InventoryEquipment equipment)
        {
            if (equipment == null || equipment.Slots.Length <= (int)LeftHolster) return false;
            Slot slot = equipment.GetSlot(LeftHolster);
            return slot != null && slot.ID == LeftHolsterName;
        }

        internal void BeforeEquipmentShow(InventoryEquipment equipment)
        {
            if (!_captured || HasLeftHolster(equipment) == _originals.ContainsKey(LeftHolster))
                return;

            // DualHolster clones the right slot and remembers its geometry in its prefix.
            // Give it native coordinates when the same tab switches equipment types.
            string mode = _appliedLayoutMode;
            if (_isCustomApplied) RestoreVanilla(false);
            ReleaseSnapshots();
            _appliedLayoutMode = mode;
            _layoutDirty = true;
        }

        internal void ReleaseSnapshots()
        {
            FlushAutoSave();
            foreach (OriginalSlotState state in _originals.Values)
            {
                state.RestoreOpacity();
                CustomSlotIds.Remove(state.ViewId);
                RotatedSlotIds.Remove(state.ViewId);
                BackSnapshots.Remove(state.ViewId);
            }
            _originals.Clear();
            _captured = false;
        }

        internal void Attach(EquipmentTab tab)
        {
            if (tab == null) return;
            if (_tab != tab)
            {
                _tab = tab;
                _tabRect = tab.GetComponent<RectTransform>();
                ReleaseSnapshots();
                _working.Clear();
                _isCustomApplied = false;
                _layoutDirty = true;
                _appliedLayoutMode = null;
                _lastConfigLayoutMode = null;
            }

            CaptureOriginalIfNeeded();
        }

        internal void CaptureOriginalIfNeeded()
        {
            if (_captured || _tab == null || _tabRect == null)
                return;

            Dictionary<EquipmentSlot, SlotView> views = ReflectionCache.GetEquipmentTabSlotViews(_tab);
            if (views == null || views.Count == 0)
                return;

            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_tabRect);

            _tabRefSize = _tabRect.rect.size;
            Vector3[] corners = new Vector3[4];

            for (int i = 0; i < OrderedSlots.Length; i++)
            {
                EquipmentSlot slot = OrderedSlots[i];
                SlotView view;
                if (!views.TryGetValue(slot, out view) || view == null)
                    continue;
                if (slot == LeftHolster && !HasLeftHolster(ReflectionCache.GetEquipmentTabEquipment(_tab)))
                    continue;

                RectTransform rect = view.GetComponent<RectTransform>();
                if (rect == null) continue;

                rect.GetWorldCorners(corners);
                Vector2 localMin = _tabRect.InverseTransformPoint(corners[0]);
                Vector2 localMax = _tabRect.InverseTransformPoint(corners[2]);
                Vector2 center = (localMin + localMax) * 0.5f;
                Vector2 size = new Vector2(Mathf.Abs(localMax.x - localMin.x), Mathf.Abs(localMax.y - localMin.y));

                if (size.x < 10f || size.y < 10f)
                {
                    size = rect.rect.size;
                    if (size.x < 10f || size.y < 10f)
                        return; // Layout not ready yet; try again next frame.
                }

                LayoutElement le = view.GetComponent<LayoutElement>();
                OriginalSlotState orig = new OriginalSlotState
                {
                    ViewId = view.GetInstanceID(),
                    View = view,
                    Rect = rect,
                    Parent = rect.parent,
                    SiblingIndex = rect.GetSiblingIndex(),
                    AnchorMin = rect.anchorMin,
                    AnchorMax = rect.anchorMax,
                    Pivot = rect.pivot,
                    AnchoredPosition = rect.anchoredPosition,
                    SizeDelta = rect.sizeDelta,
                    LocalScale = rect.localScale,
                    HadLayoutElement = le != null,
                    OrigIgnoreLayout = le != null && le.ignoreLayout,
                    OrigPreserveAspect = view.SlotBackImage != null && view.SlotBackImage.preserveAspect,
                    VanillaCenter = new Vector2(Mathf.Round(center.x), Mathf.Round(center.y)),
                    VanillaSize = new Vector2(Mathf.Round(size.x), Mathf.Round(size.y))
                };

                if (view.SlotBackImage != null)
                {
                    RectTransform backRect = view.SlotBackImage.rectTransform;
                    orig.BackCaptured = true;
                    orig.BackAnchorMin = backRect.anchorMin;
                    orig.BackAnchorMax = backRect.anchorMax;
                    orig.BackPivot = backRect.pivot;
                    orig.BackAnchoredPosition = backRect.anchoredPosition;
                    orig.BackSizeDelta = backRect.sizeDelta;
                    orig.BackLocalRotation = backRect.localRotation;
                    orig.BackLocalScale = backRect.localScale;

                    BackSnapshots[view.GetInstanceID()] = new BackImageSnapshot
                    {
                        PreserveAspect = view.SlotBackImage.preserveAspect,
                        AnchorMin = backRect.anchorMin,
                        AnchorMax = backRect.anchorMax,
                        Pivot = backRect.pivot,
                        AnchoredPosition = backRect.anchoredPosition,
                        SizeDelta = backRect.sizeDelta,
                        LocalRotation = backRect.localRotation,
                        LocalScale = backRect.localScale
                    };
                }

                _originals[slot] = orig;

                if (slot == LeftHolster && !_working.ContainsKey(slot) &&
                    (_appliedLayoutMode == Plugin.LayoutPerimeterHorizontal || _appliedLayoutMode == Plugin.LayoutPerimeterVertical))
                {
                    SetLeftHolsterPreset(_appliedLayoutMode == Plugin.LayoutPerimeterVertical);
                }
                else if (!_working.ContainsKey(slot))
                {
                    _working[slot] = new SlotRectData
                    {
                        Slot = slot,
                        X = orig.VanillaCenter.x,
                        Y = orig.VanillaCenter.y,
                        Width = orig.VanillaSize.x,
                        Height = orig.VanillaSize.y,
                        Visible = true
                    };
                }
            }

            _captured = _originals.Count > 0;
        }

        internal SlotRectData GetWorkingSlot(EquipmentSlot slot)
        {
            SlotRectData data;
            _working.TryGetValue(slot, out data);
            return data;
        }

        internal SlotView GetSlotView(EquipmentSlot slot)
        {
            OriginalSlotState orig;
            return _originals.TryGetValue(slot, out orig) ? orig.View : null;
        }

        internal RectTransform GetTabRect()
        {
            return _tabRect;
        }

        internal void ApplyWorkingLayout()
        {
            CaptureOriginalIfNeeded();
            if (!_captured || _tab == null) return;
#if PREVIEW_DIAGNOSTICS
            Plugin.Layouts++;
#endif

            for (int i = 0; i < OrderedSlots.Length; i++)
            {
                EquipmentSlot slot = OrderedSlots[i];
                ApplySlot(slot);
            }
            _isCustomApplied = true;
            _layoutDirty = false;
        }

        internal void EditOpacity(EquipmentSlot slot)
        {
            OriginalSlotState orig;
            if (!_originals.TryGetValue(slot, out orig) || orig.View == null) return;
            orig.ApplyOpacity(_working[slot].Opacity);
            _isCustomApplied = true;
            ScheduleAutoSave();
        }

        internal void ApplySlot(EquipmentSlot slot)
        {
            OriginalSlotState orig;
            SlotRectData data;
            if (!_originals.TryGetValue(slot, out orig) || !_working.TryGetValue(slot, out data))
                return;
            if (orig.View == null || orig.Rect == null)
                return;

            RectTransform rect = orig.Rect;
            if (rect.parent != _tab.transform)
                rect.SetParent(_tab.transform, false);
            rect.SetAsLastSibling();

            LayoutElement le = orig.View.GetComponent<LayoutElement>();
            if (le == null)
                le = orig.View.gameObject.AddComponent<LayoutElement>();
            le.ignoreLayout = true;

            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(data.X, data.Y);
            rect.sizeDelta = new Vector2(data.Width, data.Height);
            rect.localScale = Vector3.one;

            if (orig.View.SlotBackImage != null)
                orig.View.SlotBackImage.preserveAspect = true;

            orig.ApplyOpacity(data.Opacity);
            if (orig.View.gameObject.activeSelf != data.Visible)
                orig.View.gameObject.SetActive(data.Visible);

            bool rotated = data.Visible && data.Rotated;
            SetSlotViewState(orig.View, true, rotated);

            LayoutRebuilder.ForceRebuildLayoutImmediate(rect);
            ApplyBackImageTransform(orig.View, true, rotated);
            ApplyItemViewRotation(orig.View, rotated);

            if (orig.View._slotPlace != null)
                orig.View.ScaleItem(orig.View._slotPlace.rect.size);
        }

        internal static void ApplyItemViewRotation(SlotView view, bool rotated)
        {
            if (view == null) return;
            ItemView itemView = ReflectionCache.GetSlotViewItemView(view);
            if (itemView == null) return;

            ItemRotation target = rotated ? ItemRotation.Vertical : ItemRotation.Horizontal;
            if (itemView.ItemRotation != target)
                itemView.ItemRotation = target;

            if (itemView.MainImage != null)
            {
                itemView.MainImage.transform.localRotation = rotated
                    ? GetVerticalRotationQuaternion()
                    : Quaternion.identity;
            }
        }

        internal static void ApplyBackImageTransform(SlotView view, bool custom, bool rotated)
        {
            if (view == null || view.SlotBackImage == null)
                return;

            RectTransform imgRect = view.SlotBackImage.rectTransform;
            if (!custom)
            {
                BackImageSnapshot snap;
                if (BackSnapshots.TryGetValue(view.GetInstanceID(), out snap))
                {
                    imgRect.anchorMin = snap.AnchorMin;
                    imgRect.anchorMax = snap.AnchorMax;
                    imgRect.pivot = snap.Pivot;
                    imgRect.anchoredPosition = snap.AnchoredPosition;
                    imgRect.sizeDelta = snap.SizeDelta;
                    imgRect.localRotation = snap.LocalRotation;
                    imgRect.localScale = snap.LocalScale;
                    view.SlotBackImage.preserveAspect = snap.PreserveAspect;
                }
                else
                {
                    imgRect.localRotation = Quaternion.identity;
                    imgRect.localScale = Vector3.one;
                }
                return;
            }

            view.SlotBackImage.preserveAspect = true;
            imgRect.anchorMin = new Vector2(0.5f, 0.5f);
            imgRect.anchorMax = new Vector2(0.5f, 0.5f);
            imgRect.pivot = new Vector2(0.5f, 0.5f);

            if (view.SlotBackImage.sprite != null)
                imgRect.sizeDelta = view.SlotBackImage.sprite.rect.size;

            Vector3 localCenter = Vector3.zero;
            Vector2 avail = Vector2.zero;
            if (view._slotPlace != null)
            {
                avail = view._slotPlace.rect.size;
                if (imgRect.parent != null && imgRect.parent != view._slotPlace)
                {
                    Vector3 worldCenter = view._slotPlace.TransformPoint(view._slotPlace.rect.center);
                    localCenter = imgRect.parent.InverseTransformPoint(worldCenter);
                }
            }

            if (avail.x < 10f || avail.y < 10f)
            {
                RectTransform slotRect = view.GetComponent<RectTransform>();
                if (slotRect != null)
                {
                    avail = slotRect.rect.size;
                    avail.y = Mathf.Max(20f, avail.y - 24f);
                }
            }

            float natW = Mathf.Max(1f, imgRect.sizeDelta.x);
            float natH = Mathf.Max(1f, imgRect.sizeDelta.y);
            float scale = rotated
                ? Mathf.Min((avail.y * 0.88f) / natW, (avail.x * 0.88f) / natH)
                : Mathf.Min((avail.x * 0.88f) / natW, (avail.y * 0.88f) / natH);
            scale = Mathf.Clamp(scale, 0.05f, rotated ? 1.2f : 1.0f);

            imgRect.localPosition = new Vector3(localCenter.x, localCenter.y, imgRect.localPosition.z);
            imgRect.localRotation = rotated ? GetVerticalRotationQuaternion() : Quaternion.identity;
            imgRect.localScale = new Vector3(scale, scale, 1f);
        }

        internal void RestoreVanilla(bool resetWorkingData)
        {
            FlushAutoSave();
            if (!_captured || _tabRect == null)
                return;

            foreach (KeyValuePair<EquipmentSlot, OriginalSlotState> kvp in _originals)
            {
                EquipmentSlot slot = kvp.Key;
                OriginalSlotState orig = kvp.Value;
                if (orig.View == null || orig.Rect == null) continue;

                RectTransform rect = orig.Rect;
                if (orig.Parent != null && rect.parent != orig.Parent)
                    rect.SetParent(orig.Parent, false);
                rect.SetSiblingIndex(orig.SiblingIndex);

                rect.anchorMin = orig.AnchorMin;
                rect.anchorMax = orig.AnchorMax;
                rect.pivot = orig.Pivot;
                rect.anchoredPosition = orig.AnchoredPosition;
                rect.sizeDelta = orig.SizeDelta;
                rect.localScale = orig.LocalScale;

                LayoutElement le = orig.View.GetComponent<LayoutElement>();
                if (le != null)
                {
                    if (!orig.HadLayoutElement)
                        UnityEngine.Object.Destroy(le);
                    else
                        le.ignoreLayout = orig.OrigIgnoreLayout;
                }

                if (orig.View.SlotBackImage != null)
                    orig.View.SlotBackImage.preserveAspect = orig.OrigPreserveAspect;

                orig.RestoreOpacity();
                SetSlotViewState(orig.View, false, false);
                ApplyBackImageTransform(orig.View, false, false);
                ApplyItemViewRotation(orig.View, false);

                if (!orig.View.gameObject.activeSelf)
                    orig.View.gameObject.SetActive(true);

                if (resetWorkingData)
                {
                    _working[slot] = new SlotRectData
                    {
                        Slot = slot,
                        X = orig.VanillaCenter.x,
                        Y = orig.VanillaCenter.y,
                        Width = orig.VanillaSize.x,
                        Height = orig.VanillaSize.y,
                        Visible = true,
                        Rotated = false
                    };
                }
            }

            Canvas.ForceUpdateCanvases();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_tabRect);

            foreach (KeyValuePair<EquipmentSlot, OriginalSlotState> kvp in _originals)
            {
                OriginalSlotState orig = kvp.Value;
                if (orig.View != null && orig.View._slotPlace != null)
                    orig.View.ScaleItem(orig.View._slotPlace.rect.size);
            }

            _isCustomApplied = false;
            _layoutDirty = false;
            _appliedLayoutMode = Plugin.LayoutVanilla;
            if (resetWorkingData)
            {
                Controls = LayoutControl.Read(null);
                SetFrame(null);
            }
        }

        internal void ApplyConfiguredLayout()
        {
            CaptureOriginalIfNeeded();
            if (!_captured) return;

            string desiredMode = Plugin.LayoutMode != null ? Plugin.LayoutMode.Value : Plugin.LayoutPerimeterHorizontal;
            string desiredFacing = Plugin.VerticalWeaponFacing != null ? Plugin.VerticalWeaponFacing.Value : Plugin.FacingMuzzleUp;
            bool wantVanilla = string.Equals(desiredMode, Plugin.LayoutVanilla, StringComparison.OrdinalIgnoreCase);
            bool wantVertical = string.Equals(desiredMode, Plugin.LayoutPerimeterVertical, StringComparison.OrdinalIgnoreCase);
            int index = Array.IndexOf(Plugin.CustomLayouts, desiredMode);

            bool configModeChanged = !string.Equals(_lastConfigLayoutMode, desiredMode, StringComparison.OrdinalIgnoreCase);
            bool configFacingChanged = !string.Equals(_lastConfigFacing, desiredFacing, StringComparison.OrdinalIgnoreCase);
            if (configModeChanged) FlushAutoSave();

            if (wantVanilla)
            {
                if (_isCustomApplied || configModeChanged || !string.Equals(_appliedLayoutMode, Plugin.LayoutVanilla, StringComparison.Ordinal))
                    RestoreVanilla(true);
                _appliedLayoutMode = Plugin.LayoutVanilla;
                _lastConfigLayoutMode = desiredMode;
                _lastConfigFacing = desiredFacing;
                return;
            }

            if (configModeChanged || string.IsNullOrEmpty(_appliedLayoutMode) ||
                _appliedLayoutMode == Plugin.LayoutVanilla ||
                (index >= 0 && (_revision != Revisions[index] || _layoutDirty)))
            {
                if (index < 0 || !LoadLayout(index, false))
                {
                    LoadPerimeterPreset(wantVertical);
                    if (index >= 0) _revision = Revisions[index];
                }
            }
            else if (_layoutDirty || !_isCustomApplied || NeedsPerimeterRelayout())
            {
                ApplyWorkingLayout();
            }
            else
            {
                // DualHolster rewrites these rects on every Show, including single-slot profiles.
                ReapplyIfMoved(EquipmentSlot.FirstPrimaryWeapon);
                ReapplyIfMoved(EquipmentSlot.Holster);
                ReapplyIfMoved(LeftHolster);
                if (configFacingChanged) RefreshRotatedVisuals();
            }

            _lastConfigLayoutMode = desiredMode;
            _lastConfigFacing = desiredFacing;
        }

        private void ReapplyIfMoved(EquipmentSlot slot)
        {
            OriginalSlotState orig;
            SlotRectData data;
            if (!_originals.TryGetValue(slot, out orig) || orig.Rect == null || !_working.TryGetValue(slot, out data))
                return;
            if (orig.Rect.parent != _tab.transform || orig.View.gameObject.activeSelf != data.Visible ||
                orig.Rect.anchoredPosition != new Vector2(data.X, data.Y) ||
                orig.Rect.sizeDelta != new Vector2(data.Width, data.Height))
                ApplySlot(slot);
        }

        private void RefreshRotatedVisuals()
        {
            if (!_captured) return;

            for (int i = 0; i < OrderedSlots.Length; i++)
            {
                EquipmentSlot slot = OrderedSlots[i];
                OriginalSlotState orig;
                SlotRectData data;
                if (!_originals.TryGetValue(slot, out orig) || !_working.TryGetValue(slot, out data))
                    continue;
                if (orig.View == null)
                    continue;

                bool rotated = data.Visible && data.Rotated;
                ApplyBackImageTransform(orig.View, true, rotated);
                ApplyItemViewRotation(orig.View, rotated);
                if (rotated && orig.View._slotPlace != null)
                    orig.View.ScaleItem(orig.View._slotPlace.rect.size);
            }
        }

        private bool NeedsPerimeterRelayout()
        {
            OriginalSlotState orig;
            SlotRectData data;
            if (!_originals.TryGetValue(EquipmentSlot.Headwear, out orig) ||
                !_working.TryGetValue(EquipmentSlot.Headwear, out data))
                return false;

            if (orig.Rect == null || _tab == null)
                return false;

            if (orig.Rect.parent != _tab.transform)
                return true;

            Vector2 delta = orig.Rect.anchoredPosition - new Vector2(data.X, data.Y);
            return delta.sqrMagnitude > 0.5f;
        }

        internal void LoadPerimeterPreset()
        {
            string desiredMode = Plugin.LayoutMode != null ? Plugin.LayoutMode.Value : Plugin.LayoutPerimeterHorizontal;
            bool wantVertical = string.Equals(desiredMode, Plugin.LayoutPerimeterVertical, StringComparison.OrdinalIgnoreCase);
            LoadPerimeterPreset(wantVertical);
        }

        internal void LoadPerimeterPreset(bool verticalWeapons)
        {
            FlushAutoSave();
            CaptureOriginalIfNeeded();
            if (!_captured) return;

            float curW = _tabRefSize.x > 100f ? _tabRefSize.x : PerimeterRefWidth;
            float curH = _tabRefSize.y > 100f ? _tabRefSize.y : PerimeterRefHeight;
            float sx = curW / PerimeterRefWidth;
            float sy = curH / PerimeterRefHeight;
            if (Mathf.Abs(sx - 1f) < 0.02f) sx = 1f;
            if (Mathf.Abs(sy - 1f) < 0.02f) sy = 1f;

            if (verticalWeapons)
            {
                SetWorkingScaled(EquipmentSlot.Headwear, 240f, 280f, 100f, 100f, sx, sy, false);
                SetWorkingScaled(EquipmentSlot.Earpiece, 240f, 150f, 100f, 100f, sx, sy, false);
                SetWorkingScaled(EquipmentSlot.FaceCover, -240f, 280f, 100f, 100f, sx, sy, false);
                SetWorkingScaled(EquipmentSlot.Eyewear, -240f, 150f, 100f, 100f, sx, sy, false);
                SetWorkingScaled(EquipmentSlot.ArmBand, -240f, 47f, 100f, 45f, sx, sy, false);
                SetWorkingScaled(EquipmentSlot.ArmorVest, 240f, 8f, 100f, 125f, sx, sy, false);
                SetWorkingScaled(EquipmentSlot.Dogtag, -240f, -28f, 100f, 45f, sx, sy, false);
                SetWorkingScaled(EquipmentSlot.FirstPrimaryWeapon, -240f, -235f, 100f, 300f, sx, sy, true);
                SetWorkingScaled(EquipmentSlot.SecondPrimaryWeapon, 240f, -235f, 100f, 300f, sx, sy, true);
                SetWorkingScaled(EquipmentSlot.Holster, -130f, -336f, 100f, 100f, sx, sy, false);
                SetWorkingScaled(EquipmentSlot.Scabbard, 130f, -334f, 100f, 100f, sx, sy, false);
            }
            else
            {
                SetWorkingScaled(EquipmentSlot.Headwear, 240f, 280f, 100f, 100f, sx, sy, false);
                SetWorkingScaled(EquipmentSlot.Earpiece, 240f, 150f, 100f, 100f, sx, sy, false);
                SetWorkingScaled(EquipmentSlot.FaceCover, -240f, 280f, 100f, 100f, sx, sy, false);
                SetWorkingScaled(EquipmentSlot.Eyewear, -240f, 150f, 100f, 100f, sx, sy, false);
                SetWorkingScaled(EquipmentSlot.ArmBand, -240f, 47f, 100f, 45f, sx, sy, false);
                SetWorkingScaled(EquipmentSlot.ArmorVest, 240f, 7f, 100f, 125f, sx, sy, false);
                SetWorkingScaled(EquipmentSlot.Dogtag, -240f, -28f, 100f, 45f, sx, sy, false);
                SetWorkingScaled(EquipmentSlot.FirstPrimaryWeapon, -145f, -345f, 285f, 100f, sx, sy, false);
                SetWorkingScaled(EquipmentSlot.SecondPrimaryWeapon, 150f, -345f, 285f, 100f, sx, sy, false);
                SetWorkingScaled(EquipmentSlot.Holster, -240f, -215f, 100f, 100f, sx, sy, false);
                SetWorkingScaled(EquipmentSlot.Scabbard, 240f, -215f, 100f, 100f, sx, sy, false);
            }

            if (_originals.ContainsKey(LeftHolster))
                SetLeftHolsterPreset(verticalWeapons);
            else
                _working.Remove(LeftHolster);
            ApplyWorkingLayout();
            Controls = LayoutControl.Read(null);
            SetFrame(null);
            _appliedLayoutMode = verticalWeapons ? Plugin.LayoutPerimeterVertical : Plugin.LayoutPerimeterHorizontal;
        }

        private void SetLeftHolsterPreset(bool verticalWeapons)
        {
            SlotRectData right = _working[EquipmentSlot.Holster];
            // Match the preset column gap and the row pitch including the title bar.
            float x = verticalWeapons ? right.X : right.X + right.Width * 1.10f;
            float y = verticalWeapons ? right.Y + right.Height * 1.30f : right.Y;
            SetWorking(LeftHolster, x, y, right.Width, right.Height, true, false);
        }

        private void SetWorkingScaled(EquipmentSlot slot, float x, float y, float w, float h, float sx, float sy, bool rotated)
        {
            SetWorking(slot, x * sx, y * sy, w * sx, h * sy, true, rotated);
        }

        internal void ResetSingleSlotToVanilla(EquipmentSlot slot)
        {
            OriginalSlotState orig;
            if (!_originals.TryGetValue(slot, out orig))
                return;

            _working[slot] = new SlotRectData
            {
                Slot = slot,
                X = orig.VanillaCenter.x,
                Y = orig.VanillaCenter.y,
                Width = orig.VanillaSize.x,
                Height = orig.VanillaSize.y,
                Visible = true,
                Rotated = false
            };
            EditSlot(slot);
        }

        private void SetWorking(EquipmentSlot slot, float x, float y, float w, float h, bool visible, bool rotated)
        {
            _working[slot] = new SlotRectData
            {
                Slot = slot,
                X = Mathf.Round(x),
                Y = Mathf.Round(y),
                Width = Mathf.Round(w),
                Height = Mathf.Round(h),
                Visible = visible,
                Rotated = rotated
            };
        }

        internal string ExportJson()
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            StringBuilder sb = new StringBuilder(1024);
            sb.AppendLine("{");
            sb.AppendFormat(inv, "  \"tabRefSize\": {{ \"w\": {0:F0}, \"h\": {1:F0} }},\n", _tabRefSize.x, _tabRefSize.y);
            sb.Append("  \"controls\": ").Append(LayoutControl.Write(Controls).ToString(Formatting.None)).AppendLine(",");
            if (IncludeFrame)
            {
                sb.AppendLine("  \"includeFrame\": true,");
                sb.Append("  \"model\": ").Append(CaptureFrame().ToJson().ToString(Formatting.None)).AppendLine(",");
            }
            sb.AppendLine("  \"slots\": {");

            int written = 0;
            for (int i = 0; i < OrderedSlots.Length; i++)
            {
                EquipmentSlot slot = OrderedSlots[i];
                SlotRectData data;
                if (slot == LeftHolster && !_originals.ContainsKey(slot)) continue;
                if (!_working.TryGetValue(slot, out data)) continue;

                if (written > 0) sb.AppendLine(",");
                sb.AppendFormat(inv,
                    "    \"{0}\": {{ \"x\": {1:F1}, \"y\": {2:F1}, \"w\": {3:F1}, \"h\": {4:F1}, \"visible\": {5}, \"rotated\": {6}, \"opacity\": {7:R} }}",
                    slot == LeftHolster ? LeftHolsterName : slot.ToString(),
                    data.X,
                    data.Y,
                    data.Width,
                    data.Height,
                    data.Visible ? "true" : "false",
                    data.Rotated ? "true" : "false",
                    data.Opacity);
                written++;
            }

            sb.AppendLine();
            sb.AppendLine("  }");
            sb.Append("}");
            return sb.ToString();
        }

        internal int ActiveSave { get { return Array.IndexOf(Plugin.CustomLayouts, _appliedLayoutMode); } }
        internal Func<PreviewFrame> CaptureFrame;
        internal Action<PreviewFrame?> FrameLoaded;
        internal Action<PreviewFrame?> FrameSaved;
        internal LayoutControl[] Controls = LayoutControl.Read(null);
        internal bool IncludeFrame;
        internal bool AutoSave;
        internal string SaveError;
        private float _saveAt;
        private static readonly int[] Revisions = new int[Plugin.CustomLayouts.Length];
        private int _revision;

        internal void FrameEdited()
        {
            if (IncludeFrame && AutoSave && Plugin.EnableLayoutEditor.Value && ActiveSave >= 0)
                _saveAt = Time.realtimeSinceStartup + 0.8f;
        }

        private void SetFrame(PreviewFrame? frame)
        {
            IncludeFrame = frame.HasValue;
            FrameLoaded(frame);
        }

        internal void EditSlot(EquipmentSlot slot)
        {
            ApplySlot(slot);
            _isCustomApplied = true;
            ScheduleAutoSave();
        }

        internal void ScheduleAutoSave()
        {
            if (AutoSave && ActiveSave >= 0) _saveAt = Time.realtimeSinceStartup + 0.8f;
        }

        internal void UpdateAutoSave()
        {
            if (_saveAt > 0 && (!Plugin.EnableLayoutEditor.Value || Time.realtimeSinceStartup >= _saveAt))
                FlushAutoSave();
        }

        internal void FlushAutoSave()
        {
            if (_saveAt <= 0) return;
            _saveAt = 0;
            if (ActiveSave >= 0 && _revision == Revisions[ActiveSave]) SaveLayout(ActiveSave, false);
        }

        private static string SavedPath(int index)
        {
            string suffix = index == 0 ? string.Empty : (index + 1).ToString(CultureInfo.InvariantCulture);
            return Path.Combine(BepInEx.Paths.ConfigPath, "LiveGearPreview_CustomLayout" + suffix + ".json");
        }

        private void SelectSave(int index)
        {
            _revision = Revisions[index];
            _appliedLayoutMode = _lastConfigLayoutMode = Plugin.CustomLayouts[index];
            SaveError = null;
        }

        internal bool SaveLayout(int index, bool select)
        {
            _saveAt = 0;
            string path = SavedPath(index);
            string temp = path + ".tmp";
            try
            {
                JObject layout = JObject.Parse(ExportJson());
                // Retain a saved optional slot when editing on a client without DualHolster.
                if (!_originals.ContainsKey(LeftHolster) && File.Exists(path))
                {
                    try
                    {
                        JObject old = JObject.Parse(File.ReadAllText(path));
                        JObject slots = old["slots"] as JObject;
                        if (slots != null && slots[LeftHolsterName] != null)
                        {
                            SlotRectData left = ReadSlot(old, LeftHolster);
                            layout["slots"][LeftHolsterName] = JObject.FromObject(new {
                                x = left.X, y = left.Y, w = left.Width, h = left.Height,
                                visible = left.Visible, rotated = left.Rotated, opacity = left.Opacity });
                        }
                    }
                    catch (JsonException) { /* Replacing an invalid file keeps its backup. */ }
                }
                ParseSlots(layout);
                File.WriteAllText(temp, layout.ToString());
                if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
                else File.Move(temp, path);
                Revisions[index]++;
                SelectSave(index);
                FrameSaved(IncludeFrame ? (PreviewFrame?)CaptureFrame() : null);
                if (select) Plugin.LayoutMode.Value = Plugin.CustomLayouts[index];
                return true;
            }
            catch (Exception ex)
            {
                SaveError = "Save failed: " + ex.Message;
                Plugin.LogWarning(SaveError);
                return false;
            }
        }

        internal bool LoadLayout(int index, bool select)
        {
            FlushAutoSave();
            try
            {
                string path = SavedPath(index);
                if (!File.Exists(path)) throw new IOException(Plugin.CustomLayouts[index] + " is empty. Save a layout first.");
                ApplyDocument(JObject.Parse(File.ReadAllText(path)), false);
                SelectSave(index);
                if (select) Plugin.LayoutMode.Value = Plugin.CustomLayouts[index];
                return true;
            }
            catch (Exception ex)
            {
                SaveError = "Load failed: " + ex.Message;
                Plugin.LogWarning(SaveError);
                return false;
            }
        }

        internal static float Number(JObject obj, string key)
        {
            JToken token = obj[key];
            if (token == null || (token.Type != JTokenType.Integer && token.Type != JTokenType.Float))
                throw new JsonException("Missing number " + key);
            float value = (float)token;
            if (float.IsNaN(value) || float.IsInfinity(value) || Math.Abs(value) > 10000f)
                throw new JsonException("Invalid number " + key);
            return value;
        }

        private SlotRectData ReadSlot(JObject document, EquipmentSlot slot)
        {
            string name = slot == LeftHolster ? LeftHolsterName : slot.ToString();
            JObject data = document["slots"][name] as JObject;
            if (data == null || data["visible"] == null || data["visible"].Type != JTokenType.Boolean ||
                (data["rotated"] != null && data["rotated"].Type != JTokenType.Boolean))
                throw new JsonException("Invalid slot " + name);
            float sx = 1f, sy = 1f;
            JObject size = document["tabRefSize"] as JObject;
            if (size != null)
            {
                float width = Number(size, "w"), height = Number(size, "h");
                if (width <= 0 || height <= 0) throw new JsonException("Invalid reference size");
                sx = _tabRefSize.x / width;
                sy = _tabRefSize.y / height;
            }
            SlotRectData result = new SlotRectData {
                Slot = slot, X = Number(data, "x") * sx, Y = Number(data, "y") * sy,
                Width = Number(data, "w") * sx, Height = Number(data, "h") * sy,
                Opacity = data["opacity"] == null ? 100f : Mathf.Clamp(Number(data, "opacity"), 0f, 100f),
                Visible = (bool)data["visible"], Rotated = (bool?)data["rotated"] ?? false
            };
            if (result.Width < 1 || result.Height < 1 || result.Width > 4096 || result.Height > 4096 ||
                Math.Abs(result.X) > 4096 || Math.Abs(result.Y) > 4096)
                throw new JsonException("Invalid dimensions for " + name);
            return result;
        }

        private Dictionary<EquipmentSlot, SlotRectData> ParseSlots(JObject document)
        {
            JObject slots = document["slots"] as JObject;
            if (slots == null) throw new JsonException("Missing slots");
            var parsed = new Dictionary<EquipmentSlot, SlotRectData>();
            foreach (EquipmentSlot slot in OrderedSlots)
            {
                if (slot == LeftHolster && (!_originals.ContainsKey(slot) || slots[LeftHolsterName] == null)) continue;
                if (!_originals.ContainsKey(slot)) continue;
                parsed.Add(slot, ReadSlot(document, slot));
            }
            if (parsed.Count == 0) throw new JsonException("No matching slots");
            return parsed;
        }

        private void ApplyDocument(JObject document, bool importModel)
        {
            var parsed = ParseSlots(document);
            var controls = LayoutControl.Read(document["controls"]);
            JObject model = document["model"] as JObject;
            // v1.4 always exported a model block, even when saving slots only.
            bool include = (bool?)document["includeFrame"] ?? false;
            if (include && model == null) throw new JsonException("Missing camera settings");
            PreviewFrame? frame = model != null && (include || importModel)
                ? (PreviewFrame?)PreviewFrame.FromJson(model) : null;
            Controls = controls;
            foreach (var pair in parsed) _working[pair.Key] = pair.Value;
            if (_originals.ContainsKey(LeftHolster) && !parsed.ContainsKey(LeftHolster))
                SetLeftHolsterPreset(_working[EquipmentSlot.FirstPrimaryWeapon].Rotated);
            ApplyWorkingLayout();
            SetFrame(frame);
        }

        internal bool ImportJson(string json)
        {
            FlushAutoSave();
            try
            {
                ApplyDocument(JObject.Parse(json), true);
                _appliedLayoutMode = "Clipboard";
                SaveError = null;
                return true;
            }
            catch (Exception ex)
            {
                SaveError = "Import failed: " + ex.Message;
                return false;
            }
        }
    }
}

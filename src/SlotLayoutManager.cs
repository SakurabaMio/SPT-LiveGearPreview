using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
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
                Visible = Visible,
                Rotated = Rotated
            };
        }
    }

    internal sealed class SlotLayoutManager
    {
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
            EquipmentSlot.Scabbard
        };

        private sealed class OriginalSlotState
        {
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

        private static readonly HashSet<int> RotatedSlotIds = new HashSet<int>();
        private static readonly Dictionary<int, BackImageSnapshot> BackSnapshots =
            new Dictionary<int, BackImageSnapshot>(16);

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
                   slot == EquipmentSlot.Scabbard;
        }

        private static void SetSlotViewRotated(SlotView view, bool rotated)
        {
            if (view == null) return;
            int id = view.GetInstanceID();
            if (rotated)
                RotatedSlotIds.Add(id);
            else
                RotatedSlotIds.Remove(id);
        }

        internal bool HasCaptured { get { return _captured; } }
        internal bool IsCustomApplied { get { return _isCustomApplied; } }
        internal Vector2 TabRefSize { get { return _tabRefSize; } }

        internal void Attach(EquipmentTab tab)
        {
            if (tab == null) return;
            if (_tab != tab)
            {
                _tab = tab;
                _tabRect = tab.GetComponent<RectTransform>();
                _originals.Clear();
                _captured = false;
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

                if (!_working.ContainsKey(slot))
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

            for (int i = 0; i < OrderedSlots.Length; i++)
            {
                EquipmentSlot slot = OrderedSlots[i];
                ApplySlot(slot);
            }
            _isCustomApplied = true;
            _layoutDirty = false;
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

            if (orig.View.gameObject.activeSelf != data.Visible)
                orig.View.gameObject.SetActive(data.Visible);

            bool rotated = data.Visible && data.Rotated;
            SetSlotViewRotated(orig.View, rotated);

            LayoutRebuilder.ForceRebuildLayoutImmediate(rect);
            ApplyBackImageRotation(orig.View, rotated);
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

        internal static void ApplyBackImageRotation(SlotView view, bool rotated)
        {
            if (view == null || view.SlotBackImage == null)
                return;

            RectTransform imgRect = view.SlotBackImage.rectTransform;
            if (!rotated)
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
            float scale = Mathf.Min((avail.y * 0.88f) / natW, (avail.x * 0.88f) / natH);
            scale = Mathf.Clamp(scale, 0.05f, 1.2f);

            imgRect.localPosition = new Vector3(localCenter.x, localCenter.y, imgRect.localPosition.z);
            imgRect.localRotation = GetVerticalRotationQuaternion();
            imgRect.localScale = new Vector3(scale, scale, 1f);
        }

        internal void RestoreVanilla(bool resetWorkingData)
        {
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

                SetSlotViewRotated(orig.View, false);
                ApplyBackImageRotation(orig.View, false);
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
        }

        internal void ApplyConfiguredLayout()
        {
            CaptureOriginalIfNeeded();
            if (!_captured) return;

            string desiredMode = Plugin.LayoutMode != null ? Plugin.LayoutMode.Value : Plugin.LayoutPerimeterHorizontal;
            string desiredFacing = Plugin.VerticalWeaponFacing != null ? Plugin.VerticalWeaponFacing.Value : Plugin.FacingMuzzleUp;
            bool wantVanilla = string.Equals(desiredMode, Plugin.LayoutVanilla, StringComparison.OrdinalIgnoreCase);
            bool wantVertical = string.Equals(desiredMode, Plugin.LayoutPerimeterVertical, StringComparison.OrdinalIgnoreCase);
            string canonicalPerimeterMode = wantVertical ? Plugin.LayoutPerimeterVertical : Plugin.LayoutPerimeterHorizontal;

            bool configModeChanged = !string.Equals(_lastConfigLayoutMode, desiredMode, StringComparison.OrdinalIgnoreCase);
            bool configFacingChanged = !string.Equals(_lastConfigFacing, desiredFacing, StringComparison.OrdinalIgnoreCase);

            if (wantVanilla)
            {
                if (_isCustomApplied || !string.Equals(_appliedLayoutMode, Plugin.LayoutVanilla, StringComparison.Ordinal))
                    RestoreVanilla(false);
                _appliedLayoutMode = Plugin.LayoutVanilla;
                _lastConfigLayoutMode = desiredMode;
                _lastConfigFacing = desiredFacing;
                return;
            }

            if (string.Equals(_appliedLayoutMode, Plugin.LayoutVanilla, StringComparison.Ordinal) ||
                string.IsNullOrEmpty(_appliedLayoutMode) ||
                configModeChanged)
            {
                LoadPerimeterPreset(wantVertical);
            }
            else if (configFacingChanged)
            {
                RefreshRotatedVisuals();
            }
            else if (_layoutDirty || !_isCustomApplied || NeedsPerimeterRelayout())
            {
                ApplyWorkingLayout();
            }

            _appliedLayoutMode = canonicalPerimeterMode;
            _lastConfigLayoutMode = desiredMode;
            _lastConfigFacing = desiredFacing;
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
                ApplyBackImageRotation(orig.View, rotated);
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

            ApplyWorkingLayout();
            _appliedLayoutMode = verticalWeapons ? Plugin.LayoutPerimeterVertical : Plugin.LayoutPerimeterHorizontal;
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
            ApplySlot(slot);
            _isCustomApplied = true;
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
            sb.AppendFormat(inv, "  \"model\": {{ \"scale\": {0:F2}, \"x\": {1:F2}, \"y\": {2:F2}, \"z\": {3:F2}, \"yawOffset\": {4:F1} }},\n",
                Plugin.ModelScale.Value,
                Plugin.PositionX.Value,
                Plugin.PositionY.Value,
                Plugin.PositionZ.Value,
                Plugin.DefaultYawOffset.Value);
            sb.AppendLine("  \"slots\": {");

            int written = 0;
            for (int i = 0; i < OrderedSlots.Length; i++)
            {
                EquipmentSlot slot = OrderedSlots[i];
                SlotRectData data;
                if (!_working.TryGetValue(slot, out data)) continue;

                if (written > 0) sb.AppendLine(",");
                sb.AppendFormat(inv,
                    "    \"{0}\": {{ \"x\": {1:F1}, \"y\": {2:F1}, \"w\": {3:F1}, \"h\": {4:F1}, \"visible\": {5}, \"rotated\": {6} }}",
                    slot.ToString(),
                    data.X,
                    data.Y,
                    data.Width,
                    data.Height,
                    data.Visible ? "true" : "false",
                    data.Rotated ? "true" : "false");
                written++;
            }

            sb.AppendLine();
            sb.AppendLine("  }");
            sb.Append("}");
            return sb.ToString();
        }

        internal bool ImportJson(string json)
        {
            if (string.IsNullOrEmpty(json))
                return false;

            CultureInfo inv = CultureInfo.InvariantCulture;
            Match modelMatch = Regex.Match(
                json,
                "\"model\"\\s*:\\s*\\{[^}]*?\"scale\"\\s*:\\s*([-0-9.]+)[^}]*?\"x\"\\s*:\\s*([-0-9.]+)[^}]*?\"y\"\\s*:\\s*([-0-9.]+)[^}]*?\"z\"\\s*:\\s*([-0-9.]+)(?:[^}]*?\"yawOffset\"\\s*:\\s*([-0-9.]+))?");

            if (modelMatch.Success)
            {
                float val;
                if (float.TryParse(modelMatch.Groups[1].Value, NumberStyles.Float, inv, out val)) Plugin.ModelScale.Value = val;
                if (float.TryParse(modelMatch.Groups[2].Value, NumberStyles.Float, inv, out val)) Plugin.PositionX.Value = val;
                if (float.TryParse(modelMatch.Groups[3].Value, NumberStyles.Float, inv, out val)) Plugin.PositionY.Value = val;
                if (float.TryParse(modelMatch.Groups[4].Value, NumberStyles.Float, inv, out val)) Plugin.PositionZ.Value = val;
                if (modelMatch.Groups[5].Success && float.TryParse(modelMatch.Groups[5].Value, NumberStyles.Float, inv, out val))
                    Plugin.DefaultYawOffset.Value = val;
            }

            MatchCollection slotMatches = Regex.Matches(
                json,
                "\"([A-Za-z0-9]+)\"\\s*:\\s*\\{\\s*\"x\"\\s*:\\s*([-0-9.]+)\\s*,\\s*\"y\"\\s*:\\s*([-0-9.]+)\\s*,\\s*\"w\"\\s*:\\s*([-0-9.]+)\\s*,\\s*\"h\"\\s*:\\s*([-0-9.]+)\\s*,\\s*\"visible\"\\s*:\\s*(true|false)(?:\\s*,\\s*\"rotated\"\\s*:\\s*(true|false))?\\s*\\}");

            if (slotMatches.Count == 0)
                return false;

            for (int i = 0; i < slotMatches.Count; i++)
            {
                Match m = slotMatches[i];
                EquipmentSlot slot;
                if (!Enum.TryParse(m.Groups[1].Value, out slot))
                    continue;

                float x, y, w, h;
                if (!float.TryParse(m.Groups[2].Value, NumberStyles.Float, inv, out x)) continue;
                if (!float.TryParse(m.Groups[3].Value, NumberStyles.Float, inv, out y)) continue;
                if (!float.TryParse(m.Groups[4].Value, NumberStyles.Float, inv, out w)) continue;
                if (!float.TryParse(m.Groups[5].Value, NumberStyles.Float, inv, out h)) continue;
                bool visible = string.Equals(m.Groups[6].Value, "true", StringComparison.OrdinalIgnoreCase);
                bool rotated = m.Groups[7].Success && string.Equals(m.Groups[7].Value, "true", StringComparison.OrdinalIgnoreCase);

                SetWorking(slot, x, y, w, h, visible, rotated);
            }

            ApplyWorkingLayout();
            return true;
        }

        internal static string GetSavedFilePath()
        {
            return Path.Combine(BepInEx.Paths.ConfigPath, "LiveGearPreview_CustomLayout.json");
        }
    }
}

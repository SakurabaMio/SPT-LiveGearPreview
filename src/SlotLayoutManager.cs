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

        internal SlotRectData Clone()
        {
            return new SlotRectData
            {
                Slot = Slot,
                X = X,
                Y = Y,
                Width = Width,
                Height = Height,
                Visible = Visible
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
            internal Vector2 VanillaCenter;
            internal Vector2 VanillaSize;
        }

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
        private Vector2 _tabRefSize;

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

            LayoutRebuilder.ForceRebuildLayoutImmediate(rect);
            if (orig.View._slotPlace != null)
                orig.View.ScaleItem(orig.View._slotPlace.rect.size);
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
                        Visible = true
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

            string desiredMode = Plugin.LayoutMode != null ? Plugin.LayoutMode.Value : Plugin.LayoutPerimeter;
            bool wantVanilla = string.Equals(desiredMode, Plugin.LayoutVanilla, StringComparison.OrdinalIgnoreCase);

            if (wantVanilla)
            {
                if (_isCustomApplied || !string.Equals(_appliedLayoutMode, Plugin.LayoutVanilla, StringComparison.Ordinal))
                    RestoreVanilla(false);
                _appliedLayoutMode = Plugin.LayoutVanilla;
                return;
            }

            if (!string.Equals(_appliedLayoutMode, Plugin.LayoutPerimeter, StringComparison.Ordinal))
            {
                LoadPerimeterPreset();
            }
            else if (_layoutDirty || !_isCustomApplied || NeedsPerimeterRelayout())
            {
                ApplyWorkingLayout();
            }

            _appliedLayoutMode = Plugin.LayoutPerimeter;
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
            CaptureOriginalIfNeeded();
            if (!_captured) return;

            float curW = _tabRefSize.x > 100f ? _tabRefSize.x : PerimeterRefWidth;
            float curH = _tabRefSize.y > 100f ? _tabRefSize.y : PerimeterRefHeight;
            float sx = curW / PerimeterRefWidth;
            float sy = curH / PerimeterRefHeight;
            if (Mathf.Abs(sx - 1f) < 0.02f) sx = 1f;
            if (Mathf.Abs(sy - 1f) < 0.02f) sy = 1f;

            SetWorkingScaled(EquipmentSlot.Headwear, 240f, 280f, 100f, 100f, sx, sy);
            SetWorkingScaled(EquipmentSlot.Earpiece, 240f, 150f, 100f, 100f, sx, sy);
            SetWorkingScaled(EquipmentSlot.FaceCover, -240f, 280f, 100f, 100f, sx, sy);
            SetWorkingScaled(EquipmentSlot.Eyewear, -240f, 150f, 100f, 100f, sx, sy);
            SetWorkingScaled(EquipmentSlot.ArmBand, -240f, 47f, 100f, 45f, sx, sy);
            SetWorkingScaled(EquipmentSlot.ArmorVest, 240f, 7f, 100f, 125f, sx, sy);
            SetWorkingScaled(EquipmentSlot.Dogtag, -240f, -28f, 100f, 45f, sx, sy);
            SetWorkingScaled(EquipmentSlot.FirstPrimaryWeapon, -145f, -345f, 285f, 100f, sx, sy);
            SetWorkingScaled(EquipmentSlot.SecondPrimaryWeapon, 150f, -345f, 285f, 100f, sx, sy);
            SetWorkingScaled(EquipmentSlot.Holster, -240f, -215f, 100f, 100f, sx, sy);
            SetWorkingScaled(EquipmentSlot.Scabbard, 240f, -215f, 100f, 100f, sx, sy);

            ApplyWorkingLayout();
            _appliedLayoutMode = Plugin.LayoutPerimeter;
        }

        private void SetWorkingScaled(EquipmentSlot slot, float x, float y, float w, float h, float sx, float sy)
        {
            SetWorking(slot, x * sx, y * sy, w * sx, h * sy, true);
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
                Visible = true
            };
            ApplySlot(slot);
            _isCustomApplied = true;
        }

        private void SetWorking(EquipmentSlot slot, float x, float y, float w, float h, bool visible)
        {
            _working[slot] = new SlotRectData
            {
                Slot = slot,
                X = Mathf.Round(x),
                Y = Mathf.Round(y),
                Width = Mathf.Round(w),
                Height = Mathf.Round(h),
                Visible = visible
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
                    "    \"{0}\": {{ \"x\": {1:F1}, \"y\": {2:F1}, \"w\": {3:F1}, \"h\": {4:F1}, \"visible\": {5} }}",
                    slot.ToString(),
                    data.X,
                    data.Y,
                    data.Width,
                    data.Height,
                    data.Visible ? "true" : "false");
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
                "\"([A-Za-z0-9]+)\"\\s*:\\s*\\{\\s*\"x\"\\s*:\\s*([-0-9.]+)\\s*,\\s*\"y\"\\s*:\\s*([-0-9.]+)\\s*,\\s*\"w\"\\s*:\\s*([-0-9.]+)\\s*,\\s*\"h\"\\s*:\\s*([-0-9.]+)\\s*,\\s*\"visible\"\\s*:\\s*(true|false)\\s*\\}");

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

                SetWorking(slot, x, y, w, h, visible);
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

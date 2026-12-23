using Il2CppInterop.Runtime;
using System.Collections.Generic;
using EFT.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LiveGearPreview
{
    // One UI mesh, rebuilt only when its state, colour or size changes.
    internal sealed class EyeButton : MaskableGraphic, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
    {
        public EyeButton(System.IntPtr pointer) : base(pointer) { }

        internal GearModelController Owner;
        internal RectTransform PresetBar;
        internal LayoutControl Settings;
        private bool _hidden;
        private bool _hover;

        internal void Configure(bool hidden)
        {
            _hidden = hidden;
            Vector2 size = new Vector2(Settings.Width, Settings.Height);
            float x = Settings.X * 0.01f;
            float y = 1f - Settings.Y * 0.01f;
            // Keep 0..100 anchored to the gear tab. Blend the extra range out to
            // the header edges even while ContentSizeFitter is sizing the tab.
            Vector2 anchor = new Vector2(Mathf.Clamp01(x), Mathf.Clamp01(y));
            Vector2 offset = new Vector2((0.5f - anchor.x) * size.x, (0.5f - anchor.y) * size.y);
            var tab = rectTransform.parent?.TryCast<RectTransform>();
            if (PresetBar != null && tab != null && PresetBar.parent == tab.parent)
            {
                float side = Mathf.Abs(x - anchor.x) * 5f;
                float up = (y - anchor.y) * 5f;
                Rect header = PresetBar.rect;
                float sign = Mathf.Sign(x);
                var corner = new Vector3(sign < 0f ? header.xMin : header.xMax, header.yMax);
                Vector3 target = tab.InverseTransformPoint(PresetBar.TransformPoint(corner));
                anchor.x = Mathf.Lerp(anchor.x, 0.5f, side);
                offset.x = Mathf.Lerp(offset.x, target.x - tab.rect.center.x - sign * (size.x * 0.5f + 8f), side);
                offset.y += up * (target.y - tab.rect.yMax);
            }
            rectTransform.anchorMin = rectTransform.anchorMax = anchor;
            rectTransform.sizeDelta = size;
            rectTransform.anchoredPosition = offset;
            color = new Color(1f, 1f, 1f, Settings.Opacity * 0.01f);
            SetVerticesDirty();
        }

        // Invert the two anchor ranges so a drag across the tab edge stays continuous.
        internal void MoveTo(Vector2 point)
        {
            var tab = rectTransform.parent.Cast<RectTransform>();
            float halfWidth = Settings.Width * 0.5f;
            float halfHeight = Settings.Height * 0.5f;
            Rect bounds = tab.rect;
            float left = bounds.xMin + halfWidth, right = bounds.xMax - halfWidth;
            float top = bounds.yMax - halfHeight, bottom = bounds.yMin + halfHeight;
            Settings.X = 100f * Mathf.InverseLerp(left, right, point.x);
            Settings.Y = 100f * Mathf.InverseLerp(top, bottom, point.y);
            if (PresetBar == null || PresetBar.parent != tab.parent) return;
            Rect header = PresetBar.rect;
            Vector3 upperLeft = tab.InverseTransformPoint(PresetBar.TransformPoint(new Vector3(header.xMin, header.yMax)));
            Vector3 upperRight = tab.InverseTransformPoint(PresetBar.TransformPoint(new Vector3(header.xMax, header.yMax)));
            if (point.x < left) Settings.X = -20f * Mathf.InverseLerp(left, upperLeft.x + halfWidth + 8f, point.x);
            if (point.x > right) Settings.X = 100f + 20f * Mathf.InverseLerp(right, upperRight.x - halfWidth - 8f, point.x);
            if (point.y > top) Settings.Y = -20f * Mathf.InverseLerp(top, upperLeft.y - halfHeight, point.y);
        }

        public void OnPointerClick(PointerEventData data)
        {
            if (Owner != null && !data.dragging && data.button == PointerEventData.InputButton.Left)
                Owner.ToggleShowcase();
        }

        public void OnPointerEnter(PointerEventData data) { _hover = true; SetVerticesDirty(); }
        public void OnPointerExit(PointerEventData data) { _hover = false; SetVerticesDirty(); }
        public override void OnDisable() { _hover = false; base.OnDisable(); }

        public override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            float rx = rectTransform.rect.width * 0.5f;
            float ry = rectTransform.rect.height * 0.5f;
            float radius = Mathf.Min(rx, ry);
            Color ink = _hover ? new Color(1f, 0.82f, 0.5f, color.a) : color;
            if (!_hidden) Disc(mesh, radius * 0.20f, ink);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 start = Vector2.left * (0.72f * rx);
                for (int i = 1; i <= 16; i++)
                {
                    float t = i / 8f - 1f;
                    Vector2 end = new Vector2(0.72f * t * rx, side * 0.42f * (1f - t * t) * ry);
                    Stroke(mesh, start, end, radius * 0.055f, ink);
                    start = end;
                }
            }
            if (_hidden)
            {
                Vector2 tip = new Vector2(0.59f * rx, -0.59f * ry);
                Stroke(mesh, -tip, tip, radius * 0.064f, ink);
            }
        }

        private static void Disc(VertexHelper mesh, float radius, Color ink)
        {
            int first = mesh.currentVertCount;
            mesh.AddVert(Vector3.zero, ink, Vector2.zero);
            for (int i = 0; i <= 32; i++)
            {
                float angle = Mathf.PI * i / 16f;
                mesh.AddVert(new Vector3(Mathf.Cos(angle), Mathf.Sin(angle)) * radius, ink, Vector2.zero);
                if (i > 0) mesh.AddTriangle(first, first + i + 1, first + i);
            }
        }

        private static void Stroke(VertexHelper mesh, Vector2 a, Vector2 b, float halfWidth, Color ink)
        {
            Vector2 normal = new Vector2(a.y - b.y, b.x - a.x).normalized * halfWidth;
            int first = mesh.currentVertCount;
            mesh.AddVert(a + normal, ink, Vector2.zero);
            mesh.AddVert(b + normal, ink, Vector2.zero);
            mesh.AddVert(b - normal, ink, Vector2.zero);
            mesh.AddVert(a - normal, ink, Vector2.zero);
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first, first + 2, first + 3);
        }
    }

    internal sealed partial class GearModelController
    {
        private struct SlotVisibility
        {
            internal CanvasGroup Group;
            internal float Alpha;
            internal bool Interactable;
            internal bool BlocksRaycasts;
        }

        private readonly List<SlotVisibility> _hiddenSlots = new List<SlotVisibility>(12);
        private EyeButton _eye;
        private bool _previewInputActive;
        private bool _holdingShowcase;

        private void RefreshEye()
        {
            _previewInputActive = true;
            bool show = Plugin.ShowEye.Value;
            if (show && _eye == null)
            {
                GameObject obj = new GameObject("LiveGearPreviewEye", Il2CppType.Of<RectTransform>(),
                    Il2CppType.Of<CanvasRenderer>(), Il2CppType.Of<LayoutElement>());
                obj.GetComponent<LayoutElement>().ignoreLayout = true;
                obj.transform.SetParent(_equipmentTab.transform, false);
                _eye = obj.AddComponent(Il2CppType.Of<EyeButton>()).Cast<EyeButton>();
                _eye.Owner = this;
            }
            if (_eye == null) return;
            _eye.gameObject.SetActive(show);
            if (!show) return;
            _eye.Settings = _layoutManager.Controls[LayoutControl.Eye];
            _eye.raycastTarget = !Plugin.EnableLayoutEditor.Value;
            var panel = FindPresetBar();
            _eye.PresetBar = panel == null ? null : panel.transform?.TryCast<RectTransform>();
            _eye.rectTransform.SetAsLastSibling();
            _eye.Configure(_hiddenSlots.Count != 0);
        }

        private void TickShowcase()
        {
            var shortcut = Plugin.ShowcaseKey.Value;
            if (shortcut.MainKey == KeyCode.None)
            {
                if (_holdingShowcase) RestoreSlots();
                return;
            }
            if (_holdingShowcase && (!Application.isFocused || !Input.GetKey(shortcut.MainKey)))
            {
                RestoreSlots();
                return;
            }
            if (!Input.GetKeyDown(shortcut.MainKey) || !shortcut.IsDown()) return;
            GameObject selected = EventSystem.current == null ? null : EventSystem.current.currentSelectedGameObject;
            if (selected != null && (selected.GetComponent<InputField>() != null || selected.GetComponent("TMP_InputField") != null)) return;
            ToggleShowcase();
            _holdingShowcase = Plugin.HoldShowcase.Value && _hiddenSlots.Count != 0;
        }

        internal void ToggleShowcase()
        {
            if (_hiddenSlots.Count != 0)
            {
                RestoreSlots();
                return;
            }
            if (Plugin.EnableLayoutEditor.Value || !CanControlPreview() || !Application.isFocused ||
                Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2)) return;
            ItemUiContext context = ItemUiContext.Instance;
            if (context != null && (context.MessageWindowActive || context.ScrolledMessageWindowActive)) return;
            if (_itemsPanel._currentTab != ItemsPanel.EItemsTab.Gear) return;

            // Preserve EFT's slot objects, subscriptions and individual visibility settings.
            foreach (var slot in SlotLayoutManager.OrderedSlots)
            {
                var view = _layoutManager.GetSlotView(slot);
                if (view == null || !view.gameObject.activeInHierarchy) continue;
                CanvasGroup group = view.GetComponent<CanvasGroup>();
                if (group == null) group = view.gameObject.AddComponent<CanvasGroup>();
                _hiddenSlots.Add(new SlotVisibility {
                    Group = group, Alpha = group.alpha, Interactable = group.interactable,
                    BlocksRaycasts = group.blocksRaycasts
                });
                group.blocksRaycasts = false;
                group.interactable = false;
                group.alpha = 0f;
            }
            if (_eye != null) _eye.Configure(_hiddenSlots.Count != 0);
        }

        private void RestoreSlots()
        {
            _holdingShowcase = false;
            if (_hiddenSlots.Count == 0) return;
            foreach (var state in _hiddenSlots)
            {
                if (state.Group == null) continue;
                state.Group.alpha = state.Alpha;
                state.Group.interactable = state.Interactable;
                state.Group.blocksRaycasts = state.BlocksRaycasts;
            }
            _hiddenSlots.Clear();
            if (_eye != null) _eye.Configure(false);
        }

        private void EndPreviewInput()
        {
            _editorWindow.CancelDrag();
            _previewInputActive = false;
            _zoomMoving = false;
            RestorePresetBar();
            RestoreSlots();
            if (_eye != null) _eye.gameObject.SetActive(false);
            FlushCamera();
        }
    }
}

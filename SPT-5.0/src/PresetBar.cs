using UnityEngine;

namespace LiveGearPreview
{
    internal sealed partial class GearModelController
    {
        private readonly PresetControl[] _presetControls = { null, new PresetControl(), new PresetControl(), new PresetControl() };

        internal RectTransform ControlRect(int index)
        {
            if (index == LayoutControl.Eye) return _eye == null ? null : _eye.rectTransform;
            return _presetControls[index].Rect;
        }

        internal void RefreshControls()
        {
            ApplyPresetBar();
            RefreshEye();
        }

        internal Vector2 ControlOrigin(int index)
        {
            if (index == LayoutControl.Eye) return _eye.rectTransform.localPosition;
            return _presetControls[index].Offset;
        }

        internal void MoveControl(int index, Vector2 position)
        {
            if (index == LayoutControl.Eye)
            {
                _eye.MoveTo(position);
                return;
            }
            var settings = _layoutManager.Controls[index];
            settings.X = position.x;
            settings.Y = -position.y;
        }

        internal void UpdateControl(int index)
        {
            _layoutManager.Controls[index].Clamp(index);
            if (index == LayoutControl.Eye)
            {
                _eye.Settings = _layoutManager.Controls[index];
                _eye.Configure(false);
            }
            else ApplyControl(index, _presetControls[index].Rect);
            _layoutManager.ScheduleAutoSave();
        }

        private EFT.UI.EquipmentBuildPanel FindPresetBar()
        {
            var parent = _equipmentTab.transform.parent;
            if (parent == null) return null;
            var panel = _itemsPanel._equipmentBuildPanel;
            if (panel != null && panel.transform.parent == parent) return panel;
            var sibling = parent.Find("EquipmentBuildPanel");
            return sibling == null ? null : sibling.GetComponent<EFT.UI.EquipmentBuildPanel>();
        }

        private void ApplyPresetBar()
        {
            var panel = FindPresetBar();
            if (panel == null)
            {
                RestorePresetBar();
                return;
            }

            ApplyControl(LayoutControl.List, panel._presetLoadButton == null ? null : panel._presetLoadButton.transform?.TryCast<RectTransform>());
            ApplyControl(LayoutControl.Name, panel.transform.Find("Header")?.TryCast<RectTransform>());
            ApplyControl(LayoutControl.Save, panel._presetSaveButton == null ? null : panel._presetSaveButton.transform?.TryCast<RectTransform>());
        }

        private void ApplyControl(int index, RectTransform rect)
        {
            _presetControls[index].Apply(rect, _layoutManager.Controls[index], LayoutControl.Shown[index].Value, index == LayoutControl.Name);
        }

        private void RestorePresetBar()
        {
            for (int i = 1; i < _presetControls.Length; i++) _presetControls[i].Restore();
        }

        private sealed class PresetControl
        {
            private RectTransform _rect;
            private Vector2 _position;
            private Vector3 _scale;
            private Vector2 _sizeDelta, _nativeSize;
            private CanvasGroup _group;
            private float _alpha;
            private bool _blocksRaycasts;

            internal RectTransform Rect { get { return _rect; } }
            internal Vector2 Offset { get { return _rect.anchoredPosition - _position; } }

            internal void Apply(RectTransform rect, LayoutControl settings, bool shown, bool isLabel)
            {
                if (_rect != rect) Restore();
                if (rect == null) return;
                bool editing = Plugin.EnableLayoutEditor.Value;
                float opacity = shown ? settings.Opacity : 0f;
                if (_rect == null)
                {
                    if (rect.rect.width <= 0f || rect.rect.height <= 0f || rect.localScale.x <= 0f || rect.localScale.y <= 0f) return;
                    _rect = rect;
                    _position = rect.anchoredPosition;
                    _scale = rect.localScale;
                    _sizeDelta = rect.sizeDelta;
                    _nativeSize = rect.rect.size;
                }

                float nativeWidth = _nativeSize.x * _scale.x;
                float nativeHeight = _nativeSize.y * _scale.y;
                settings.ResolveSize(nativeWidth, nativeHeight);
                if (!editing && settings.X == 0f && settings.Y == 0f && settings.Width == nativeWidth &&
                    settings.Height == nativeHeight && opacity == 100f)
                {
                    Restore();
                    return;
                }

                float scaleY = settings.Height / _nativeSize.y;
                float scaleX = settings.Width / _nativeSize.x;
                if (isLabel)
                {
                    // Resize the text container horizontally without stretching the glyphs.
                    scaleX = scaleY * _scale.x / _scale.y;
                    rect.sizeDelta = new Vector2(_sizeDelta.x + settings.Width / scaleX - _nativeSize.x, _sizeDelta.y);
                }
                rect.localScale = new Vector3(scaleX, scaleY, _scale.z);
                Vector2 position = _position + new Vector2(settings.X, -settings.Y);
                // EFT anchors the buttons on opposite edges, and the label at the centre.
                var parent = rect.parent?.TryCast<RectTransform>();
                if (parent != null && parent.rect.width > 0f)
                {
                    float width = rect.rect.width * rect.localScale.x;
                    float left = rect.pivot.x * width - rect.anchorMin.x * parent.rect.width;
                    position.x = Mathf.Clamp(position.x, left, left + Mathf.Max(0f, parent.rect.width - width));
                    float top = (1f - rect.anchorMin.y) * parent.rect.height;
                    position.y = Mathf.Min(position.y, top - (1f - rect.pivot.y) * rect.rect.height * rect.localScale.y);
                }
                rect.anchoredPosition = position;

                if (_group == null && (editing || opacity < 100f))
                {
                    _group = rect.GetComponent<CanvasGroup>();
                    if (_group == null) _group = rect.gameObject.AddComponent<CanvasGroup>();
                    _alpha = _group.alpha;
                    _blocksRaycasts = _group.blocksRaycasts;
                }
                if (_group != null)
                {
                    _group.alpha = _alpha * (opacity * 0.01f);
                    _group.blocksRaycasts = _blocksRaycasts && !editing && opacity > 0f;
                }
            }

            internal void Restore()
            {
                if (_rect != null)
                {
                    _rect.anchoredPosition = _position;
                    _rect.localScale = _scale;
                    _rect.sizeDelta = _sizeDelta;
                }
                if (_group != null)
                {
                    _group.alpha = _alpha;
                    _group.blocksRaycasts = _blocksRaycasts;
                }
                _rect = null;
                _group = null;
            }
        }
    }
}

using System.Globalization;
using UnityEngine;

namespace LiveGearPreview
{
    internal sealed partial class LayoutEditorWindow
    {
        private static readonly string[] ControlLabels = { "Eye", "Preset List", "Preset Name", "Save Button" };
        private GearModelController _owner;
        private int _selectedControl = -1;
        private LayoutControl _editedControl;
        private bool _draggingControl, _resizeControl;
        private Vector2 _startLocal, _startOrigin;
        private string _bufOpacity = string.Empty;
        private Vector2 _startExtent;

        internal void CancelDrag()
        {
            _draggingControl = _isDraggingSlot = _isResizingSlot = false;
        }

        private void DrawControlButtons()
        {
            GUILayout.Space(5f);
            GUILayout.BeginHorizontal();
            Color previous = GUI.backgroundColor;
            for (int i = 0; i < ControlLabels.Length; i++)
            {
                if (i == _selectedControl) GUI.backgroundColor = new Color(0.95f, 0.72f, 0.22f);
                if (GUILayout.Button(ControlLabels[i], GUILayout.Height(24f)))
                {
                    CancelDrag();
                    _selectedControl = i;
                }
                GUI.backgroundColor = previous;
            }
            GUILayout.EndHorizontal();
        }

        private void SyncControlBuffers(LayoutControl data)
        {
            _editedControl = data;
            _editedData = null;
            _bufX = data.X.ToString("0.##", CultureInfo.InvariantCulture);
            _bufY = data.Y.ToString("0.##", CultureInfo.InvariantCulture);
            _bufW = data.Width.ToString("0.##", CultureInfo.InvariantCulture);
            _bufH = data.Height.ToString("0.##", CultureInfo.InvariantCulture);
            _bufOpacity = data.Opacity.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private void DrawControlFields(SlotLayoutManager manager)
        {
            int index = _selectedControl;
            RectTransform rect = _owner.ControlRect(index);
            if (!LayoutControl.Shown[index].Value || rect == null || !rect.gameObject.activeInHierarchy)
            {
                GUILayout.Label(LayoutControl.Shown[index].Value ? "Unavailable on this screen." : "Hidden in F12 > Showcase.");
                return;
            }
            LayoutControl data = manager.Controls[index];
            bool eye = index == LayoutControl.Eye;
            GUILayout.Space(8f);
            GUILayout.BeginHorizontal();
            GUILayout.Label(ControlLabels[index]);
            bool reset = GUILayout.Button("Reset", GUILayout.Width(60f));
            GUILayout.EndHorizontal();
            if (reset)
            {
                data = manager.Controls[index] = LayoutControl.Original(index);
                _owner.UpdateControl(index);
            }
            if (_editedControl != data) SyncControlBuffers(data);
            bool changed = DrawFloatAxis(eye ? "X %" : "X Offset", ref data.X, ref _bufX, eye ? -20f : -600f, eye ? 120f : 600f);
            changed |= DrawFloatAxis(eye ? "Y %" : "Y Offset", ref data.Y, ref _bufY, eye ? -20f : -60f, eye ? 100f : 750f);
            changed |= DrawFloatAxis("W (px)", ref data.Width, ref _bufW, LayoutControl.MinSize(index), LayoutControl.MaxWidth(index));
            changed |= DrawFloatAxis("H (px)", ref data.Height, ref _bufH, LayoutControl.MinSize(index), LayoutControl.MaxHeight(index));
            changed |= DrawFloatAxis("Opacity %", ref data.Opacity, ref _bufOpacity, eye ? 5f : 0f, 100f);
            if (changed) _owner.UpdateControl(index);
        }

        private bool HandleControlMouse(SlotLayoutManager manager, Camera camera)
        {
            Event e = Event.current;
            if (_isDraggingSlot || _isResizingSlot || e == null) return false;
            bool start = e.type == EventType.MouseDown && e.button == 0 && !_windowRect.Contains(e.mousePosition) &&
                (_mouseDragMode || e.shift || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
            // Give a selected control priority when the eye overlaps a button.
            for (int pass = -1; pass < ControlLabels.Length; pass++)
            {
                int index = pass < 0 ? _selectedControl : pass;
                if (index < 0 || (pass >= 0 && (!start || index == _selectedControl))) continue;
                if (!LayoutControl.Shown[index].Value) continue;
                RectTransform rect = _owner.ControlRect(index);
                if (rect == null || !rect.gameObject.activeInHierarchy) continue;
                Rect area = GetGuiScreenRect(rect, camera);
                if (pass < 0 && e.type == EventType.Repaint)
                {
                    Color gold = new Color(0.95f, 0.72f, 0.22f, 0.95f);
                    DrawOutline(area, 2f, gold);
                    DrawSolid(new Rect(area.xMax - 10f, area.yMax - 10f, 10f, 10f), gold);
                }
                if (!start || !area.Contains(e.mousePosition) || (pass >= 0 && manager.Controls[index].Opacity == 0f)) continue;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect.parent.Cast<RectTransform>(), Input.mousePosition, camera, out _startLocal)) continue;
                _resizeControl = pass < 0 && area.xMax - e.mousePosition.x <= 10f && area.yMax - e.mousePosition.y <= 10f;
                _selectedControl = index;
                _draggingControl = true;
                _startOrigin = _owner.ControlOrigin(index);
                _startExtent = new Vector2(manager.Controls[index].Width, manager.Controls[index].Height);
                e.Use();
                return true;
            }
            if (!_draggingControl) return false;
            var target = _owner.ControlRect(_selectedControl);
            if (target == null || !target.gameObject.activeInHierarchy || !LayoutControl.Shown[_selectedControl].Value ||
                (e.type == EventType.MouseUp && e.button == 0) || !Input.GetMouseButton(0))
            {
                CancelDrag();
                if (e.type == EventType.MouseUp) e.Use();
                return true;
            }
            if (e.type != EventType.MouseDrag || e.button != 0) return true;
            Vector2 local;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(target.parent.Cast<RectTransform>(), Input.mousePosition, camera, out local))
            {
                Vector2 delta = local - _startLocal;
                var data = manager.Controls[_selectedControl];
                if (_resizeControl)
                {
                    data.Width = _startExtent.x + SnapVal(delta.x);
                    data.Height = _startExtent.y - SnapVal(delta.y);
                }
                else _owner.MoveControl(_selectedControl, _startOrigin + new Vector2(SnapVal(delta.x), SnapVal(delta.y)));
                _owner.UpdateControl(_selectedControl);
                SyncControlBuffers(data);
            }
            e.Use();
            return true;
        }
    }
}

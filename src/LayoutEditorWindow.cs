using System;
using System.Collections.Generic;
using System.Globalization;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using UnityEngine;

namespace LiveGearPreview
{
    internal sealed partial class LayoutEditorWindow
    {
        private static readonly string[] ShortNames = new[]
        {
            "Headwear", "Earpiece", "FaceCover", "Eyewear", "ArmBand",
            "ArmorVest", "Dogtag", "Primary 1", "Primary 2", "Holster", "Scabbard", "Left Holster"
        };

        private Rect _windowRect = new Rect(-1f, 80f, 420f, 670f);
        private EquipmentSlot _selectedSlot = EquipmentSlot.Headwear;
        private bool _mouseDragMode = true;
        private bool _snapToGrid = true;
        private float _copiedWidth = 92f;
        private float _copiedHeight = 92f;
        private float _rememberedCoordX;
        private float _rememberedCoordY;

        private string _statusMessage = string.Empty;
        private float _statusTimer;

        private bool _isDraggingSlot;
        private bool _isResizingSlot;
        private Vector2 _dragStartMouseGui;
        private float _dragStartX;
        private float _dragStartY;
        private float _dragStartW;
        private float _dragStartH;

        private string _editFieldSlot = string.Empty;
        private SlotRectData _editedData;
        private string _bufX = string.Empty;
        private string _bufY = string.Empty;
        private string _bufW = string.Empty;
        private string _bufH = string.Empty;

        private static Texture2D _whiteTex;
        private Vector2 _scrollPos;
        private readonly Dictionary<EquipmentSlot, Rect> _guiRects =
            new Dictionary<EquipmentSlot, Rect>(SlotLayoutManager.OrderedSlots.Length);
        private readonly Vector3[] _corners = new Vector3[4];

        internal bool CapturesPointer()
        {
            Vector3 mouse = Input.mousePosition;
            return _draggingControl || _mouseDragMode || _isDraggingSlot || _isResizingSlot ||
                Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ||
                _windowRect.Contains(new Vector2(mouse.x, Screen.height - mouse.y));
        }

        internal void OnGUI(SlotLayoutManager manager, GearModelController owner)
        {
            if (manager == null || !Plugin.EnableLayoutEditor.Value)
                return;

            manager.CaptureOriginalIfNeeded();
            if (!manager.HasCaptured)
                return;

            if (_selectedSlot == SlotLayoutManager.LeftHolster && manager.GetSlotView(_selectedSlot) == null)
            {
                _selectedSlot = EquipmentSlot.Holster;
                _isDraggingSlot = _isResizingSlot = false;
                _editFieldSlot = string.Empty;
            }

            if (_windowRect.x < 0f)
                _windowRect.x = Mathf.Max(20f, Screen.width - _windowRect.width - 28f);

            if (_statusTimer > 0f)
            {
                _statusTimer -= Time.unscaledDeltaTime;
                if (_statusTimer <= 0f) _statusMessage = string.Empty;
            }

            _owner = owner;
            var previousControls = manager.Controls;
            HandleSlotCanvasOverlayAndMouse(manager);

            GUI.depth = -100;
            _windowRect = GUI.Window(948271, _windowRect, delegate(int id)
            {
                DrawWindowContents(manager);
                GUI.DragWindow(new Rect(0f, 0f, _windowRect.width, 26f));
            }, "Live Gear Preview - Layout Editor");

            if (previousControls != manager.Controls)
            {
                CancelDrag();
                owner.RefreshControls();
            }
            _windowRect.x = Mathf.Clamp(_windowRect.x, 0f, Mathf.Max(0f, Screen.width - _windowRect.width));
            _windowRect.y = Mathf.Clamp(_windowRect.y, 0f, Mathf.Max(0f, Screen.height - 60f));
        }

        private void HandleSlotCanvasOverlayAndMouse(SlotLayoutManager manager)
        {
            RectTransform tabRect = manager.GetTabRect();
            if (tabRect == null) return;

            Canvas rootCanvas = tabRect.GetComponentInParent<Canvas>();
            Camera uiCam = (rootCanvas != null && rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
                ? rootCanvas.worldCamera
                : null;
            float canvasScale = (rootCanvas != null && rootCanvas.scaleFactor > 0.01f) ? rootCanvas.scaleFactor : 1f;

            if (HandleControlMouse(manager, uiCam)) return;
            _guiRects.Clear();
            for (int i = 0; i < SlotLayoutManager.OrderedSlots.Length; i++)
            {
                EquipmentSlot slot = SlotLayoutManager.OrderedSlots[i];
                SlotView view = manager.GetSlotView(slot);
                if (view == null || !view.gameObject.activeInHierarchy) continue;

                RectTransform rect = view.GetComponent<RectTransform>();
                if (rect == null) continue;

                Rect r = GetGuiScreenRect(rect, uiCam);
                _guiRects[slot] = r;
            }

            Rect selectedGuiRect;
            if (_selectedControl < 0 && _guiRects.TryGetValue(_selectedSlot, out selectedGuiRect))
            {
                DrawOutline(selectedGuiRect, 2f, new Color(0.95f, 0.72f, 0.22f, 0.95f));
                Rect handle = new Rect(selectedGuiRect.xMax - 12f, selectedGuiRect.yMax - 12f, 12f, 12f);
                DrawSolid(handle, new Color(0.95f, 0.72f, 0.22f, 0.95f));
            }

            Event e = Event.current;
            if (e == null) return;

            Vector2 mousePos = e.mousePosition;
            bool overEditorWindow = _windowRect.Contains(mousePos);
            bool shiftHeld = e.shift || Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool allowDrag = _mouseDragMode || shiftHeld;

            if (e.type == EventType.MouseDown && e.button == 0 && !overEditorWindow && allowDrag)
            {
                if (_selectedControl < 0 && _guiRects.TryGetValue(_selectedSlot, out selectedGuiRect))
                {
                    Rect resizeHit = new Rect(selectedGuiRect.xMax - 16f, selectedGuiRect.yMax - 16f, 20f, 20f);
                    if (resizeHit.Contains(mousePos))
                    {
                        SlotRectData data = manager.GetWorkingSlot(_selectedSlot);
                        if (data != null)
                        {
                            _isResizingSlot = true;
                            _isDraggingSlot = false;
                            _dragStartMouseGui = mousePos;
                            _dragStartW = data.Width;
                            _dragStartH = data.Height;
                            e.Use();
                            return;
                        }
                    }
                }

                for (int i = 0; i < SlotLayoutManager.OrderedSlots.Length; i++)
                {
                    EquipmentSlot slot = SlotLayoutManager.OrderedSlots[i];
                    Rect r;
                    if (!_guiRects.TryGetValue(slot, out r)) continue;
                    if (!r.Contains(mousePos)) continue;
                    SlotRectData data = manager.GetWorkingSlot(slot);
                    if (data == null || (data.Opacity == 0f && (_selectedControl >= 0 || slot != _selectedSlot))) continue;

                    _selectedControl = -1;
                    _selectedSlot = slot;
                    SyncTextBuffers(data);
                    _isDraggingSlot = true;
                    _isResizingSlot = false;
                    _dragStartMouseGui = mousePos;
                    _dragStartX = data.X;
                    _dragStartY = data.Y;
                    e.Use();
                    return;
                }
            }
            else if (e.type == EventType.MouseDrag && e.button == 0 && (_isDraggingSlot || _isResizingSlot))
            {
                SlotRectData data = manager.GetWorkingSlot(_selectedSlot);
                if (data != null)
                {
                    Vector2 delta = (mousePos - _dragStartMouseGui) / canvasScale;
                    if (_isDraggingSlot)
                    {
                        float nx = _dragStartX + delta.x;
                        float ny = _dragStartY - delta.y;
                        data.X = SnapVal(nx);
                        data.Y = SnapVal(ny);
                    }
                    else if (_isResizingSlot)
                    {
                        float nw = Mathf.Max(40f, _dragStartW + delta.x);
                        float nh = Mathf.Max(40f, _dragStartH + delta.y);
                        data.Width = SnapVal(nw);
                        data.Height = SnapVal(nh);
                    }

                    manager.EditSlot(_selectedSlot);
                    SyncTextBuffers(data);
                }
                e.Use();
            }
            else if (e.type == EventType.MouseUp && e.button == 0 && (_isDraggingSlot || _isResizingSlot))
            {
                _isDraggingSlot = false;
                _isResizingSlot = false;
                e.Use();
            }
        }

        private void DrawWindowContents(SlotLayoutManager manager)
        {
            _scrollPos = GUILayout.BeginScrollView(_scrollPos, false, false);

            GUILayout.BeginHorizontal();
            _mouseDragMode = GUILayout.Toggle(_mouseDragMode, " Mouse Drag/Resize Slots", GUILayout.Width(195f));
            _snapToGrid = GUILayout.Toggle(_snapToGrid, " Snap 5px", GUILayout.Width(95f));
            if (GUILayout.Button("Close", GUILayout.Width(75f)))
            {
                Plugin.EnableLayoutEditor.Value = false;
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Horizontal", GUILayout.Height(26f)))
            {
                manager.LoadPerimeterPreset(false);
                SyncTextBuffers(manager.GetWorkingSlot(_selectedSlot));
                SetStatus("Loaded Horizontal Perimeter preset.");
            }
            if (GUILayout.Button("Vertical", GUILayout.Height(26f)))
            {
                manager.LoadPerimeterPreset(true);
                SyncTextBuffers(manager.GetWorkingSlot(_selectedSlot));
                SetStatus("Loaded Vertical Perimeter preset.");
            }
            if (GUILayout.Button("Vanilla", GUILayout.Height(26f), GUILayout.Width(80f)))
            {
                manager.RestoreVanilla(true);
                SyncTextBuffers(manager.GetWorkingSlot(_selectedSlot));
                SetStatus("Restored vanilla layout.");
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.Label(manager.ActiveSave < 0 ? "Save a copy to Custom 1, 2 or 3" :
                "Editing " + Plugin.CustomLayouts[manager.ActiveSave]);
            manager.IncludeFrame = GUILayout.Toggle(manager.IncludeFrame, " Include camera, position, yaw and animation");
            if (manager.IncludeFrame)
            {
                PreviewFrame view = manager.CaptureFrame();
                GUILayout.Label(string.Format(CultureInfo.InvariantCulture,
                    "Zoom {0:0.#}%   Pan ({1:0.00}, {2:0.00})   Yaw {3:0.#}°",
                    view.Distance, view.Pan.x, view.Pan.y, view.Yaw));
                if (_mouseDragMode) GUILayout.Label("Turn off Mouse Drag/Resize to adjust the camera.");
            }
            GUILayout.BeginHorizontal();
            for (int i = 0; i < Plugin.CustomLayouts.Length; i++)
            {
                if (GUILayout.Button("Save " + (i + 1), GUILayout.Height(26f)) && manager.SaveLayout(i, true))
                    SetStatus("Saved and selected " + Plugin.CustomLayouts[i]);
            }
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            for (int i = 0; i < Plugin.CustomLayouts.Length; i++)
            {
                if (GUILayout.Button("Load " + (i + 1), GUILayout.Height(26f)) && manager.LoadLayout(i, true))
                {
                    SyncTextBuffers(manager.GetWorkingSlot(_selectedSlot));
                    SetStatus("Loaded " + Plugin.CustomLayouts[i]);
                }
            }
            GUILayout.EndHorizontal();
            bool autoSave = GUILayout.Toggle(manager.AutoSave, " Auto-save edits to the active Custom layout");
            if (!autoSave && manager.AutoSave) manager.FlushAutoSave();
            manager.AutoSave = autoSave;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Copy JSON", GUILayout.Height(26f)))
            {
                GUIUtility.systemCopyBuffer = manager.ExportJson();
                SetStatus("Copied layout to clipboard.");
            }
            if (GUILayout.Button("Load Clipboard", GUILayout.Height(26f)) && manager.ImportJson(GUIUtility.systemCopyBuffer))
            {
                SyncTextBuffers(manager.GetWorkingSlot(_selectedSlot));
                SetStatus("Imported. Choose Save 1, 2 or 3 to keep this layout.");
            }
            GUILayout.EndHorizontal();
            if (manager.SaveError != null)
            {
                SetStatus(manager.SaveError);
                manager.SaveError = null;
            }

            if (!string.IsNullOrEmpty(_statusMessage))
            {
                Color oldColor = GUI.contentColor;
                GUI.contentColor = new Color(0.55f, 0.95f, 0.55f);
                GUILayout.Label(_statusMessage);
                GUI.contentColor = oldColor;
            }

            GUILayout.Space(6f);
            GUILayout.Label("Equipment Slots (Tab Ref: " +
                Mathf.RoundToInt(manager.TabRefSize.x) + "x" + Mathf.RoundToInt(manager.TabRefSize.y) + "):");

            for (int row = 0; row < 4; row++)
            {
                GUILayout.BeginHorizontal();
                for (int col = 0; col < 3; col++)
                {
                    int idx = row * 3 + col;
                    if (idx >= SlotLayoutManager.OrderedSlots.Length ||
                        manager.GetSlotView(SlotLayoutManager.OrderedSlots[idx]) == null)
                    {
                        GUILayout.FlexibleSpace();
                        continue;
                    }

                    EquipmentSlot slot = SlotLayoutManager.OrderedSlots[idx];
                    bool selected = _selectedControl < 0 && slot == _selectedSlot;
                    Color oldBg = GUI.backgroundColor;
                    if (selected) GUI.backgroundColor = new Color(0.95f, 0.72f, 0.22f);

                    string label = slot == EquipmentSlot.Holster && manager.GetSlotView(SlotLayoutManager.LeftHolster) != null
                        ? "Right Holster" : ShortNames[idx];
                    if (GUILayout.Button(label, GUILayout.Height(24f), GUILayout.Width(120f)))
                    {
                        _selectedControl = -1;
                        _selectedSlot = slot;
                        SyncTextBuffers(manager.GetWorkingSlot(slot));
                    }

                    GUI.backgroundColor = oldBg;
                }
                GUILayout.EndHorizontal();
            }

            DrawControlButtons();
            if (_selectedControl >= 0)
            {
                DrawControlFields(manager);
                GUILayout.EndScrollView();
                return;
            }
            SlotRectData current = manager.GetWorkingSlot(_selectedSlot);
            if (current != null)
            {
                if (_editedData != current || _editFieldSlot != _selectedSlot.ToString())
                    SyncTextBuffers(current);

                GUILayout.Space(8f);
                GUILayout.BeginHorizontal();
                string slotName = _selectedSlot == SlotLayoutManager.LeftHolster ? SlotLayoutManager.LeftHolsterName : _selectedSlot.ToString();
                GUILayout.Label(slotName, GUILayout.Width(135f));
                bool newVisible = GUILayout.Toggle(current.Visible, " Visible", GUILayout.Width(72f));
                if (newVisible != current.Visible)
                {
                    current.Visible = newVisible;
                    manager.EditSlot(_selectedSlot);
                }
                if (SlotLayoutManager.IsWeaponSlot(_selectedSlot))
                {
                    bool newRotated = GUILayout.Toggle(current.Rotated, " Rotate 90°", GUILayout.Width(95f));
                    if (newRotated != current.Rotated)
                    {
                        current.Rotated = newRotated;
                        float tmp = current.Width;
                        current.Width = current.Height;
                        current.Height = tmp;
                        SyncTextBuffers(current);
                        manager.EditSlot(_selectedSlot);
                    }
                }
                else
                {
                    GUILayout.FlexibleSpace();
                }
                if (GUILayout.Button("Reset", GUILayout.Width(60f)))
                {
                    manager.ResetSingleSlotToVanilla(_selectedSlot);
                    current = manager.GetWorkingSlot(_selectedSlot);
                    SyncTextBuffers(current);
                }
                GUILayout.EndHorizontal();

                bool changed = false;
                changed |= DrawFloatAxis("X", ref current.X, ref _bufX, -500f, 500f);
                changed |= DrawFloatAxis("Y", ref current.Y, ref _bufY, -550f, 550f);
                changed |= DrawFloatAxis("W", ref current.Width, ref _bufW, 40f, 450f);
                changed |= DrawFloatAxis("H", ref current.Height, ref _bufH, 40f, 400f);

                bool opacityChanged = DrawFloatAxis("Opacity %", ref current.Opacity, ref _bufOpacity, 0f, 100f);
                if (changed) manager.EditSlot(_selectedSlot);
                else if (opacityChanged) manager.EditOpacity(_selectedSlot);

                GUILayout.Space(4f);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Copy Size (" + Mathf.RoundToInt(current.Width) + "x" + Mathf.RoundToInt(current.Height) + ")"))
                {
                    _copiedWidth = current.Width;
                    _copiedHeight = current.Height;
                    SetStatus("Copied size " + Mathf.RoundToInt(_copiedWidth) + "x" + Mathf.RoundToInt(_copiedHeight));
                }
                if (GUILayout.Button("Paste Size"))
                {
                    current.Width = _copiedWidth;
                    current.Height = _copiedHeight;
                    SyncTextBuffers(current);
                    manager.EditSlot(_selectedSlot);
                }
                GUILayout.EndHorizontal();

                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Mark X/Y (" + Mathf.RoundToInt(current.X) + "," + Mathf.RoundToInt(current.Y) + ")"))
                {
                    _rememberedCoordX = current.X;
                    _rememberedCoordY = current.Y;
                    SetStatus("Marked X=" + Mathf.RoundToInt(_rememberedCoordX) + ", Y=" + Mathf.RoundToInt(_rememberedCoordY));
                }
                if (GUILayout.Button("Align X", GUILayout.Width(72f)))
                {
                    current.X = _rememberedCoordX;
                    SyncTextBuffers(current);
                    manager.EditSlot(_selectedSlot);
                }
                if (GUILayout.Button("Align Y", GUILayout.Width(72f)))
                {
                    current.Y = _rememberedCoordY;
                    SyncTextBuffers(current);
                    manager.EditSlot(_selectedSlot);
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.EndScrollView();
        }

        private bool DrawFloatAxis(string label, ref float value, ref string buffer, float min, float max)
        {
            bool changed = false;
            GUILayout.BeginHorizontal();
            float labelWidth = _selectedControl >= 0 || label.Length > 1 ? 74f : 20f;
            GUILayout.Label(label, GUILayout.Width(labelWidth));

            float sliderVal = GUILayout.HorizontalSlider(value, min, max, GUILayout.Width(155f - labelWidth));
            if (Mathf.Abs(sliderVal - value) > 0.05f)
            {
                value = Mathf.Clamp(SnapVal(sliderVal), min, max);
                buffer = value.ToString("F0", CultureInfo.InvariantCulture);
                changed = true;
            }

            string edited = GUILayout.TextField(buffer, GUILayout.Width(52f));
            if (edited != buffer)
            {
                buffer = edited;
                float parsed;
                if (float.TryParse(edited, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) && !float.IsNaN(parsed) && !float.IsInfinity(parsed))
                {
                    value = Mathf.Clamp(parsed, min, max);
                    changed = true;
                }
            }

            if (GUILayout.Button("-5", GUILayout.Width(28f))) { value = Mathf.Clamp(value - 5f, min, max); buffer = value.ToString("F0", CultureInfo.InvariantCulture); changed = true; }
            if (GUILayout.Button("-1", GUILayout.Width(26f))) { value = Mathf.Clamp(value - 1f, min, max); buffer = value.ToString("F0", CultureInfo.InvariantCulture); changed = true; }
            if (GUILayout.Button("+1", GUILayout.Width(28f))) { value = Mathf.Clamp(value + 1f, min, max); buffer = value.ToString("F0", CultureInfo.InvariantCulture); changed = true; }
            if (GUILayout.Button("+5", GUILayout.Width(30f))) { value = Mathf.Clamp(value + 5f, min, max); buffer = value.ToString("F0", CultureInfo.InvariantCulture); changed = true; }

            GUILayout.EndHorizontal();
            return changed;
        }

        private void SyncTextBuffers(SlotRectData data)
        {
            _editedControl = null;
            _editedData = data;
            _editFieldSlot = _selectedSlot.ToString();
            if (data == null) return;
            _bufX = data.X.ToString("F0", CultureInfo.InvariantCulture);
            _bufY = data.Y.ToString("F0", CultureInfo.InvariantCulture);
            _bufW = data.Width.ToString("F0", CultureInfo.InvariantCulture);
            _bufH = data.Height.ToString("F0", CultureInfo.InvariantCulture);
            _bufOpacity = data.Opacity.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private float SnapVal(float v)
        {
            return _snapToGrid ? Mathf.Round(v / 5f) * 5f : Mathf.Round(v);
        }

        private void SetStatus(string msg)
        {
            _statusMessage = msg;
            _statusTimer = 5f;
        }

        private Rect GetGuiScreenRect(RectTransform rect, Camera uiCam)
        {
            rect.GetWorldCorners(_corners);
            Vector2 bl = RectTransformUtility.WorldToScreenPoint(uiCam, _corners[0]);
            Vector2 tr = RectTransformUtility.WorldToScreenPoint(uiCam, _corners[2]);
            float x = Mathf.Min(bl.x, tr.x);
            float y = Screen.height - Mathf.Max(bl.y, tr.y);
            float w = Mathf.Abs(tr.x - bl.x);
            float h = Mathf.Abs(tr.y - bl.y);
            return new Rect(x, y, w, h);
        }

        private static Texture2D GetWhiteTexture()
        {
            if (_whiteTex == null)
            {
                _whiteTex = new Texture2D(1, 1);
                _whiteTex.SetPixel(0, 0, Color.white);
                _whiteTex.Apply();
            }
            return _whiteTex;
        }

        private static void DrawSolid(Rect rect, Color color)
        {
            Color old = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, GetWhiteTexture());
            GUI.color = old;
        }

        private static void DrawOutline(Rect rect, float thickness, Color color)
        {
            DrawSolid(new Rect(rect.x, rect.y, rect.width, thickness), color);
            DrawSolid(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), color);
            DrawSolid(new Rect(rect.x, rect.y, thickness, rect.height), color);
            DrawSolid(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), color);
        }
    }
}

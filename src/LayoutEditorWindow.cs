using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using UnityEngine;

namespace LiveGearPreview
{
    internal sealed class LayoutEditorWindow
    {
        private static readonly string[] ShortNames = new[]
        {
            "Headwear", "Earpiece", "FaceCover", "Eyewear", "ArmBand",
            "ArmorVest", "Dogtag", "Primary 1", "Primary 2", "Holster", "Scabbard"
        };

        private Rect _windowRect = new Rect(-1f, 80f, 415f, 770f);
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
        private string _bufX = string.Empty;
        private string _bufY = string.Empty;
        private string _bufW = string.Empty;
        private string _bufH = string.Empty;

        private static Texture2D _whiteTex;
        private Vector2 _scrollPos;

        internal void OnGUI(SlotLayoutManager manager)
        {
            if (manager == null || !Plugin.EnableLayoutEditor.Value)
                return;

            manager.CaptureOriginalIfNeeded();
            if (!manager.HasCaptured)
                return;

            if (_windowRect.x < 0f)
                _windowRect.x = Mathf.Max(20f, Screen.width - _windowRect.width - 28f);

            if (_statusTimer > 0f)
            {
                _statusTimer -= Time.unscaledDeltaTime;
                if (_statusTimer <= 0f) _statusMessage = string.Empty;
            }

            HandleSlotCanvasOverlayAndMouse(manager);

            GUI.depth = -100;
            _windowRect = GUI.Window(948271, _windowRect, delegate(int id)
            {
                DrawWindowContents(manager);
                GUI.DragWindow(new Rect(0f, 0f, _windowRect.width, 26f));
            }, "Live Gear Preview - Slot Layout Editor");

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

            Dictionary<EquipmentSlot, Rect> guiRects = new Dictionary<EquipmentSlot, Rect>(11);
            for (int i = 0; i < SlotLayoutManager.OrderedSlots.Length; i++)
            {
                EquipmentSlot slot = SlotLayoutManager.OrderedSlots[i];
                SlotView view = manager.GetSlotView(slot);
                if (view == null || !view.gameObject.activeInHierarchy) continue;

                RectTransform rect = view.GetComponent<RectTransform>();
                if (rect == null) continue;

                Rect r = GetGuiScreenRect(rect, uiCam);
                guiRects[slot] = r;
            }

            Rect selectedGuiRect;
            if (guiRects.TryGetValue(_selectedSlot, out selectedGuiRect))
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
                if (guiRects.TryGetValue(_selectedSlot, out selectedGuiRect))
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
                    if (!guiRects.TryGetValue(slot, out r)) continue;
                    if (!r.Contains(mousePos)) continue;

                    _selectedSlot = slot;
                    SyncTextBuffers(manager.GetWorkingSlot(slot));
                    SlotRectData data = manager.GetWorkingSlot(slot);
                    if (data != null)
                    {
                        _isDraggingSlot = true;
                        _isResizingSlot = false;
                        _dragStartMouseGui = mousePos;
                        _dragStartX = data.X;
                        _dragStartY = data.Y;
                    }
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

                    manager.ApplySlot(_selectedSlot);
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
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Save & Copy JSON", GUILayout.Height(28f)))
            {
                string json = manager.ExportJson();
                GUIUtility.systemCopyBuffer = json;
                try
                {
                    File.WriteAllText(SlotLayoutManager.GetSavedFilePath(), json);
                    SetStatus("Copied JSON to clipboard & saved to config!");
                }
                catch (Exception ex)
                {
                    SetStatus("Copied JSON (file save failed: " + ex.Message + ")");
                }
            }
            if (GUILayout.Button("Load Clipboard", GUILayout.Height(28f), GUILayout.Width(120f)))
            {
                if (manager.ImportJson(GUIUtility.systemCopyBuffer))
                {
                    SyncTextBuffers(manager.GetWorkingSlot(_selectedSlot));
                    SetStatus("Loaded layout from clipboard.");
                }
                else
                {
                    SetStatus("Clipboard has no valid layout JSON.");
                }
            }
            GUILayout.EndHorizontal();

            if (!string.IsNullOrEmpty(_statusMessage))
            {
                Color oldColor = GUI.contentColor;
                GUI.contentColor = new Color(0.55f, 0.95f, 0.55f);
                GUILayout.Label(_statusMessage);
                GUI.contentColor = oldColor;
            }

            GUILayout.Space(6f);
            GUILayout.Label("1. Select Equipment Slot (Tab Ref: " +
                Mathf.RoundToInt(manager.TabRefSize.x) + "x" + Mathf.RoundToInt(manager.TabRefSize.y) + "):");

            for (int row = 0; row < 4; row++)
            {
                GUILayout.BeginHorizontal();
                for (int col = 0; col < 3; col++)
                {
                    int idx = row * 3 + col;
                    if (idx >= SlotLayoutManager.OrderedSlots.Length)
                    {
                        GUILayout.FlexibleSpace();
                        continue;
                    }

                    EquipmentSlot slot = SlotLayoutManager.OrderedSlots[idx];
                    bool selected = slot == _selectedSlot;
                    Color oldBg = GUI.backgroundColor;
                    if (selected) GUI.backgroundColor = new Color(0.95f, 0.72f, 0.22f);

                    if (GUILayout.Button(ShortNames[idx], GUILayout.Height(24f), GUILayout.Width(120f)))
                    {
                        _selectedSlot = slot;
                        SyncTextBuffers(manager.GetWorkingSlot(slot));
                    }

                    GUI.backgroundColor = oldBg;
                }
                GUILayout.EndHorizontal();
            }

            SlotRectData current = manager.GetWorkingSlot(_selectedSlot);
            if (current != null)
            {
                if (_editFieldSlot != _selectedSlot.ToString())
                    SyncTextBuffers(current);

                GUILayout.Space(8f);
                GUILayout.BeginHorizontal();
                GUILayout.Label("2. Slot: " + _selectedSlot.ToString(), GUILayout.Width(135f));
                bool newVisible = GUILayout.Toggle(current.Visible, " Visible", GUILayout.Width(72f));
                if (newVisible != current.Visible)
                {
                    current.Visible = newVisible;
                    manager.ApplySlot(_selectedSlot);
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
                        manager.ApplySlot(_selectedSlot);
                    }
                }
                else
                {
                    GUILayout.FlexibleSpace();
                }
                if (GUILayout.Button("Reset", GUILayout.Width(60f)))
                {
                    manager.ResetSingleSlotToVanilla(_selectedSlot);
                    SyncTextBuffers(manager.GetWorkingSlot(_selectedSlot));
                }
                GUILayout.EndHorizontal();

                bool changed = false;
                changed |= DrawFloatAxis("X", ref current.X, ref _bufX, -500f, 500f);
                changed |= DrawFloatAxis("Y", ref current.Y, ref _bufY, -550f, 550f);
                changed |= DrawFloatAxis("W", ref current.Width, ref _bufW, 40f, 450f);
                changed |= DrawFloatAxis("H", ref current.Height, ref _bufH, 40f, 400f);

                if (changed)
                    manager.ApplySlot(_selectedSlot);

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
                    manager.ApplySlot(_selectedSlot);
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
                    manager.ApplySlot(_selectedSlot);
                }
                if (GUILayout.Button("Align Y", GUILayout.Width(72f)))
                {
                    current.Y = _rememberedCoordY;
                    SyncTextBuffers(current);
                    manager.ApplySlot(_selectedSlot);
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(10f);
            GUILayout.Label("3. 3D Character Model Framing:");
            DrawConfigSlider("Scale", Plugin.ModelScale, 0.6f, 1.5f, 0.05f);
            DrawConfigSlider("Pos X", Plugin.PositionX, -1.5f, 1.5f, 0.05f);
            DrawConfigSlider("Pos Y", Plugin.PositionY, -2.5f, 1.0f, 0.05f);
            DrawConfigSlider("Pos Z", Plugin.PositionZ, 2.0f, 10.0f, 0.1f);
            DrawConfigSlider("Yaw", Plugin.DefaultYawOffset, -180f, 180f, 5f);

            GUILayout.EndScrollView();
        }

        private bool DrawFloatAxis(string label, ref float value, ref string buffer, float min, float max)
        {
            bool changed = false;
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(20f));

            float sliderVal = GUILayout.HorizontalSlider(value, min, max, GUILayout.Width(135f));
            if (Mathf.Abs(sliderVal - value) > 0.05f)
            {
                value = SnapVal(sliderVal);
                buffer = value.ToString("F0", CultureInfo.InvariantCulture);
                changed = true;
            }

            string edited = GUILayout.TextField(buffer, GUILayout.Width(52f));
            if (edited != buffer)
            {
                buffer = edited;
                float parsed;
                if (float.TryParse(edited, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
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

        private static void DrawConfigSlider(string label, BepInEx.Configuration.ConfigEntry<float> entry, float min, float max, float step)
        {
            if (entry == null) return;
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(45f));
            float val = entry.Value;
            float newVal = GUILayout.HorizontalSlider(val, min, max, GUILayout.Width(175f));
            if (Mathf.Abs(newVal - val) > 0.004f)
            {
                entry.Value = (float)Math.Round(newVal, 2);
            }
            GUILayout.Label(entry.Value.ToString("F2", CultureInfo.InvariantCulture), GUILayout.Width(48f));
            if (GUILayout.Button("-", GUILayout.Width(28f)))
                entry.Value = Mathf.Clamp((float)Math.Round(entry.Value - step, 2), min, max);
            if (GUILayout.Button("+", GUILayout.Width(28f)))
                entry.Value = Mathf.Clamp((float)Math.Round(entry.Value + step, 2), min, max);
            GUILayout.EndHorizontal();
        }

        private void SyncTextBuffers(SlotRectData data)
        {
            _editFieldSlot = _selectedSlot.ToString();
            if (data == null) return;
            _bufX = data.X.ToString("F0", CultureInfo.InvariantCulture);
            _bufY = data.Y.ToString("F0", CultureInfo.InvariantCulture);
            _bufW = data.Width.ToString("F0", CultureInfo.InvariantCulture);
            _bufH = data.Height.ToString("F0", CultureInfo.InvariantCulture);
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

        private static Rect GetGuiScreenRect(RectTransform rect, Camera uiCam)
        {
            Vector3[] corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            Vector2 bl = RectTransformUtility.WorldToScreenPoint(uiCam, corners[0]);
            Vector2 tr = RectTransformUtility.WorldToScreenPoint(uiCam, corners[2]);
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

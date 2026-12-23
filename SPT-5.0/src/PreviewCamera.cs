using System;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using UnityEngine;
using UnityEngine.EventSystems;

namespace LiveGearPreview
{
    internal struct PreviewFrame
    {
        internal Vector3 Position;
        internal Vector2 Pan;
        internal float Distance;
        internal float Yaw;
        internal bool Animate;

        internal static PreviewFrame Defaults()
        {
            return new PreviewFrame {
                Position = new Vector3 { x = Plugin.PositionX.Value, y = Plugin.PositionY.Value, z = Plugin.PositionZ.Value },
                Distance = Plugin.CameraDistance.Value,
                Yaw = Plugin.DefaultYawOffset.Value,
                Animate = Plugin.AnimateWeapon.Value
            };
        }

        internal JsonObject ToJson()
        {
            return new JsonObject {
                { "x", Position.x }, { "y", Position.y }, { "z", Position.z },
                { "yawOffset", Yaw }, { "distance", Distance },
                { "panX", Pan.x }, { "panY", Pan.y }, { "animate", Animate }
            };
        }

        internal static PreviewFrame FromJson(JsonObject model)
        {
            PreviewFrame frame = Defaults();
            frame.Position.x = Read(model, "x", -1.5f, 1.5f);
            frame.Position.y = Read(model, "y", -2.5f, 1f);
            frame.Position.z = Read(model, "z", 2f, 10f);
            if (model["yawOffset"] != null) frame.Yaw = Read(model, "yawOffset", -180f, 180f);
            if (model["distance"] != null) frame.Distance = Read(model, "distance", -100f, 100f);
            if (model["panX"] != null) frame.Pan.x = Read(model, "panX", -1.2f, 1.2f);
            if (model["panY"] != null) frame.Pan.y = Read(model, "panY", -1.2f, 1.2f);
            if (model["animate"] != null)
            {
                if (model["animate"].GetValueKind() is not (JsonValueKind.True or JsonValueKind.False)) throw new JsonException("Invalid animation flag");
                frame.Animate = (bool)model["animate"];
            }
            return frame;
        }

        private static float Read(JsonObject data, string key, float min, float max)
        {
            float value = SlotLayoutManager.Number(data, key);
            return Math.Clamp(value, min, max);
        }
    }

    internal sealed class PreviewClick : MonoBehaviour, IPointerClickHandler
    {
        public PreviewClick(System.IntPtr pointer) : base(pointer) { }

        internal GearModelController Owner;

        public void OnPointerClick(PointerEventData data)
        {
            if (Owner == null || data.dragging || data.clickCount != 2) return;
            if (data.button == PointerEventData.InputButton.Left || data.button == PointerEventData.InputButton.Middle)
                Owner.ResetView(data.button == PointerEventData.InputButton.Left);
        }
    }

    internal sealed partial class GearModelController
    {
        private PreviewFrame _baseline;
        private PreviewFrame _frame;
        private bool _viewInitialized;
        private bool _customFrame;
        private bool _zoomMoving;
        private float _writeCameraAt;

        private void OnFrameSaved(PreviewFrame? frame)
        {
            FlushCamera();
            _baseline = frame ?? PreviewFrame.Defaults();
            _customFrame = frame.HasValue;
        }

        private void LoadFrame(PreviewFrame? saved)
        {
            FlushCamera();
            bool previousAnimation = _frame.Animate;
            _customFrame = saved.HasValue;
            _baseline = saved ?? PreviewFrame.Defaults();
            _frame = _baseline;
            if (!saved.HasValue && Plugin.RememberCamera.Value) ReadCamera();
            _viewInitialized = true;
            ApplyLiveTransformSettings();
            ApplyWheelCameraSettings();
            ApplyYawLive();
            if (previousAnimation != _frame.Animate) ApplyAnimateLive();
        }

        private void ReadCamera()
        {
            string saved = Plugin.LastView.Value;
            if (string.IsNullOrEmpty(saved)) return;
            string[] values = saved.Split(',');
            if (values.Length != 4) return;
            float[] parsed = new float[4];
            for (int i = 0; i < parsed.Length; i++)
            {
                if (!float.TryParse(values[i], NumberStyles.Float, CultureInfo.InvariantCulture, out parsed[i]) ||
                    float.IsNaN(parsed[i]) || float.IsInfinity(parsed[i])) return;
            }
            if (Mathf.Approximately(parsed[0], _baseline.Distance))
                _frame.Distance = Mathf.Clamp(parsed[1], -100f, 100f);
            _frame.Pan = new Vector2(Mathf.Clamp(parsed[2], -PanRange, PanRange), Mathf.Clamp(parsed[3], -PanRange, PanRange));
        }

        private void CameraEdited()
        {
            _layoutManager.FrameEdited();
            if (!_customFrame && Plugin.RememberCamera.Value)
                _writeCameraAt = Time.realtimeSinceStartup + 0.6f;
        }

        private void FlushCamera()
        {
            if (_writeCameraAt == 0f) return;
            _writeCameraAt = 0f;
            if (!Plugin.RememberCamera.Value) return;
            Plugin.LastView.Value = string.Format(CultureInfo.InvariantCulture, "{0:R},{1:R},{2:R},{3:R}",
                _baseline.Distance, _frame.Distance, _frame.Pan.x, _frame.Pan.y);
        }

        private void ApplyFrameChanges(PreviewChange changes)
        {
            if ((changes & PreviewChange.Memory) != 0 && !Plugin.RememberCamera.Value) _writeCameraAt = 0f;
            if ((changes & PreviewChange.X) != 0) _frame.Position.x = _baseline.Position.x = Plugin.PositionX.Value;
            if ((changes & PreviewChange.Y) != 0) _frame.Position.y = _baseline.Position.y = Plugin.PositionY.Value;
            if ((changes & PreviewChange.Z) != 0) _frame.Position.z = _baseline.Position.z = Plugin.PositionZ.Value;
            if ((changes & PreviewChange.Distance) != 0)
            {
                _frame.Distance = _baseline.Distance = Plugin.CameraDistance.Value;
                if (_previewInputActive) CameraEdited();
            }
            if ((changes & PreviewChange.Yaw) != 0) _frame.Yaw = _baseline.Yaw = Plugin.DefaultYawOffset.Value;
            if ((changes & PreviewChange.Animation) != 0) _frame.Animate = _baseline.Animate = Plugin.AnimateWeapon.Value;
            if (_previewInputActive && (changes & (PreviewChange.Transform | PreviewChange.Animation | PreviewChange.Yaw)) != 0)
                _layoutManager.FrameEdited();
        }

        internal void ResetView(bool resetYaw)
        {
            if (!CanControlPreview()) return;
            _frame.Distance = _baseline.Distance;
            _frame.Pan = _baseline.Pan;
            if (resetYaw)
            {
                _frame.Yaw = _baseline.Yaw;
                ApplyYawLive();
            }
            ApplyWheelCameraSettings();
            CameraEdited();
        }

        private bool CanControlPreview()
        {
            return _previewInputActive && _container != null && _container.activeInHierarchy && _modelView != null &&
                _modelView.LoadingComplete && (!Plugin.EnableLayoutEditor.Value || !_editorWindow.CapturesPointer());
        }

        private void TickCamera()
        {
            if (_writeCameraAt > 0f && Time.realtimeSinceStartup >= _writeCameraAt) FlushCamera();
            if (!_zoomMoving || _modelCamera == null) return;
            Transform camera = _modelCamera.transform;
            Vector3 position = camera.localPosition;
            float target = _defaultCameraLocalPos.z + CameraOffset();
            position.z = Mathf.Lerp(position.z, target, 1f - Mathf.Exp(-24f * Time.unscaledDeltaTime));
            if (Mathf.Abs(position.z - target) < 0.0005f)
            {
                position.z = target;
                _zoomMoving = false;
            }
            camera.localPosition = position;
        }
    }
}

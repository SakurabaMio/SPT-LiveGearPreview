using BepInEx.Configuration;
using System.Text.Json;
using System.Text.Json.Nodes;
using System;

namespace LiveGearPreview
{
    internal sealed class LayoutControl
    {
        internal const int Eye = 0, List = 1, Name = 2, Save = 3;
        internal static readonly string[] Keys = { "Eye", "List", "Name", "Save" };
        internal static readonly ConfigEntry<bool>[] Shown = new ConfigEntry<bool>[Keys.Length];
        private static readonly LayoutControl[] Defaults = new LayoutControl[Keys.Length];

        internal float X, Y, Width, Height, Opacity;
        private float _legacyScale;

        internal static float MaxWidth(int index) { return index == Eye ? 160f : 620f; }
        internal static float MaxHeight(int index) { return index == Eye ? 160f : 400f; }
        internal static float MinSize(int index) { return index == Name ? 12f : 16f; }

        private void ReadSize(int index, float size)
        {
            if (float.IsNaN(size)) size = index == Eye ? 30f : 100f;
            if (index == Eye) Width = Height = Math.Clamp(size, 16f, 72f);
            else _legacyScale = Math.Clamp(size, 30f, 150f);
        }

        // Convert old percentages once, from EFT's unmodified dimensions.
        internal void ResolveSize(float width, float height)
        {
            if (_legacyScale == 0f) return;
            Width = width * (_legacyScale * 0.01f);
            Height = height * (_legacyScale * 0.01f);
            _legacyScale = 0f;
        }

        internal static LayoutControl Original(int index)
        {
            return index == Eye ? new LayoutControl { X = 50f, Y = 4f, Width = 30f, Height = 30f, Opacity = 75f }
                                : new LayoutControl { _legacyScale = 100f, Opacity = 100f };
        }

        // Build 2 stored geometry globally. Use it as the starting point for older layouts.
        internal static void ReadLegacy(ConfigFile config)
        {
            var hidden = new ConfigDescription("Legacy layout default", null, new ConfigurationManagerAttributes { Browsable = false });
            for (int i = 0; i < Keys.Length; i++)
            {
                string section = i == Eye ? "Showcase" : "Preset Bar";
                var data = Original(i);
                data.X = config.Bind(section, Keys[i] + "X", data.X, hidden).Value;
                data.Y = config.Bind(section, Keys[i] + "Y", data.Y, hidden).Value;
                data.ReadSize(i, config.Bind(section, Keys[i] + (i == Eye ? "Size" : "Scale"), i == Eye ? 30f : 100f, hidden).Value);
                data.Opacity = config.Bind(section, Keys[i] + "Opacity", data.Opacity, hidden).Value;
                data.Clamp(i);
                Defaults[i] = data;
            }
        }

        internal void Clamp(int index)
        {
            bool eye = index == Eye;
            X = Math.Clamp(float.IsNaN(X) ? 0f : X, eye ? -20f : -600f, eye ? 120f : 600f);
            Y = Math.Clamp(float.IsNaN(Y) ? 0f : Y, eye ? -20f : -60f, eye ? 100f : 750f);
            if (_legacyScale == 0f)
            {
                Width = Math.Clamp(Width, MinSize(index), MaxWidth(index));
                Height = Math.Clamp(Height, MinSize(index), MaxHeight(index));
            }
            Opacity = Math.Clamp(float.IsNaN(Opacity) ? 100f : Opacity, eye ? 5f : 0f, 100f);
        }

        internal static LayoutControl[] Read(JsonNode token)
        {
            if (token != null && !(token is JsonObject)) throw new JsonException("Invalid layout controls");
            var result = new LayoutControl[Keys.Length];
            for (int i = 0; i < Keys.Length; i++)
            {
                if (token == null || token[Keys[i]] == null)
                {
                    result[i] = (LayoutControl)Defaults[i].MemberwiseClone();
                    continue;
                }
                var item = token[Keys[i]] as JsonObject;
                if (item == null) throw new JsonException("Invalid " + Keys[i]);
                result[i] = new LayoutControl {
                    X = SlotLayoutManager.Number(item, "x"), Y = SlotLayoutManager.Number(item, "y"),
                    Opacity = SlotLayoutManager.Number(item, "opacity")
                };
                if (item["w"] == null && item["h"] == null)
                    result[i].ReadSize(i, SlotLayoutManager.Number(item, "size"));
                else
                {
                    result[i].Width = SlotLayoutManager.Number(item, "w");
                    result[i].Height = SlotLayoutManager.Number(item, "h");
                }
                result[i].Clamp(i);
            }
            return result;
        }

        internal static JsonObject Write(LayoutControl[] controls)
        {
            var result = new JsonObject();
            for (int i = 0; i < Keys.Length; i++)
            {
                var data = controls[i];
                var item = new JsonObject { { "x", data.X }, { "y", data.Y }, { "opacity", data.Opacity } };
                // A screen without the preset bar cannot resolve legacy dimensions yet.
                if (data._legacyScale > 0f) item["size"] = data._legacyScale;
                else
                {
                    item["w"] = data.Width;
                    item["h"] = data.Height;
                }
                result[Keys[i]] = item;
            }
            return result;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace LiveGearPreview
{
    /// <summary>
    /// BepInEx ConfigurationManager tag object read via reflection in SettingEntryBase.SetFromAttributes.
    /// </summary>
    internal sealed class ConfigurationManagerAttributes
    {
        public string Category;
        public string DispName;
        public string Description;
        public int? Order;
    }

    internal static class Localization
    {
        internal const string LangEn = "English";
        internal const string LangZh = "中文";

        private sealed class EntryText
        {
            internal ConfigEntryBase ConfigEntry;
            internal ConfigurationManagerAttributes Attr;
            internal string CategoryZh;
            internal string CategoryEn;
            internal string NameZh;
            internal string NameEn;
            internal string DescZh;
            internal string DescEn;
        }

        private static readonly List<EntryText> Entries = new List<EntryText>(16);
        private static readonly FieldInfo ConfigDescField = AccessTools.Field(typeof(ConfigDescription), "<Description>k__BackingField");

        internal static ConfigurationManagerAttributes Register(
            int order,
            string categoryZh, string categoryEn,
            string nameZh, string nameEn,
            string descZh, string descEn)
        {
            ConfigurationManagerAttributes attr = new ConfigurationManagerAttributes
            {
                Order = order
            };

            EntryText entry = new EntryText
            {
                Attr = attr,
                CategoryZh = categoryZh,
                CategoryEn = categoryEn,
                NameZh = nameZh,
                NameEn = nameEn,
                DescZh = descZh,
                DescEn = descEn
            };

            Entries.Add(entry);
            ApplyToEntry(entry, IsChinese());
            return attr;
        }

        internal static void BindEntry(ConfigEntryBase configEntry, ConfigurationManagerAttributes attr)
        {
            for (int i = 0; i < Entries.Count; i++)
            {
                if (Entries[i].Attr == attr)
                {
                    Entries[i].ConfigEntry = configEntry;
                    ApplyToEntry(Entries[i], IsChinese());
                    return;
                }
            }
        }

        internal static void Clear()
        {
            Entries.Clear();
        }

        internal static bool IsChinese()
        {
            if (Plugin.Language == null)
                return false;

            return string.Equals(Plugin.Language.Value, LangZh, StringComparison.OrdinalIgnoreCase);
        }

        internal static void ApplyAll()
        {
            bool zh = IsChinese();
            for (int i = 0; i < Entries.Count; i++)
            {
                ApplyToEntry(Entries[i], zh);
            }
        }

        private static void ApplyToEntry(EntryText entry, bool zh)
        {
            string desc = zh ? entry.DescZh : entry.DescEn;
            entry.Attr.Category = zh ? entry.CategoryZh : entry.CategoryEn;
            entry.Attr.DispName = zh ? entry.NameZh : entry.NameEn;
            entry.Attr.Description = desc;

            if (ConfigDescField != null && entry.ConfigEntry != null && entry.ConfigEntry.Description != null)
                ConfigDescField.SetValue(entry.ConfigEntry.Description, desc);
        }

        internal static void RefreshConfigurationManager()
        {
            try
            {
                Type cmType = AccessTools.TypeByName("ConfigurationManager.ConfigurationManager");
                if (cmType == null)
                    return;

                UnityEngine.Object cmInstance = UnityEngine.Object.FindObjectOfType(cmType);
                if (cmInstance == null)
                    return;

                MethodInfo buildMethod = AccessTools.Method(cmType, "BuildSettingList");
                if (buildMethod != null)
                {
                    buildMethod.Invoke(cmInstance, null);
                }
            }
            catch (Exception ex)
            {
                Plugin.LogWarning("Could not refresh ConfigurationManager UI after language switch: " + ex.Message);
            }
        }
    }
}

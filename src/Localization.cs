using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;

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
        public bool? Browsable;
    }

    internal static class Localization
    {
        internal const string LangEn = "English";
        internal const string LangZh = "中文";
        internal const string LangRu = "Русский";

        internal enum MenuLang
        {
            En,
            Zh,
            Ru
        }

        private sealed class EntryText
        {
            internal ConfigEntryBase ConfigEntry;
            internal ConfigurationManagerAttributes Attr;
            internal string CategoryZh;
            internal string CategoryEn;
            internal string CategoryRu;
            internal string NameZh;
            internal string NameEn;
            internal string NameRu;
            internal string DescZh;
            internal string DescEn;
            internal string DescRu;
        }

        private static readonly List<EntryText> Entries = new List<EntryText>(16);
        private static readonly FieldInfo ConfigDescField = AccessTools.Field(typeof(ConfigDescription), "<Description>k__BackingField");

        internal static ConfigurationManagerAttributes Register(
            int order,
            string categoryZh, string categoryEn, string categoryRu,
            string nameZh, string nameEn, string nameRu,
            string descZh, string descEn, string descRu)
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
                CategoryRu = categoryRu,
                NameZh = nameZh,
                NameEn = nameEn,
                NameRu = nameRu,
                DescZh = descZh,
                DescEn = descEn,
                DescRu = descRu
            };

            Entries.Add(entry);
            ApplyToEntry(entry, GetCurrentLang());
            return attr;
        }

        internal static void BindEntry(ConfigEntryBase configEntry, ConfigurationManagerAttributes attr)
        {
            for (int i = 0; i < Entries.Count; i++)
            {
                if (Entries[i].Attr == attr)
                {
                    Entries[i].ConfigEntry = configEntry;
                    ApplyToEntry(Entries[i], GetCurrentLang());
                    return;
                }
            }
        }

        internal static void Clear()
        {
            Entries.Clear();
        }

        internal static MenuLang GetCurrentLang()
        {
            if (Plugin.Language == null)
                return MenuLang.En;

            string val = Plugin.Language.Value;
            if (string.Equals(val, LangZh, StringComparison.OrdinalIgnoreCase))
                return MenuLang.Zh;
            if (string.Equals(val, LangRu, StringComparison.OrdinalIgnoreCase))
                return MenuLang.Ru;
            return MenuLang.En;
        }

        internal static void ApplyAll()
        {
            MenuLang lang = GetCurrentLang();
            for (int i = 0; i < Entries.Count; i++)
            {
                ApplyToEntry(Entries[i], lang);
            }
        }

        private static void ApplyToEntry(EntryText entry, MenuLang lang)
        {
            string cat;
            string name;
            string desc;

            switch (lang)
            {
                case MenuLang.Zh:
                    cat = entry.CategoryZh;
                    name = entry.NameZh;
                    desc = entry.DescZh;
                    break;
                case MenuLang.Ru:
                    cat = entry.CategoryRu;
                    name = entry.NameRu;
                    desc = entry.DescRu;
                    break;
                default:
                    cat = entry.CategoryEn;
                    name = entry.NameEn;
                    desc = entry.DescEn;
                    break;
            }

            entry.Attr.Category = cat;
            entry.Attr.DispName = name;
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

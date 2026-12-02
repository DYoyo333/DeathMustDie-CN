using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Pseudo;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

namespace DeathMustDie.Chinese
{
    [HarmonyPatch]
    internal static class LocalizationPatch
    {
        private static readonly HashSet<int> Applied = new HashSet<int>();
        private static bool _reentrant;

        internal static void ApplyTable(StringTable table)
        {
            if (table == null) return;
            int id = table.GetInstanceID();
            if (Applied.Contains(id)) return;
            Applied.Add(id);

            string name;
            try { name = table.TableCollectionName; } catch { return; }
            if (string.IsNullOrEmpty(name)) return;

            Dictionary<string, string> map;
            if (!ChinesePlugin.Db.TryGetValue(name, out map)) return;

            int n = 0;
            foreach (var entry in table.Values)
            {
                if (entry == null) continue;
                string key = entry.Key;
                if (key == null) continue;
                string zh;
                if (!map.TryGetValue(key.Trim(), out zh)) continue;
                if (!string.Equals(entry.Value, zh, StringComparison.Ordinal))
                {
                    entry.Value = zh;
                    n++;
                }
            }
            ChinesePlugin.Log.LogInfo($"[zh-CN] 注入 {name}: {n} 条");
        }

        [HarmonyPatch(typeof(LocalizedStringDatabase), "GenerateLocalizedString")]
        [HarmonyPrefix]
        private static void Generate_Prefix(StringTable table)
        {
            if (!ChinesePlugin.Enabled.Value) return;
            ApplyTable(table);
        }

        [HarmonyPatch(typeof(StringTableEntry), nameof(StringTableEntry.GetLocalizedString),
            new Type[] { typeof(IFormatProvider), typeof(IList<object>), typeof(PseudoLocale) })]
        [HarmonyPrefix]
        private static void EntryGet_Prefix(StringTableEntry __instance)
        {
            if (!ChinesePlugin.Enabled.Value) return;
            ApplyTable(__instance.Table as StringTable);
        }

        [HarmonyPatch(typeof(TMP_Text), "set_text")]
        [HarmonyPostfix]
        private static void Text_Postfix(TMP_Text __instance, string value)
        {
            if (_reentrant || string.IsNullOrEmpty(value) || !ChinesePlugin.Enabled.Value || !ChinesePlugin.TranslateHardcoded.Value) return;
            string zh = LayoutLocalizationPatch.TranslateBulletin(__instance, value);
            if (zh == null) ChinesePlugin.ValueMap.TryGetValue(value, out zh);
            if (zh == null || zh == value) return;
            _reentrant = true;
            try { __instance.text = zh; } finally { _reentrant = false; }
        }

    }
}

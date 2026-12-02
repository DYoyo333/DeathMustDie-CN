using System;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace DeathMustDie.Chinese
{
    internal static class LayoutLocalizationPatch
    {
        private const string PageTable = "DmdLayout";
        private static readonly Regex Outcome = new Regex(
            @"^(Defeat|Victory) - Act ([0-9]+)( - Pact of Greed)?$", RegexOptions.Compiled);
        private static readonly Regex UnitSuffix = new Regex(
            @"(?<=\d)(</color>)?[ \t]*(sec\.|sq|s)(?![\p{L}\p{N}])", RegexOptions.Compiled);
        private static readonly Color ArmoryHelpColor = new Color32(185, 174, 151, 255);

        private static bool Enabled => ChinesePlugin.Enabled.Value;
        private static bool TranslateHardcoded => Enabled && ChinesePlugin.TranslateHardcoded.Value;

        internal static void Install(Harmony harmony)
        {
            Patch(harmony, "Death.TimesRealm.UserInterface.Darkness.GUI_DarknessChallenge",
                "UpdateDisplayAsync", postfix: nameof(DarknessPoints));
            Patch(harmony, "Death.TimesRealm.UserInterface.CharacterSelect.GUI_CharacterSelect",
                "ShowAsync", prefix: nameof(CharacterSelect));
            Patch(harmony, "Death.Run.UserInterface.Results.GUI_Results",
                "SetInformation", postfix: nameof(Results));
            Patch(harmony, "Death.App.Options.SpeechBubblePreview",
                "PlayLine", prefix: nameof(BubblePreview));
            Patch(harmony, "Death.TimesRealm.UserInterface.Screen_Armory",
                "OnShow", postfix: nameof(Armory));
            Patch(harmony, "Death.Run.UserInterface.CharacterStats.GUI_CharacterStatsEntry",
                "SetTexts", prefix: nameof(CharacterStatValue));
            Patch(harmony, "Death.UserInterface.Descriptions.GUI_ResizableText",
                "set_Text", prefix: nameof(ItemStatValue));
            Patch(harmony, "Death.App.PatchNotes.UserInterface.GUI_PatchNotes",
                "Init", postfix: nameof(PatchNotes));
            Patch(harmony, "Death.Bulletins.UserInterface.GUI_BulletinButton",
                "OnInit", postfix: nameof(BulletinListTitle));
        }

        private static void Patch(Harmony harmony, string typeName, string method,
            string prefix = null, string postfix = null)
        {
            try
            {
                Type type = AccessTools.TypeByName(typeName);
                MethodInfo target = type == null ? null : AccessTools.DeclaredMethod(type, method);
                if (target == null)
                {
                    ChinesePlugin.Log.LogWarning("界面排版补丁找不到入口: " + typeName + "." + method);
                    return;
                }

                harmony.Patch(target,
                    prefix == null ? null : new HarmonyMethod(typeof(LayoutLocalizationPatch), prefix),
                    postfix == null ? null : new HarmonyMethod(typeof(LayoutLocalizationPatch), postfix));
            }
            catch (Exception e)
            {
                ChinesePlugin.Log.LogWarning("界面排版补丁安装失败: " + typeName + "." + method + " " + e.Message);
            }
        }

        private static void DarknessPoints(TMP_Text ____pointsText)
        {
            if (!Enabled || ____pointsText == null) return;
            string label = ____pointsText.text;
            ChinesePlugin.ValueMap.TryGetValue("Max", out string nameTranslation);
            if (label == "Max" || (nameTranslation != null && label == nameTranslation))
                ____pointsText.text = "满";
        }

        private static void CharacterSelect(Component __instance)
        {
            if (!TranslateHardcoded) return;
            SetLabel(__instance.transform, "Panel/Text_Title", "营火");
            SetLabel(__instance.transform, "Panel/Text_Subtitle", "选择角色");
            SetLabel(__instance.transform, "Panel/Button_Confirm/Text", "选择");
        }

        private static void Results(TMP_Text ____summaryText, Component ____continueButton)
        {
            if (!TranslateHardcoded || ____summaryText == null) return;
            SetLabel(____summaryText.transform.parent, "Text_Title", "结算");
            if (____continueButton != null) SetLabel(____continueButton.transform, "Text", "继续");

            Match match = Outcome.Match(____summaryText.text ?? string.Empty);
            if (!match.Success) return;
            string outcome = match.Groups[1].Value == "Victory" ? "胜利" : "失败";
            string pact = match.Groups[3].Success ? " · 贪婪契约" : string.Empty;
            ____summaryText.text = outcome + " · 第 " + match.Groups[2].Value + " 幕" + pact;
        }

        private static void BubblePreview(ref string __1)
        {
            if (!TranslateHardcoded || __1 == null) return;
            if (DialoguePatch.Map.TryGetValue(__1, out string text)) __1 = text;
        }

        private static void Armory(Component __instance)
        {
            if (!Enabled) return;
            Transform panel = __instance.transform.Find("GUI_ItemManager_Armory/GUI_MultiPanel_Armory");
            if (panel == null) return;
            if (TranslateHardcoded)
                SetLabel(panel, "GUI_ArmoryTransferToStash/Text", "移至储物箱");
            TMP_Text help = panel.Find("Text_Helper")?.GetComponent<TMP_Text>();
            if (help != null)
            {
                help.color = ArmoryHelpColor;
                help.fontStyle &= ~FontStyles.Italic;
            }
        }

        private static void SetLabel(Transform owner, string path, string label)
        {
            TMP_Text element = owner?.Find(path)?.GetComponent<TMP_Text>();
            if (element != null && element.text != label) element.text = label;
        }

        private static void CharacterStatValue(ref string __2)
        {
            if (Enabled) __2 = LocalizeUnits(__2, string.Empty);
        }

        private static void ItemStatValue(ref string __0)
        {
            if (Enabled) __0 = LocalizeUnits(__0, " ");
        }

        private static string LocalizeUnits(string text, string timeSeparator)
        {
            if (string.IsNullOrEmpty(text)) return text;
            return UnitSuffix.Replace(text, match =>
                match.Groups[1].Value + (match.Groups[2].Value == "sq" ? "格²" : timeSeparator + "秒"));
        }

        private static void PatchNotes(TMP_Text ____notesText)
        {
            if (!Enabled || ____notesText == null || string.IsNullOrEmpty(____notesText.text)) return;
            string translated = FindDocument("patchnotes.", ____notesText.text);
            if (translated != null) ____notesText.text = translated;
        }

        private static void BulletinListTitle(TMP_Text ____titleText)
        {
            if (!TranslateHardcoded || ____titleText == null) return;
            string translated = FindText("bulletin.list." + ____titleText.text)
                ?? FindText("bulletin.title." + ____titleText.text);
            if (translated != null) ____titleText.text = translated;
        }

        // The post's content arrives after its addressable has finished loading.
        internal static string TranslateBulletin(TMP_Text element, string original)
        {
            if (element.name != "Text_Regular" && element.name != "Text_Header") return null;
            for (Transform parent = element.transform.parent; parent != null; parent = parent.parent)
            {
                if (parent.name != "GUI_Bulletin") continue;
                return element.name == "Text_Header"
                    ? FindText("bulletin.title." + original)
                    : FindDocument("bulletin.body.", original);
            }
            return null;
        }

        private static string FindText(string key)
        {
            if (ChinesePlugin.Db.TryGetValue(PageTable, out var table) && table.TryGetValue(key, out var text))
                return text;
            return null;
        }

        private static string FindDocument(string prefix, string original)
        {
            string normalized = original.Replace("\r", string.Empty).Replace('\t', ' ');
            using (var sha = SHA256.Create())
            {
                string digest = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(normalized)))
                    .Replace("-", string.Empty).ToLowerInvariant();
                return FindText(prefix + digest);
            }
        }
    }
}

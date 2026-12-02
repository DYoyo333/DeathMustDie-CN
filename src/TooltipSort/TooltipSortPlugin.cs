using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using BepInEx;
using Death.Data;
using Death.Items;
using Death.UserInterface.Localization;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace DeathMustDie.Chinese.TooltipSort
{
    [BepInPlugin("dmd.zhcn.tooltip-sort", "DMD Chinese Tooltip Sort", "1.0.0")]
    [BepInDependency("dmd.zhcn", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class TooltipSortPlugin : BaseUnityPlugin
    {
        private void Awake()
        {
            try
            {
                new Harmony("dmd.zhcn.tooltip-sort").PatchAll(Assembly.GetExecutingAssembly());
                Logger.LogInfo("装备提示框依次显示基础属性、普通词缀和特效。每秒伤害及其对比差值加粗并各自置底。");
            }
            catch (Exception exception)
            {
                Logger.LogError("装备说明排序补丁安装失败: " + exception);
            }
        }
    }

    [HarmonyPatch]
    internal static class ItemInfoDescriptionSortPatch
    {
        private const string ItemInfoTypeName = "Death.UserInterface.Descriptions.GUI_ItemInfo";
        private const string LineTypeName = "Death.UserInterface.Descriptions.GUI_ResizableText";
        private const string SpecialTypeName = "Death.UserInterface.Descriptions.GUI_AffixSpecial";

        private static readonly Regex RichTextTag = new Regex("<[^>]*>", RegexOptions.Compiled);
        private static readonly Regex DebugPrefix = new Regex("^\\s*(?:\\[[^\\]]*\\]\\s*)+", RegexOptions.Compiled);
        private static readonly Regex LeadingNumericValue = new Regex(
            @"^\s*[+\-−]?\s*\d+(?:[.,]\d+)?(?:\s*[-–—]\s*[+\-−]?\s*\d+(?:[.,]\d+)?)?(?:\s*[%％])?(?:\s*(?:秒|生命|次))?\s+",
            RegexOptions.Compiled);
        private static readonly ConditionalWeakTable<Component, HashSet<Transform>> CoreRows =
            new ConditionalWeakTable<Component, HashSet<Transform>>();
        private static readonly ConditionalWeakTable<Component, SpecialLabel> SpecialLabels =
            new ConditionalWeakTable<Component, SpecialLabel>();
        private static readonly ConditionalWeakTable<Component, RectTransform> CoreSeparators =
            new ConditionalWeakTable<Component, RectTransform>();

        private static Type _lineType;
        private static Type _specialType;
        private static PropertyInfo _lineTextProperty;
        private static FieldInfo _comparisonSeparatorField;

        private enum Section { Core, Affix, Special, DamagePerSecond }

        private sealed class SpecialLabel
        {
            public int Length;
        }

        private static IEnumerable<MethodBase> TargetMethods()
        {
            Assembly gameAssembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(assembly => assembly.GetName().Name == "Death");
            if (gameAssembly == null)
                throw new InvalidOperationException("Could not find the Death game assembly.");

            Type itemInfoType = gameAssembly.GetType(ItemInfoTypeName, false);
            if (itemInfoType == null)
                throw new InvalidOperationException("Could not find GUI_ItemInfo or IReadOnlyItem.");

            yield return AccessTools.Method(itemInfoType, "GenerateDescriptions", new[] { typeof(IReadOnlyItem) });
            yield return AccessTools.Method(itemInfoType, "GenerateComparisons", new[] { typeof(IReadOnlyItem), typeof(IReadOnlyItem) });
        }

        private static void Postfix(Component __instance, MethodBase __originalMethod)
        {
            CacheTypes(__instance.GetType().Assembly);
            if (_lineType == null)
                return;

            Transform root = __instance.transform;
            bool isComparison = __originalMethod.Name == "GenerateComparisons";
            int startIndex = 0;
            HashSet<Transform> coreRows = null;
            if (isComparison)
            {
                if (!(_comparisonSeparatorField?.GetValue(__instance) is Transform separator) || separator.parent != root)
                    return;
                startIndex = separator.GetSiblingIndex() + 1;
            }
            else
            {
                CoreRows.TryGetValue(__instance, out coreRows);
                CoreRows.Remove(__instance);
            }

            List<Row> rows = new List<Row>();
            for (int i = startIndex; i < root.childCount; i++)
            {
                Transform child = root.GetChild(i);
                if (!child.gameObject.activeSelf)
                    continue;

                Component line = child.GetComponent(_lineType);
                if (line != null)
                {
                    Section section = IsEstimatedDamageLine(ReadLineText(line)) ? Section.DamagePerSecond
                        : coreRows != null && coreRows.Contains(child) ? Section.Core : Section.Affix;
                    rows.Add(new Row(child, ProcessLine(line), i, section));
                    continue;
                }

                if (_specialType != null)
                {
                    Component special = child.GetComponent(_specialType);
                    if (special != null)
                        rows.Add(new Row(child, ProcessSpecial(special), i, Section.Special));
                }
            }

            if (rows.Count < 2)
                return;

            // OrderBy is stable, so equal-length names preserve native stat order.
            int index = rows[0].SiblingIndex;
            List<Row> sorted = rows.OrderBy(row => row.Section).ThenBy(row => row.LabelLength).ToList();
            foreach (Row row in sorted)
                row.Transform.SetSiblingIndex(index++);

            if (sorted[0].Section == Section.Core)
            {
                Row firstAffix = sorted.FirstOrDefault(row => row.Section == Section.Affix);
                if (firstAffix != null)
                {
                    RectTransform gap = CoreSeparators.GetValue(__instance, CreateCoreSeparator);
                    int affixIndex = firstAffix.Transform.GetSiblingIndex();
                    if (gap.GetSiblingIndex() < affixIndex)
                        affixIndex--;
                    gap.SetSiblingIndex(affixIndex);
                    gap.gameObject.SetActive(true);
                }
            }
        }

        private static RectTransform CreateCoreSeparator(Component owner)
        {
            var gap = new GameObject("CoreStatSpacing", typeof(RectTransform), typeof(LayoutElement));
            var rect = (RectTransform)gap.transform;
            rect.SetParent(owner.transform, false);
            rect.sizeDelta = new Vector2(0f, 6f);
            gap.GetComponent<LayoutElement>().preferredHeight = rect.sizeDelta.y;
            return rect;
        }

        private static void CacheTypes(Assembly gameAssembly)
        {
            if (_lineType != null)
                return;

            _lineType = gameAssembly.GetType(LineTypeName, false);
            _specialType = gameAssembly.GetType(SpecialTypeName, false);
            _lineTextProperty = _lineType?.GetProperty("Text", BindingFlags.Instance | BindingFlags.Public);
            _comparisonSeparatorField = AccessTools.Field(gameAssembly.GetType(ItemInfoTypeName, false), "_statChangesSeparator");
        }

        private static string ReadLineText(Component line)
        {
            return _lineTextProperty?.GetValue(line, null) as string ?? string.Empty;
        }

        private static int ProcessSpecial(Component special)
        {
            foreach (Component nestedLine in special.GetComponentsInChildren(_lineType, false))
                ProcessLine(nestedLine);
            return SpecialLabels.TryGetValue(special, out SpecialLabel label) ? label.Length : 0;
        }

        private static int ProcessLine(Component line)
        {
            string text = ReadLineText(line);
            bool isEstimatedDamage = IsEstimatedDamageLine(text);
            string normalized = isEstimatedDamage ? RemoveOuterParentheses(text) : text;
            string reordered = MoveLabelBeforeValue(normalized);
            if (isEstimatedDamage)
                reordered = BoldLine(reordered);

            if (!string.Equals(text, reordered, StringComparison.Ordinal))
                _lineTextProperty?.SetValue(line, reordered, null);

            return GetLabelLength(reordered);
        }

        private static string MoveLabelBeforeValue(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            int colon = text.IndexOfAny(new[] { ':', '：' });
            if (colon > 0 && colon < text.Length - 1)
            {
                string label = text.Substring(0, colon).Trim();
                string value = text.Substring(colon + 1).Trim();
                string visibleValue = RichTextTag.Replace(value, string.Empty).Trim();
                if (label.Length > 0 && Regex.IsMatch(visibleValue, @"^[+\-−]?\s*\d"))
                    return label + ":" + value;
                return text;
            }

            string visible = RichTextTag.Replace(text, string.Empty);
            Match numericPrefix = LeadingNumericValue.Match(visible);
            if (!numericPrefix.Success || numericPrefix.Length >= visible.Length)
                return text;

            int rawSplit = GetRawIndexAfterVisibleCharacters(text, numericPrefix.Length);
            if (rawSplit <= 0 || rawSplit >= text.Length)
                return text;

            string valuePrefix = text.Substring(0, rawSplit).Trim();
            string trailingLabel = text.Substring(rawSplit).Trim();
            string visiblePrefix = RichTextTag.Replace(valuePrefix, string.Empty).Trim();
            if (trailingLabel.Length == 0 || !Regex.IsMatch(visiblePrefix, @"^[+\-−]?\s*\d"))
                return text;

            return trailingLabel + ":" + valuePrefix;
        }

        private static int GetRawIndexAfterVisibleCharacters(string text, int visibleLength)
        {
            int visibleCount = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '<')
                {
                    int tagEnd = text.IndexOf('>', i);
                    if (tagEnd >= 0)
                    {
                        i = tagEnd;
                        continue;
                    }
                }

                visibleCount++;
                if (visibleCount == visibleLength)
                    return i + 1;
            }

            return -1;
        }

        private static bool IsEstimatedDamageLine(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;

            string visible = RemoveOuterParentheses(RichTextTag.Replace(text, string.Empty)).Trim();
            int colon = visible.IndexOfAny(new[] { ':', '：' });
            string label = colon >= 0
                ? visible.Substring(0, colon).Trim()
                : LeadingNumericValue.Replace(visible, string.Empty, 1).Trim();
            label = label.TrimStart('（', '(', '[', '【', '「', '『').TrimEnd('）', ')', ']', '】', '」', '』').Trim();
            return string.Equals(label, "每秒伤害", StringComparison.Ordinal)
                || string.Equals(label, "DPS", StringComparison.OrdinalIgnoreCase);
        }

        private static string RemoveOuterParentheses(string text)
        {
            if (string.IsNullOrEmpty(text))
                return text;

            string trimmed = text.Trim();
            if (trimmed.Length >= 2
                && ((trimmed[0] == '（' && trimmed[trimmed.Length - 1] == '）')
                    || (trimmed[0] == '(' && trimmed[trimmed.Length - 1] == ')')))
                return trimmed.Substring(1, trimmed.Length - 2).Trim();

            return text;
        }

        private static string BoldLine(string text)
        {
            if (string.IsNullOrEmpty(text)
                || (text.StartsWith("<b>", StringComparison.Ordinal)
                    && text.EndsWith("</b>", StringComparison.Ordinal)))
                return text;

            return "<b>" + text + "</b>";
        }

        private static int GetLabelLength(string value)
        {
            if (string.IsNullOrEmpty(value))
                return 0;

            string visible = RichTextTag.Replace(value, string.Empty);
            int newline = visible.IndexOfAny(new[] { '\r', '\n' });
            if (newline >= 0)
                visible = visible.Substring(0, newline);

            visible = DebugPrefix.Replace(visible, string.Empty).Trim();
            int colon = visible.IndexOfAny(new[] { ':', '：' });
            if (colon >= 0)
                visible = visible.Substring(0, colon);
            else
                visible = LeadingNumericValue.Replace(visible, string.Empty, 1);

            visible = visible.Trim().TrimStart('（', '(', '[', '【', '「', '『').Trim();
            return visible.Length;
        }

        private sealed class Row
        {
            public Row(Transform transform, int labelLength, int siblingIndex, Section section)
            {
                Transform = transform;
                LabelLength = labelLength;
                SiblingIndex = siblingIndex;
                Section = section;
            }

            public Transform Transform { get; }
            public int LabelLength { get; }
            public int SiblingIndex { get; }
            public Section Section { get; }
        }

        [HarmonyPatch]
        private static class CoreStatRowsPatch
        {
            private static MethodBase TargetMethod() => AccessTools.Method(ItemInfoTypeName + ":AddCoreStats");

            private static void Postfix(Component __instance, IReadOnlyItem __0)
            {
                if (CoreSeparators.TryGetValue(__instance, out RectTransform gap))
                    gap.gameObject.SetActive(false);
                var coreRows = CoreRows.GetOrCreateValue(__instance);
                coreRows.Clear();
                if (__0.Type != ItemType.Weapon)
                    return;

                // The weapon's percentage affix is appended after its own stat lines.
                Transform root = __instance.transform;
                int end = root.childCount - (__0.Affixes.Any(affix => affix.Code == AffixCode.Damage) ? 1 : 0);
                for (int i = 0; i < end; i++)
                {
                    Transform child = root.GetChild(i);
                    if (child.gameObject.activeSelf)
                        coreRows.Add(child);
                }
            }
        }

        [HarmonyPatch]
        private static class IntrinsicAffixRowPatch
        {
            private static MethodBase TargetMethod() => AccessTools.Method(ItemInfoTypeName + ":AddRegularAffix");

            private static void Postfix(Component __instance, IReadOnlyItem __0, ItemAffix __1)
            {
                if (__1.Code == AffixCode.Damage || !Database.ItemSubtypes.Get(__0.SubtypeCode).IsBaseAffix(__1.Code))
                    return;

                // Native pool insertion puts each rendered affix at the end of the panel.
                Transform root = __instance.transform;
                CoreRows.GetOrCreateValue(__instance).Add(root.GetChild(root.childCount - 1));
            }
        }

        [HarmonyPatch]
        private static class SpecialAffixLabelPatch
        {
            private static MethodBase TargetMethod() => AccessTools.Method(SpecialTypeName + ":ShowHeader");

            private static void Postfix(Component __instance, ItemAffix __0)
            {
                // Resolve the current title before the pooled text's localization event is rendered.
                string label = LocalizationManager.GetSpecialAffixName(__0.Code.ToString());
                SpecialLabels.GetOrCreateValue(__instance).Length = GetLabelLength(label);
            }
        }
    }

    [HarmonyPatch]
    internal static class TooltipBackgroundPatch
    {
        private const float BackgroundOpacity = .94f;

        private static MethodBase TargetMethod() =>
            AccessTools.Method("Death.UserInterface.Descriptions.GUI_ItemTooltip:Awake");

        private static void Postfix(Component __instance)
        {
            Image background = __instance.transform.Find("Image_Background")?.GetComponent<Image>();
            if (background == null)
                return;

            Color tint = background.color;
            tint.a = Mathf.Max(tint.a, BackgroundOpacity);
            background.color = tint;
        }
    }

    [HarmonyPatch]
    internal static class RaritySpecificPromptPatch
    {
        private const string ItemInfoTypeName = "Death.UserInterface.Descriptions.GUI_ItemInfo";
        private const string ItemInterfaceTypeName = "Death.Items.IReadOnlyItem";
        private static readonly ConditionalWeakTable<Component, HeaderState> Headers =
            new ConditionalWeakTable<Component, HeaderState>();

        private sealed class HeaderState
        {
            public int DisplayId;
            public string PromptSuffix;
        }

        private static IEnumerable<MethodBase> TargetMethods()
        {
            Assembly gameAssembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(assembly => assembly.GetName().Name == "Death");
            Type itemInfoType = gameAssembly?.GetType(ItemInfoTypeName, false);
            Type itemInterfaceType = gameAssembly?.GetType(ItemInterfaceTypeName, false);
            if (itemInfoType == null || itemInterfaceType == null)
                throw new InvalidOperationException("Could not find GUI_ItemInfo.ShowFooter target types.");

            return itemInfoType.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(method =>
                {
                    ParameterInfo[] parameters = method.GetParameters();
                    return method.Name == "Show" && parameters.Length == 2
                            && parameters[0].ParameterType == itemInterfaceType
                        || method.Name == "ShowComparison" && parameters.Length == 3
                            && parameters[0].ParameterType == itemInterfaceType
                            && parameters[1].ParameterType == itemInterfaceType;
                })
                .Cast<MethodBase>()
                .ToArray();
        }

        private static void Prefix(Component __instance)
        {
            HeaderState state = Headers.GetValue(__instance, _ => new HeaderState());
            state.DisplayId++;

            Type itemInfoType = __instance.GetType();
            object titleText = ReadTextComponent(AccessTools.Field(itemInfoType, "_itemType")?.GetValue(__instance));
            string title = ReadText(titleText);
            // The game's localization event does not refresh when the item category stays the same.
            if (state.PromptSuffix != null && title != null && title.EndsWith(state.PromptSuffix, StringComparison.Ordinal))
                WriteText(titleText, title.Substring(0, title.Length - state.PromptSuffix.Length));
            state.PromptSuffix = null;

            // Wait for this item's localized label rather than reading the previous footer's text.
            object promptText = ReadTextComponent(AccessTools.Field(itemInfoType, "_charSpecific")?.GetValue(__instance));
            if (promptText != null)
                WriteText(promptText, string.Empty);
        }

        private static void Postfix(MonoBehaviour __instance)
        {
            if (!__instance.gameObject.activeInHierarchy || !Headers.TryGetValue(__instance, out HeaderState state))
                return;

            ApplyPromptAndStyle(__instance, state);
            __instance.StartCoroutine(ApplyAfterLocalization(__instance, state, state.DisplayId));
        }

        private static IEnumerator ApplyAfterLocalization(Component owner, HeaderState state, int displayId)
        {
            for (int i = 0; i < 8; i++)
            {
                yield return null;
                if (owner == null || !owner.gameObject.activeInHierarchy || state.DisplayId != displayId)
                    yield break;

                ApplyPromptAndStyle(owner, state);
            }
        }

        private static void ApplyPromptAndStyle(Component owner, HeaderState state)
        {
            Type itemInfoType = owner.GetType();
            object rarityRef = AccessTools.Field(itemInfoType, "_rarity")?.GetValue(owner);
            object promptRef = AccessTools.Field(itemInfoType, "_charSpecific")?.GetValue(owner);
            object itemTypeRef = AccessTools.Field(itemInfoType, "_itemType")?.GetValue(owner);
            object rarityText = ReadTextComponent(rarityRef);
            object promptText = ReadTextComponent(promptRef);
            object itemTypeText = ReadTextComponent(itemTypeRef);
            string rarity = ReadText(rarityText);
            if (!string.IsNullOrWhiteSpace(rarity))
            {
                string bold = BoldQuality(rarity);
                if (bold != rarity)
                    WriteText(rarityText, bold);
            }

            string title = ReadText(itemTypeText);
            if (string.IsNullOrWhiteSpace(title))
                return;

            string prompt = ReadText(promptText);
            if (IsActive(promptRef) && !string.IsNullOrWhiteSpace(prompt))
            {
                state.PromptSuffix = " " + ColorizePrompt(prompt, promptText);
                SetActive(promptRef, false);
            }

            // If localization refreshed the category after Show, put this display's label back.
            if (state.PromptSuffix != null && !title.EndsWith(state.PromptSuffix, StringComparison.Ordinal))
                WriteText(itemTypeText, title + state.PromptSuffix);
        }

        private static bool IsActive(object textRef)
        {
            object transform = textRef == null
                ? null
                : AccessTools.Property(textRef.GetType(), "Transform")?.GetValue(textRef, null);
            return transform is Transform unityTransform && unityTransform.gameObject.activeSelf;
        }

        private static void SetActive(object textRef, bool value)
        {
            if (textRef == null)
                return;

            AccessTools.Method(textRef.GetType(), "SetActive", new[] { typeof(bool) })
                ?.Invoke(textRef, new object[] { value });
        }

        private static string ColorizePrompt(string prompt, object textComponent)
        {
            object colorValue = AccessTools.Property(textComponent.GetType(), "color")?.GetValue(textComponent, null);
            if (!(colorValue is Color color))
                return prompt;

            // Lift dark class colors against the nearly black tooltip while keeping their hue.
            for (int step = 0; step < 10; step++)
            {
                Color linear = color.linear;
                float luminance = .2126f * linear.r + .7152f * linear.g + .0722f * linear.b;
                if (luminance >= .21f) break;
                color = Color.Lerp(color, Color.white, .08f);
            }
            return "<color=#" + ColorUtility.ToHtmlStringRGB(color) + ">" + prompt + "</color>";
        }

        private static string RemoveMergedPrompt(string text)
        {
            int separator = text.LastIndexOf(" · ", StringComparison.Ordinal);
            if (separator > 0 && text.Substring(0, separator).EndsWith("</b>", StringComparison.Ordinal))
                return text.Substring(0, separator);
            return text;
        }

        private static object ReadTextComponent(object textRef)
        {
            return textRef == null ? null : AccessTools.Property(textRef.GetType(), "Text")?.GetValue(textRef, null);
        }

        private static string ReadText(object textComponent)
        {
            return textComponent == null
                ? null
                : AccessTools.Property(textComponent.GetType(), "text")?.GetValue(textComponent, null) as string;
        }

        private static void WriteText(object textComponent, string value)
        {
            AccessTools.Property(textComponent.GetType(), "text")?.SetValue(textComponent, value, null);
        }

        private static string BoldQuality(string text)
        {
            text = RemoveMergedPrompt(text);
            if (text.StartsWith("<b>", StringComparison.Ordinal) && text.EndsWith("</b>", StringComparison.Ordinal))
                return text;
            return "<b>" + text + "</b>";
        }
    }
}

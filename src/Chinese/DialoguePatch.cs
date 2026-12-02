using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json;

namespace DeathMustDie.Chinese
{
    /// <summary>NPC 对话（Death.Dialogues）替换。对话文本不在本地化表里，而在叙事表的 TextPerLocale 字段。</summary>
    internal static class DialoguePatch
    {
        internal static Dictionary<string, string> Map = new Dictionary<string, string>(StringComparer.Ordinal);

        internal static void Load()
        {
            string p = Path.Combine(ChinesePlugin.DataDir, "dialogue_zh.json");
            if (!File.Exists(p)) { ChinesePlugin.Log.LogWarning("[zh-CN] 未找到对话词库"); return; }
            try
            {
                Map = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(p, System.Text.Encoding.UTF8))
                      ?? new Dictionary<string, string>();
                ChinesePlugin.Log.LogInfo($"[zh-CN] 对话词库: {Map.Count} 句");
            }
            catch (Exception e) { ChinesePlugin.Log.LogError("[zh-CN] 对话词库解析失败: " + e.Message); }
        }

        internal static void Install(Harmony harmony)
        {
            try
            {
                var utils = AccessTools.TypeByName("Death.Dialogues.LineUtils");
                var line = AccessTools.TypeByName("Death.Dialogues.Core.Line");
                if (utils == null || line == null) { ChinesePlugin.Log.LogWarning("[zh-CN] 找不到对话类型"); return; }

                var pre = new HarmonyMethod(typeof(DialoguePatch).GetMethod(nameof(Pre), BindingFlags.NonPublic | BindingFlags.Static));
                var post = new HarmonyMethod(typeof(DialoguePatch).GetMethod(nameof(Post), BindingFlags.NonPublic | BindingFlags.Static));

                var m1 = AccessTools.Method(utils, "GetTextInCurrentLocale", new[] { line });
                if (m1 != null) harmony.Patch(m1, prefix: pre);
                var m2 = AccessTools.Method(utils, "GetTextInLocale", new[] { line, typeof(UnityEngine.Localization.Locale) });
                if (m2 != null) harmony.Patch(m2, postfix: post);

                ChinesePlugin.Log.LogInfo($"[zh-CN] 对话补丁: current={m1 != null} locale={m2 != null}");
            }
            catch (Exception e) { ChinesePlugin.Log.LogError("[zh-CN] 对话补丁失败: " + e); }
        }

        /// <summary>直接取第 0 列（英文原文）查表，避免受当前语言（bg）影响。优先按「说话者+原文」匹配，再退回原文匹配。</summary>
        private static bool Pre(object __0, ref string __result)
        {
            if (Map.Count == 0 || __0 == null) return true;
            try
            {
                var t = __0.GetType();
                var texts = t.GetField("TextPerLocale", BindingFlags.Public | BindingFlags.Instance)?.GetValue(__0) as string[];
                if (texts == null || texts.Length == 0) return true;

                string speaker = t.GetField("SpeakerId", BindingFlags.Public | BindingFlags.Instance)?.GetValue(__0) as string ?? "";
                string zh;
                if (!string.IsNullOrEmpty(speaker) && Map.TryGetValue(speaker + "\u0001" + texts[0], out zh) && !string.IsNullOrEmpty(zh))
                {
                    __result = zh;
                    return false;
                }
                if (Map.TryGetValue(texts[0], out zh) && !string.IsNullOrEmpty(zh))
                {
                    __result = zh;
                    return false;
                }
            }
            catch { }
            return true;
        }

        private static void Post(ref string __result)
        {
            if (string.IsNullOrEmpty(__result) || Map.Count == 0) return;
            string zh;
            if (Map.TryGetValue(__result, out zh) && !string.IsNullOrEmpty(zh)) __result = zh;
        }

        /// <summary>用一句真实台词验证补丁是否生效（需在本地化初始化之后调用）。</summary>
        internal static void SelfTest(Type utils, Type lineType)
        {
            try
            {
                foreach (var kv in Map)
                {
                    string key = kv.Key;
                    string speaker = "";
                    if (key.Contains("\u0001"))
                    {
                        var parts = key.Split(new[] { '\u0001' }, 2);
                        speaker = parts[0];
                        key = parts[1];
                    }
                    var say = lineType.GetMethod("Say", BindingFlags.Public | BindingFlags.Static, null,
                        new[] { typeof(string), typeof(string[]), typeof(string) }, null);
                    object line = say != null
                        ? say.Invoke(null, new object[] { speaker, new[] { key, key }, null })
                        : Activator.CreateInstance(lineType);
                    var f = lineType.GetField("TextPerLocale", BindingFlags.Public | BindingFlags.Instance);
                    f?.SetValue(line, new[] { key });
                    var sf = lineType.GetField("SpeakerId", BindingFlags.Public | BindingFlags.Instance);
                    sf?.SetValue(line, speaker);
                    var mi = utils.GetMethod("GetTextInCurrentLocale", BindingFlags.Public | BindingFlags.Static);
                    var got = mi?.Invoke(null, new[] { line }) as string;
                    ChinesePlugin.Log.LogInfo($"[zh-CN] 对话自检: {(got == kv.Value ? "通过" : "失败")} 「{(got ?? "<null>").Substring(0, Math.Min(24, (got ?? "").Length))}」");
                    return;
                }
            }
            catch (Exception e) { ChinesePlugin.Log.LogWarning("[zh-CN] 对话自检异常: " + (e.InnerException?.Message ?? e.Message)); }
        }
    }
}

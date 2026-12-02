using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json;

namespace DeathMustDie.Chinese
{
    /// <summary>把游戏 Dialogue 表（NPC 对话）导出为 JSON，供翻译使用。</summary>
    internal static class DialogueDump
    {
        internal static bool Done;

        private static void DumpRawNarrative(Type dbType, object db)
        {
            try
            {
                var assets = dbType.GetField("_narrative", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(db) as UnityEngine.TextAsset[];
                if (assets == null || assets.Length == 0) { ChinesePlugin.Log.LogWarning("[zh-CN] _narrative 资源为空"); return; }
                var dir = Path.Combine(ChinesePlugin.DataDir, "narrative_raw");
                Directory.CreateDirectory(dir);
                int i = 0;
                foreach (var ta in assets)
                {
                    if (ta == null) continue;
                    File.WriteAllText(Path.Combine(dir, $"{i:00}_{ta.name}.txt"), ta.text, System.Text.Encoding.UTF8);
                    i++;
                }
                // 顺带导出邮件/馈赠等文本资源，便于排查
                foreach (var fname in new[] { "_bulletins", "_gifts", "_characters", "_monsters" })
                {
                    var raw = dbType.GetField(fname, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(db);
                    var arr = raw as UnityEngine.TextAsset[];
                    if (arr != null)
                    {
                        foreach (var one in arr)
                            if (one != null)
                                File.WriteAllText(Path.Combine(dir, "extra_" + one.name + ".txt"), one.text, System.Text.Encoding.UTF8);
                    }
                    else if (raw is UnityEngine.TextAsset one)
                    {
                        File.WriteAllText(Path.Combine(dir, "extra_" + one.name + ".txt"), one.text, System.Text.Encoding.UTF8);
                    }
                }
                ChinesePlugin.Log.LogInfo($"[zh-CN] 已导出 {i} 份叙事原始数据 -> {dir}");
                Done = true;
            }
            catch (Exception e) { ChinesePlugin.Log.LogError("[zh-CN] 导出叙事原始数据失败: " + e.Message); }
        }

        internal static void Run()
        {
            if (Done) return;
            Done = true;
            try
            {
                var dbType = Type.GetType("Death.Data.Database, Death");
                if (dbType == null) { ChinesePlugin.Log.LogWarning("[zh-CN] 找不到 Database 类型"); return; }
                var cur = dbType.GetProperty("Current", BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
                          ?? dbType.GetField("gCurrent", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
                if (cur == null) { ChinesePlugin.Log.LogWarning("[zh-CN] Database.Current 为空"); return; }

                var narrative = dbType.GetProperty("Narrative", BindingFlags.Public | BindingFlags.Instance)?.GetValue(cur);
                if (narrative == null)
                {
                    DumpRawNarrative(dbType, cur);
                    Done = false;
                    return;
                }

                var entriesField = narrative.GetType().GetField("_entries", BindingFlags.NonPublic | BindingFlags.Instance);
                var entries = entriesField?.GetValue(narrative) as IEnumerable;
                if (entries == null) { ChinesePlugin.Log.LogWarning("[zh-CN] 取不到 narrative entries"); return; }

                var rows = new List<object>();
                int lineCount = 0;
                foreach (var trig in entries)
                {
                    if (trig == null) continue;
                    var tt = trig.GetType();
                    string id = tt.GetField("Id")?.GetValue(trig) as string;
                    string group = tt.GetField("GroupId")?.GetValue(trig) as string;
                    var dlg = tt.GetField("Dialogue")?.GetValue(trig);
                    if (dlg == null) continue;
                    var lines = dlg.GetType().GetField("Lines")?.GetValue(dlg) as IList;
                    if (lines == null || lines.Count == 0) continue;

                    var arr = new List<object>();
                    foreach (var line in lines)
                    {
                        if (line == null) continue;
                        var lt = line.GetType();
                        string speaker = lt.GetField("SpeakerId")?.GetValue(line) as string;
                        var texts = lt.GetField("TextPerLocale")?.GetValue(line) as string[];
                        if (texts == null || texts.Length == 0 || string.IsNullOrEmpty(texts[0])) continue;
                        arr.Add(new { speaker, text = texts[0] });
                        lineCount++;
                    }
                    if (arr.Count > 0)
                        rows.Add(new { id, group, lines = arr });
                }

                string outPath = Path.Combine(ChinesePlugin.DataDir, "dialogue_dump.json");
                File.WriteAllText(outPath, JsonConvert.SerializeObject(rows, Formatting.Indented), System.Text.Encoding.UTF8);
                ChinesePlugin.Log.LogInfo($"[zh-CN] 对话导出完成: {rows.Count} 段 / {lineCount} 句 -> {outPath}");
            }
            catch (Exception e)
            {
                ChinesePlugin.Log.LogError("[zh-CN] 对话导出失败: " + e);
            }
        }
    }
}

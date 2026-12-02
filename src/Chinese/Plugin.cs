using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace DeathMustDie.Chinese
{
    [BepInPlugin(Guid, "Death Must Die - 简体中文（暗黑风）", Version)]
    public class ChinesePlugin : BaseUnityPlugin
    {
        public const string Guid = "dmd.zhcn";
        public const string Version = "1.0.0";

        internal static ChinesePlugin Instance;
        internal static BepInEx.Logging.ManualLogSource Log;
        internal static Dictionary<string, Dictionary<string, string>> Db = new Dictionary<string, Dictionary<string, string>>();
        internal static Dictionary<string, string> ValueMap = new Dictionary<string, string>(StringComparer.Ordinal);
        internal static string DataDir;

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> TranslateHardcoded;
        internal static ConfigEntry<bool> DumpDialogue;

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            DataDir = Path.Combine(Paths.PluginPath, "DeathMustDie_Chinese");
            Enabled = Config.Bind("General", "Enabled", true, "启用简体中文 / Enable Simplified Chinese.");
            TranslateHardcoded = Config.Bind("General", "TranslateHardcoded", true, "替换代码里硬编码的英文文本。");
            DumpDialogue = Config.Bind("Advanced", "DumpDialogue", false, "调试：导出 NPC 对话原文。");

            LoadDatabase();
            FontSupport.Init();
            var harmony = new Harmony(Guid);
            try { harmony.PatchAll(typeof(LocalizationPatch)); }
            catch (Exception e) { Log.LogError("本地化补丁安装失败: " + e.Message); }
            DialoguePatch.Load();
            DialoguePatch.Install(harmony);
            LayoutLocalizationPatch.Install(harmony);

            var go = new GameObject("DeathMustDie_Chinese_Runner");
            go.hideFlags = HideFlags.HideAndDontSave;
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<Runner>();

            Log.LogInfo($"[zh-CN] 词库加载完成: {Db.Count} 张表 / {ValueMap.Count} 条文本");
        }

        private static void LoadDatabase()
        {
            string path = Path.Combine(DataDir, "strings_zh.json");
            string vpath = Path.Combine(DataDir, "value_map.json");
            if (!File.Exists(path)) { Log.LogError("找不到词库: " + path); return; }
            try
            {
                var parsed = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, Dictionary<string, string>>>(
                    File.ReadAllText(path, System.Text.Encoding.UTF8));
                if (parsed != null) Db = parsed;
            }
            catch (Exception e) { Log.LogError("词库解析失败: " + e.Message); return; }

            if (File.Exists(vpath))
            {
                try
                {
                    var vm = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, string>>(
                        File.ReadAllText(vpath, System.Text.Encoding.UTF8));
                    if (vm != null) ValueMap = new Dictionary<string, string>(vm, StringComparer.Ordinal);
                }
                catch (Exception e) { Log.LogWarning("value_map 解析失败: " + e.Message); }
            }
        }
    }

    public class Runner : MonoBehaviour
    {
        private bool _selfTested;
        private float _next;
        private int _frames;

        private void Start()
        {
            ChinesePlugin.Log.LogInfo("[zh-CN] Runner 启动");
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnSceneLoaded(UnityEngine.SceneManagement.Scene s, UnityEngine.SceneManagement.LoadSceneMode m)
        {
            FontSupport.Refresh();
        }

        private void Update()
        {
            if (Time.unscaledTime < _next) return;
            if (!FontSupport.Ready)
            {
                _next = Time.unscaledTime + 1f;
                FontSupport.TryInit();
                return;
            }
            _next = Time.unscaledTime + 15f;
            FontSupport.Refresh();
            if (ChinesePlugin.DumpDialogue.Value && !DialogueDump.Done && Time.unscaledTime > 12f) DialogueDump.Run();
            if (!_selfTested && Time.unscaledTime > 15f)
            {
                _selfTested = true;
                var u = AccessTools.TypeByName("Death.Dialogues.LineUtils");
                var l = AccessTools.TypeByName("Death.Dialogues.Core.Line");
                if (u != null && l != null) DialoguePatch.SelfTest(u, l);
            }
        }
    }
}

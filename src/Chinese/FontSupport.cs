using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace DeathMustDie.Chinese
{
    internal static class FontSupport
    {
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int AddFontResourceExW(string lpFileName, uint fl, IntPtr pdv);

        private const uint FR_PRIVATE = 0x10;

        internal static Font Dummy;
        internal static byte[] Bytes;
        private static TMP_FontAsset _cjk;
        private static int _attempts;
        private static string _family;

        internal static bool Ready => _cjk != null;

        internal static void Init()
        {
            string path = Path.Combine(ChinesePlugin.DataDir, "NotoSerifSC-Regular.otf");
            try
            {
                if (File.Exists(path))
                {
                    AddFontResourceExW(path, FR_PRIVATE, IntPtr.Zero);
                    Bytes = File.ReadAllBytes(path);
                    _family = ReadFamilyName(path) ?? "Noto Serif SC";
                    ChinesePlugin.Log.LogInfo($"[zh-CN] 字体文件已载入: {_family} ({Bytes.Length / 1024} KB)");
                }
            }
            catch (Exception e) { ChinesePlugin.Log.LogWarning("[zh-CN] 读取字体失败: " + e.Message); }

            Harmony.CreateAndPatchAll(typeof(FontEngineRedirect), ChinesePlugin.Guid);
            TryInit();
        }

        internal static void TryInit()
        {
            if (_cjk != null) { Refresh(); return; }
            if (_attempts > 120 || Bytes == null) return;
            _attempts++;
            try
            {
                if (Dummy == null)
                    Dummy = Font.CreateDynamicFontFromOSFont(new[] { _family ?? "Noto Serif SC" }, 32);
                if (Dummy == null) return;

                TMP_FontAsset asset = TMP_FontAsset.CreateFontAsset(Dummy, 32, 6, GlyphRenderMode.SDFAA, 2048, 2048, AtlasPopulationMode.Dynamic, true);
                if (asset == null) { if (_attempts <= 3) ChinesePlugin.Log.LogWarning("[zh-CN] CreateFontAsset 返回 null"); return; }

                string missing;
                if (!asset.TryAddCharacters("中文测试死亡必须死", out missing))
                {
                    if (_attempts <= 3) ChinesePlugin.Log.LogWarning("[zh-CN] 字形缺失: " + missing);
                    UnityEngine.Object.Destroy(asset);
                    return;
                }
                asset.name = "CJK-NotoSerifSC";
                _cjk = asset;
                UnityEngine.Object.DontDestroyOnLoad(_cjk);
                ChinesePlugin.Log.LogInfo($"[zh-CN] 中文字体就绪 (第 {_attempts} 次尝试)");
                Refresh();
            }
            catch (Exception e)
            {
                if (_attempts <= 3) ChinesePlugin.Log.LogWarning("[zh-CN] 字体创建异常: " + e);
            }
        }

        internal static void Refresh()
        {
            if (_cjk == null) return;
            try
            {
                var all = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
                for (int i = 0; i < all.Length; i++) AddFallback(all[i]);
                var def = TMP_Settings.defaultFontAsset;
                if (def != null) AddFallback(def);
                var list = TMP_Settings.fallbackFontAssets;
                if (list != null && !list.Contains(_cjk)) list.Add(_cjk);
            }
            catch { }
        }

        private static void AddFallback(TMP_FontAsset fa)
        {
            if (fa == null || fa == _cjk) return;
            if (fa.fallbackFontAssetTable == null) fa.fallbackFontAssetTable = new List<TMP_FontAsset>();
            if (fa.fallbackFontAssetTable.Contains(_cjk)) return;
            fa.fallbackFontAssetTable.Add(_cjk);
        }

        private static string ReadFamilyName(string path)
        {
            try
            {
                using (var fs = File.OpenRead(path))
                using (var br = new BinaryReader(fs))
                {
                    br.ReadBytes(4);
                    int numTables = ReadUInt16BE(br);
                    br.ReadBytes(6);
                    for (int i = 0; i < numTables; i++)
                    {
                        var tag = new string(br.ReadChars(4));
                        br.ReadInt32();
                        int offset = ReadInt32BE(br);
                        br.ReadInt32();
                        if (tag != "name") continue;
                        fs.Position = offset;
                        ReadUInt16BE(br);
                        int count = ReadUInt16BE(br);
                        int stringOffset = ReadUInt16BE(br);
                        string best = null;
                        for (int j = 0; j < count; j++)
                        {
                            int platformId = ReadUInt16BE(br);
                            ReadUInt16BE(br);
                            ReadUInt16BE(br);
                            int nameId = ReadUInt16BE(br);
                            int len = ReadUInt16BE(br);
                            int off = ReadUInt16BE(br);
                            if (nameId != 1 && nameId != 16) continue;
                            long p = fs.Position;
                            fs.Position = offset + stringOffset + off;
                            byte[] raw = br.ReadBytes(len);
                            fs.Position = p;
                            string s = platformId == 3 ? System.Text.Encoding.BigEndianUnicode.GetString(raw) : System.Text.Encoding.UTF8.GetString(raw);
                            if (nameId == 16) return s;
                            if (best == null) best = s;
                        }
                        return best;
                    }
                }
            }
            catch { }
            return null;
        }

        private static int ReadUInt16BE(BinaryReader br) { var b = br.ReadBytes(2); return (b[0] << 8) | b[1]; }
        private static int ReadInt32BE(BinaryReader br) { var b = br.ReadBytes(4); return (b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3]; }
    }

    /// <summary>
    /// TMP 只能从 UnityEngine.Font 的嵌入数据建字体，而运行时无法构造这种 Font。
    /// 这里把针对“占位 Font”的加载请求重定向到内存中的 TTF/OTF 字节。
    /// </summary>
    [HarmonyPatch]
    internal static class FontEngineRedirect
    {
        private static bool _logged;

        [HarmonyPatch(typeof(FontEngine), "LoadFontFace", new Type[] { typeof(Font), typeof(int) })]
        [HarmonyPrefix]
        private static bool LoadFontFace_Size(Font font, int pointSize, ref FontEngineError __result)
        {
            if (font == null || font != FontSupport.Dummy || FontSupport.Bytes == null) return true;
            __result = FontEngine.LoadFontFace(FontSupport.Bytes, pointSize);
            if (!_logged) { _logged = true; ChinesePlugin.Log.LogInfo("[zh-CN] 字体加载重定向生效: " + __result); }
            return false;
        }

        [HarmonyPatch(typeof(FontEngine), "LoadFontFace", new Type[] { typeof(Font) })]
        [HarmonyPrefix]
        private static bool LoadFontFace_NoSize(Font font, ref FontEngineError __result)
        {
            if (font == null || font != FontSupport.Dummy || FontSupport.Bytes == null) return true;
            FontEngine.InitializeFontEngine();
            __result = FontEngine.LoadFontFace(FontSupport.Bytes);
            return false;
        }

        [HarmonyPatch(typeof(FontEngine), "LoadFontFace", new Type[] { typeof(Font), typeof(int), typeof(int) })]
        [HarmonyPrefix]
        private static bool LoadFontFace_Face(Font font, int pointSize, int faceIndex, ref FontEngineError __result)
        {
            if (font == null || font != FontSupport.Dummy || FontSupport.Bytes == null) return true;
            __result = FontEngine.LoadFontFace(FontSupport.Bytes, pointSize, faceIndex);
            return false;
        }
    }
}
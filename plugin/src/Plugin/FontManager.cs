using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx.Logging;
using HarmonyLib;
using I2.Loc;
using LilysWorldCN.Core;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

namespace LilysWorldCN.Plugin
{
    /// <summary>
    /// 简体中文字体回退与外部字体覆盖管理器：
    /// 1. 通过 I2Languages.mSource.Assets 定位内置 NotoSansSC-Regular SDF（pid=1485）并取出其 10.56 MB 源字体 NotoSansSC-Regular（pid=316）；
    /// 2. 构造 2048x2048@48pt、Multi-Atlas Dynamic SDFAA 回退字体，同步 hashCode/materialHashCode，并修复原版 NotoSansSC-Regular SDF 的爆图集缺陷；
    /// 3. 通过 FontFallbackGraphGuard 严格保证所有 TMP_FontAsset.fallbackFontAssetTable 构成有向无环图（DAG），彻底杜绝自引用与环引用死循环；
    /// 4. 提供 RepairChineseFontField() 修复 VoicePlayerThree (level4 pid=32824) 等 6 个脚本的 chineseFont == null 风险；
    /// 5. 支持外部 fonts/ 目录按风格覆盖，并为旧版 UnityEngine.UI.Text 兜底内置 NotoSansSC-Regular Font。
    /// </summary>
    public sealed class FontManager
    {
        private readonly string _fontsDir;
        private readonly PluginConfig _config;
        private readonly ManualLogSource _logger;

        private Font _builtinChineseFont;
        private TMP_FontAsset _builtinChineseSdf;
        private Font _activeLegacyChineseFont;
        private TMP_FontAsset _primaryDynamicFallback;
        private readonly List<TMP_FontAsset> _fallbackChain = new List<TMP_FontAsset>();

        private readonly Dictionary<string, string> _externalFontMap =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TMP_FontAsset> _externalFontAssetCache =
            new Dictionary<string, TMP_FontAsset>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Font> _externalUnityFontCache =
            new Dictionary<string, Font>(StringComparer.OrdinalIgnoreCase);

        // 热路径缓存：已挂载完中文回退的 TMP_FontAsset InstanceID，避免在 TMP_Text.set_text 中重复查盘 File.Exists
        private readonly HashSet<int> _patchedFontAssetIds = new HashSet<int>();
        private readonly ReentryGate _fontMutationGate = new ReentryGate(maxDepth: 1);

        public FontManager(string fontsDir, PluginConfig config, ManualLogSource logger)
        {
            _fontsDir = fontsDir;
            _config = config;
            _logger = logger;
        }

        public TMP_FontAsset PrimaryChineseFallback => _primaryDynamicFallback ?? _builtinChineseSdf;
        public TMP_FontAsset BuiltinChineseSdf => _builtinChineseSdf;
        public Font LegacyChineseFont => _activeLegacyChineseFont ?? _builtinChineseFont;

        public void InitializeOrReload(TranslationStore store)
        {
            if (!_config.EnableFontFallback.Value)
            {
                return;
            }

            if (!_fontMutationGate.TryEnter(out ReentryGate.Scope scope))
            {
                return;
            }

            try
            {
                _patchedFontAssetIds.Clear();
                LoadExternalFontMap();
                DiscoverBuiltinChineseFonts();
                BuildPrimaryFallbackChain(store);
                AttachFallbacksToGlobalAndAllLoadedFontsInternal(store);
            }
            finally
            {
                scope.Dispose();
            }
        }

        /// <summary>
        /// 修复 AudioPlayer / VoicePlay / VoicePlayerThree (level4) / VoicePlayIris / MeditationPlayer / Calculator 等脚本
        /// 的 chineseFont 字段（若为 null 或仍指向原版单图集 NotoSansSC-Regular SDF，则替换为高容量多图集动态中文字体）。
        /// </summary>
        public TMP_FontAsset ResolveSafeChineseFont(TMP_FontAsset currentField, TranslationStore store)
        {
            if (!_config.EnableFontFallback.Value)
            {
                return currentField;
            }

            if (_fallbackChain.Count == 0 && _fontMutationGate.TryEnter(out ReentryGate.Scope initScope))
            {
                try
                {
                    DiscoverBuiltinChineseFonts();
                    BuildPrimaryFallbackChain(store);
                }
                finally
                {
                    initScope.Dispose();
                }
            }

            TMP_FontAsset primary = PrimaryChineseFallback;
            if (primary == null)
            {
                return currentField;
            }

            if (currentField == null || ReferenceEquals(currentField, _builtinChineseSdf))
            {
                return primary;
            }

            EnsureFallbackForFontAsset(currentField, store);
            return currentField;
        }

        public void EnsureFallbackForFontAsset(TMP_FontAsset fontAsset, TranslationStore store)
        {
            if (!_config.EnableFontFallback.Value || fontAsset == null)
            {
                return;
            }

            if (IsOwnFallbackAsset(fontAsset))
            {
                // 持续确保自建主动态回退字库绝不含自引用或环引用
                SanitizeOwnedFallbackNode(fontAsset);
                return;
            }

            // O(1) 热路径快检：若已处理且主回退仍在列表内，直接返回，零磁盘 I/O
            int assetId = fontAsset.GetInstanceID();
            if (_fallbackChain.Count > 0 &&
                _patchedFontAssetIds.Contains(assetId) &&
                HasPrimaryFallbackAttached(fontAsset))
            {
                return;
            }

            if (!_fontMutationGate.TryEnter(out ReentryGate.Scope scope))
            {
                return;
            }

            try
            {
                EnsureFallbackForFontAssetInternal(fontAsset, store);
            }
            finally
            {
                scope.Dispose();
            }
        }

        public int AttachFallbacksToGlobalAndAllLoadedFonts(TranslationStore store)
        {
            if (!_config.EnableFontFallback.Value)
            {
                return 0;
            }

            if (!_fontMutationGate.TryEnter(out ReentryGate.Scope scope))
            {
                return 0;
            }

            try
            {
                return AttachFallbacksToGlobalAndAllLoadedFontsInternal(store);
            }
            finally
            {
                scope.Dispose();
            }
        }

        private int AttachFallbacksToGlobalAndAllLoadedFontsInternal(TranslationStore store)
        {
            if (_fallbackChain.Count == 0)
            {
                DiscoverBuiltinChineseFonts();
                BuildPrimaryFallbackChain(store);
            }

            if (_fallbackChain.Count == 0)
            {
                return 0;
            }

            // 确保持续保护动态字体及其运行期扩容生成的所有多图集纹理与材质，防止 Resources.UnloadUnusedAssets 误回收
            ProtectAllOwnedDynamicFontResources();

            // 确保持有动态主回退字库永远是无环图的叶节点（不挂任何回退，杜绝任何环引用）
            SanitizeOwnedFallbackNode(_primaryDynamicFallback);
            foreach (var kv in _externalFontAssetCache)
            {
                SanitizeOwnedFallbackNode(kv.Value);
            }

            // 1. 挂载到全局 TMP_Settings.fallbackFontAssets（全游戏 89 种 SDF 字体与 TMPFontEnforcer 共享）
            //    注意：TMP_Settings.fallbackFontAssets 仅暴露 getter，若底层 m_fallbackFontAssets 为 null 需反射初始化
            try
            {
                List<TMP_FontAsset> globalFallbacks = TMP_Settings.fallbackFontAssets;
                if (globalFallbacks == null && TMP_Settings.instance != null)
                {
                    FieldInfo backingField = AccessTools.Field(typeof(TMP_Settings), "m_fallbackFontAssets");
                    if (backingField != null)
                    {
                        globalFallbacks = new List<TMP_FontAsset>();
                        backingField.SetValue(TMP_Settings.instance, globalFallbacks);
                    }
                }

                if (globalFallbacks != null)
                {
                    FontFallbackGraphGuard.SanitizeFallbackList(
                        owner: null,
                        list: globalFallbacks,
                        getFallbacks: GetFontFallbacks);

                    for (int i = _fallbackChain.Count - 1; i >= 0; i--)
                    {
                        FontFallbackGraphGuard.TryInsertSafe(
                            owner: null,
                            list: globalFallbacks,
                            candidate: _fallbackChain[i],
                            index: 0,
                            getFallbacks: GetFontFallbacks);
                    }
                }

                if (TMP_Settings.defaultFontAsset != null)
                {
                    EnsureFallbackForFontAssetInternal(TMP_Settings.defaultFontAsset, store);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning($"[FontManager] Unable to patch TMP_Settings.fallbackFontAssets: {ex.Message}");
            }

            // 2. 修复原版 NotoSansSC-Regular SDF 的多图集开关并安全挂载动态主回退（严格禁自引用与成环）
            if (_builtinChineseSdf != null)
            {
                try
                {
                    _builtinChineseSdf.isMultiAtlasTexturesEnabled = true;
                    if (_builtinChineseSdf.fallbackFontAssetTable == null)
                    {
                        _builtinChineseSdf.fallbackFontAssetTable = new List<TMP_FontAsset>();
                    }

                    int removedCycles = FontFallbackGraphGuard.SanitizeFallbackList(
                        _builtinChineseSdf,
                        _builtinChineseSdf.fallbackFontAssetTable,
                        GetFontFallbacks);
                    if (removedCycles > 0 && _config.DebugLogging.Value)
                    {
                        _logger.LogWarning($"[FontManager] Removed {removedCycles} invalid/cyclic fallback entry(s) from builtin NotoSansSC SDF.");
                    }

                    if (_primaryDynamicFallback != null && !ReferenceEquals(_builtinChineseSdf, _primaryDynamicFallback))
                    {
                        FontFallbackGraphGuard.TryInsertSafe(
                            _builtinChineseSdf,
                            _builtinChineseSdf.fallbackFontAssetTable,
                            _primaryDynamicFallback,
                            0,
                            GetFontFallbacks);
                    }
                }
                catch
                {
                    // 忽略只读异常
                }
            }

            // 3. 遍历全部已加载 TMP_FontAsset（覆盖全部 89+ 种字体资产）
            int patchedCount = 0;
            TMP_FontAsset[] allFonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
            for (int i = 0; i < allFonts.Length; i++)
            {
                TMP_FontAsset fa = allFonts[i];
                if (fa == null || IsOwnFallbackAsset(fa))
                {
                    continue;
                }

                EnsureFallbackForFontAssetInternal(fa, store);
                patchedCount++;
            }

            if (_config.DebugLogging.Value)
            {
                _logger.LogInfo($"[FontManager] Attached Chinese dynamic fallback to {patchedCount} TMP_FontAsset(s). Chain={_fallbackChain.Count}");
            }

            return patchedCount;
        }

        private void EnsureFallbackForFontAssetInternal(TMP_FontAsset fontAsset, TranslationStore store)
        {
            if (fontAsset == null || IsOwnFallbackAsset(fontAsset))
            {
                return;
            }

            if (_fallbackChain.Count == 0)
            {
                DiscoverBuiltinChineseFonts();
                BuildPrimaryFallbackChain(store);
            }

            if (_fallbackChain.Count == 0)
            {
                return;
            }

            if (fontAsset.fallbackFontAssetTable == null)
            {
                fontAsset.fallbackFontAssetTable = new List<TMP_FontAsset>();
            }

            // 先清理潜在的 null、重复项、自引用与历史环引用，再按 DAG 规则安全插入
            FontFallbackGraphGuard.SanitizeFallbackList(
                fontAsset,
                fontAsset.fallbackFontAssetTable,
                GetFontFallbacks);

            TMP_FontAsset styleOverride = TryGetStyleOverrideFallback(fontAsset.name, store);
            bool insertedStyle = false;
            if (styleOverride != null && !ReferenceEquals(styleOverride, fontAsset))
            {
                insertedStyle = FontFallbackGraphGuard.TryInsertSafe(
                    fontAsset,
                    fontAsset.fallbackFontAssetTable,
                    styleOverride,
                    0,
                    GetFontFallbacks);
            }

            int baseIndex = (styleOverride != null && insertedStyle) ? 1 : 0;
            for (int i = _fallbackChain.Count - 1; i >= 0; i--)
            {
                TMP_FontAsset fb = _fallbackChain[i];
                if (fb == null || ReferenceEquals(fb, fontAsset))
                {
                    continue;
                }

                FontFallbackGraphGuard.TryInsertSafe(
                    fontAsset,
                    fontAsset.fallbackFontAssetTable,
                    fb,
                    baseIndex,
                    GetFontFallbacks);
            }

            _patchedFontAssetIds.Add(fontAsset.GetInstanceID());
        }

        public void EnsureFontForTmpText(TMP_Text tmp, TranslationStore store)
        {
            if (!_config.EnableFontFallback.Value || tmp == null)
            {
                return;
            }

            if (tmp.font == null)
            {
                TMP_FontAsset primary = PrimaryChineseFallback;
                if (primary != null)
                {
                    using (TranslationRuntime.EnterMutationScope())
                    {
                        tmp.font = primary;
                    }
                }
                return;
            }

            if (ReferenceEquals(tmp.font, _builtinChineseSdf) && _primaryDynamicFallback != null)
            {
                // 确保使用多图集动态字库防止爆图集，且严格只单向挂 _primaryDynamicFallback（无环）
                try
                {
                    _builtinChineseSdf.isMultiAtlasTexturesEnabled = true;
                    if (_builtinChineseSdf.fallbackFontAssetTable == null)
                    {
                        _builtinChineseSdf.fallbackFontAssetTable = new List<TMP_FontAsset>();
                    }

                    if (!HasFallbackReference(_builtinChineseSdf.fallbackFontAssetTable, _primaryDynamicFallback))
                    {
                        FontFallbackGraphGuard.TryInsertSafe(
                            _builtinChineseSdf,
                            _builtinChineseSdf.fallbackFontAssetTable,
                            _primaryDynamicFallback,
                            0,
                            GetFontFallbacks);
                    }
                }
                catch
                {
                    // 忽略只读异常
                }
            }
            else
            {
                EnsureFallbackForFontAsset(tmp.font, store);
            }
        }

        public void EnsureLegacyUiTextFont(Text uiText, string textContent)
        {
            if (!_config.EnableLegacyUiFontFallback.Value || uiText == null || string.IsNullOrEmpty(textContent))
            {
                return;
            }

            if (!TextNormalizer.ContainsCjk(textContent))
            {
                return;
            }

            if (_activeLegacyChineseFont == null && _fontMutationGate.TryEnter(out ReentryGate.Scope scope))
            {
                try
                {
                    DiscoverBuiltinChineseFonts();
                    _activeLegacyChineseFont = _builtinChineseFont;
                }
                finally
                {
                    scope.Dispose();
                }
            }

            Font chineseFont = LegacyChineseFont;
            if (chineseFont == null || ReferenceEquals(uiText.font, chineseFont))
            {
                return;
            }

            Font current = uiText.font;
            bool missingGlyph = current == null ||
                                string.Equals(current.name, "Arial", StringComparison.OrdinalIgnoreCase);

            if (!missingGlyph)
            {
                for (int i = 0; i < textContent.Length; i++)
                {
                    char c = textContent[i];
                    if (TextNormalizer.IsCjkChar(c) && !current.HasCharacter(c))
                    {
                        missingGlyph = true;
                        break;
                    }
                }
            }

            if (missingGlyph)
            {
                using (TranslationRuntime.EnterMutationScope())
                {
                    uiText.font = chineseFont;
                }
            }
        }

        private void LoadExternalFontMap()
        {
            _externalFontMap.Clear();
            if (!_config.EnableExternalFontOverrides.Value || string.IsNullOrEmpty(_fontsDir) || !Directory.Exists(_fontsDir))
            {
                return;
            }

            string mapFile = Path.Combine(_fontsDir, "font_map.json");
            if (!File.Exists(mapFile))
            {
                return;
            }

            try
            {
                string json = File.ReadAllText(mapFile, Encoding.UTF8);
                var parsed = JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
                if (parsed != null)
                {
                    foreach (var kv in parsed)
                    {
                        if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                        {
                            _externalFontMap[kv.Key.Trim()] = kv.Value.Trim();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning($"[FontManager] Failed to parse font_map.json: {ex.Message}");
            }
        }

        /// <summary>
        /// 按逆向实证路径获取游戏内置 NotoSansSC-Regular SDF（pid=1485）与 10.56 MB 完整源字体（pid=316）：
        /// 优先通过 Resources.Load&lt;LanguageSourceAsset&gt;("I2Languages").mSource.Assets 直接读取，
        /// 避免直接 Resources.Load("NotoSansSC-Regular SDF") 返回 null 的陷阱。
        /// </summary>
        private void DiscoverBuiltinChineseFonts()
        {
            if (_builtinChineseSdf == null)
            {
                try
                {
                    LanguageSourceAsset i2Asset = Resources.Load<LanguageSourceAsset>("I2Languages");
                    if (i2Asset != null && i2Asset.mSource != null && i2Asset.mSource.Assets != null)
                    {
                        var assets = i2Asset.mSource.Assets;
                        for (int i = 0; i < assets.Count; i++)
                        {
                            UnityEngine.Object obj = assets[i];
                            if (obj is TMP_FontAsset fa &&
                                fa.name.IndexOf("NotoSansSC", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                _builtinChineseSdf = fa;
                                break;
                            }
                            if (_builtinChineseFont == null &&
                                obj is Font f &&
                                f.name.IndexOf("NotoSansSC", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                _builtinChineseFont = f;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning($"[FontManager] Failed reading I2Languages.mSource.Assets: {ex.Message}");
                }
            }

            if (_builtinChineseSdf == null)
            {
                TMP_FontAsset[] loadedSdfs = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
                for (int i = 0; i < loadedSdfs.Length; i++)
                {
                    TMP_FontAsset fa = loadedSdfs[i];
                    if (fa != null && fa.name.IndexOf("NotoSansSC", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _builtinChineseSdf = fa;
                        break;
                    }
                }
            }

            if (_builtinChineseFont == null && _builtinChineseSdf != null && _builtinChineseSdf.sourceFontFile != null)
            {
                _builtinChineseFont = _builtinChineseSdf.sourceFontFile;
            }

            if (_builtinChineseFont == null)
            {
                Font[] loadedFonts = Resources.FindObjectsOfTypeAll<Font>();
                for (int i = 0; i < loadedFonts.Length; i++)
                {
                    Font f = loadedFonts[i];
                    if (f != null && f.name.IndexOf("NotoSansSC", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _builtinChineseFont = f;
                        break;
                    }
                }
            }
        }

        private void BuildPrimaryFallbackChain(TranslationStore store)
        {
            _fallbackChain.Clear();

            // 1. 可选外部默认中文字体覆盖：fonts/default.ttf|otf 或 font_map["default"]
            Font externalDefaultFont = null;
            if (_config.EnableExternalFontOverrides.Value)
            {
                string explicitDefault = null;
                if (_externalFontMap.TryGetValue("default", out string mapDefault))
                {
                    explicitDefault = mapDefault;
                }
                else if (store != null)
                {
                    explicitDefault = store.GetFontOverride("default");
                }

                string defaultFontPath = ResourceRedirectHelper.ResolveFontFilePath(_fontsDir, "default", explicitDefault);
                if (!string.IsNullOrEmpty(defaultFontPath))
                {
                    externalDefaultFont = LoadOrGetExternalUnityFont(defaultFontPath);
                    TMP_FontAsset externalSdf = LoadOrCreateExternalTmpFont(defaultFontPath);
                    if (externalSdf != null)
                    {
                        _fallbackChain.Add(externalSdf);
                    }
                }
            }

            // 2. 基于游戏内置 10.56 MB NotoSansSC-Regular TTF 构造 2048x2048@48pt Multi-Atlas Dynamic SDF
            Font baseFontForDynamic = _builtinChineseFont;
            if (baseFontForDynamic == null)
            {
                try
                {
                    baseFontForDynamic = Font.CreateDynamicFontFromOSFont(
                        new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Noto Sans SC" }, 48);
                    ApplyPersistentHideFlags(baseFontForDynamic);
                }
                catch
                {
                    baseFontForDynamic = null;
                }
            }

            if (_config.ForceDynamicFallback.Value && baseFontForDynamic != null)
            {
                if (_primaryDynamicFallback == null || _primaryDynamicFallback.sourceFontFile != baseFontForDynamic)
                {
                    _primaryDynamicFallback = CreateDynamicSdfFromFont(baseFontForDynamic, "LilysWorldCN_NotoSansSC_Dynamic");
                }

                if (_primaryDynamicFallback != null && !HasFallbackReference(_fallbackChain, _primaryDynamicFallback))
                {
                    _fallbackChain.Add(_primaryDynamicFallback);
                }
            }

            // 3. 保留修复多图集后的内置 NotoSansSC-Regular SDF 作为兜底回退
            if (_builtinChineseSdf != null)
            {
                try
                {
                    _builtinChineseSdf.isMultiAtlasTexturesEnabled = true;
                }
                catch
                {
                    // 忽略只读异常
                }

                if (!HasFallbackReference(_fallbackChain, _builtinChineseSdf))
                {
                    _fallbackChain.Add(_builtinChineseSdf);
                }
            }

            _activeLegacyChineseFont = externalDefaultFont ?? _builtinChineseFont ?? baseFontForDynamic;

            if (_fallbackChain.Count > 0)
            {
                _logger.LogInfo(
                    $"[FontManager] Chinese fallback ready. BuiltinTTF={_builtinChineseFont?.name ?? "null"}, " +
                    $"BuiltinSDF={_builtinChineseSdf?.name ?? "null"} (multiAtlas={_builtinChineseSdf?.isMultiAtlasTexturesEnabled}), " +
                    $"DynamicPrimary={_primaryDynamicFallback?.name ?? "null"} (2048x2048@48pt), ChainCount={_fallbackChain.Count}");
            }
            else
            {
                _logger.LogWarning("[FontManager] No Chinese font source available yet; will retry on I2/scene load.");
            }
        }

        private TMP_FontAsset TryGetStyleOverrideFallback(string originalFontName, TranslationStore store)
        {
            if (!_config.EnableExternalFontOverrides.Value || string.IsNullOrEmpty(originalFontName))
            {
                return null;
            }

            string cleanName = ResourceRedirectHelper.CleanUnityAssetName(originalFontName);
            string explicitFile = null;
            if (!_externalFontMap.TryGetValue(cleanName, out explicitFile) && store != null)
            {
                explicitFile = store.GetFontOverride(cleanName);
            }

            string path = ResourceRedirectHelper.ResolveFontFilePath(_fontsDir, cleanName, explicitFile);
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            return LoadOrCreateExternalTmpFont(path);
        }

        private Font LoadOrGetExternalUnityFont(string fontPath)
        {
            if (_externalUnityFontCache.TryGetValue(fontPath, out Font cached) && cached != null)
            {
                return cached;
            }

            try
            {
                var font = new Font(fontPath);
                ApplyPersistentHideFlags(font);
                _externalUnityFontCache[fontPath] = font;
                return font;
            }
            catch (Exception ex)
            {
                _logger.LogWarning($"[FontManager] Failed to load external font '{fontPath}': {ex.Message}");
                return null;
            }
        }

        private TMP_FontAsset LoadOrCreateExternalTmpFont(string fontPath)
        {
            if (_externalFontAssetCache.TryGetValue(fontPath, out TMP_FontAsset cached) && cached != null)
            {
                return cached;
            }

            Font unityFont = LoadOrGetExternalUnityFont(fontPath);
            if (unityFont == null)
            {
                return null;
            }

            string assetName = "LilysWorldCN_Ext_" + Path.GetFileNameWithoutExtension(fontPath);
            TMP_FontAsset created = CreateDynamicSdfFromFont(unityFont, assetName);
            if (created != null)
            {
                _externalFontAssetCache[fontPath] = created;
            }

            return created;
        }

        private TMP_FontAsset CreateDynamicSdfFromFont(Font sourceFont, string assetName)
        {
            try
            {
                // 单张 2048x2048 @ 48pt 可容纳 ~1200+ 汉字，并开启 MultiAtlas 自动扩展杜绝爆图集
                TMP_FontAsset sdf = TMP_FontAsset.CreateFontAsset(
                    sourceFont,
                    48,
                    5,
                    GlyphRenderMode.SDFAA,
                    2048,
                    2048,
                    AtlasPopulationMode.Dynamic,
                    true);

                if (sdf == null)
                {
                    return null;
                }

                sdf.name = assetName;
                sdf.isMultiAtlasTexturesEnabled = true;

                // 保持自建动态字库为严格叶节点（无子节点），从源头杜绝回退环
                if (sdf.fallbackFontAssetTable != null && sdf.fallbackFontAssetTable.Count > 0)
                {
                    sdf.fallbackFontAssetTable.Clear();
                }

                AlignShaderWithGameTmp(sdf, assetName);

                // 同步 TMP_Asset.hashCode 与 materialHashCode（CreateFontAsset 在改名前按空名称算过哈希）
                sdf.hashCode = TMP_TextUtilities.GetSimpleHashCode(sdf.name);
                if (sdf.material != null)
                {
                    sdf.material.name = assetName + " Material";
                    sdf.materialHashCode = TMP_TextUtilities.GetSimpleHashCode(sdf.material.name);
                }

                ProtectDynamicFontAssetSubObjects(sdf);
                return sdf;
            }
            catch (Exception ex)
            {
                _logger.LogWarning($"[FontManager] CreateFontAsset failed for '{assetName}': {ex.Message}");
                return null;
            }
        }

        private void AlignShaderWithGameTmp(TMP_FontAsset sdf, string assetName)
        {
            if (sdf == null)
            {
                return;
            }

            Shader targetShader = null;
            if (_builtinChineseSdf != null && _builtinChineseSdf.material != null)
            {
                targetShader = _builtinChineseSdf.material.shader;
            }
            else if (TMP_Settings.defaultFontAsset != null && TMP_Settings.defaultFontAsset.material != null)
            {
                targetShader = TMP_Settings.defaultFontAsset.material.shader;
            }

            if (sdf.material == null && targetShader != null)
            {
                var mat = new Material(targetShader)
                {
                    name = assetName + " Material"
                };
                if (sdf.atlasTexture != null)
                {
                    mat.SetTexture(ShaderUtilities.ID_MainTex, sdf.atlasTexture);
                }
                mat.SetFloat(ShaderUtilities.ID_TextureWidth, sdf.atlasWidth);
                mat.SetFloat(ShaderUtilities.ID_TextureHeight, sdf.atlasHeight);
                mat.SetFloat(ShaderUtilities.ID_GradientScale, sdf.atlasPadding + 1);
                mat.SetFloat(ShaderUtilities.ID_WeightNormal, sdf.normalStyle);
                mat.SetFloat(ShaderUtilities.ID_WeightBold, sdf.boldStyle);
                sdf.material = mat;
            }
            else if (sdf.material != null && targetShader != null && sdf.material.shader != targetShader)
            {
                sdf.material.shader = targetShader;
            }

            ApplyPersistentHideFlags(sdf.material);
        }

        /// <summary>
        /// 为插件动态创建的 TMP_FontAsset、Material 及全部多图集 Texture2D 设置 HideFlags.HideAndDontSave，
        /// 防止 Unity 在切场景或执行 Resources.UnloadUnusedAssets() 时错误卸载导致方块或紫块。
        /// </summary>
        public void ProtectAllOwnedDynamicFontResources()
        {
            ProtectDynamicFontAssetSubObjects(_primaryDynamicFallback);

            foreach (var kv in _externalFontAssetCache)
            {
                ProtectDynamicFontAssetSubObjects(kv.Value);
            }

            foreach (var kv in _externalUnityFontCache)
            {
                ApplyPersistentHideFlags(kv.Value);
            }
        }

        private static void ProtectDynamicFontAssetSubObjects(TMP_FontAsset sdf)
        {
            if (sdf == null)
            {
                return;
            }

            ApplyPersistentHideFlags(sdf);
            ApplyPersistentHideFlags(sdf.material);
            ApplyPersistentHideFlags(sdf.atlasTexture);

            Texture2D[] atlases = sdf.atlasTextures;
            if (atlases != null)
            {
                for (int i = 0; i < atlases.Length; i++)
                {
                    ApplyPersistentHideFlags(atlases[i]);
                }
            }
        }

        private static void ApplyPersistentHideFlags(UnityEngine.Object obj)
        {
            if (obj != null)
            {
                obj.hideFlags = HideFlags.HideAndDontSave;
            }
        }

        private void SanitizeOwnedFallbackNode(TMP_FontAsset owned)
        {
            if (owned == null || owned.fallbackFontAssetTable == null)
            {
                return;
            }

            // 自建动态主字库与外部字体作为叶节点必须保持无子节点，内置 NotoSansSC SDF 允许单向指向 _primaryDynamicFallback
            if (ReferenceEquals(owned, _builtinChineseSdf))
            {
                FontFallbackGraphGuard.SanitizeFallbackList(owned, owned.fallbackFontAssetTable, GetFontFallbacks);
            }
            else if (owned.fallbackFontAssetTable.Count > 0)
            {
                owned.fallbackFontAssetTable.Clear();
            }
        }

        private bool HasPrimaryFallbackAttached(TMP_FontAsset fontAsset)
        {
            if (fontAsset == null || fontAsset.fallbackFontAssetTable == null || fontAsset.fallbackFontAssetTable.Count == 0)
            {
                return false;
            }

            TMP_FontAsset primary = PrimaryChineseFallback;
            return primary != null && HasFallbackReference(fontAsset.fallbackFontAssetTable, primary);
        }

        private bool IsOwnFallbackAsset(TMP_FontAsset fa)
        {
            if (fa == null)
            {
                return false;
            }

            if (ReferenceEquals(fa, _primaryDynamicFallback))
            {
                return true;
            }

            for (int i = 0; i < _fallbackChain.Count; i++)
            {
                if (ReferenceEquals(fa, _fallbackChain[i]))
                {
                    return true;
                }
            }

            foreach (var kv in _externalFontAssetCache)
            {
                if (ReferenceEquals(fa, kv.Value))
                {
                    return true;
                }
            }

            return false;
        }

        private static IEnumerable<TMP_FontAsset> GetFontFallbacks(TMP_FontAsset font)
        {
            return font?.fallbackFontAssetTable;
        }

        private static bool HasFallbackReference(List<TMP_FontAsset> list, TMP_FontAsset target)
        {
            if (list == null || target == null)
            {
                return false;
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], target))
                {
                    return true;
                }
            }

            return false;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx.Logging;
using LilysWorldCN.Core;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace LilysWorldCN.Plugin
{
    public readonly struct SceneRefreshStats
    {
        public int TranslatedTmp { get; }
        public int TranslatedLegacyUi { get; }
        public int ReplacedTextures { get; }

        public SceneRefreshStats(int translatedTmp, int translatedLegacyUi, int replacedTextures)
        {
            TranslatedTmp = translatedTmp;
            TranslatedLegacyUi = translatedLegacyUi;
            ReplacedTextures = replacedTextures;
        }

        public bool HasAnyChange => TranslatedTmp > 0 || TranslatedLegacyUi > 0 || ReplacedTextures > 0;
    }

    /// <summary>
    /// 插件运行时核心调度中心，集中协调翻译包、字体、贴图、PDF 重定向、重入保护与限流异常日志。
    /// </summary>
    public sealed class TranslationRuntime
    {
        public static TranslationRuntime Instance { get; private set; }

        public string PluginRootDir { get; }
        public string TranslationsDir { get; }
        public string FontsDir { get; }
        public string TexturesDir { get; }
        public string MediaDir { get; }

        public PluginConfig Config { get; }
        public ManualLogSource Logger { get; }
        public TranslationStore Store { get; }
        public FontManager Fonts { get; }
        public TextureReplacer Textures { get; }
        public PdfRedirectManager PdfRedirect { get; }
        public PatchExceptionRateLimiter ExceptionLogLimiter { get; }

        [ThreadStatic]
        private static int _reentryDepth;

        private readonly ReentryGate _sceneRefreshGate = new ReentryGate(maxDepth: 1);

        public static bool IsInPluginMutation => _reentryDepth > 0;

        public TranslationRuntime(string pluginRootDir, PluginConfig config, ManualLogSource logger)
        {
            PluginRootDir = pluginRootDir;
            TranslationsDir = Path.Combine(pluginRootDir, "translations");
            FontsDir = Path.Combine(pluginRootDir, "fonts");
            TexturesDir = Path.Combine(pluginRootDir, "textures");
            MediaDir = Path.Combine(pluginRootDir, "media");

            Config = config;
            Logger = logger;
            Store = new TranslationStore
            {
                StrictPlaceholderValidation = config.StrictPlaceholderValidation.Value,
                RecordUntranslatedSamples = config.RecordUntranslated.Value
            };
            Fonts = new FontManager(FontsDir, config, logger);
            Textures = new TextureReplacer(TexturesDir, config, logger);
            PdfRedirect = new PdfRedirectManager(MediaDir, config, logger);
            ExceptionLogLimiter = new PatchExceptionRateLimiter(initialBurstLimit: 3, periodicSampleInterval: 100);

            Instance = this;
        }

        public void LogPatchException(string patchName, Exception ex)
        {
            if (ex == null || Logger == null)
            {
                return;
            }

            if (ExceptionLogLimiter.ShouldLog(patchName, out int total, out int suppressed))
            {
                string suffix = suppressed > 0 ? $" (suppressed={suppressed}, total={total})" : $" (count={total})";
                Logger.LogWarning($"[LilysWorldCN] Exception in {patchName}{suffix}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        public static IDisposable EnterMutationScope()
        {
            _reentryDepth++;
            return new MutationScopeToken();
        }

        private sealed class MutationScopeToken : IDisposable
        {
            private bool _disposed;
            public void Dispose()
            {
                if (!_disposed)
                {
                    _disposed = true;
                    if (_reentryDepth > 0)
                    {
                        _reentryDepth--;
                    }
                }
            }
        }

        public bool IsActive => Config != null && Config.Enabled.Value;

        public PackLoadReport ReloadAll(bool refreshCurrentScene)
        {
            Store.StrictPlaceholderValidation = Config.StrictPlaceholderValidation.Value;
            Store.RecordUntranslatedSamples = Config.RecordUntranslated.Value;
            ExceptionLogLimiter.Clear();
            Patches.I2PatchHelper.ResetBootstrapState();

            PackLoadReport report = Store.LoadFromDirectory(TranslationsDir);
            Logger.LogInfo(
                $"[LilysWorldCN] Loaded {report.LoadedFiles.Count} translation file(s): " +
                $"I2={report.I2TermCount}, Yarn={report.YarnLineCount}, ScenePaths={report.ScenePathCount}, " +
                $"Components={report.ComponentEntryCount}, Exact={report.ExactTextCount}, Patterns={report.PatternCount}, " +
                $"Protected={report.ProtectedTextCount}/{report.ProtectedPathCount}.");

            for (int i = 0; i < report.Warnings.Count; i++)
            {
                Logger.LogWarning($"[LilysWorldCN] Pack warning: {report.Warnings[i]}");
            }
            for (int i = 0; i < report.Errors.Count; i++)
            {
                Logger.LogError($"[LilysWorldCN] Pack error: {report.Errors[i]}");
            }

            Fonts.InitializeOrReload(Store);
            Textures.Reload(Store);

            if (refreshCurrentScene)
            {
                SceneRefreshStats stats = RefreshActiveScene();
                string activeSceneName = SceneManager.GetActiveScene().name;
                if (string.IsNullOrEmpty(activeSceneName))
                {
                    activeSceneName = "<unnamed>";
                }

                Logger.LogInfo(
                    $"[LilysWorldCN] Scene '{activeSceneName}' refreshed (reload): " +
                    $"TMP={stats.TranslatedTmp}, LegacyUI={stats.TranslatedLegacyUi}, Textures={stats.ReplacedTextures}.");
            }

            return report;
        }

        public SceneRefreshStats RefreshActiveScene()
        {
            if (!IsActive)
            {
                return default;
            }

            if (!_sceneRefreshGate.TryEnter(out ReentryGate.Scope refreshScope))
            {
                return default;
            }

            try
            {
                try
                {
                    Patches.I2PatchHelper.FixI2ChineseLanguageMetadataAndEnsureChinese(this, fromInitPostfix: false);
                }
                catch (Exception ex)
                {
                    LogPatchException("RefreshActiveScene.I2", ex);
                }

                try
                {
                    Fonts.AttachFallbacksToGlobalAndAllLoadedFonts(Store);
                }
                catch (Exception ex)
                {
                    LogPatchException("RefreshActiveScene.Fonts", ex);
                }

                try
                {
                    Patches.SubtitlePatchHelper.RefreshAllLiveMediaPlayers(this);
                }
                catch (Exception ex)
                {
                    LogPatchException("RefreshActiveScene.MediaPlayers", ex);
                }

                int translatedTmp = 0;
                int translatedLegacy = 0;

                using (EnterMutationScope())
                {
                    // 扫描全部激活与非激活 TMP_Text（仅限真实场景对象，避免改动尚未实例化的 Prefab 资产）
                    try
                    {
                        TMP_Text[] allTmps = Resources.FindObjectsOfTypeAll<TMP_Text>();
                        for (int i = 0; i < allTmps.Length; i++)
                        {
                            TMP_Text tmp = allTmps[i];
                            if (tmp == null || !IsSceneObject(tmp.gameObject))
                            {
                                continue;
                            }

                            try
                            {
                                Fonts.EnsureFontForTmpText(tmp, Store);
                                if (Patches.TextPatchHelper.ShouldSkipManagedTmp(tmp))
                                {
                                    continue;
                                }

                                string current = tmp.text;
                                if (string.IsNullOrEmpty(current))
                                {
                                    continue;
                                }

                                string scene = UnityHierarchyHelper.GetSceneName(tmp);
                                string path = UnityHierarchyHelper.GetHierarchyPath(tmp.transform);
                                if (Store.TryTranslateSceneText(scene, path, current, out string translated) &&
                                    !string.Equals(translated, current, StringComparison.Ordinal))
                                {
                                    tmp.text = translated;
                                    translatedTmp++;
                                }
                            }
                            catch (Exception ex)
                            {
                                LogPatchException("RefreshActiveScene.TmpItem", ex);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        LogPatchException("RefreshActiveScene.TmpScan", ex);
                    }

                    // 扫描旧版 UnityEngine.UI.Text
                    try
                    {
                        Text[] allUiTexts = Resources.FindObjectsOfTypeAll<Text>();
                        for (int i = 0; i < allUiTexts.Length; i++)
                        {
                            Text uiText = allUiTexts[i];
                            if (uiText == null || !IsSceneObject(uiText.gameObject))
                            {
                                continue;
                            }

                            try
                            {
                                if (UnityHierarchyHelper.IsInputFieldDisplayText(uiText))
                                {
                                    continue;
                                }

                                string current = uiText.text;
                                if (string.IsNullOrEmpty(current))
                                {
                                    continue;
                                }

                                string scene = UnityHierarchyHelper.GetSceneName(uiText);
                                string path = UnityHierarchyHelper.GetHierarchyPath(uiText.transform);
                                if (Store.TryTranslateSceneText(scene, path, current, out string translated) &&
                                    !string.Equals(translated, current, StringComparison.Ordinal))
                                {
                                    uiText.text = translated;
                                    Fonts.EnsureLegacyUiTextFont(uiText, translated);
                                    translatedLegacy++;
                                }
                                else
                                {
                                    Fonts.EnsureLegacyUiTextFont(uiText, current);
                                }
                            }
                            catch (Exception ex)
                            {
                                LogPatchException("RefreshActiveScene.LegacyUiItem", ex);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        LogPatchException("RefreshActiveScene.LegacyUiScan", ex);
                    }
                }

                int replacedTextures = 0;
                try
                {
                    replacedTextures = Textures.ReplaceInActiveScene(Store);
                }
                catch (Exception ex)
                {
                    LogPatchException("RefreshActiveScene.Textures", ex);
                }

                return new SceneRefreshStats(translatedTmp, translatedLegacy, replacedTextures);
            }
            finally
            {
                refreshScope.Dispose();
            }
        }

        public string DumpUntranslatedToFile()
        {
            Directory.CreateDirectory(TranslationsDir);
            string outPath = Path.Combine(TranslationsDir, "untranslated_dump.json");
            var samples = Store.GetUntranslatedSamples();
            string json = JsonConvert.SerializeObject(samples, Formatting.Indented);
            File.WriteAllText(outPath, json, new UTF8Encoding(false));
            Logger.LogInfo($"[LilysWorldCN] Dumped {samples.Count} untranslated text sample(s) to '{outPath}'.");
            return outPath;
        }

        public static bool IsSceneObject(GameObject go)
        {
            if (go == null)
            {
                return false;
            }

            return go.scene.IsValid() && go.scene.isLoaded;
        }
    }
}

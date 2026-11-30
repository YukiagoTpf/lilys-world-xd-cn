using System;
using System.Collections;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using LilysWorldCN.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace LilysWorldCN.Plugin
{
    [BepInPlugin(PluginInfo.Guid, PluginInfo.Name, PluginInfo.Version)]
    public sealed class LilysWorldCNPlugin : BaseUnityPlugin
    {
        private static readonly PluginLifecycleGuard LifecycleGuard = new PluginLifecycleGuard();
        private static PluginConfig _sharedConfig;
        private static TranslationRuntime _sharedRuntime;
        private static ManualLogSource _sharedLogger;
        private static Harmony _harmony;
        private static LilysWorldRuntimeDriver _driver;

        internal static PluginConfig SharedConfig => _sharedConfig;
        internal static TranslationRuntime SharedRuntime => _sharedRuntime;
        internal static ManualLogSource SharedLogger => _sharedLogger;

        private void Awake()
        {
            if (!LifecycleGuard.TryBeginInitialization())
            {
                EnsureRuntimeDriver();
                Logger.LogInfo("[LilysWorldCN] Plugin already initialized; keeping active Harmony patches and scene listener.");
                return;
            }

            _sharedLogger = Logger;
            _sharedConfig = new PluginConfig(Config);

            string pluginDir = Path.GetDirectoryName(Info.Location) ?? Paths.PluginPath;
            _sharedRuntime = new TranslationRuntime(pluginDir, _sharedConfig, _sharedLogger);

            if (!_sharedConfig.Enabled.Value)
            {
                LifecycleGuard.CancelInitializationBeforeActivation();
                _sharedLogger.LogInfo("[LilysWorldCN] Plugin disabled by configuration.");
                return;
            }

            _sharedRuntime.ReloadAll(refreshCurrentScene: false);

            _harmony = new Harmony(PluginInfo.Guid);
            ApplyAllPatchesSafely(_harmony, _sharedLogger);
            LifecycleGuard.MarkHarmonyApplied();

            if (LifecycleGuard.TryMarkSceneListenerRegistered())
            {
                SceneManager.sceneLoaded += OnSceneLoadedStatic;
            }

            LilysWorldRuntimeDriver driver = EnsureRuntimeDriver();

            Scene activeScene = SceneManager.GetActiveScene();
            if (activeScene.IsValid() && activeScene.isLoaded && !string.IsNullOrEmpty(activeScene.name))
            {
                SceneRefreshStats initialStats = _sharedRuntime.RefreshActiveScene();
                _sharedLogger.LogInfo(
                    $"[LilysWorldCN] Scene '{activeScene.name}' refreshed (startup): " +
                    $"TMP={initialStats.TranslatedTmp}, LegacyUI={initialStats.TranslatedLegacyUi}, Textures={initialStats.ReplacedTextures}.");
                driver?.ScheduleNextFrameRefresh(activeScene.name);
            }

            _sharedLogger.LogInfo($"[LilysWorldCN] {PluginInfo.Name} v{PluginInfo.Version} initialized.");
        }

        private void OnDestroy()
        {
            // 当 BepInEx.cfg 默认 HideManagerGameObject = false 时，Unity 2022.3 在切场景（如 Kwalee Splash -> Start screen）
            // 会销毁 BepInEx 的 Manager GameObject。此处严禁执行 _harmony?.UnpatchSelf() 或解绑 SceneManager.sceneLoaded，
            // 以确保全部 Harmony 补丁、场景监听、字体回退与贴图替换全程持久生效。
            LifecycleGuard.RecordHostDestroyed();
            _sharedLogger?.LogInfo(
                "[LilysWorldCN] Host plugin GameObject destroyed; Harmony patches and static scene listener remain active.");
        }

        private static void OnSceneLoadedStatic(Scene scene, LoadSceneMode mode)
        {
            if (!LifecycleGuard.ShouldHandleSceneLoaded() || _sharedRuntime == null || !_sharedRuntime.IsActive)
            {
                return;
            }

            try
            {
                string sceneName = string.IsNullOrEmpty(scene.name) ? "<unnamed>" : scene.name;
                SceneRefreshStats stats = _sharedRuntime.RefreshActiveScene();
                _sharedLogger?.LogInfo(
                    $"[LilysWorldCN] Scene '{sceneName}' refreshed: " +
                    $"TMP={stats.TranslatedTmp}, LegacyUI={stats.TranslatedLegacyUi}, Textures={stats.ReplacedTextures}.");

                EnsureRuntimeDriver()?.ScheduleNextFrameRefresh(sceneName);
            }
            catch (Exception ex)
            {
                _sharedRuntime?.LogPatchException(nameof(OnSceneLoadedStatic), ex);
            }
        }

        internal static int IssueDelayedRefreshToken()
        {
            return LifecycleGuard.IssueDelayedRefreshToken();
        }

        internal static bool IsLatestDelayedRefreshToken(int token)
        {
            return LifecycleGuard.IsLatestDelayedRefreshToken(token);
        }

        internal static void ClearDriverReferenceIfSame(LilysWorldRuntimeDriver candidate)
        {
            if (ReferenceEquals(_driver, candidate))
            {
                _driver = null;
            }
        }

        internal static LilysWorldRuntimeDriver EnsureRuntimeDriver()
        {
            if (_driver != null)
            {
                return _driver;
            }

            try
            {
                var go = new GameObject("LilysWorldCN_RuntimeDriver");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.hideFlags = HideFlags.HideAndDontSave;

                var driver = go.AddComponent<LilysWorldRuntimeDriver>();
                driver.hideFlags = HideFlags.HideAndDontSave;
                _driver = driver;
                return _driver;
            }
            catch (Exception ex)
            {
                _sharedLogger?.LogWarning($"[LilysWorldCN] Failed to create persistent runtime driver: {ex.Message}");
                return null;
            }
        }

        private static void ApplyAllPatchesSafely(Harmony harmony, ManualLogSource logger)
        {
            Assembly self = typeof(LilysWorldCNPlugin).Assembly;
            int applied = 0;
            int failed = 0;

            foreach (Type type in self.GetTypes())
            {
                if (type.GetCustomAttribute<HarmonyPatch>() == null)
                {
                    continue;
                }

                try
                {
                    harmony.CreateClassProcessor(type).Patch();
                    applied++;
                }
                catch (Exception ex)
                {
                    failed++;
                    logger.LogError($"[LilysWorldCN] Failed to apply Harmony patch class '{type.FullName}': {ex}");
                }
            }

            logger.LogInfo($"[LilysWorldCN] Harmony patches applied: {applied}, failed: {failed}.");
        }
    }

    /// <summary>
    /// 独立的隐藏常驻驱动组件（DontDestroyOnLoad + HideFlags.HideAndDontSave）。
    /// 负责快捷键检测（F9/F10）与切场景后的下一帧延迟补刷；自身销毁时仅清理自身协程与引用，绝不影响全局 Harmony 补丁。
    /// </summary>
    internal sealed class LilysWorldRuntimeDriver : MonoBehaviour
    {
        private bool _legacyInputUnsupported;
        private Coroutine _delayedRefreshCoroutine;

        internal void ScheduleNextFrameRefresh(string sceneName)
        {
            int token = LilysWorldCNPlugin.IssueDelayedRefreshToken();
            if (_delayedRefreshCoroutine != null)
            {
                StopCoroutine(_delayedRefreshCoroutine);
                _delayedRefreshCoroutine = null;
            }

            _delayedRefreshCoroutine = StartCoroutine(DelayedSceneRefreshCoroutine(sceneName, token));
        }

        private IEnumerator DelayedSceneRefreshCoroutine(string sceneName, int token)
        {
            yield return null;
            _delayedRefreshCoroutine = null;

            if (!LilysWorldCNPlugin.IsLatestDelayedRefreshToken(token))
            {
                yield break;
            }

            TranslationRuntime runtime = LilysWorldCNPlugin.SharedRuntime;
            PluginConfig config = LilysWorldCNPlugin.SharedConfig;
            ManualLogSource logger = LilysWorldCNPlugin.SharedLogger;
            if (runtime == null || !runtime.IsActive)
            {
                yield break;
            }

            try
            {
                SceneRefreshStats stats = runtime.RefreshActiveScene();
                if (stats.HasAnyChange || (config != null && config.DebugLogging.Value))
                {
                    logger?.LogInfo(
                        $"[LilysWorldCN] Scene '{sceneName}' next-frame refresh: " +
                        $"TMP={stats.TranslatedTmp}, LegacyUI={stats.TranslatedLegacyUi}, Textures={stats.ReplacedTextures}.");
                }
            }
            catch (Exception ex)
            {
                runtime.LogPatchException(nameof(DelayedSceneRefreshCoroutine), ex);
            }
        }

        private void Update()
        {
            TranslationRuntime runtime = LilysWorldCNPlugin.SharedRuntime;
            PluginConfig config = LilysWorldCNPlugin.SharedConfig;
            if (runtime == null || config == null)
            {
                return;
            }

            if (IsHotkeyPressed(config.ReloadHotkey.Value, Key.F9))
            {
                LilysWorldCNPlugin.SharedLogger?.LogInfo("[LilysWorldCN] Hot-reloading translation pack, fonts, and textures...");
                runtime.ReloadAll(refreshCurrentScene: true);
            }

            if (IsHotkeyPressed(config.DumpUntranslatedHotkey.Value, Key.F10))
            {
                runtime.DumpUntranslatedToFile();
            }
        }

        private void OnDestroy()
        {
            if (_delayedRefreshCoroutine != null)
            {
                StopCoroutine(_delayedRefreshCoroutine);
                _delayedRefreshCoroutine = null;
            }

            LilysWorldCNPlugin.ClearDriverReferenceIfSame(this);
        }

        /// <summary>
        /// 兼容 Unity 新 Input System 与旧 Legacy Input 的快捷键检测，避免在仅启用新 Input System 的场景中抛 InvalidOperationException。
        /// </summary>
        private bool IsHotkeyPressed(KeyboardShortcut shortcut, Key fallbackNewInputKey)
        {
            if (!_legacyInputUnsupported)
            {
                try
                {
                    if (shortcut.IsDown())
                    {
                        return true;
                    }
                }
                catch (InvalidOperationException)
                {
                    _legacyInputUnsupported = true;
                }
                catch
                {
                    // 忽略非预期输入异常
                }
            }

            try
            {
                Keyboard kb = Keyboard.current;
                if (kb != null)
                {
                    Key mapped = MapKeyCodeToNewInputKey(shortcut.MainKey, fallbackNewInputKey);
                    if (mapped != Key.None && kb[mapped].wasPressedThisFrame)
                    {
                        return true;
                    }
                }
            }
            catch
            {
                // 新 Input System 不可用时静默跳过
            }

            return false;
        }

        private static Key MapKeyCodeToNewInputKey(KeyCode code, Key fallback)
        {
            switch (code)
            {
                case KeyCode.F1: return Key.F1;
                case KeyCode.F2: return Key.F2;
                case KeyCode.F3: return Key.F3;
                case KeyCode.F4: return Key.F4;
                case KeyCode.F5: return Key.F5;
                case KeyCode.F6: return Key.F6;
                case KeyCode.F7: return Key.F7;
                case KeyCode.F8: return Key.F8;
                case KeyCode.F9: return Key.F9;
                case KeyCode.F10: return Key.F10;
                case KeyCode.F11: return Key.F11;
                case KeyCode.F12: return Key.F12;
                default: return fallback;
            }
        }
    }
}

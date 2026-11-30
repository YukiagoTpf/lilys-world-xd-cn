using System;
using System.Threading;

namespace LilysWorldCN.Core
{
    /// <summary>
    /// 插件生命周期与切场景保活状态守护器（无 Unity 依赖，便于单元测试直接验证）。
    /// 保证即使宿主 BepInEx Manager GameObject 因 HideManagerGameObject=false 被 Unity 切场景销毁，
    /// Harmony 补丁状态与静态场景监听器依然保持激活，绝不触发卸载。
    /// </summary>
    public sealed class PluginLifecycleGuard
    {
        private int _initialized;
        private int _harmonyApplied;
        private int _sceneListenerRegistered;
        private int _hostDestroyedCount;
        private int _delayedRefreshToken;

        public bool IsInitialized => Volatile.Read(ref _initialized) == 1;
        public bool IsHarmonyActive => Volatile.Read(ref _harmonyApplied) == 1;
        public bool IsSceneListenerActive => Volatile.Read(ref _sceneListenerRegistered) == 1;
        public int HostDestroyedCount => Volatile.Read(ref _hostDestroyedCount);

        /// <summary>
        /// 尝试进入一次性初始化流程；同一进程内重复触发 Awake 时返回 false，防止重复打补丁。
        /// </summary>
        public bool TryBeginInitialization()
        {
            return Interlocked.CompareExchange(ref _initialized, 1, 0) == 0;
        }

        /// <summary>
        /// 仅在插件配置显式禁用或初始化失败未完成时回滚初始化状态。
        /// </summary>
        public void CancelInitializationBeforeActivation()
        {
            if (!IsHarmonyActive && !IsSceneListenerActive)
            {
                Interlocked.Exchange(ref _initialized, 0);
            }
        }

        public void MarkHarmonyApplied()
        {
            Interlocked.Exchange(ref _harmonyApplied, 1);
        }

        /// <summary>
        /// 尝试登记静态 SceneManager.sceneLoaded 回调，保证全局仅绑定一次。
        /// </summary>
        public bool TryMarkSceneListenerRegistered()
        {
            return Interlocked.CompareExchange(ref _sceneListenerRegistered, 1, 0) == 0;
        }

        /// <summary>
        /// 记录宿主 BaseUnityPlugin GameObject 被 Unity 销毁的事件。
        /// 严格保持 IsHarmonyActive 与 IsSceneListenerActive 不变，严禁卸载补丁或解绑场景监听。
        /// </summary>
        public void RecordHostDestroyed()
        {
            Interlocked.Increment(ref _hostDestroyedCount);
        }

        public bool ShouldHandleSceneLoaded()
        {
            return IsInitialized && IsSceneListenerActive;
        }

        /// <summary>
        /// 生成单调递增的下一帧延迟刷新令牌，连续切场景时旧协程可据此自动让出。
        /// </summary>
        public int IssueDelayedRefreshToken()
        {
            return Interlocked.Increment(ref _delayedRefreshToken);
        }

        public bool IsLatestDelayedRefreshToken(int token)
        {
            return token > 0 && Volatile.Read(ref _delayedRefreshToken) == token;
        }
    }
}

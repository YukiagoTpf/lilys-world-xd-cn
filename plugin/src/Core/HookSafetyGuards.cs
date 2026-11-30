using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace LilysWorldCN.Core
{
    /// <summary>
    /// 基于每线程深度的零分配重入保护门。
    /// 用于彻底拦截 Harmony Hook 触发的自身递归调用（例如 I2 InitializeIfNeeded <-> CurrentLanguage、
    /// TMP_Text.set_font、贴图替换 Hook、场景刷新等）。
    /// </summary>
    public sealed class ReentryGate
    {
        private readonly ThreadLocal<int> _depth = new ThreadLocal<int>(() => 0);

        public int MaxDepth { get; }

        public ReentryGate(int maxDepth = 1)
        {
            if (maxDepth < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxDepth), "maxDepth must be at least 1.");
            }

            MaxDepth = maxDepth;
        }

        public int CurrentDepth => _depth.Value;
        public bool IsEntered => _depth.Value > 0;
        public bool IsAtCapacity => _depth.Value >= MaxDepth;

        public bool TryEnter(out Scope scope)
        {
            int cur = _depth.Value;
            if (cur >= MaxDepth)
            {
                scope = default;
                return false;
            }

            _depth.Value = cur + 1;
            scope = new Scope(this);
            return true;
        }

        private void Exit()
        {
            int cur = _depth.Value;
            if (cur > 0)
            {
                _depth.Value = cur - 1;
            }
        }

        public struct Scope : IDisposable
        {
            private ReentryGate _owner;

            internal Scope(ReentryGate owner)
            {
                _owner = owner;
            }

            public void Dispose()
            {
                ReentryGate owner = _owner;
                if (owner != null)
                {
                    _owner = null;
                    owner.Exit();
                }
            }
        }
    }

    /// <summary>
    /// 带键循环检测与最大嵌套深度限制的每线程重入保护器。
    /// 允许不同 Term 的受控嵌套查询（如参数本地化 TermA -> TermB），但 100% 拦截自循环（TermA -> TermA）、
    /// 互循环（TermA -> TermB -> TermA）以及超过深度上限的递归。
    /// </summary>
    public sealed class TermCycleReentryGate
    {
        private sealed class ThreadState
        {
            public readonly HashSet<string> ActiveKeys = new HashSet<string>(StringComparer.Ordinal);
            public int Depth;
        }

        private readonly ThreadLocal<ThreadState> _state = new ThreadLocal<ThreadState>(() => new ThreadState());

        public int MaxDepth { get; }

        public TermCycleReentryGate(int maxDepth = 4)
        {
            if (maxDepth < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxDepth), "maxDepth must be at least 1.");
            }

            MaxDepth = maxDepth;
        }

        public int CurrentDepth => _state.Value.Depth;

        public bool TryEnter(string key, out Scope scope)
        {
            ThreadState st = _state.Value;
            if (st.Depth >= MaxDepth)
            {
                scope = default;
                return false;
            }

            bool trackedKey = !string.IsNullOrEmpty(key);
            if (trackedKey && !st.ActiveKeys.Add(key))
            {
                scope = default;
                return false;
            }

            st.Depth++;
            scope = new Scope(this, trackedKey ? key : null);
            return true;
        }

        private void Exit(string key)
        {
            ThreadState st = _state.Value;
            if (st.Depth > 0)
            {
                st.Depth--;
            }

            if (key != null)
            {
                st.ActiveKeys.Remove(key);
            }
        }

        public struct Scope : IDisposable
        {
            private TermCycleReentryGate _owner;
            private string _key;

            internal Scope(TermCycleReentryGate owner, string key)
            {
                _owner = owner;
                _key = key;
            }

            public void Dispose()
            {
                TermCycleReentryGate owner = _owner;
                if (owner != null)
                {
                    string key = _key;
                    _owner = null;
                    _key = null;
                    owner.Exit(key);
                }
            }
        }
    }

    /// <summary>
    /// I2.Loc 初始化与中文自动切换状态机：
    /// 1. 严格非重入保护，阻断 InitializeIfNeeded Postfix -> HasLanguage/CurrentLanguage -> InitializeIfNeeded 无限递归；
    /// 2. 仅在 I2 Sources 与 mCurrentLanguage 实际就绪后执行一次性引导，随后 InitializeIfNeeded Postfix O(1) 短路返回，
    ///    避免热路径重复扫描全场景字体资产。
    /// </summary>
    public sealed class I2BootstrapState
    {
        private readonly ReentryGate _gate = new ReentryGate(maxDepth: 1);
        private volatile bool _languageCodeFixed;
        private volatile bool _fontsAttachedAfterInit;
        private volatile bool _initialBootstrapCompleted;

        public bool IsInProgress => _gate.IsEntered;
        public bool IsLanguageCodeFixed => _languageCodeFixed;
        public bool IsFontsAttachedAfterInit => _fontsAttachedAfterInit;
        public bool IsInitialBootstrapCompleted => _initialBootstrapCompleted;

        public bool ShouldSkipInitPostfix()
        {
            return _gate.IsEntered || _initialBootstrapCompleted;
        }

        public void MarkLanguageCodeFixed()
        {
            _languageCodeFixed = true;
        }

        public void MarkFontsAttachedAfterInit()
        {
            _fontsAttachedAfterInit = true;
        }

        public void MarkInitialBootstrapCompleted()
        {
            _initialBootstrapCompleted = true;
        }

        public void ResetForReload()
        {
            _fontsAttachedAfterInit = false;
            _initialBootstrapCompleted = false;
        }

        /// <summary>
        /// 在严格单线程非重入保护下执行 I2 状态规范化。
        /// 若当前已在执行中，或来自 InitializeIfNeeded Postfix 但 I2 尚未加载任何语言源，则立即安全返回 false。
        /// </summary>
        public bool TryRunProtected(bool fromInitPostfix, bool hasLoadedSources, bool hasCurrentLanguage, Action action)
        {
            if (action == null)
            {
                return false;
            }

            if (fromInitPostfix && (_initialBootstrapCompleted || !hasLoadedSources || !hasCurrentLanguage))
            {
                return false;
            }

            if (!_gate.TryEnter(out ReentryGate.Scope scope))
            {
                return false;
            }

            try
            {
                action();
                return true;
            }
            finally
            {
                scope.Dispose();
            }
        }
    }

    /// <summary>
    /// TMP 字体回退图有向无环图（DAG）保护器：
    /// 彻底杜绝直接自引用（fontA -> fontA）与多跳环引用（fontA -> fontB -> fontA），
    /// 并可清理已有列表中的 null、重复项与环边。
    /// </summary>
    public static class FontFallbackGraphGuard
    {
        private sealed class ReferenceComparer<T> : IEqualityComparer<T> where T : class
        {
            public static readonly ReferenceComparer<T> Instance = new ReferenceComparer<T>();
            public bool Equals(T x, T y) => ReferenceEquals(x, y);
            public int GetHashCode(T obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }

        /// <summary>
        /// 判定若将 candidate 挂入 owner 的 fallback 列表，是否会形成自引用或环引用。
        /// </summary>
        public static bool WouldCreateCycle<T>(
            T owner,
            T candidate,
            Func<T, IEnumerable<T>> getFallbacks,
            IEqualityComparer<T> comparer = null) where T : class
        {
            if (owner == null || candidate == null)
            {
                return true;
            }

            IEqualityComparer<T> cmp = comparer ?? ReferenceComparer<T>.Instance;
            if (cmp.Equals(owner, candidate))
            {
                return true;
            }

            if (getFallbacks == null)
            {
                return false;
            }

            var visited = new HashSet<T>(cmp) { candidate };
            var queue = new Queue<T>();
            queue.Enqueue(candidate);

            while (queue.Count > 0)
            {
                T current = queue.Dequeue();
                IEnumerable<T> children = getFallbacks(current);
                if (children == null)
                {
                    continue;
                }

                foreach (T next in children)
                {
                    if (next == null)
                    {
                        continue;
                    }

                    if (cmp.Equals(next, owner))
                    {
                        return true;
                    }

                    if (visited.Add(next))
                    {
                        queue.Enqueue(next);
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// 安全向 owner 的 fallback 列表插入 candidate（去重、禁空、禁自引用、禁成环）。
        /// </summary>
        public static bool TryInsertSafe<T>(
            T owner,
            IList<T> list,
            T candidate,
            int index,
            Func<T, IEnumerable<T>> getFallbacks,
            IEqualityComparer<T> comparer = null) where T : class
        {
            if (list == null || candidate == null)
            {
                return false;
            }

            IEqualityComparer<T> cmp = comparer ?? ReferenceComparer<T>.Instance;
            if (owner != null && WouldCreateCycle(owner, candidate, getFallbacks, cmp))
            {
                return false;
            }

            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && cmp.Equals(list[i], candidate))
                {
                    return false;
                }
            }

            int clamped = Math.Max(0, Math.Min(index, list.Count));
            list.Insert(clamped, candidate);
            return true;
        }

        /// <summary>
        /// 清理 fallback 列表中的 null、重复项、自引用与任何会回指 owner 的环边。
        /// </summary>
        public static int SanitizeFallbackList<T>(
            T owner,
            IList<T> list,
            Func<T, IEnumerable<T>> getFallbacks,
            IEqualityComparer<T> comparer = null) where T : class
        {
            if (list == null || list.Count == 0)
            {
                return 0;
            }

            IEqualityComparer<T> cmp = comparer ?? ReferenceComparer<T>.Instance;
            var seen = new HashSet<T>(cmp);
            int removed = 0;

            for (int i = list.Count - 1; i >= 0; i--)
            {
                T item = list[i];
                bool invalid = item == null ||
                               !seen.Add(item) ||
                               (owner != null && WouldCreateCycle(owner, item, getFallbacks, cmp));
                if (invalid)
                {
                    list.RemoveAt(i);
                    removed++;
                }
            }

            return removed;
        }
    }

    /// <summary>
    /// Harmony Hook 异常日志限流器：避免热路径（如 set_text / Update）偶发异常刷爆日志与拖垮帧率。
    /// </summary>
    public sealed class PatchExceptionRateLimiter
    {
        private sealed class Counter
        {
            public int TotalCount;
            public int SuppressedSinceLastLog;
        }

        private readonly ConcurrentDictionary<string, Counter> _counters =
            new ConcurrentDictionary<string, Counter>(StringComparer.Ordinal);

        public int InitialBurstLimit { get; }
        public int PeriodicSampleInterval { get; }

        public PatchExceptionRateLimiter(int initialBurstLimit = 3, int periodicSampleInterval = 100)
        {
            InitialBurstLimit = Math.Max(1, initialBurstLimit);
            PeriodicSampleInterval = Math.Max(1, periodicSampleInterval);
        }

        public bool ShouldLog(string patchKey, out int totalCount, out int suppressedCount)
        {
            string key = string.IsNullOrEmpty(patchKey) ? "<unknown>" : patchKey;
            Counter counter = _counters.GetOrAdd(key, _ => new Counter());

            lock (counter)
            {
                counter.TotalCount++;
                totalCount = counter.TotalCount;

                if (counter.TotalCount <= InitialBurstLimit)
                {
                    suppressedCount = 0;
                    return true;
                }

                if ((counter.TotalCount - InitialBurstLimit) % PeriodicSampleInterval == 0)
                {
                    suppressedCount = counter.SuppressedSinceLastLog;
                    counter.SuppressedSinceLastLog = 0;
                    return true;
                }

                counter.SuppressedSinceLastLog++;
                suppressedCount = 0;
                return false;
            }
        }

        public void Clear()
        {
            _counters.Clear();
        }
    }

    /// <summary>
    /// 通用 TMP 托管组件跳过判定纯逻辑守卫：
    /// 仅跳过 InputField 用户输入正文，以及处于激活启用态的 RadiantPathSystemAwareness.displayText 本身，
    /// 防止误跳过其子树下的静态文本（如 PopUpCanvas/IsThisYouText）或禁用态 RPSA（如 ScaryPopUpCanvas (1)）。
    /// </summary>
    public static class ManagedTmpSkipGuard
    {
        public static bool ShouldSkip(
            bool isInputFieldDisplayText,
            bool hasRpsaParent,
            bool isRpsaActiveAndEnabled,
            object rpsaDisplayText,
            object targetTmp)
        {
            if (targetTmp == null || isInputFieldDisplayText)
            {
                return true;
            }

            return hasRpsaParent &&
                   isRpsaActiveAndEnabled &&
                   ReferenceEquals(rpsaDisplayText, targetTmp);
        }
    }
}

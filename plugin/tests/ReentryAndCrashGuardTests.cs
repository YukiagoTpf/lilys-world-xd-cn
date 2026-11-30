using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using LilysWorldCN.Core;
using Xunit;

namespace LilysWorldCN.Tests
{
    /// <summary>
    /// 验证崩溃根治相关的重入保护、I2 初始化状态机、TMP 字体回退图环检测与限流异常日志。
    /// </summary>
    public sealed class ReentryAndCrashGuardTests
    {
        private sealed class FakeFontNode
        {
            public string Name { get; }
            public List<FakeFontNode> Fallbacks { get; } = new List<FakeFontNode>();

            public FakeFontNode(string name)
            {
                Name = name;
            }
        }

        [Fact]
        public void ReentryGate_BlocksNestedReentryAndReleasesAfterException()
        {
            var gate = new ReentryGate(maxDepth: 1);
            Assert.False(gate.IsEntered);
            Assert.Equal(0, gate.CurrentDepth);

            Assert.True(gate.TryEnter(out ReentryGate.Scope outer));
            try
            {
                Assert.True(gate.IsEntered);
                Assert.Equal(1, gate.CurrentDepth);
                Assert.False(gate.TryEnter(out ReentryGate.Scope nested));
                nested.Dispose();
                Assert.Equal(1, gate.CurrentDepth);
            }
            finally
            {
                outer.Dispose();
            }

            Assert.False(gate.IsEntered);
            Assert.Equal(0, gate.CurrentDepth);

            // 异常路径下也能正确释放，不造成永久锁死
            Assert.Throws<InvalidOperationException>((Action)(() =>
            {
                Assert.True(gate.TryEnter(out ReentryGate.Scope throwingScope));
                using (throwingScope)
                {
                    Assert.True(gate.IsEntered);
                    throw new InvalidOperationException("simulated hook failure");
                }
            }));

            Assert.False(gate.IsEntered);
            Assert.True(gate.TryEnter(out ReentryGate.Scope afterRecovery));
            afterRecovery.Dispose();
        }

        [Fact]
        public void I2BootstrapState_PreventsInitializeIfNeededInfiniteRecursion()
        {
            var state = new I2BootstrapState();
            int normalizationCalls = 0;
            int initPostfixCalls = 0;
            int maxObservedDepth = 0;
            int activeDepth = 0;

            void SimulateInitializeIfNeededPostfix()
            {
                initPostfixCalls++;
                if (state.ShouldSkipInitPostfix())
                {
                    return;
                }

                state.TryRunProtected(
                    fromInitPostfix: true,
                    hasLoadedSources: true,
                    hasCurrentLanguage: true,
                    action: () =>
                    {
                        activeDepth++;
                        if (activeDepth > maxObservedDepth)
                        {
                            maxObservedDepth = activeDepth;
                        }

                        try
                        {
                            normalizationCalls++;
                            state.MarkLanguageCodeFixed();
                            state.MarkFontsAttachedAfterInit();

                            // 模拟原崩溃链路：调用 CurrentLanguage getter/setter -> 再次进入 InitializeIfNeeded() -> 触发 Postfix
                            SimulateInitializeIfNeededPostfix();
                            SimulateInitializeIfNeededPostfix();

                            state.MarkInitialBootstrapCompleted();
                        }
                        finally
                        {
                            activeDepth--;
                        }
                    });
            }

            // 模拟 Start screen 首次触发 InitializeIfNeeded
            SimulateInitializeIfNeededPostfix();

            Assert.Equal(1, normalizationCalls);
            Assert.Equal(1, maxObservedDepth);
            Assert.Equal(3, initPostfixCalls);
            Assert.True(state.IsInitialBootstrapCompleted);
            Assert.True(state.ShouldSkipInitPostfix());

            // 后续数千次热路径调用 InitializeIfNeeded（来自 TryGetTranslation/CurrentLanguage）必须 O(1) 跳过
            for (int i = 0; i < 1000; i++)
            {
                SimulateInitializeIfNeededPostfix();
            }

            Assert.Equal(1, normalizationCalls);
            Assert.False(state.IsInProgress);
        }

        [Fact]
        public void I2BootstrapState_WaitsUntilSourcesAndLanguageReadyThenCompletesOnce()
        {
            var state = new I2BootstrapState();
            int executed = 0;

            // 模拟 Kwalee Splash 阶段：Sources 尚未加载，Postfix 不应过早标记完成
            bool ranEarly = state.TryRunProtected(
                fromInitPostfix: true,
                hasLoadedSources: false,
                hasCurrentLanguage: false,
                action: () => executed++);
            Assert.False(ranEarly);
            Assert.Equal(0, executed);
            Assert.False(state.IsInitialBootstrapCompleted);
            Assert.False(state.ShouldSkipInitPostfix());

            // 模拟 Start screen 阶段：I2 首次加载完成后允许执行一次并锁定幂等状态
            bool ranOnStartScreen = state.TryRunProtected(
                fromInitPostfix: true,
                hasLoadedSources: true,
                hasCurrentLanguage: true,
                action: () =>
                {
                    executed++;
                    state.MarkLanguageCodeFixed();
                    state.MarkFontsAttachedAfterInit();
                    state.MarkInitialBootstrapCompleted();
                });

            Assert.True(ranOnStartScreen);
            Assert.Equal(1, executed);
            Assert.True(state.ShouldSkipInitPostfix());

            // 模拟 F9 热重载后允许显式重置并重新引导
            state.ResetForReload();
            Assert.False(state.ShouldSkipInitPostfix());
            bool ranAfterReload = state.TryRunProtected(
                fromInitPostfix: false,
                hasLoadedSources: true,
                hasCurrentLanguage: true,
                action: () =>
                {
                    executed++;
                    state.MarkInitialBootstrapCompleted();
                });
            Assert.True(ranAfterReload);
            Assert.Equal(2, executed);
        }

        [Fact]
        public void TermCycleReentryGate_BlocksSelfAndMutualCyclesWhileAllowingDistinctNestedTerms()
        {
            var gate = new TermCycleReentryGate(maxDepth: 4);

            Assert.True(gate.TryEnter("TermA", out TermCycleReentryGate.Scope scopeA));
            using (scopeA)
            {
                // 直接自循环 TermA -> TermA 必须被阻断
                Assert.False(gate.TryEnter("TermA", out _));

                // 不同 Term 的参数嵌套查询 TermA -> TermB 允许通过
                Assert.True(gate.TryEnter("TermB", out TermCycleReentryGate.Scope scopeB));
                using (scopeB)
                {
                    // 互循环 TermA -> TermB -> TermA 必须被阻断
                    Assert.False(gate.TryEnter("TermA", out _));
                    Assert.False(gate.TryEnter("TermB", out _));

                    Assert.True(gate.TryEnter("TermC", out TermCycleReentryGate.Scope scopeC));
                    using (scopeC)
                    {
                        Assert.True(gate.TryEnter("TermD", out TermCycleReentryGate.Scope scopeD));
                        using (scopeD)
                        {
                            // 超过 MaxDepth=4 必须被阻断
                            Assert.False(gate.TryEnter("TermE", out _));
                        }
                    }
                }
            }

            Assert.Equal(0, gate.CurrentDepth);
            // 退出作用域后可正常再次进入 TermA
            Assert.True(gate.TryEnter("TermA", out TermCycleReentryGate.Scope again));
            again.Dispose();
        }

        [Fact]
        public void FontFallbackGraphGuard_BlocksSelfReferenceMultiHopCyclesAndAllowsDagDiamonds()
        {
            var fontA = new FakeFontNode("GameFontA");
            var fontB = new FakeFontNode("BuiltinNotoSDF");
            var fontC = new FakeFontNode("DynamicNotoSDF");
            var fontD = new FakeFontNode("ExternalStyleFont");

            static IEnumerable<FakeFontNode> GetChildren(FakeFontNode n) => n?.Fallbacks;

            // 1. 直接自引用：fontA -> fontA 必须拒绝
            Assert.True(FontFallbackGraphGuard.WouldCreateCycle(fontA, fontA, GetChildren));
            Assert.False(FontFallbackGraphGuard.TryInsertSafe(fontA, fontA.Fallbacks, fontA, 0, GetChildren));
            Assert.Empty(fontA.Fallbacks);

            // 2. 构建合法链：fontA -> fontB -> fontC（模拟 游戏字体 -> 内置NotoSDF -> 动态主NotoSDF）
            Assert.True(FontFallbackGraphGuard.TryInsertSafe(fontB, fontB.Fallbacks, fontC, 0, GetChildren));
            Assert.True(FontFallbackGraphGuard.TryInsertSafe(fontA, fontA.Fallbacks, fontB, 0, GetChildren));

            // 3. 2 跳环引用：fontC -> fontB 必须拒绝
            Assert.True(FontFallbackGraphGuard.WouldCreateCycle(fontC, fontB, GetChildren));
            Assert.False(FontFallbackGraphGuard.TryInsertSafe(fontC, fontC.Fallbacks, fontB, 0, GetChildren));

            // 4. 3 跳环引用：fontC -> fontA 必须拒绝
            Assert.True(FontFallbackGraphGuard.WouldCreateCycle(fontC, fontA, GetChildren));
            Assert.False(FontFallbackGraphGuard.TryInsertSafe(fontC, fontC.Fallbacks, fontA, 0, GetChildren));

            // 5. 菱形有向无环图（DAG）必须允许：fontA -> fontD -> fontC，同时 fontA -> fontB -> fontC
            Assert.True(FontFallbackGraphGuard.TryInsertSafe(fontD, fontD.Fallbacks, fontC, 0, GetChildren));
            Assert.True(FontFallbackGraphGuard.TryInsertSafe(fontA, fontA.Fallbacks, fontD, 0, GetChildren));
            Assert.Equal(2, fontA.Fallbacks.Count);
            Assert.Same(fontD, fontA.Fallbacks[0]);
            Assert.Same(fontB, fontA.Fallbacks[1]);

            // 6. 重复插入必须被静默去重
            Assert.False(FontFallbackGraphGuard.TryInsertSafe(fontA, fontA.Fallbacks, fontB, 0, GetChildren));
            Assert.Equal(2, fontA.Fallbacks.Count);

            // 7. SanitizeFallbackList 必须清理历史脏数据（null、重复项、自引用、已有环边）
            fontC.Fallbacks.Add(null);
            fontC.Fallbacks.Add(fontC); // 自引用
            fontC.Fallbacks.Add(fontA); // 形成 fontC -> fontA -> fontB -> fontC 环
            fontC.Fallbacks.Add(fontA); // 重复环边
            int removed = FontFallbackGraphGuard.SanitizeFallbackList(fontC, fontC.Fallbacks, GetChildren);
            Assert.Equal(4, removed);
            Assert.Empty(fontC.Fallbacks);
        }

        [Fact]
        public void PatchExceptionRateLimiter_ThrottlesRepeatedHotPathErrors()
        {
            var limiter = new PatchExceptionRateLimiter(initialBurstLimit: 2, periodicSampleInterval: 5);

            Assert.True(limiter.ShouldLog("HotPatch", out int t1, out int s1));
            Assert.Equal(1, t1);
            Assert.Equal(0, s1);

            Assert.True(limiter.ShouldLog("HotPatch", out int t2, out int s2));
            Assert.Equal(2, t2);
            Assert.Equal(0, s2);

            // 第 3~6 次被限流静默
            for (int i = 3; i <= 6; i++)
            {
                Assert.False(limiter.ShouldLog("HotPatch", out int ti, out _));
                Assert.Equal(i, ti);
            }

            // 第 7 次（2 + 5）触发周期采样并汇报抑制数 4
            Assert.True(limiter.ShouldLog("HotPatch", out int t7, out int s7));
            Assert.Equal(7, t7);
            Assert.Equal(4, s7);
        }

        [Fact]
        public void CompiledPluginDll_I2PatchDoesNotCallCurrentLanguageGetterDirectly()
        {
            string baseDir = AppContext.BaseDirectory;
            string pluginRoot = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", ".."));
            string releaseDll = Path.Combine(pluginRoot, "bin", "Release", "LilysWorldCN.dll");
            string debugDll = Path.Combine(pluginRoot, "bin", "Debug", "LilysWorldCN.dll");
            string pluginDll = (File.Exists(releaseDll) && File.Exists(debugDll))
                ? (File.GetLastWriteTimeUtc(releaseDll) >= File.GetLastWriteTimeUtc(debugDll) ? releaseDll : debugDll)
                : (File.Exists(releaseDll) ? releaseDll : debugDll);

            Assert.True(File.Exists(pluginDll), $"Built plugin DLL not found: {pluginDll}");

            // 直接检查 PE MemberRef 表：确认插件不再直接调用 I2.Loc.LocalizationManager::get_CurrentLanguage()
            // （该函数 IL_0000 会无条件回调 InitializeIfNeeded()，曾直接触发 2470 层无限递归栈溢出）
            using FileStream fs = File.OpenRead(pluginDll);
            using var peReader = new PEReader(fs);
            MetadataReader mdReader = peReader.GetMetadataReader();

            bool foundCurrentLanguageGetter = false;
            foreach (MemberReferenceHandle handle in mdReader.MemberReferences)
            {
                MemberReference mr = mdReader.GetMemberReference(handle);
                string memberName = mdReader.GetString(mr.Name);
                if (string.Equals(memberName, "get_CurrentLanguage", StringComparison.Ordinal))
                {
                    foundCurrentLanguageGetter = true;
                    break;
                }
            }

            Assert.False(
                foundCurrentLanguageGetter,
                "Compiled LilysWorldCN.dll must NOT call LocalizationManager.get_CurrentLanguage() directly; read mCurrentLanguage safely under I2BootstrapState.");
        }

        [Fact]
        public void ManagedTmpSkipGuard_OnlySkipsActiveEnabledRpsaDisplayText()
        {
            var rpsaDisplayTmp = new object();
            var siblingStaticTmp = new object();

            // 1. null 与 InputField 用户输入正文始终跳过
            Assert.True(ManagedTmpSkipGuard.ShouldSkip(
                isInputFieldDisplayText: false,
                hasRpsaParent: false,
                isRpsaActiveAndEnabled: false,
                rpsaDisplayText: null,
                targetTmp: null));

            Assert.True(ManagedTmpSkipGuard.ShouldSkip(
                isInputFieldDisplayText: true,
                hasRpsaParent: false,
                isRpsaActiveAndEnabled: false,
                rpsaDisplayText: null,
                targetTmp: siblingStaticTmp));

            // 2. 激活启用态 RPSA 且正是其 displayText -> 跳过保护
            Assert.True(ManagedTmpSkipGuard.ShouldSkip(
                isInputFieldDisplayText: false,
                hasRpsaParent: true,
                isRpsaActiveAndEnabled: true,
                rpsaDisplayText: rpsaDisplayTmp,
                targetTmp: rpsaDisplayTmp));

            // 3. 激活启用态 RPSA 子树下的其它静态标签（如 PopUpCanvas/IsThisYouText "see you soon :)"）-> 绝不误跳过
            Assert.False(ManagedTmpSkipGuard.ShouldSkip(
                isInputFieldDisplayText: false,
                hasRpsaParent: true,
                isRpsaActiveAndEnabled: true,
                rpsaDisplayText: rpsaDisplayTmp,
                targetTmp: siblingStaticTmp));

            // 4. 禁用态 RPSA（如 ScaryPopUpCanvas (1) "THIS IS THE RADIANT PATH"）即使就是 displayText -> 绝不误跳过
            Assert.False(ManagedTmpSkipGuard.ShouldSkip(
                isInputFieldDisplayText: false,
                hasRpsaParent: true,
                isRpsaActiveAndEnabled: false,
                rpsaDisplayText: rpsaDisplayTmp,
                targetTmp: rpsaDisplayTmp));

            // 5. 普通场景 TMP（无 RPSA 祖先）-> 正常翻译
            Assert.False(ManagedTmpSkipGuard.ShouldSkip(
                isInputFieldDisplayText: false,
                hasRpsaParent: false,
                isRpsaActiveAndEnabled: false,
                rpsaDisplayText: null,
                targetTmp: siblingStaticTmp));
        }

        [Fact]
        public void CompiledPluginDll_ShouldSkipManagedTmpChecksRpsaActiveAndDisplayText()
        {
            string baseDir = AppContext.BaseDirectory;
            string pluginRoot = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", ".."));
            string releaseDll = Path.Combine(pluginRoot, "bin", "Release", "LilysWorldCN.dll");
            string debugDll = Path.Combine(pluginRoot, "bin", "Debug", "LilysWorldCN.dll");
            string pluginDll = (File.Exists(releaseDll) && File.Exists(debugDll))
                ? (File.GetLastWriteTimeUtc(releaseDll) >= File.GetLastWriteTimeUtc(debugDll) ? releaseDll : debugDll)
                : (File.Exists(releaseDll) ? releaseDll : debugDll);

            Assert.True(File.Exists(pluginDll), $"Built plugin DLL not found: {pluginDll}");

            // 检查编译产物 MemberRef：确认插件对 RPSA 使用了 Behaviour.get_isActiveAndEnabled 与 RadiantPathSystemAwareness.displayText
            using FileStream fs = File.OpenRead(pluginDll);
            using var peReader = new PEReader(fs);
            MetadataReader mdReader = peReader.GetMetadataReader();

            bool refsIsActiveAndEnabled = false;
            bool refsDisplayText = false;
            foreach (MemberReferenceHandle handle in mdReader.MemberReferences)
            {
                MemberReference mr = mdReader.GetMemberReference(handle);
                string memberName = mdReader.GetString(mr.Name);
                if (string.Equals(memberName, "get_isActiveAndEnabled", StringComparison.Ordinal))
                {
                    refsIsActiveAndEnabled = true;
                }
                else if (string.Equals(memberName, "displayText", StringComparison.Ordinal))
                {
                    refsDisplayText = true;
                }
            }

            Assert.True(refsIsActiveAndEnabled, "Compiled LilysWorldCN.dll must check Behaviour.isActiveAndEnabled for RPSA (RB-03).");
            Assert.True(refsDisplayText, "Compiled LilysWorldCN.dll must check RadiantPathSystemAwareness.displayText (RB-03).");
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using LilysWorldCN.Core;
using Xunit;

namespace LilysWorldCN.Tests
{
    /// <summary>
    /// 验证插件切场景生命周期保活机制：
    /// 1. PluginLifecycleGuard 在宿主对象被 Unity 销毁（HideManagerGameObject=false）后仍保持 Harmony 与场景监听激活；
    /// 2. 编译产出的 LilysWorldCN.dll 中 LilysWorldCNPlugin 使用静态状态与静态场景加载处理器、
    ///    拥有独立隐藏驱动组件 LilysWorldRuntimeDriver，且 OnDestroy 严禁调用 UnpatchSelf / UnpatchAll / remove_sceneLoaded。
    /// </summary>
    public sealed class PluginLifecycleTests
    {
        private const string DefaultManagedDir =
            @"E:\SteamLibrary\steamapps\common\lily's world XD\lily's world XD_Data\Managed";

        [Fact]
        public void HostDestroyed_KeepsHarmonyAndSceneListenerActive()
        {
            var guard = new PluginLifecycleGuard();

            Assert.True(guard.TryBeginInitialization());
            Assert.False(guard.TryBeginInitialization());

            guard.MarkHarmonyApplied();
            Assert.True(guard.TryMarkSceneListenerRegistered());
            Assert.False(guard.TryMarkSceneListenerRegistered());

            Assert.True(guard.IsInitialized);
            Assert.True(guard.IsHarmonyActive);
            Assert.True(guard.IsSceneListenerActive);
            Assert.True(guard.ShouldHandleSceneLoaded());

            // 模拟 Unity 切场景销毁 BepInEx Manager GameObject 触发 OnDestroy
            guard.RecordHostDestroyed();
            Assert.Equal(1, guard.HostDestroyedCount);
            Assert.True(guard.IsInitialized);
            Assert.True(guard.IsHarmonyActive);
            Assert.True(guard.IsSceneListenerActive);
            Assert.True(guard.ShouldHandleSceneLoaded());

            // 多次宿主销毁后依然保持保活，不会重复初始化
            guard.RecordHostDestroyed();
            Assert.Equal(2, guard.HostDestroyedCount);
            Assert.False(guard.TryBeginInitialization());
            Assert.True(guard.ShouldHandleSceneLoaded());
        }

        [Fact]
        public void CancelInitializationBeforeActivation_AllowsRetryOnlyWhenNotActivated()
        {
            var guard = new PluginLifecycleGuard();
            Assert.True(guard.TryBeginInitialization());

            guard.CancelInitializationBeforeActivation();
            Assert.False(guard.IsInitialized);
            Assert.False(guard.ShouldHandleSceneLoaded());

            // 激活后取消操作必须被忽略，防止运行期意外清空状态
            Assert.True(guard.TryBeginInitialization());
            guard.MarkHarmonyApplied();
            guard.CancelInitializationBeforeActivation();
            Assert.True(guard.IsInitialized);
            Assert.True(guard.IsHarmonyActive);
        }

        [Fact]
        public void DelayedRefreshToken_SupersedesPreviousPendingRefresh()
        {
            var guard = new PluginLifecycleGuard();
            int t1 = guard.IssueDelayedRefreshToken();
            Assert.True(guard.IsLatestDelayedRefreshToken(t1));

            int t2 = guard.IssueDelayedRefreshToken();
            Assert.False(guard.IsLatestDelayedRefreshToken(t1));
            Assert.True(guard.IsLatestDelayedRefreshToken(t2));
            Assert.False(guard.IsLatestDelayedRefreshToken(0));
        }

        [Fact]
        public void CompiledPluginDll_UsesStaticSceneHandlerAndPersistentDriverWithoutUnpatchingOnDestroy()
        {
            string managedDir = Environment.GetEnvironmentVariable("LILYSWORLD_MANAGED_DIR");
            if (string.IsNullOrWhiteSpace(managedDir))
            {
                managedDir = DefaultManagedDir;
            }

            Assert.True(Directory.Exists(managedDir), $"Game Managed directory not found: {managedDir}");
            string pluginDll = FindBuiltPluginDll();
            Assert.True(File.Exists(pluginDll), $"Built plugin DLL not found: {pluginDll}");

            // 1. MetadataLoadContext 校验类型、静态字段、静态场景加载回调与独立隐藏驱动类
            var allDllPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            void AddDll(string p)
            {
                if (!File.Exists(p)) return;
                string name = Path.GetFileName(p);
                if (!allDllPaths.ContainsKey(name)) allDllPaths[name] = p;
            }

            AddDll(pluginDll);
            foreach (string dll in Directory.GetFiles(managedDir, "*.dll"))
            {
                AddDll(dll);
            }

            string nugetRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".nuget",
                "packages");
            foreach (string dll in FindBepInExAndHarmonyDlls(nugetRoot))
            {
                AddDll(dll);
            }

            foreach (string dll in Directory.GetFiles(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "*.dll"))
            {
                AddDll(dll);
            }

            var resolver = new PathAssemblyResolver(allDllPaths.Values);
            using (var mlc = new MetadataLoadContext(resolver, "mscorlib"))
            {
                Assembly pluginAsm = mlc.LoadFromAssemblyPath(pluginDll);
                Type pluginType = pluginAsm.GetType("LilysWorldCN.Plugin.LilysWorldCNPlugin", throwOnError: true);
                Type driverType = pluginAsm.GetType("LilysWorldCN.Plugin.LilysWorldRuntimeDriver", throwOnError: true);

                // 验证独立驱动类继承自 UnityEngine.MonoBehaviour
                Assert.Equal("UnityEngine.MonoBehaviour", driverType.BaseType?.FullName);

                // 验证 Harmony 与 TranslationRuntime 字段均为静态常驻（不随 BaseUnityPlugin 实例销毁而失效）
                const BindingFlags allDeclared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
                FieldInfo harmonyField = pluginType.GetFields(allDeclared)
                    .FirstOrDefault(f => f.FieldType.FullName == "HarmonyLib.Harmony");
                Assert.NotNull(harmonyField);
                Assert.True(harmonyField.IsStatic, "Harmony instance field must be static to survive host GameObject destruction.");

                FieldInfo runtimeField = pluginType.GetFields(allDeclared)
                    .FirstOrDefault(f => f.FieldType.FullName == "LilysWorldCN.Plugin.TranslationRuntime");
                Assert.NotNull(runtimeField);
                Assert.True(runtimeField.IsStatic, "TranslationRuntime field must be static to survive host GameObject destruction.");

                // 验证静态 SceneManager.sceneLoaded 处理方法存在且签名准确
                MethodInfo staticSceneHandler = pluginType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(m =>
                    {
                        var ps = m.GetParameters();
                        return ps.Length == 2 &&
                               ps[0].ParameterType.FullName == "UnityEngine.SceneManagement.Scene" &&
                               ps[1].ParameterType.FullName == "UnityEngine.SceneManagement.LoadSceneMode";
                    });
                Assert.NotNull(staticSceneHandler);

                // 验证不存在实例级别的 OnSceneLoaded 避免绑定到易被销毁的宿主对象
                MethodInfo instanceSceneHandler = pluginType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .FirstOrDefault(m =>
                    {
                        var ps = m.GetParameters();
                        return ps.Length == 2 &&
                               ps[0].ParameterType.FullName == "UnityEngine.SceneManagement.Scene" &&
                               ps[1].ParameterType.FullName == "UnityEngine.SceneManagement.LoadSceneMode";
                    });
                Assert.Null(instanceSceneHandler);
            }

            // 2. 直接解析 PE 元数据 MemberRef 表，确认编译后的 LilysWorldCN.dll 完全不引用 UnpatchSelf / UnpatchAll / remove_sceneLoaded
            using (FileStream fs = File.OpenRead(pluginDll))
            using (var peReader = new PEReader(fs))
            {
                MetadataReader mdReader = peReader.GetMetadataReader();
                var forbiddenRefs = new HashSet<string>(StringComparer.Ordinal)
                {
                    "UnpatchSelf",
                    "UnpatchAll",
                    "remove_sceneLoaded"
                };

                var foundForbidden = new List<string>();
                foreach (MemberReferenceHandle handle in mdReader.MemberReferences)
                {
                    MemberReference mr = mdReader.GetMemberReference(handle);
                    string memberName = mdReader.GetString(mr.Name);
                    if (forbiddenRefs.Contains(memberName))
                    {
                        foundForbidden.Add(memberName);
                    }
                }

                Assert.True(
                    foundForbidden.Count == 0,
                    "Compiled plugin DLL must NOT reference teardown APIs that break HideManagerGameObject=false: " +
                    string.Join(", ", foundForbidden));
            }
        }

        private static string FindBuiltPluginDll()
        {
            string baseDir = AppContext.BaseDirectory;
            string pluginRoot = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", ".."));
            string releaseDll = Path.Combine(pluginRoot, "bin", "Release", "LilysWorldCN.dll");
            string debugDll = Path.Combine(pluginRoot, "bin", "Debug", "LilysWorldCN.dll");

            if (File.Exists(releaseDll) && File.Exists(debugDll))
            {
                return File.GetLastWriteTimeUtc(releaseDll) >= File.GetLastWriteTimeUtc(debugDll)
                    ? releaseDll
                    : debugDll;
            }

            return File.Exists(releaseDll) ? releaseDll : debugDll;
        }

        private static IEnumerable<string> FindBepInExAndHarmonyDlls(string nugetRoot)
        {
            if (!Directory.Exists(nugetRoot))
            {
                yield break;
            }

            string[] packageNames = { "bepinex.core", "bepinex.baselib", "harmonyx", "monomod.runtimedetour", "monomod.utils", "mono.cecil" };
            foreach (string pkg in packageNames)
            {
                string pkgDir = Path.Combine(nugetRoot, pkg);
                if (!Directory.Exists(pkgDir))
                {
                    continue;
                }

                foreach (string dll in Directory.GetFiles(pkgDir, "*.dll", SearchOption.AllDirectories))
                {
                    if (dll.IndexOf("netstandard2.0", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        dll.IndexOf("net452", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        dll.IndexOf("net35", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        yield return dll;
                    }
                }
            }
        }
    }
}

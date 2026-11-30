using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;
using Xunit.Abstractions;

namespace LilysWorldCN.Tests
{
    /// <summary>
    /// 使用 MetadataLoadContext 直接读取游戏只读 Managed/*.dll，
    /// 对编译产出的 LilysWorldCN.dll 中所有 [HarmonyPatch] 目标类型、方法名与参数签名做全量交叉校验。
    /// </summary>
    public sealed class GameAssemblySignatureTests
    {
        private const string DefaultManagedDir =
            @"E:\SteamLibrary\steamapps\common\lily's world XD\lily's world XD_Data\Managed";

        private readonly ITestOutputHelper _output;

        public GameAssemblySignatureTests(ITestOutputHelper output)
        {
            _output = output;
        }

        [Fact]
        public void AllHarmonyPatchTargetsMatchRealGameAssemblies()
        {
            string managedDir = Environment.GetEnvironmentVariable("LILYSWORLD_MANAGED_DIR");
            if (string.IsNullOrWhiteSpace(managedDir))
            {
                managedDir = DefaultManagedDir;
            }

            Assert.True(
                Directory.Exists(managedDir),
                $"Game Managed directory not found at '{managedDir}'. Set LILYSWORLD_MANAGED_DIR if installed elsewhere.");

            string pluginDll = FindBuiltPluginDll();
            Assert.True(
                File.Exists(pluginDll),
                $"Built plugin DLL not found. Run 'dotnet build LilysWorldCN.csproj -c Release' first. Searched near: {pluginDll}");

            var allDllPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            void AddDll(string p)
            {
                if (!File.Exists(p)) return;
                string name = Path.GetFileName(p);
                if (!allDllPaths.ContainsKey(name))
                {
                    allDllPaths[name] = p;
                }
            }

            AddDll(pluginDll);
            foreach (string dll in Directory.GetFiles(managedDir, "*.dll"))
            {
                AddDll(dll);
            }

            // 加入 NuGet 缓存中的 BepInEx & HarmonyX DLL 以便 MetadataLoadContext 解析特性类型
            string nugetRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".nuget",
                "packages");
            foreach (string candidate in FindBepInExAndHarmonyDlls(nugetRoot))
            {
                AddDll(candidate);
            }

            // 加入 .NET runtime 路径以便兜底解析基础类型
            foreach (string dll in Directory.GetFiles(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "*.dll"))
            {
                AddDll(dll);
            }

            var resolver = new PathAssemblyResolver(allDllPaths.Values);
            using var mlc = new MetadataLoadContext(resolver, "mscorlib");

            Assembly pluginAsm = mlc.LoadFromAssemblyPath(pluginDll);
            int verifiedCount = 0;
            var failures = new List<string>();

            foreach (Type type in pluginAsm.GetTypes())
            {
                var patchAttrs = type.GetCustomAttributesData()
                    .Where(a => string.Equals(a.AttributeType.FullName, "HarmonyLib.HarmonyPatch", StringComparison.Ordinal))
                    .ToList();

                if (patchAttrs.Count == 0)
                {
                    continue;
                }

                Type targetType = null;
                string methodName = null;
                string[] paramTypeNames = null;
                int[] argTypeEnums = null;
                int methodTypeEnum = 0; // 0=Normal, 1=Getter, 2=Setter, 3=Constructor

                foreach (CustomAttributeData attr in patchAttrs)
                {
                    foreach (CustomAttributeTypedArgument arg in attr.ConstructorArguments)
                    {
                        if (arg.ArgumentType.FullName == "System.Type" && arg.Value is Type t)
                        {
                            targetType = t;
                        }
                        else if (arg.ArgumentType.FullName == "System.String" && arg.Value is string s)
                        {
                            methodName = s;
                        }
                        else if (arg.ArgumentType.FullName == "System.Type[]" && arg.Value is IReadOnlyCollection<CustomAttributeTypedArgument> arr)
                        {
                            paramTypeNames = arr.Select(x => ((Type)x.Value).FullName).ToArray();
                        }
                        else if (arg.ArgumentType.FullName == "HarmonyLib.ArgumentType[]" && arg.Value is IReadOnlyCollection<CustomAttributeTypedArgument> argArr)
                        {
                            argTypeEnums = argArr.Select(x => (int)x.Value).ToArray();
                        }
                        else if (arg.ArgumentType.FullName == "HarmonyLib.MethodType" && arg.Value is int mt)
                        {
                            methodTypeEnum = mt;
                        }
                    }
                }

                // 若声明了 ArgumentType.Ref(1) / ArgumentType.Out(2)，为对应参数类型名追加 "&" 以匹配 IL ByRef 签名
                if (paramTypeNames != null && argTypeEnums != null && paramTypeNames.Length == argTypeEnums.Length)
                {
                    for (int i = 0; i < paramTypeNames.Length; i++)
                    {
                        if ((argTypeEnums[i] == 1 || argTypeEnums[i] == 2) && !paramTypeNames[i].EndsWith("&", StringComparison.Ordinal))
                        {
                            paramTypeNames[i] += "&";
                        }
                    }
                }

                if (targetType == null)
                {
                    // 可能使用 TargetMethod()/TargetMethods() 动态绑定，跳过静态声明检查但记录
                    MethodInfo dynamicTarget = type.GetMethod("TargetMethod", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                        ?? type.GetMethod("TargetMethods", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    if (dynamicTarget != null)
                    {
                        _output.WriteLine($"[DYNAMIC] {type.Name} uses {dynamicTarget.Name}()");
                        verifiedCount++;
                        continue;
                    }

                    failures.Add($"{type.FullName}: missing HarmonyPatch target type and no TargetMethod().");
                    continue;
                }

                if (methodTypeEnum == 1 && !string.IsNullOrEmpty(methodName))
                {
                    methodName = "get_" + methodName;
                }
                else if (methodTypeEnum == 2 && !string.IsNullOrEmpty(methodName))
                {
                    methodName = "set_" + methodName;
                }

                const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
                MethodBase matched = null;

                if (methodTypeEnum == 3)
                {
                    matched = targetType.GetConstructors(flags)
                        .FirstOrDefault(c => ParametersMatch(c.GetParameters(), paramTypeNames));
                }
                else
                {
                    matched = targetType.GetMethods(flags)
                        .FirstOrDefault(m => m.Name == methodName && ParametersMatch(m.GetParameters(), paramTypeNames));
                }

                if (matched == null)
                {
                    string sig = paramTypeNames == null ? "(any)" : "(" + string.Join(", ", paramTypeNames) + ")";
                    failures.Add($"{type.FullName} -> {targetType.FullName}.{methodName}{sig} NOT FOUND in {targetType.Assembly.GetName().Name}.dll");
                }
                else
                {
                    string foundParams = string.Join(", ", matched.GetParameters().Select(p => p.ParameterType.Name));
                    _output.WriteLine($"[OK] {type.Name} -> {targetType.FullName}.{matched.Name}({foundParams})");
                    verifiedCount++;
                }
            }

            _output.WriteLine($"Verified Harmony patch targets: {verifiedCount}");
            Assert.True(verifiedCount > 0, "Expected at least one [HarmonyPatch] class in LilysWorldCN.dll.");
            Assert.True(failures.Count == 0, "HarmonyPatch signature mismatches:\n" + string.Join("\n", failures));
        }

        [Fact]
        public void AllCriticalReflectionFieldsMatchRealGameAssemblies()
        {
            string managedDir = Environment.GetEnvironmentVariable("LILYSWORLD_MANAGED_DIR");
            if (string.IsNullOrWhiteSpace(managedDir))
            {
                managedDir = DefaultManagedDir;
            }

            Assert.True(Directory.Exists(managedDir), $"Game Managed directory not found at '{managedDir}'.");

            var dllPaths = Directory.GetFiles(managedDir, "*.dll").ToList();
            dllPaths.AddRange(Directory.GetFiles(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "*.dll"));
            var uniqueDlls = dllPaths
                .GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();

            var resolver = new PathAssemblyResolver(uniqueDlls);
            using var mlc = new MetadataLoadContext(resolver, "mscorlib");

            Assembly csharpAsm = mlc.LoadFromAssemblyPath(Path.Combine(managedDir, "Assembly-CSharp.dll"));
            Assembly tmpAsm = mlc.LoadFromAssemblyPath(Path.Combine(managedDir, "Unity.TextMeshPro.dll"));

            var expectedFields = new (Assembly Asm, string TypeName, string FieldName)[]
            {
                (tmpAsm, "TMPro.TMP_Settings", "m_fallbackFontAssets"),
                (csharpAsm, "I2.Loc.LocalizationManager", "mCurrentLanguage"),
                (csharpAsm, "TMPFontEnforcer", "fontToForce"),
                (csharpAsm, "ButtonTextChanger", "selectedSongTitle"),
                (csharpAsm, "VideoSubtitles", "subtitles"),
                (csharpAsm, "VideoSubtitles", "chineseFont"),
                (csharpAsm, "VideoSubtitles", "videoPlayer"),
                (csharpAsm, "AudioPlayer", "subtitleDictionary"),
                (csharpAsm, "AudioPlayer", "chineseFont"),
                (csharpAsm, "VoicePlay", "subtitleDictionary"),
                (csharpAsm, "VoicePlay", "chineseFont"),
                (csharpAsm, "VoicePlayerThree", "subtitleDictionary"),
                (csharpAsm, "VoicePlayerThree", "chineseFont"),
                (csharpAsm, "VoicePlayIris", "subtitleDictionary"),
                (csharpAsm, "VoicePlayIris", "chineseFont"),
                (csharpAsm, "VoicePlayIris", "songTitles"),
                (csharpAsm, "MeditationPlayer", "subtitleDictionary"),
                (csharpAsm, "MeditationPlayer", "chineseFont"),
                (csharpAsm, "VoiceNotePlayer", "subtitlesSet1"),
                (csharpAsm, "VoiceNotePlayer", "subtitlesSet2"),
                (csharpAsm, "VoiceNotePlayer", "subtitlesSet3"),
                (csharpAsm, "VoiceNotePlayer", "chineseFont"),
                (csharpAsm, "PhoneDialer", "voicemailSubtitles"),
                (csharpAsm, "PhoneDialer", "chineseFont"),
                (csharpAsm, "PhoneDialer", "errorText"),
                (csharpAsm, "SimpleVideoPlayerUI", "playPauseLabel"),
                (csharpAsm, "SimpleVideoPlayerUIScrubFix", "playPauseLabel"),
                (csharpAsm, "QuizManager", "questions"),
                (csharpAsm, "QuizManager", "nextButtonText"),
                (csharpAsm, "SimpleQuizManager", "questions"),
                (csharpAsm, "SimpleQuizManager", "questionText"),
                (csharpAsm, "SimpleQuizManager", "nextButtonText"),
                (csharpAsm, "FlavorTextTrigger_UI", "localizedTemplate"),
                (csharpAsm, "FlavorTextTrigger_UI", "fallbackEnglish"),
                (csharpAsm, "PhoneObjectiveController", "subtitleLocalizedTemplate"),
                (csharpAsm, "PhoneObjectiveController", "subtitleFallbackEnglish"),
                (csharpAsm, "ConsoleHackAnimationLocalized", "consoleText"),
                (csharpAsm, "ConsoleHackAnimationLocalized", "promptEnglish"),
                (csharpAsm, "ConsoleHackAnimationLocalized", "promptChinese"),
                (csharpAsm, "ConsoleTransferInterrupted", "consoleText"),
                (csharpAsm, "ConsoleTransferInterrupted", "lineDelay"),
                (csharpAsm, "WindowsTTS", "_lines"),
                (csharpAsm, "EmailKeywordError", "errorMessage"),
                (csharpAsm, "WhereDidYouFind", "keywords"),
                (csharpAsm, "FriendshipTest", "congratsMessage"),
                (csharpAsm, "JournalController", "messages"),
                (csharpAsm, "SystemNotification", "Notifications"),
                (csharpAsm, "RadiantPathSystemAwareness", "displayText"),
                (csharpAsm, "ObjectiveManager", "overlayCaption"),
                (csharpAsm, "ShooterScoreManager", "scoreText"),
                (csharpAsm, "DisplayDate", "messageText"),
                (csharpAsm, "DisplayDateMessenger", "dateText"),
                (csharpAsm, "TaskbarClock", "timeLabel"),
                (csharpAsm, "AdminNameUpdater", "dateFormat"),
                (csharpAsm, "DateUpdater", "dateFormat"),
                (csharpAsm, "FutureDateUpdater", "dateFormat"),
                (csharpAsm, "Calculator", "chineseFont"),
                (csharpAsm, "Calculator", "displayText"),
                (csharpAsm, "PDFDownloader", "fileName"),
                (csharpAsm, "PDFDownloader", "pdfUrl"),
                (csharpAsm, "Yarn.Unity.Example.PhoneChatDialogueHelper", "inputField"),
                (csharpAsm, "Yarn.Unity.Example.PhoneChatDialogueHelper", "pendingSubmissionText"),
                (csharpAsm, "Yarn.Unity.Example.SecLinkDialogue", "inputField")
            };

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            var missing = new List<string>();
            foreach (var (asm, typeName, fieldName) in expectedFields)
            {
                Type t = asm.GetType(typeName);
                if (t == null)
                {
                    missing.Add($"Type not found: {typeName}");
                    continue;
                }

                FieldInfo f = t.GetField(fieldName, flags);
                if (f == null)
                {
                    missing.Add($"Field not found: {typeName}.{fieldName}");
                }
            }

            _output.WriteLine($"Verified reflection fields: {expectedFields.Length - missing.Count}/{expectedFields.Length}");
            Assert.True(missing.Count == 0, "Reflection field mismatches:\n" + string.Join("\n", missing));
        }

        [Fact]
        public void ClockDateAndRpsaFieldTypesAndMethodsMatchRealGameAssembly()
        {
            string managedDir = Environment.GetEnvironmentVariable("LILYSWORLD_MANAGED_DIR");
            if (string.IsNullOrWhiteSpace(managedDir))
            {
                managedDir = DefaultManagedDir;
            }

            Assert.True(Directory.Exists(managedDir), $"Game Managed directory not found at '{managedDir}'.");

            var dllPaths = Directory.GetFiles(managedDir, "*.dll").ToList();
            dllPaths.AddRange(Directory.GetFiles(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), "*.dll"));
            var uniqueDlls = dllPaths
                .GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();

            var resolver = new PathAssemblyResolver(uniqueDlls);
            using var mlc = new MetadataLoadContext(resolver, "mscorlib");
            Assembly csharpAsm = mlc.LoadFromAssemblyPath(Path.Combine(managedDir, "Assembly-CSharp.dll"));

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;

            // RB-03: RadiantPathSystemAwareness.displayText 必须为 TMPro.TextMeshProUGUI
            Type rpsaType = csharpAsm.GetType("RadiantPathSystemAwareness");
            Assert.NotNull(rpsaType);
            FieldInfo displayTextField = rpsaType.GetField("displayText", flags);
            Assert.NotNull(displayTextField);
            Assert.Equal("TMPro.TextMeshProUGUI", displayTextField.FieldType.FullName);

            // RB-04: TaskbarClock.Refresh() 与 TaskbarClock.timeLabel (TMPro.TMP_Text)
            Type clockType = csharpAsm.GetType("TaskbarClock");
            Assert.NotNull(clockType);
            MethodInfo refreshMethod = clockType.GetMethod("Refresh", flags);
            Assert.NotNull(refreshMethod);
            Assert.Empty(refreshMethod.GetParameters());
            FieldInfo timeLabelField = clockType.GetField("timeLabel", flags);
            Assert.NotNull(timeLabelField);
            Assert.Equal("TMPro.TMP_Text", timeLabelField.FieldType.FullName);

            // RB-05: AdminNameUpdater / DateUpdater / FutureDateUpdater 方法签名与 System.String dateFormat
            var dateUpdaters = new (string TypeName, string MethodName)[]
            {
                ("AdminNameUpdater", "UpdateTextWithAdminName"),
                ("DateUpdater", "UpdateTextWithDate"),
                ("FutureDateUpdater", "UpdateText")
            };

            foreach (var (typeName, methodName) in dateUpdaters)
            {
                Type t = csharpAsm.GetType(typeName);
                Assert.NotNull(t);
                MethodInfo m = t.GetMethod(methodName, flags);
                Assert.NotNull(m);
                Assert.Empty(m.GetParameters());
                FieldInfo df = t.GetField("dateFormat", flags);
                Assert.NotNull(df);
                Assert.Equal("System.String", df.FieldType.FullName);
            }
        }

        private static bool ParametersMatch(ParameterInfo[] actual, string[] expectedFullNames)
        {
            if (expectedFullNames == null)
            {
                return true;
            }

            if (actual.Length != expectedFullNames.Length)
            {
                return false;
            }

            for (int i = 0; i < actual.Length; i++)
            {
                string actName = actual[i].ParameterType.FullName ?? actual[i].ParameterType.Name;
                string expName = expectedFullNames[i];
                if (!string.Equals(actName, expName, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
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

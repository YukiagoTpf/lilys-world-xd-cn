using System;
using System.IO;
using System.Text;
using LilysWorldCN.Core;
using Xunit;

namespace LilysWorldCN.Tests
{
    public sealed class TranslationStoreTests
    {
        private const string SamplePackJson = @"{
  ""meta"": {
    ""schemaVersion"": 1,
    ""language"": ""zh-CN"",
    ""packVersion"": ""1.0.0""
  },
  ""i2Terms"": {
    ""UI/Play"": ""开始游戏"",
    ""UI/WelcomeParam"": ""欢迎回来，{[ADMIN_NAME]}！""
  },
  ""yarnLines"": {
    ""line:001"": ""你好，这是通用台词。""
  },
  ""yarnByProject"": {
    ""ChatDialogue_en"": {
      ""line:001"": ""你好，这是聊天项目专属台词。""
    }
  },
  ""scenePaths"": {
    ""Game::Canvas/Desktop/BtnClose"": ""关闭窗口"",
    ""Game::Canvas/Desktop/Toggle||Open"": ""打开面板"",
    ""Game::Canvas/Desktop/Toggle||Close"": ""收起面板""
  },
  ""components"": {
    ""videoSubtitles"": {
      ""IntroClip||Hello world"": ""你好，世界（开场视频）"",
      ""Subtitle line 2"": ""字幕第二行""
    },
    ""emailErrors"": {
      ""Invalid keyword entered."": ""输入的关键词无效。""
    },
    ""dllHardcoded"": {
      ""ChatManager.SendSystem||Connection lost"": ""连接已断开""
    }
  },
  ""exactTexts"": {
    ""Settings"": ""设置"",
    ""Click here to continue"": ""点击此处继续"",
    ""Line one\nLine two"": ""第一行\n第二行"",
    ""Visit <link=\""secret_01\"">Archive</link>"": ""访问<link=\""secret_01\"">档案室</link>"",
    ""Broken <link=\""secret_02\"">Archive</link>"": ""访问档案室""
  },
  ""normalizedTexts"": {
    ""Don't give up..."": ""不要放弃……""
  },
  ""patterns"": [
    {
      ""id"": ""unread_count"",
      ""regex"": ""^(?<n>\\d+) unread messages$"",
      ""replacement"": ""${n} 条未读消息"",
      ""scope"": ""global""
    }
  ],
  ""protectedTexts"": [
    ""lily@radiantpath.org"",
    ""PASSWORD_1999""
  ],
  ""protectedPaths"": [
    ""Game::Canvas/Desktop/PasswordInput/*"",
    ""Canvas/SecretCode""
  ],
  ""protectedRegexes"": [
    ""^KEY-[0-9]{4}$""
  ],
  ""ttsOverrides"": {
    ""Welcome home, Lily."": {
      ""text"": ""欢迎回家，莉莉。"",
      ""durationSeconds"": 2.4,
      ""rate"": -1
    }
  },
  ""fontOverrides"": {
    ""Arial SDF"": ""CustomSans.ttf""
  },
  ""textureOverrides"": {
    ""Banner_Home"": ""Banner_Home_zh.png""
  }
}";

        [Fact]
        public void I2AndYarnLookupRespectsPrecedence()
        {
            var store = new TranslationStore();
            var report = store.LoadFromJson(SamplePackJson);

            Assert.True(report.Success);
            Assert.True(store.TryTranslateI2("UI/Play", "Play", out string play));
            Assert.Equal("开始游戏", play);

            Assert.True(store.TryTranslateI2("UI/WelcomeParam", "Welcome back, {[ADMIN_NAME]}!", out string welcome));
            Assert.Equal("欢迎回来，{[ADMIN_NAME]}！", welcome);

            // YarnByProject 优先于全局 YarnLines
            Assert.True(store.TryTranslateYarn("line:001", "ChatDialogue_en", "Hello", out string projLine));
            Assert.Equal("你好，这是聊天项目专属台词。", projLine);

            Assert.True(store.TryTranslateYarn("line:001", "OtherProject", "Hello", out string globalLine));
            Assert.Equal("你好，这是通用台词。", globalLine);
        }

        [Fact]
        public void ScenePathDisambiguationAndExactFallbackWork()
        {
            var store = new TranslationStore();
            store.LoadFromJson(SamplePackJson);

            Assert.True(store.TryTranslateSceneText("Game", "Canvas/Desktop/BtnClose", "Close", out string closeBtn));
            Assert.Equal("关闭窗口", closeBtn);

            Assert.True(store.TryTranslateSceneText("Game", "Canvas/Desktop/Toggle", "Open", out string openToggle));
            Assert.Equal("打开面板", openToggle);

            Assert.True(store.TryTranslateSceneText("Game", "Canvas/Desktop/Toggle", "Close", out string closeToggle));
            Assert.Equal("收起面板", closeToggle);

            // 路径未命中时回退到 exactTexts
            Assert.True(store.TryTranslateSceneText("Game", "Canvas/Other/Label", "Settings", out string settings));
            Assert.Equal("设置", settings);
        }

        [Fact]
        public void ProtectedTextsPathsAndRegexesAreNeverTranslated()
        {
            var store = new TranslationStore();
            store.LoadFromJson(SamplePackJson);

            Assert.True(store.IsProtectedText("PASSWORD_1999"));
            Assert.True(store.IsProtectedText("KEY-2025"));
            Assert.True(store.IsProtectedPath("Game", "Canvas/Desktop/PasswordInput/Text"));
            Assert.True(store.IsProtectedPath("AnyScene", "Canvas/SecretCode"));

            Assert.False(store.TryTranslateSceneText("Game", "Canvas/Desktop/PasswordInput/Text", "Settings", out _));
            Assert.False(store.TryTranslateText("PASSWORD_1999", "global", out _));
            Assert.False(store.TryTranslateText("KEY-2025", "global", out _));
        }

        [Fact]
        public void NormalizedOuterRichTextCollapsedAndPatternsWork()
        {
            var store = new TranslationStore();
            store.LoadFromJson(SamplePackJson);

            // 弯引号与省略号规范化
            Assert.True(store.TryTranslateText("  Don’t   give up… ", "global", out string norm));
            Assert.Equal("  不要放弃…… ", norm);

            // 外层富文本标签剥离与无损还原
            Assert.True(store.TryTranslateText("<color=#FF0000><b>Settings</b></color>", "global", out string wrapped));
            Assert.Equal("<color=#FF0000><b>设置</b></color>", wrapped);

            // 跨行折叠回退（Windows CRLF + 多余空白）
            Assert.True(store.TryTranslateText("Line one\r\nLine two", "global", out string multiline));
            Assert.Equal("第一行\n第二行", multiline);

            // 正则模板动态替换
            Assert.True(store.TryTranslateText("12 unread messages", "global", out string patternHit));
            Assert.Equal("12 条未读消息", patternHit);

            // 已知译文不再被二次翻译
            Assert.False(store.TryTranslateText("设置", "global", out _));
        }

        [Fact]
        public void StrictPlaceholderValidationBlocksBrokenLinkTags()
        {
            var store = new TranslationStore { StrictPlaceholderValidation = true };
            store.LoadFromJson(SamplePackJson);

            Assert.True(store.TryTranslateText("Visit <link=\"secret_01\">Archive</link>", "global", out string ok));
            Assert.Equal("访问<link=\"secret_01\">档案室</link>", ok);

            // 译文丢失了 <link="secret_02">，严格模式下拒绝替换
            Assert.False(store.TryTranslateText("Broken <link=\"secret_02\">Archive</link>", "global", out _));
        }

        [Fact]
        public void DirectoryLoadOverlaysOverridesJsonOverPackJson()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "LilysWorldCN_Test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                File.WriteAllText(Path.Combine(tempDir, "pack.json"), SamplePackJson, Encoding.UTF8);
                File.WriteAllText(
                    Path.Combine(tempDir, "overrides.json"),
                    @"{ ""exactTexts"": { ""Settings"": ""系统设置（覆盖）"" }, ""i2Terms"": { ""UI/Play"": ""进入游戏"" } }",
                    Encoding.UTF8);

                var store = new TranslationStore();
                var report = store.LoadFromDirectory(tempDir);

                Assert.True(report.Success);
                Assert.Equal(2, report.LoadedFiles.Count);

                Assert.True(store.TryTranslateText("Settings", "global", out string settings));
                Assert.Equal("系统设置（覆盖）", settings);

                Assert.True(store.TryTranslateI2("UI/Play", "Play", out string play));
                Assert.Equal("进入游戏", play);
            }
            finally
            {
                Directory.Delete(tempDir, true);
            }
        }

        [Fact]
        public void ComponentScopedAndTtsOverridesWork()
        {
            var store = new TranslationStore();
            store.LoadFromJson(SamplePackJson);

            Assert.True(store.TryTranslateComponent(
                ComponentTranslations.BucketVideoSubtitles,
                "IntroClip",
                "Hello world",
                out string sub));
            Assert.Equal("你好，世界（开场视频）", sub);

            Assert.True(store.TryTranslateComponent(
                ComponentTranslations.BucketDllHardcoded,
                "ChatManager.SendSystem",
                "Connection lost",
                out string dllText));
            Assert.Equal("连接已断开", dllText);

            Assert.True(store.TryGetTtsOverride("Welcome home, Lily.", out var tts));
            Assert.Equal("欢迎回家，莉莉。", tts.Text);
            Assert.Equal(2.4f, tts.DurationSeconds);
            Assert.Equal(-1, tts.Rate);

            Assert.Equal("CustomSans.ttf", store.GetFontOverride("Arial SDF"));
            Assert.Equal("Banner_Home_zh.png", store.GetTextureOverride("Banner_Home"));
        }

        [Fact]
        public void ExtendedAndDynamicComponentBucketsWork()
        {
            const string json = @"{
  ""components"": {
    ""journal"": { ""Entry 1"": ""日记第一篇"" },
    ""phoneDialer"": { ""Voicemail 1"": ""语音信箱 1"" },
    ""notifications"": { ""New Message"": ""新消息提醒"" },
    ""uiMisc"": { ""Wi-Fi Connected"": ""Wi-Fi 已连接"" },
    ""yarnHints"": { ""Try looking in [the site](hopetherapycenter.com)."": ""试试查看[该网站](hopetherapycenter.com)。"" },
    ""customFutureBucket"": { ""Dynamic Item"": ""扩展桶条目"" }
  }
}";
            var store = new TranslationStore();
            var report = store.LoadFromJson(json);

            Assert.True(report.Success);
            Assert.Equal(6, report.ComponentEntryCount);

            Assert.True(store.TryTranslateComponent(ComponentTranslations.BucketJournal, null, "Entry 1", out string j));
            Assert.Equal("日记第一篇", j);

            Assert.True(store.TryTranslateComponent(ComponentTranslations.BucketPhoneDialer, null, "Voicemail 1", out string p));
            Assert.Equal("语音信箱 1", p);

            Assert.True(store.TryTranslateComponent(ComponentTranslations.BucketNotifications, null, "New Message", out string n));
            Assert.Equal("新消息提醒", n);

            Assert.True(store.TryTranslateComponent(ComponentTranslations.BucketUiMisc, null, "Wi-Fi Connected", out string u));
            Assert.Equal("Wi-Fi 已连接", u);

            Assert.True(store.TryTranslateComponent(ComponentTranslations.BucketYarnHints, null, "Try looking in [the site](hopetherapycenter.com).", out string yh));
            Assert.Equal("试试查看[该网站](hopetherapycenter.com)。", yh);

            Assert.True(store.TryTranslateComponent("customFutureBucket", null, "Dynamic Item", out string c));
            Assert.Equal("扩展桶条目", c);
        }

        [Fact]
        public void CarriageReturnKeysInScenePathsComponentsAndTtsOverridesMatchAfterNormalization()
        {
            const string json = @"{
  ""scenePaths"": {
    ""Game::Canvases/MinigameCanvas (1)/RealMinigameParent/Finished/LinkText||\r<link=\""hosty.com/radiantpath/radiant-retreat\""><color=blue><u>Yes</u></color></link>"": ""\n<link=\""hosty.com/radiantpath/radiant-retreat\""><color=blue><u>是</u></color></link>""
  },
  ""components"": {
    ""videoSubtitles"": {
      ""RadiantPathEditedTestimonial||\rthe amenities here are just incredible"": ""这里的设施简直太棒了""
    },
    ""quizzes"": {
      ""Question line 1\r\nQuestion line 2"": ""问题第一行\n问题第二行""
    }
  },
  ""ttsOverrides"": {
    ""I can see you,\r\n{name}."": {
      ""text"": ""我看见你了，{name}。"",
      ""durationSeconds"": 2.8,
      ""rate"": -1
    }
  }
}";
            var store = new TranslationStore();
            var report = store.LoadFromJson(json);
            Assert.True(report.Success);

            // 1. ScenePath 键含原始 \r，无论运行时传入 \r 或 \n 均应精确命中
            Assert.True(store.TryTranslateSceneText(
                "Game",
                "Canvases/MinigameCanvas (1)/RealMinigameParent/Finished/LinkText",
                "\r<link=\"hosty.com/radiantpath/radiant-retreat\"><color=blue><u>Yes</u></color></link>",
                out string sceneHit));
            Assert.Equal("\n<link=\"hosty.com/radiantpath/radiant-retreat\"><color=blue><u>是</u></color></link>", sceneHit);

            // 2. Component 带 || 的限定键含原始 \r 应精确命中
            Assert.True(store.TryTranslateComponent(
                ComponentTranslations.BucketVideoSubtitles,
                "RadiantPathEditedTestimonial",
                "\rthe amenities here are just incredible",
                out string vsHit));
            Assert.Equal("这里的设施简直太棒了", vsHit);

            // 3. Component 直接键含 \r\n 应精确命中
            Assert.True(store.TryTranslateComponent(
                ComponentTranslations.BucketQuizzes,
                "QuizManager[0]",
                "Question line 1\r\nQuestion line 2",
                out string quizHit));
            Assert.Equal("问题第一行\n问题第二行", quizHit);

            // 4. TtsOverrides 键含 \r\n 应精确命中
            Assert.True(store.TryGetTtsOverride("I can see you,\r\n{name}.", out var ttsHit));
            Assert.Equal("我看见你了，{name}。", ttsHit.Text);
            Assert.Equal(2.8f, ttsHit.DurationSeconds);
        }

        [Fact]
        public void PrefabScenePath_StripsCloneAndMatchesLongestSegmentSuffixWithPrecedence()
        {
            const string json = @"{
  ""scenePaths"": {
    ""Game::Canvases/ExactOverride/GOFixed(Clone)/Horoscopes/Aries/Title||Aries"": ""精确场景覆盖白羊座"",
    ""prefab::GOFixed/Horoscopes/Aries/Title||Aries"": ""白羊座"",
    ""prefab::Horoscopes/Aries/Title||Aries"": ""较短后缀白羊座"",
    ""prefab::GOFixed/Quiz/Quiz/Nextbutton/Text (TMP)||Next"": ""下一题"",
    ""prefab::Tab/Text (TMP)||Tab"": ""标签页"",
    ""prefab::Tab/Text (TMP)"": ""无原文限定标签页"",
    ""prefab::MissingPeople/Home/White/Orange/Logo/Text (TMP) (1)||MISSING\r\n"": ""失踪"",
    ""prefab::EmailText||Email body"": ""邮件正文""
  },
  ""exactTexts"": {
    ""Next"": ""下一步""
  }
}";
            var store = new TranslationStore();
            var report = store.LoadFromJson(json);
            Assert.True(report.Success);

            // 1. StripCloneSuffixes 行为校验：无 (Clone) 零分配原样返回，单/多层 (Clone) 精准剥离
            const string noClone = "Canvases/Browser/Panel/Title";
            Assert.Same(noClone, TranslationStore.StripCloneSuffixes(noClone));
            Assert.Equal(
                "Canvases/Browser/GOFixed/Horoscopes/Aries/Title",
                TranslationStore.StripCloneSuffixes("Canvases/Browser/GOFixed(Clone)/Horoscopes/Aries/Title"));
            Assert.Equal(
                "Canvases/TaskBar/Tab/Text (TMP)",
                TranslationStore.StripCloneSuffixes("Canvases/TaskBar(Clone)/Tab(Clone)(Clone)/Text (TMP)"));

            // 2. 精确 Scene::FullPath||en 优先级高于 prefab::
            Assert.True(store.TryTranslateSceneText(
                "Game",
                "Canvases/ExactOverride/GOFixed(Clone)/Horoscopes/Aries/Title",
                "Aries",
                out string exactSceneHit));
            Assert.Equal("精确场景覆盖白羊座", exactSceneHit);

            // 3. 剥离 (Clone) 后按 '/' 段边界从长到短匹配 prefab::<suffix>||<en>（最长后缀优先）
            Assert.True(store.TryTranslateSceneText(
                "Game",
                "Canvases/Browser/Viewport/GOFixed(Clone)/Horoscopes/Aries/Title",
                "Aries",
                out string longestPrefabHit));
            Assert.Equal("白羊座", longestPrefabHit);

            // 4. prefab::<suffix>||<en> 优先于 exactTexts（同词 Next 在测验预制体译为“下一题”，其他场景回退“下一步”）
            Assert.True(store.TryTranslateSceneText(
                "Game",
                "Canvases/Browser/GOFixed(Clone)/Quiz/Quiz/Nextbutton/Text (TMP)",
                "Next",
                out string quizNext));
            Assert.Equal("下一题", quizNext);

            Assert.True(store.TryTranslateSceneText(
                "Game",
                "Canvases/Browser/CultSite/Login/NextButton/Text (TMP)",
                "Next",
                out string loginNext));
            Assert.Equal("下一步", loginNext);

            // 5. 带原文限定的 prefab::<suffix>||<en> 优先于无原文限定的 prefab::<suffix>；未匹配原文时回退无原文限定
            Assert.True(store.TryTranslateSceneText(
                "GameDuplicate",
                "Main Camera/Tabs/Tab(Clone)/Text (TMP)",
                "Tab",
                out string tabTextScoped));
            Assert.Equal("标签页", tabTextScoped);

            Assert.True(store.TryTranslateSceneText(
                "GameDuplicate",
                "Main Camera/Tabs/Tab(Clone)/Text (TMP)",
                "CustomTabTitle",
                out string tabPathOnly));
            Assert.Equal("无原文限定标签页", tabPathOnly);

            // 6. 段边界安全：MyTab/Text (TMP) 绝不能误命中 prefab::Tab/Text (TMP)
            Assert.False(store.TryTranslateSceneText(
                "Game",
                "Canvases/MyTab/Text (TMP)",
                "Tab",
                out _));

            // 7. 含 \r/\r\n 换行键归一化后在 prefab:: 下精确命中
            Assert.True(store.TryTranslateSceneText(
                "Game",
                "Canvases/Browser/MissingPeople(Clone)/Home/White/Orange/Logo/Text (TMP) (1)",
                "MISSING\r",
                out string missingHit));
            Assert.Equal("失踪", missingHit);

            // 8. 单段预制体根名（如 EmailText(Clone)）同样精准命中
            Assert.True(store.TryTranslateSceneText(
                "Game",
                "Canvases/EmailCanvas/EmailText(Clone)",
                "Email body",
                out string singleSegHit));
            Assert.Equal("邮件正文", singleSegHit);
        }
    }
}

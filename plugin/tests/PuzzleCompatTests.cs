using System;
using System.Text;
using LilysWorldCN.Core;
using Xunit;

namespace LilysWorldCN.Tests
{
    public sealed class PuzzleCompatTests
    {
        [Fact]
        public void ContainsAsWholeWordCjkSafeFixesChineseSentencesAndPreservesEnglishWordBoundaries()
        {
            // 中文无空格句子：旧版 IsWordChar 会必返回 false，修复后应命中
            Assert.True(PuzzleCompatHelper.ContainsAsWholeWordCjkSafe("我是在垃圾桶里找到的", "垃圾桶"));
            Assert.False(PuzzleCompatHelper.ContainsAsWholeWordCjkSafe("我是在抽屉里找到的", "垃圾桶"));

            // 英文保持整词边界
            Assert.True(PuzzleCompatHelper.ContainsAsWholeWordCjkSafe("I found it in the trash.", "trash"));
            Assert.False(PuzzleCompatHelper.ContainsAsWholeWordCjkSafe("That was a crash.", "trash"));
            Assert.False(PuzzleCompatHelper.ContainsAsWholeWordCjkSafe("trashed already", "trash"));
        }

        [Fact]
        public void HelpCommandAndKeywordExpansionPreserveEnglishOriginals()
        {
            Assert.True(PuzzleCompatHelper.IsHelpCommandInput("help"));
            Assert.True(PuzzleCompatHelper.IsHelpCommandInput("  HELP "));
            Assert.True(PuzzleCompatHelper.IsHelpCommandInput("帮助"));
            Assert.True(PuzzleCompatHelper.IsHelpCommandInput("提示"));
            Assert.False(PuzzleCompatHelper.IsHelpCommandInput("hello"));

            string expanded = PuzzleCompatHelper.ExpandCsvKeywords("trash, garbage", k =>
                k == "trash" ? "垃圾桶,垃圾" : null);
            Assert.Equal("trash,垃圾桶,垃圾,garbage", expanded);
        }

        [Fact]
        public void NotepadSanitizerRemovesNonBmpSurrogatesButKeepsChineseBmp()
        {
            string input = "你好莉莉！\uD83D\uDC96别回头\n快逃";
            string cleaned = PuzzleCompatHelper.SanitizeForNotepadBmp(input);
            Assert.Equal("你好莉莉！别回头\n快逃", cleaned);
        }

        [Fact]
        public void YarnSpeakerPrefixAndMarkdownUrlProtectionWork()
        {
            Assert.Equal("Me: 你好世界", PuzzleCompatHelper.PreserveYarnSpeakerPrefix("Me: Hello world", "你好世界"));
            Assert.Equal("Them: 已经在那了", PuzzleCompatHelper.PreserveYarnSpeakerPrefix("Them: Already there", "Them: 已经在那了"));

            Assert.True(RichTextProtector.ValidateTranslation(
                "Check [this site](hopetherapycenter.com) [party]",
                "查看[这个网站](hopetherapycenter.com) [party]").IsValid);

            Assert.False(RichTextProtector.ValidateTranslation(
                "Check [this site](hopetherapycenter.com)",
                "查看[这个网站](希望疗愈中心.com)").IsValid);
        }

        [Fact]
        public void SapiVoiceInjectionAndEncodedCommandWork()
        {
            const string rawPs = "$v = New-Object -ComObject SAPI.SpVoice; $v.Speak('测试', 8)";
            string injected = PuzzleCompatHelper.InjectChineseSapiVoiceSelection(rawPs, extraRateOffset: -1);
            Assert.Contains("GetVoices('Language=804')", injected);
            Assert.Contains("$v.Voice = $zh.Item(0)", injected);
            Assert.Contains("$v.Rate =", injected);

            // 幂等性：重复注入不会出现两段
            string injectedTwice = PuzzleCompatHelper.InjectChineseSapiVoiceSelection(injected, extraRateOffset: -1);
            Assert.Equal(injected, injectedTwice);

            string b64 = PuzzleCompatHelper.EncodePowerShellEncodedCommand(injected);
            string decoded = Encoding.Unicode.GetString(Convert.FromBase64String(b64));
            Assert.Equal(injected, decoded);
        }

        [Fact]
        public void BuiltInProtectedTextsGuardStrictTechnicalLiteralsWithoutBlockingUiLabels()
        {
            var store = new TranslationStore();
            store.LoadFromJson(@"{
  ""exactTexts"": {
    ""lilysworldxd"": ""莉莉世界"",
    ""4242399559"": ""号码"",
    ""Evelyn Tan"": ""伊芙琳·谭"",
    ""Holistic Living"": ""整体生活""
  },
  ""components"": {
    ""uiMisc"": {
      ""New Tab"": ""新标签页"",
      ""History"": ""历史记录"",
      ""Blog"": ""博客""
    },
    ""dllHardcoded"": {
      ""ChatKeyword||lilysworldxd"": ""莉莉世界同义词"",
      ""ChatKeyword||trash"": ""垃圾桶,垃圾""
    }
  }
}");

            // 严格技术字面量必须受内置保护，绝不被翻译
            Assert.True(store.IsProtectedText("lilysworldxd"));
            Assert.True(store.IsProtectedText("4242399559"));
            Assert.True(store.IsProtectedText("radiantlilyhan@gmail.com"));
            Assert.True(store.IsProtectedText("20030325"));
            Assert.True(store.IsProtectedText("0140"));
            Assert.True(store.IsProtectedText("Admin"));
            Assert.True(store.IsProtectedText("Password123"));
            Assert.True(store.IsProtectedText("404Tab"));
            Assert.True(store.IsProtectedText("Simonb"));
            Assert.False(store.TryTranslateText("lilysworldxd", "global", out _));
            Assert.False(store.TryTranslateText("4242399559", "global", out _));

            // 正常 UI 标签与普通自由问答词绝不被内置保护误伤
            Assert.False(store.IsProtectedText("New Tab"));
            Assert.False(store.IsProtectedText("History"));
            Assert.False(store.IsProtectedText("Blog"));
            Assert.False(store.IsProtectedText("cat"));
            Assert.False(store.IsProtectedText("trash"));
            Assert.False(store.IsProtectedText("help"));

            Assert.True(store.TryTranslateComponent(ComponentTranslations.BucketUiMisc, "TabManager", "New Tab", out string tabZh));
            Assert.Equal("新标签页", tabZh);
            Assert.True(store.TryTranslateComponent(ComponentTranslations.BucketUiMisc, "TabManager", "History", out string histZh));
            Assert.Equal("历史记录", histZh);
            Assert.True(store.TryTranslateComponent(ComponentTranslations.BucketUiMisc, "TabManager", "Blog", out string blogZh));
            Assert.Equal("博客", blogZh);
            Assert.True(store.TryTranslateText("Evelyn Tan", "global", out string evZh));
            Assert.Equal("伊芙琳·谭", evZh);
            Assert.True(store.TryTranslateText("Holistic Living", "global", out string hlZh));
            Assert.Equal("整体生活", hlZh);

            // 元数据直查不受 protectedTexts 拦截影响
            Assert.True(store.TryLookupComponentMetadata(ComponentTranslations.BucketDllHardcoded, "ChatKeyword||lilysworldxd", out string synProtected));
            Assert.Equal("莉莉世界同义词", synProtected);
            Assert.True(store.TryLookupComponentMetadata(ComponentTranslations.BucketDllHardcoded, "ChatKeyword||trash", out string synTrash));
            Assert.Equal("垃圾桶,垃圾", synTrash);
        }

        [Fact]
        public void ConsoleTransferFullMultilineHeaderMatchesConsoleHackBucket()
        {
            const string fullHeaderEn =
                "C:\\Users\\Lily>initiate_transfer.exe --target=mainframe.net --authkey=9X2-7TR-HQ1\n" +
                "[+] Initializing secure handshake...\n" +
                "[+] Verifying encryption keys...\n" +
                "[+] Authentication successful.\n" +
                "[+] Preparing data stream...\n" +
                "[+] Transferring emails... (complete)\n\n" +
                "C:\\Users\\Lily>transfer_data --source=\"C:\\Users\\You\\Documents\" --recursive --stealth\n";

            const string fullHeaderZh =
                "C:\\Users\\Lily>initiate_transfer.exe --target=mainframe.cn --authkey=9X2-7TR-HQ1\n" +
                "[+] 正在初始化安全握手……\n" +
                "[+] 正在验证加密密钥……\n" +
                "[+] 身份验证成功。\n" +
                "[+] 正在准备数据流……\n" +
                "[+] 正在传输邮件……（完成）\n\n" +
                "C:\\Users\\Lily>transfer_data --source=\"C:\\Users\\You\\Documents\" --recursive --stealth\n";

            string packJson = Newtonsoft.Json.JsonConvert.SerializeObject(new
            {
                components = new
                {
                    consoleHack = new System.Collections.Generic.Dictionary<string, string>
                    {
                        [fullHeaderEn] = fullHeaderZh
                    }
                }
            });

            var store = new TranslationStore();
            store.LoadFromJson(packJson);

            Assert.True(store.TryTranslateComponent(
                ComponentTranslations.BucketConsoleHack,
                "ConsoleTransferInterrupted.MoveNext",
                fullHeaderEn,
                out string hit));
            Assert.Equal(fullHeaderZh, hit);
        }

        [Fact]
        public void StripTmpTagsProtectsJournalTypewriter()
        {
            Assert.Equal("日记第一行", PuzzleCompatHelper.StripTmpRichTextTags("<color=#FF0000><b>日记第一行</b></color>"));
        }
    }
}

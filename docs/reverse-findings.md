# 《lily's world XD》逆向机制与代码分析报告

- **目标版本**：Unity 2022.3.62f2（Mono 后端，64 位 Windows）
- **分析范围（只读）**：
  - `Managed\Assembly-CSharp.dll`（反编译 586 个 `.cs`）
  - `Managed\Assembly-CSharp-firstpass.dll`（240 个 `.cs`，Easy Save 3）
  - `Managed\YarnSpinner.Unity.dll`（48 个 `.cs`）
  - `Managed\Unity.TextMeshPro.dll`（115 个 `.cs`）
  - Unity 资产二进制解析：`globalgamemanagers`、`globalgamemanagers.assets`、`resources.assets`、`level0`~`level5`、`sharedassets0`~`sharedassets5.assets`
- **协作对齐**：本文档所有字段与 Hook 建议已对齐公告板 #7~#9 敲定的 `pack.json` Schema v1。

---

## 关键发现速览（高危阻塞项 Top 10）

1. **`I2Languages` 原生中文实为未完工残桩 + 启动自动切中文陷阱**：`resources.assets (path_id=1504)` 中 `Chinese (Simplified)` 的语言代码误写为 `"av"`（阿瓦尔语），全表 367 条中仅 16 条非空（12 条字体映射 + 4 条测试占位文本 `"你好"`）。但在简体中文 Windows 上，`LocalizationManager.SelectStartupLanguage()` 会自动切入 `"Chinese (Simplified)"`。
2. **`NotoSansSC-Regular SDF`（`path_id=1485`）单图集会爆图集**：虽为 `Dynamic` 且已绑定内置 10.56 MB 完整 `NotoSansSC-Regular` 源字体（`path_id=316`），但图集仅 `1024×1024`、采样字号 `90pt`、`padding=9`，且 **`m_IsMultiAtlasTexturesEnabled = false`**（已占 105 字形）。直接复用会在显示约 80~100 个汉字后全部变成方块。同时它不在 `ResourceManager` 中，`Resources.Load("NotoSansSC-Regular SDF")` 返回 `null`，必须从 `I2Languages.mSource.Assets` 获取。
3. **6 个字幕/计算器脚本切中文时存在 `chineseFont == null` 无判空赋值风险**：`AudioPlayer`、`VoicePlay`、`VoicePlayerThree`、`VoicePlayIris`、`MeditationPlayer`、`Calculator` 均直接执行 `subtitleText.font = chineseFont;` 不判空；二进制核查证实 **`level4` 中启用的 `VoicePlayerThree`（`pid=32824`）未绑定 `NotoSansSC-Regular SDF`**。
4. **`ConsoleHackAnimationLocalized` 与 `ConsoleTransferInterrupted` 存在 `== "Chinese"` 死分支 Bug**：两类均内置完整中文台词，但用 `LocalizationManager.CurrentLanguage == "Chinese"` 精确比对，在 I2 语言为 `"Chinese (Simplified)"` 时永不触发。
5. **`PhoneChatDialogueHelper.ContainsAsWholeWord` 存在中文分词致命 Bug**：该方法用 `char.IsLetterOrDigit(c)` 判定词边界；在 .NET 中汉字返回 `true`，导致任何中文关键词在无空格中文句子中匹配必返回 `false`。此外 `SetHintMessage` 直接走 Yarn 命令字节码而非 `Yarn.Unity.Localization` 字符串表。
6. **`WhereDidYouFind` 硬编码英文关键词**：`keywords = { "trash", "rubbish", "dumpster", "garbage" }`，需保留英文并由插件运行时追加中文同义词；`ForgotPasswordRadiant`、`FriendshipTest`、`UniversalLogin` 的自由问答同样建议“保留英文原答案 + 兼容中文答案”。
7. **`TabManager.Tab.pageName` 与 `TaskbarEntry.windowName` 是内部路由主键，绝不可直接改写**：仅可翻译 UI 显示文本（`TabManager.UpdateTabName` 写入的 `title.text`、`TaskbarEntry.appName`、`TaskbarGroup.displayName`）。
8. **`WindowsTTS` 存在三重中文致命缺陷**：(a) `CountWords()` 按空格分词，中文无空格被算作 1 词导致估算时长仅 ~2 秒、被 Watchdog 中途强杀；(b) `WriteHauntScript()` 用无 BOM UTF-8 写 `.ps1`，在 PowerShell 5.1 下中文乱码或语法报错；(c) 未筛选 `Language=804` 中文 SAPI5 语音，英文语音引擎会静默跳过汉字。
9. **`PDFDownloader` 与 `OpenLink.OpenEbook()` 根本不读 `StreamingAssets\RadiantPathEbook.pdf`**：`StreamingAssets` 中的 PDF 在全工程零引用；游戏实际从 Google Drive 下载并保存为 `Downloads\RadiantPathIntro.pdf`，或浏览器打开 Google Drive 链接。必须双点 Hook 重定向到本地中文 PDF。
10. **`level4`（`GameDuplicate.unity`）是正式流程使用的重置后主场景，绝非废弃副本**：通过 `RedirectAndLoadButtonProxy` 与 `level5 (ResetMenu.unity)` 中的 `StartScreen` 进入，必须完整汉化并同步应用全部插件 Hook。

---

## 1. 解谜与输入判定清单

### 1.1 密码、邮箱与关键词输入判定脚本

| 类名 | 关键字段（序列化/硬编码） | 判定方法与算法 | 绝不能翻译的原文/键值 | 可安全汉化的文案/组件 |
| :--- | :--- | :--- | :--- | :--- |
| `EmailKeywordError` | `TMP_InputField inputField`<br>`string keyword = "radiantlilyhan@gmail.com"`<br>`bool caseInsensitive = true`<br>`string errorMessage = "ACCESS DENIED: This address has been flagged."` | `CheckAndShow()`：按 `caseInsensitive` 检查 `inputField.text` 是否 `Contains(keyword)`，命中则将 `errorText.text` 设为 `errorMessage` 并显示。 | `keyword`（默认 `"radiantlilyhan@gmail.com"` 及场景中覆写值）；所有提示该邮箱地址的线索文本中的邮箱本体。 | `errorMessage`（默认 `"ACCESS DENIED: This address has been flagged."`）及 `errorText` 挂载对象。 |
| `InputFieldChecker` | `TMP_InputField inputField`<br>`GameObject gameobjectBlogButton`, `date`, `gameobjectErrorText` | `SubmitInput(string input)`：**硬编码** `if (input.ToLower().Contains("lilysworldxd"))` 命中则启用博客按钮与日期，否则激活 `gameobjectErrorText`。 | `"lilysworldxd"`（所有引导玩家输入的博客名/搜索词线索必须保留精确拼写）。 | `gameobjectErrorText` 下的错误提示 TMP。 |
| `FixedSequenceTMPInput` | `TMP_InputField input`<br>`string target = "20030325"`<br>`GameObject placeholderGO` | `ValidateChar(string, int, char)` / `ClampToTargetPrefix(string)`：拦截每次按键，强制输出 `target[insertionIndex]` 并设 `input.characterLimit = target.Length`。 | `target`（默认 `"20030325"` 及场景序列化值，日期/密码序列）。 | `placeholderGO` 下的占位提示文本。 |
| `WhereDidYouFind` | `TMP_InputField inputField`<br>`GameObject correctObject`, `incorrectObject`<br>`private string[] keywords = new string[4] { "trash", "rubbish", "dumpster", "garbage" };` | `CheckAnswer()`：取 `inputField.text.ToLower()`，循环检查 `text.Contains(value)`；命中则激活 `correctObject` 并关闭 `incorrectObject`（无 `conditionalModifier` 字段）。 | 硬编码英文关键词 `"trash"`, `"rubbish"`, `"dumpster"`, `"garbage"`。**强烈建议插件 Hook `CheckAnswer()` 或反射扩充 `keywords`**，追加中文同义词（如 `"垃圾桶"`, `"垃圾"`, `"垃圾箱"`, `"废物箱"`, `"垃圾堆"`）。 | `incorrectObject` 下的错误提示与问题标题 UI。 |
| `ForgotPasswordRadiant` | `TMP_InputField loginInput`, `securityInput`<br>`string[] loginAcceptedAnswers`, `securityAcceptedAnswers`（场景序列化） | `ValidateLogin()` / `ValidateSecurity()` -> `HasMatch(string[], string)` -> `Normalize(string)`：去首尾空白、`ToLowerInvariant()`、合并连续空白，然后**精确相等比对**（`==`）。 | `loginAcceptedAnswers`、`securityAcceptedAnswers` 原有英文条目不可覆盖删除。建议插件启动时向数组**追加**对应中文答案（需先由 `extractor` 导出场景序列化值确定语义）。 | `loginErrorMessage`、`securityErrorMessage` 对应的提示 UI。 |
| `FriendshipTest` | `List<Question> questions`（每项含 `List<string> acceptedAnswers`、`GameObject incorrectTextObject`）<br>`public string congratsMessage = "Congrats! You passed the test \ud83d\udc96";` | `Submit()` -> `IsAnswerCorrect(string, List<string>)` -> `Normalize(string)`：仅保留 `char.IsLetterOrDigit(c) \|\| char.IsWhiteSpace(c)`，转小写合并空格后做 **`Contains` 子串匹配**。 | 各题 `acceptedAnswers` 英文原值（同样建议插件按需追加中文同义词）。 | `congratsMessage`（注意原文含非 BMP 表情 `\ud83d\udc96`，建议译文省略或用常规符号）、`incorrectTextObject` 及题目 UI。 |
| `UniversalLogin` | `public List<Login> loginList`（支持 `CredentialMode.UsernamePassword` 与 `CredentialMode.AnswerFields`）；含 `correctUsername(s)`, `correctPassword(s)`, `credentialRoutes`, `loginPageAddress`, `pageAddress`, `lockedPageAddresses`, `redirectAddress`, `MainTabID`, `answerFields[].acceptedAnswers` | `AttemptLogin(Login, bool)`：账号密码模式用 `.ToLower()` 精确比对（`MatchesUsername`/`MatchesPassword`/`MatchesCredentials`）；`EvaluateAnswerFields(Login, bool)` -> `AnswerFieldMatches` -> `NormalizeAnswer`：去标点转小写后按 `answerContainsMatch` 做 `Contains` 或 `==`。 | 全部用户名、密码、`loginPageAddress`、`pageAddress`、`lockedPageAddresses`、`redirectAddress`、`MainTabID`；`answerFields[].acceptedAnswers` 英文原值（可向 `acceptedAnswers` 追加中文同义词）。 | 顶层 `WrongPasswordObject`、`Login.wrongPasswordObject`、`AnswerField.incorrectObject` 提示对象与表单标签 UI。 |
| `PasswordEnter` | `TMP_InputField passwordtext`<br>`public string correctPassword;`<br>`GameObject loading`, `secretDiary`, `passwordEntry`<br>`private ConditionalModifier cModifier` | `PasswordAttempt()`：**区分大小写精确匹配** `passwordtext.text == correctPassword`；命中则执行 `loadDiary()`，不匹配仅 `Debug.Log("incorrect")`（脚本本身无 `errorMessage` 字段）。 | `correctPassword` 及相关密码线索。 | `loading`、`passwordEntry`、`secretDiary` 下的界面文案。 |
| `CultLoginManager` | 硬编码 `Dictionary<string, string> validCredentials`：`{"user1":"Password1"}`, `{"user2":"Password2"}`, `{"user3":"Password3"}` | `AttemptLogin()`：用户名 `.ToLower()` 精确匹配，密码**区分大小写**精确匹配。 | `"user1"`, `"user2"`, `"user3"`, `"Password1"`, `"Password2"`, `"Password3"`。 | `errorMessage` 对应对象。 |
| `PalsterUsernamePw` | `private string correctUsername = "Admin";`<br>`private string correctPassword = "Password123";` | `public void Login()`：**区分大小写精确匹配**。 | `"Admin"`, `"Password123"`。 | `feedbackMessage` 对应对象。 |
| `WrongPasswordOnSubmit` | `public TMP_InputField inputField`<br>`public GameObject wrongPasswordObject` | `Awake()` 绑定 `inputField.onEndEdit.AddListener(OnEndEdit)`；`OnEndEdit(string _)` 在按下 Return/KeypadEnter 时无条件显示 `wrongPasswordObject`（无 `Update()`，不做任何文本比对）。 | 无。 | `wrongPasswordObject` 提示文本。 |
| `StartScreen` | `public string rightPassword;`（实测 `level1` 与 `level5` 序列化为 `"cat"`）<br>`public bool requiresPassword = true;` | `PlayGame()`：`string.Equals(passwordAnswer.text, rightPassword, StringComparison.OrdinalIgnoreCase)`。 | `rightPassword`（`"cat"`）及场景跳转字段 `fallbackNewGameScene`（默认 `"Game"`）、`overrideSceneName`（`"GameDuplicate"`）、`redirectSceneName`（`"ResetMenu"`）。 | `incorrectPassword`、`loading` UI 文本。 |
| `HowDidFindSystem` | `public TextMeshProUGUI inputField`<br>`public ConditionalModifier cModifier` | `Update()`：回车时仅判断 `inputField.text != string.Empty`（注意字段类型为 `TMPro.TextMeshProUGUI` 而非 `TMP_InputField`），接受任意非空文本（天然兼容中文）。 | 无。 | 相关提示 UI。 |

### 1.2 电话、计算器与问答系统

| 类名 | 关键字段与判定逻辑 | 绝不能翻译的原文/键值 | 可安全汉化的文案/组件 |
| :--- | :--- | :--- | :--- |
| `PhoneDialer` | C# 默认 `public string targetNumber = "8058069860";`，**二进制实测 `level2 (pid=46181)` 与 `level4 (pid=29262)` 中场景覆写为 `"4242399559"`**。`Call()` 做 `enteredNumber == targetNumber` 精确比对；不匹配时硬编码赋值 `errorText.text = "We do not recognize this number. Try again.";`（L183）。语音信箱字幕存于全局类型 `public SubtitleEntry[] voicemailSubtitles`（字段为 `text` / `chineseText`）。 | 号码 `"4242399559"`、`"8058069860"`、语音信箱中提及的 `"911"` 与网址 `"hopetherapycenter.com"`。 | L183 硬编码错误提示 `"We do not recognize this number. Try again."`；`voicemailSubtitles` 全部 9 条语音信箱字幕（含 `*ringing*` / `*beep*`）。 |
| `Calculator` | `OnEqualsPressed()`（L165-182）：判定 `if (expression == "0140" \|\| displayText.text == "140")` 触发 `cModifier.ApplyAllModificationsToAllConditionals()` 并输出彩蛋文本（中文时显示 `ohioChinese = "俄亥俄州"`，英文时 `ohioEnglish = "Ohio"`）；运算异常时输出硬编码 `"Error"`（L208）。 | 数字密码 `"0140"` / `"140"` 线索不可改。 | `"Ohio"`（已内置 `"俄亥俄州"`）、L208 `"Error"`（可改为 `"错误"`）。 |
| `QuizManager` | `public string[] questions`（场景序列化），`private int currentQuestion`。`private void OnAnswerSelected(Answer ans)` 仅用枚举 `Answer.Yes/No/Maybe` 判定，**无文本比对**。`UpdateUI()`（L163）硬编码按钮文案 `nextButtonText.text = ((currentQuestion == questions.Length - 1) ? "Finish" : "Next");`。 | Conditional 存档/状态键：`"QuizStarted"`, `"QuizCompleted"`, `"QuizQuestionIndex"`, `"QuizAnswers"`。 | 全部 `questions[]` 题目文本、L163 `"Next"` / `"Finish"`、结果面板 UI。 |
| `SimpleQuizManager` | `public QuizQuestion[] questions`（全局 `QuizQuestion` 含 `questionText`, `yesLabel`, `maybeLabel`, `noLabel`）。`private void OnAnswerSelected(SimpleQuizAnswer ans)` 仅用枚举 `SimpleQuizAnswer` 判定，**无文本比对**。`Start()`（L87）硬编码 `"No questions assigned."`；`UpdateUI()`（L129）硬编码 `"Finish"` / `"Next"`。 | 无解谜关键词。 | `questionText` / `yesLabel` / `maybeLabel` / `noLabel`、`"Next"` / `"Finish"`、`"No questions assigned."`。 |

### 1.3 超链接点击、浏览器网址、标签页与任务栏

1. **`TMPLinkClickHandler`**（`TMPLinkClickHandler.cs`）：空壳 `MonoBehaviour`（仅 `[RequireComponent(typeof(TextMeshProUGUI))]`，无任何逻辑）。
2. **`TMPro.TMP_TextEventHandler`**：每帧调用 `TMP_TextUtilities.FindIntersectingLink(m_TextComponent, Input.mousePosition, m_Camera)`，命中时通过 `onLinkSelection` 回调传出 `(linkInfo.GetLinkID(), linkInfo.GetLinkText(), index)`。
3. **`LinkButton`**（`LinkButton.cs`）：`OnPointerClick` 调用 `TMP_TextUtilities.FindIntersectingLink`，读取 `string linkID = _text.textInfo.linkInfo[num].GetLinkID()`，同时触发 `onClickWithID.Invoke(linkID)`（常直接作为目标网址送入 `AddressBarSystem`）以及精确匹配 `onLinkClicked[i].linkID == linkID`。
4. **`TabHook`**（`TabHook.cs`）：当 `useLinkEvent == true` 时，`Update()` 要求 `FindIntersectingLink(text, mousePos, cam) != -1` 才触发标签页跳转。
   - **铁律**：所有 TMP 富文本和 Yarn 台词中的 `<link="ID">显示文本</link>` 必须**原封不动保留 `<link="ID">` 与 `</link>` 标签及 `ID` 本身**，只翻译中间的显示文本！
5. **浏览器地址与网页系统**（`AddressBarSystem`, `Website`, `Webpage`, `HistoryEntry`, `SwitchPanel`, `DressupController`, `DressupControllerBackupSystem`）：
   - `AddressBarSystem.OnAddressSubmitted(string input)` 将用户输入与各 `Website.Page.pageAddresses` 做不区分大小写精确匹配，并调用 `DebugConsole.TryUnlockWithCode(input)`。
   - **绝不可翻译的内置地址/标识符**：
     - `"404Tab"`, `"404"`, `"New Tab"`, `"history"`
     - `"GalleryViewAddress"`, `"galleryreturnaddress"`, `"defaultgalleryreturnaddress"`
     - `"PlayGameAddress"`, `"FinishedGamePageAddress"`
     - `"girlygames.com/dressup"`, `"girlygames.com/dressupcomplete/id:6565"`
     - 所有 `Website.MainTabID`、`Website.Page.pageAddresses`、`Webpage.webAddress`、`Webpage.defaultPageAddress`（如 `lilysworldxd.com/...`、`hopetherapycenter.com` 等）。
6. **`TabManager`（高危坑点）**：
   - `TabManager.Tab.pageName` 与 `Website.MainTabID` 既是路由查找键（`TabManager.cs` L664, 725, 747, 813, 832, 885, 940, 1227, 1265, 1309, 1426 等 30+ 处直接用 `==` 比对 `pageName`），又会直接传入 `TabManager.UpdateTabName(int index, string newName)`（L1434）显示在标签页按钮上。
   - **规则**：**严禁修改 `Tab.pageName`、`Website.MainTabID`、`startTab`（`"Blog"`）**！插件应 Hook `TabManager.UpdateTabName(int index, string newName)`，仅在渲染到 `TabButtonCache.title.text` 时将 `newName` 查表替换为中文标签名。
7. **`TaskBar` / `TaskbarEntry` / `TaskbarGroup`**：
   - **绝不可翻译的键**：`TaskbarEntry.windowName`、`TaskbarEntry.groupId`、`TaskbarGroup.id`、`TaskbarGroup.defaultWindowName`、`TaskBar.MinimizedWindowsKey`（`"Taskbar_MinimizedWindows"`）。
   - **可安全翻译**：`TaskbarEntry.appName`、`TaskbarGroup.displayName`（纯 UI 显示标签）。

### 1.4 邮件、日记、聊天与 Yarn 对话交互

1. **`EmailInbox` 与 `switchEmails`**：纯按钮点击 `SetActive` 切换，**无任何文本比对**。邮件标题/正文均可安全汉化，但须保留正文中的密码、邮箱（如 `radiantlilyhan@gmail.com`）、网址及 `<link="ID">...</link>` 链接 ID。
2. **`JournalController`**（`JournalController.cs`）：
   - `List<LilyMessage> messages` 每项含 `string ID`（查找键，L118 硬编码 `"Default"`，L141 `m.ID == ID`，**绝不可翻译**）与 `string message`（可安全汉化）。
   - **打字机警告**：当 `usesTypewriter == true` 时，`PlayMessageWithTypewriter()`（L163-167）逐 `char` 拼接 `textMeshPro.text += c`。BMP 汉字安全，但**译文不可插入 TMP 富文本标签**（否则打字过程中会暴露 `<color=...>` 源码）。
3. **`DialogueController`**：`nextNodeName`（默认 `"NextConversation"`）是 Yarn 节点名，**绝不可翻译**。
4. **`ChatManager` / `ChatDialogueView` / `ChatUnreadNotifier` / `SpeakerDatabase` / `TextInput`**：
   - `SpeakerDatabase`（L61, 146）：强制要求存在 `speakerID == "Me"` 与 `"Friend"` 的配置；无 Steam/主播模式回退名见第 4 节。
   - `ChatUnreadNotifier.IsPlayerLine`：检查 `line.CharacterName == "Me"` 及 `text.StartsWith("Me:", StringComparison.Ordinal)`。
   - `PhoneChatDialogueHelper.CreateBubbleFromHistory`（L2643-2650）：按 `StringComparison.Ordinal` 剥离 `"Me:"` 与 `"Them:"` 前缀。
   - `ChatManager.AddLine`：按精确层级路径查找子物体 `"Avatar"`、`"TextContainer/UsernameText"`、`"TextContainer/BodyText"`。
   - `TextInput`：`[YarnCommand("WaitForAnswer")]` 将 `$answer` 设为 `inputField.text.Trim().ToLower()`。
   - **规则**：**绝不可翻译 Yarn 说话人前缀（`Me:`、`Them:`、`Friend:` 等）及 `SpeakerProfile.speakerID`**。
5. **`Yarn.Unity.Example.PhoneChatDialogueHelper`（4302 行）与 `Yarn.Unity.Example.SecLinkDialogue`（334 行）——核心逆向发现**：
   - 二者位于命名空间 `Yarn.Unity.Example` 下，向 `DialogueRunner` 注册核心 Yarn 命令：`WaitForPlayerAnswer`、`SetCorrectAnswers(string keywordsCSV)`、`StripForCorrectAnswers(string substringsCSV)`、`SetHintMessage(string)`、`ResponseTargetBegin`、`ResponseTargetEnd`、`TerminateResponse`、`Me`、`Them` 等（`PhoneChatDialogueHelper` 另含 `EnableApplicationLink`、`EnableWebsiteLink`、`EnableAddToGalleryLink`、`cwait`、`showTypingIndicator`）。
   - **问题 1 — `"help"` 提示触发**：两类均写死 `text.Equals("help", StringComparison.OrdinalIgnoreCase)`（`PhoneChatDialogueHelper` L4185、L4227；`SecLinkDialogue`）才弹出 `hintMessage`。建议 `plugin-dev` Hook 使其同时接受 `"帮助"` / `"提示"`（并保持 `"help"` 有效）。
   - **问题 2 — `SetHintMessage` 绕过 Yarn 字符串表**：提示语直接作为 Yarn 命令参数编码在编译后的 `.yarn` 字节码里，**不经过 `Yarn.Unity.Localization`**！`plugin-dev` 必须 Hook `Yarn.Unity.Example.PhoneChatDialogueHelper.SetHintMessage(string markdown)` 和 `Yarn.Unity.Example.SecLinkDialogue.SetHintMessage(string message)` 对参数查表翻译。注意 `private` 方法 `PhoneChatDialogueHelper.ParseMarkdown` 会将 Markdown `[显示文字](url)` 转为 `<link="url">显示文字</link>`，并解析 `[color=...]...[/color]`，翻译提示语时**必须保留 `(url)` 与 `[color=...]` 语法**。
   - **问题 3（致命 Bug）— `private static bool PhoneChatDialogueHelper.ContainsAsWholeWord(string haystack, string keyword)`（L3947-3984，以及 `private static bool IsWordChar(char c)`）**：
     ```csharp
     // 源码逻辑（Yarn.Unity.Example.PhoneChatDialogueHelper，均为 private static）：
     private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';
     // 在匹配 keyword 前后要求 !IsWordChar(haystack[start - 1]) && !IsWordChar(haystack[end])
     ```
     在 .NET 中，**所有中文汉字的 `char.IsLetterOrDigit(c)` 均返回 `true`**。若向 `SetCorrectAnswers` / `StripForCorrectAnswers` 注入中文关键词（例如 `"垃圾桶"`），当玩家输入无空格中文句子 `"我在垃圾桶找到的"` 时，前后汉字都被判定为词字符，**`ContainsAsWholeWord` 必返回 `false` 导致卡关**！
     - **修复方案（`plugin-dev` 必做）**：Harmony Prefix 拦截 `Yarn.Unity.Example.PhoneChatDialogueHelper.ContainsAsWholeWord(string haystack, string keyword)`（`private static`，须用 `AccessTools.Method` 定位）：若 `keyword` 含任意 CJK 字符（`>= 0x4E00`），直接返回 `haystack.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0`（跳过 `IsWordChar` 边界检查）；英文关键词维持原整词逻辑。同时可 Hook `SetCorrectAnswers` / `StripForCorrectAnswers` 保留英文原关键词并按映射表追加中文同义词。

### 1.5 动态占位符、富文本标签与状态键白名单（绝不可翻译）

| 类型 | 精确符号 / 模式 | 消费脚本 |
| :--- | :--- | :--- |
| 运行时文本占位符 | `[adminname]`、`[date]` | `AdminNameUpdater`、`DateUpdater`、`DateUpdaterV2`、`FutureDateUpdater` |
| 恐吓/TTS 占位符 | `{name}` | `NotepadTyper.ApplyParams`、`WindowsTTS.PrepareText/TypeAndSpeak/WriteHauntScript` |
| 表情精灵占位符 | `[party]`、`[watermelon]`、`[alien]` | `EmojiReplacer.ReplaceKeywords`（替换为 `<sprite asset="..." name="...">`） |
| 富文本与 Markdown | `<link="ID">...</link>`、`[显示文](url)`、`[color=...]...[/color]`、TMP `<color>`/`<b>`/`<u>`/`<s>`/`<sprite>` | `LinkButton`、`TabHook`、`TMP_TextEventHandler`、`PhoneChatDialogueHelper.ParseMarkdown` |
| Yarn 语法与角色前缀 | `{0}`, `{1}`, `{$adminName}`, `{$answer}`, `{$stripCorrectAnswer}`, 行首 `Me:` / `Them:` / `Friend:` | `YarnSpinner.Unity`、`ChatUnreadNotifier`、`PhoneChatDialogueHelper` |
| I2.Loc 控制标签 | `[i2nt]...[/i2nt]`、`[i2s_...]` | `I2.Loc.LocalizationManager` |
| Conditional / Save 键 | `"GameState"`, `"PRINTER_USED"`, `"FIND_GUN_BAG"`, `"FINISH_PAINTING"`, `"PHONE_ANSWERED"`, `"endEscapeRoom"`, `"ScaryItemRemoved"`, `"lilyLetter"`, `"Purple"`/`"Blue"`/`"Pink"`/`"Yellow"`, `"Default"`, `"Taskbar_MinimizedWindows"`, `"QuizStarted"`, `"QuizCompleted"`, `"QuizQuestionIndex"`, `"QuizAnswers"` | `ObjectiveManager`、`PhoneObjectiveController`、`JournalController`、`TaskBar`、`QuizManager`、`ChangeBGColor` |

### 1.6 对 `pack.json` 保护字段的直接建议

- **`protectedTexts`（至少收录）**：`radiantlilyhan@gmail.com`, `lilysworldxd`, `20030325`, `4242399559`, `8058069860`, `0140`, `140`, `cat`, `Admin`, `Password123`, `user1`, `user2`, `user3`, `Password1`, `Password2`, `Password3`, `trash`, `rubbish`, `dumpster`, `garbage`, `help`, `hopetherapycenter.com`, `girlygames.com/dressup`, `girlygames.com/dressupcomplete/id:6565`, `404Tab`, `New Tab`, `history`, `GalleryViewAddress`, `galleryreturnaddress`, `defaultgalleryreturnaddress`, `PlayGameAddress`, `FinishedGamePageAddress`, `Blog`, `lilypad89`, `Simonb`。
- **`protectedRegexes`（建议收录）**：
  - `^[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}$`（纯邮箱输入框/线索文本）
  - `^(https?://)?[a-zA-Z0-9.-]+\.(com|net|org|cn|io)(/[^\s]*)?$`（纯 URL/地址栏字符串）
  - `^\d{4,}$`（纯数字密码/电话号/日期码）

---

## 2. 原生中文通道与字体机制

### 2.1 `I2Languages` 资产二进制实测审计

资产位置：`resources.assets`（`path_id = 1504`，通过 `Resources.Load("I2Languages")` 加载，类型为 `I2.Loc.LanguageSourceAsset`）。

- **`mLanguages`（共 3 列）**：
  1. `[0]` `Name = "English (United States)"`，`Code = "en-US"`，`enabled = true`（314 / 367 条非空）
  2. `[1]` `Name = "Chinese (Simplified)"`，**`Code = "av"`**（错误代码，实为阿瓦尔语而非 `zh-CN`），`enabled = true`（**仅 16 / 367 条非空**）
  3. `[2]` `Name = "Description"`，`Code = ""`，`enabled = true`（0 / 367，导入 CSV 时的残余备注列）
- **关键开关**：`IgnoreDeviceLanguage = false`，`OnMissingTranslation = MissingTranslationAction.Fallback (1)`。
- **16 条非空中文条目全貌**：
  - 12 条为 `eTermType.TextMeshPFont`（次级字体 Term，值均为 `"NotoSansSC-Regular SDF"`）。
  - **仅 4 条为正文 Text Term，且译文全部是开发测试占位词 `"你好"`**（对应 Term：`"new year's resolutions!!"`、`"IRIS I'M DELETING THIS"`、`"Chinese"`、`"english"`）。
- **启动自动切中文陷阱**：在简体中文 Windows 系统上，`LocalizationManager.SelectStartupLanguage()` 检测到 `Application.systemLanguage == SystemLanguage.ChineseSimplified` 后会自动切到 `"Chinese (Simplified)"`。若插件不接管 `I2.Loc` 与以下原生分支，玩家开局就会同时遇到 4 处 `"你好"`、2 处音频字幕首句 `"这里记"` 以及单图集爆裂/空字体报错。

### 2.2 全工程 `LocalizationManager.CurrentLanguage` 消费者与原生 Bug 审计

| 类名 | 场景分布（`level1`~`level5`） | 语言判定方式与行号 | 字体切换与空指针风险 | 实际控制的内容与结论 |
| :--- | :--- | :--- | :--- | :--- |
| `I2.Loc.Localize` | 各场景挂有 `Localize` 的 TMP | 读取当前 `I2Languages` 选中列 | 通过 `SecondaryTerm` 切换字体 | 主框架仅 4 条垃圾中文 `"你好"`；插件可 Hook `LocalizationManager.TryGetTranslation` 或 `Localize.OnLocalize` 注入 `pack.json` 的 `i2Terms`。 |
| `I2.Loc.SetLanguage` | `level1` (2), `level5` (2) | `ApplyLanguage()` 调用 `LocalizationManager.CurrentLanguage = _Language;` | 无 | 标题页/重置页的语言切换按钮。 |
| `I2.Loc.SetLanguageDropdown` | 未见挂载（库脚本） | 下拉框切换 I2 语言 | 无 | 通用库组件。 |
| `LocalizeManager` | 编辑器工具脚本 | 仅含 `[ContextMenu]` 批量启用/禁用场景中已有 `Localize` 组件（`EnableAllLocalizeComponents` / `DisableAllLocalizeComponents`） | 无 | **运行时无任何逻辑**。 |
| `Calculator` | `level2` (1) | L177/223：`Contains("Chinese") \|\| Contains("中文")` | `displayText.font = chineseFont;` **无判空**（`level2` 已绑 pid=1485） | 控制 0140 彩蛋输出 `"俄亥俄州"` / `"Ohio"`。 |
| `PhoneDialer` | `level2` (1), `level4` (1) | L251：`Contains("Chinese")` | 有判空 `if (tMP_FontAsset != null)`（均已绑 pid=1485） | 控制 9 条语音信箱 `SubtitleEntry[] voicemailSubtitles` 的 `chineseText`（均为空，回落 `text`）。 |
| `VideoSubtitles` | `level2` (7), `level4` (6) | L89：`Contains("Chinese")` | 有判空 `if (tMP_FontAsset != null)`（全部 13 个均已绑 pid=1485） | 控制 `VideoSubtitleEntry.chineseText`（回落 `englishText`）。 |
| `VoiceNotePlayer` | `level2` (9), `level4` (9) | L209：`Contains("Chinese")` | 有判空 `if (tMP_FontAsset != null)`（全部 18 个均已绑 pid=1485） | 控制 3 组共 8 条硬编码字幕的 `chineseText`（全为空 `""`）。 |
| `AudioPlayer` | `level2` (2，其中 1 禁用) | L780：`Contains("Chinese")` | L784 `subtitleText.font = tMP_FontAsset;` **无判空**（禁用项 pid=36643 未绑） | 控制 58 条硬编码字幕的 `chineseText`（仅第 1 条为 `"这里记"`，余 57 条空）。 |
| `VoicePlay` | `level2` (2，其中 1 禁用) | L730：`Contains("Chinese")` | L734 `subtitleText.font = tMP_FontAsset;` **无判空** | 控制 44 条硬编码字幕的 `chineseText`（仅第 1 条为 `"这里记"`，余 43 条空）。 |
| `MeditationPlayer` | `level2` (1) | L439：`Contains("Chinese")` | L443 `subtitleText.font = tMP_FontAsset;` **无判空** | 控制 7 条硬编码字幕的 `chineseText`（全为空 `""`）。 |
| `VoicePlayerThree` | `level4` (1，**启用中**) | L668：`Contains("Chinese")` | L672 `subtitleText.font = tMP_FontAsset;` **无判空，且实测 `pid=32824` 未绑定 `chineseFont`（NULL）！** | 控制 27 条硬编码字幕的 `chineseText`（全为空 `""`）。切中文必把 `subtitleText.font` 置为 `null`！ |
| `VoicePlayIris` | `level2` (3，1 启用 2 禁用) | L488：`Contains("Chinese")` | L492 `subtitleText.font = tMP_FontAsset;` **无判空** | 控制 8 条硬编码字幕的 `chineseText`（全为空 `""`）。 |
| `ConsoleHackAnimationLocalized` | `level2` (1) | L24：`CurrentLanguage == "Chinese"` **（原生 Bug：精确匹配）** | 不切换字体 | 已内置完整中文黑客动画，但在 `"Chinese (Simplified)"` 下永不触发！ |
| `ConsoleTransferInterrupted` | `level2` (1) | L23：`CurrentLanguage == "Chinese"` **（原生 Bug：精确匹配）** | 不切换字体 | 已内置完整中文传输中断动画，但在 `"Chinese (Simplified)"` 下永不触发！ |
| `FlavorTextTrigger_UI` & `PhoneObjectiveController` | `level2` (11 + 1) | 不直接查 I2；优先读隐藏模板 `localizedTemplate.text`（若挂有 `Localize` 则受 I2 驱动），否则退回 `fallbackEnglish` / `subtitleFallbackEnglish` | 无 | 需确保场景中隐藏模板 `localizedTemplate` 与回退字段均被汉化（或 Hook 显示方法）。 |

### 2.3 `YarnSpinner.Unity` 与原生中文的彻底解耦

- `YarnSpinner.Unity`（`TextLineProvider.GetLocalizedLine` -> `YarnProject.GetLocalization(textLanguageCode).GetLocalizedString(line.ID)`）**完全不读取 `I2.Loc.LocalizationManager`**。
- 实测全游戏 4 个 `YarnProject`（`SeclinkChat`、`SteamChatProject`、`Phone Chat Program`、`AlexSeclink`）各自仅含一份名为 `"en"` 的 `Yarn.Unity.Localization` 资产（合计 739 条唯一 `line:xxx`）。
- **最佳注入机制**：`Yarn.Unity.Localization.GetLocalizedString(string key)` 源码逻辑为先查 `_runtimeStringTable`，未命中再查 `_stringTable`；且公开方法 `public void AddLocalizedString(string key, string value)` 可直接写入 `_runtimeStringTable`。因此 `plugin-dev` 可通过 Harmony Postfix/Prefix 在 `Yarn.Unity.Localization.GetLocalizedString(string key)`（或 `TextLineProvider.GetLocalizedLine`）按 `pack.json` 的 `yarnByProject` / `yarnLines` 直接返回中文译文，且无需触碰 Yarn 项目资产文件。

### 2.4 `TMPFontEnforcer` 行为分析

- 位置：`level2` 共 2 个实例。`Awake()` 与 `OnEnable()` 调用 `ForceFont()`，强制把自身及所有子物体（`includeInactive: true`）的 `TMP_Text.font` 改为 `fontToForce`，若指定 `referenceForMaterial` 则同步覆盖 `fontSharedMaterial`，随后调用 `ForceMeshUpdate()`。
- **兼容性结论**：因为 TMP 缺字回退在排版阶段自动查询全局 `TMP_Settings.fallbackFontAssets`，即使 `TMPFontEnforcer` 强制覆盖了主字体与材质，只要全局 fallback 链配置正确，中文依然会正常渲染，**无需破坏 `TMPFontEnforcer` 本身的英文字体风格**。

### 2.5 `NotoSansSC-Regular SDF`（`path_id=1485`）与全游戏 89 种 TMP 字体 / Shader 二进制实证

通过直接解析 `resources.assets` 与 `sharedassets2.assets` 的 Unity SerializedFile v22 字节流，确认以下事实：

1. **全游戏 `TMP_FontAsset` 总量：89 个**（`resources.assets` 21 个 + `sharedassets2.assets` 68 个）：
   - **AtlasPopulationMode 分布**：88 个 `Dynamic`，仅 1 个 `Static`（`LiberationSans SDF`，`resources.assets pid=1517`，即 `TMP_Settings.defaultFontAsset`）。
   - **Shader 分布（100% 为 SDF 着色器，0 个 Bitmap 字体）**：
     - `TextMeshPro/Distance Field`（`resources.assets pid=248`）：**84 个**（含 `NotoSansSC-Regular SDF`）
     - `TextMeshPro/Mobile/Distance Field`（`resources.assets pid=284`）：**5 个**
2. **`NotoSansSC-Regular SDF`（`resources.assets`, `path_id = 1485`）精确二进制参数**：
   - `m_Version = "1.1.0"`
   - **`m_AtlasPopulationMode = 1`（`AtlasPopulationMode.Dynamic`）**
   - **`m_SourceFontFile`**：指向 `resources.assets` 内嵌的 **`NotoSansSC-Regular`（`path_id = 316`，完整源字体文件，体积 10,560,750 字节 = 10.56 MB）**
   - `m_FaceInfo`：`familyName = "Noto Sans SC"`，`pointSize = 90`，`unitsPerEM = 1000`
   - `m_AtlasWidth = 1024`，`m_AtlasHeight = 1024`，`m_AtlasPadding = 9`，`m_AtlasRenderMode = 4165`（`GlyphRenderMode.SDFAA`）
   - `m_GlyphTable.Count = 106`（已预烤 105 个字形）
   - **`m_IsMultiAtlasTexturesEnabled = false`**（致命短板：90pt + padding 9 在单张 1024×1024 图集里仅能再容纳极少汉字，实际游戏中必然溢出变方块！）
   - **资源寻址陷阱**：`ResourceManager` 中**不存在** `"NotoSansSC-Regular SDF"` 路径，`Resources.Load<TMP_FontAsset>("NotoSansSC-Regular SDF")` 返回 `null`！它仅通过 `I2Languages`（`pid=1504`）的 `mSource.Assets` 数组被引用。
3. **`TMP_Settings`（`resources.assets`, `path_id = 1522`）**：
   - `m_defaultFontAsset` = `LiberationSans SDF`（`pid=1517`）
   - `m_fallbackFontAssets` = **空列表（Count = 0）**
4. **旧版 `UnityEngine.UI.Text` 实测分布**：
   - `level0`~`level5` 场景内直接挂载的 `UnityEngine.UI.Text` 为 **0 个**。
   - `resources.assets` 预制体/内置资产中含 **116 个** `UnityEngine.UI.Text`；且 `SimpleVideoPlayerUI.playPauseLabel` 与 `SimpleVideoPlayerUIScrubFix.playPauseLabel` 字段类型均为 `UnityEngine.UI.Text`。

### 2.6 全游戏 89 种 TMP 字体与旧版 `UI.Text` 零报错中文回退方案

**材质/Shader 兼容性源码证明**（`Unity.TextMeshPro.dll` -> `TMP_MaterialManager.GetFallbackMaterial(Material sourceMaterial, Material targetMaterial)`，L318-332）：
当任意主字体发生缺字回退时，TMP 会**以主字体的 `sourceMaterial` 为模板克隆新材质**（完整保留主字体的 Shader、Outline、Underlay/Drop Shadow、Glow、FaceColor 及 ScrollRect/RectMask2D 的 Stencil 裁剪参数），仅从回退字体材质复制 `_MainTex`、`_TextureWidth`、`_TextureHeight`、`_GradientScale`、`_WeightNormal`、`_WeightBold`。由于全游戏 89 种 TMP 字体**全部使用带 `_GradientScale` 的 SDF Shader**（`TextMeshPro/Distance Field` 或 `TextMeshPro/Mobile/Distance Field`），使用 `GlyphRenderMode.SDFAA` 生成的动态回退字体可与全部 89 种主字体**100% 材质兼容、零 Shader 报错、保留原美术描边/阴影特效**。

**推荐落地步骤（给 `plugin-dev`）**：

1. **获取内置 10.56 MB 源字体（无需外带字体文件即可开箱即用，亦支持 `fontOverrides` 加载外部 TTF/OTF）**：
   - 触发加载 `var i2 = Resources.Load<I2.Loc.LanguageSourceAsset>("I2Languages");`
   - 从 `i2.mSource.Assets`（或 `Resources.FindObjectsOfTypeAll<TMP_FontAsset>()`）定位原版 `NotoSansSC-Regular SDF`（`notoOrig`），取 `Font sourceFont = notoOrig.sourceFontFile;`（即内置 10.56 MB `NotoSansSC-Regular`）。若异常为 null，兜底 `Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei" }, 48)`。
2. **创建高容量多图集动态 SDF 回退字体**：
   ```csharp
   var cnFallback = TMP_FontAsset.CreateFontAsset(
       sourceFont,
       samplingPointSize: 48,        // 48pt 兼顾清晰度与图集容量（单张 2048 可容 ~1200+ 汉字）
       atlasPadding: 5,
       renderMode: GlyphRenderMode.SDFAA,
       atlasWidth: 2048,
       atlasHeight: 2048,
       atlasPopulationMode: AtlasPopulationMode.Dynamic,
       enableMultiAtlasSupport: true  // 关键！杜绝爆图集变方块
   );
   cnFallback.name = "LilysWorldCN_NotoSansSC_Dynamic";
   DontDestroyOnLoad(cnFallback);
   ```
   （`CreateFontAsset` 默认绑定已打入包的 `TextMeshPro/Mobile/Distance Field`；若需与多数主字体完全同 Shader，可按需切到 `notoOrig.material.shader`，两者均为 SDF 且全套属性齐备。）
3. **注册为全局 TMP 回退链**：
   - 将 `cnFallback` 插入 `TMP_Settings.fallbackFontAssets`（注意 `TMP_Settings.fallbackFontAssets` 为**只读静态属性**，仅公开 getter，指向 `TMP_Settings.instance.m_fallbackFontAssets`；若底层私有字段 `m_fallbackFontAssets` 为 `null`，需通过反射 `BindingFlags.Instance | BindingFlags.NonPublic` 初始化为 `new List<TMP_FontAsset>()`），同时加入 `TMP_Settings.defaultFontAsset.fallbackFontAssetTable`。
   - 此举自动覆盖全游戏 89 种 TMP 字体（含 `TMPFontEnforcer` 管控节点与运行时动态实例化预制体），且英文/数字/ASCII 依然沿用原英文字体的复古像素/手写风格，仅汉字与中文标点无缝回退到 `cnFallback`。
4. **修复原版 `NotoSansSC-Regular SDF` 与 6 个脚本的 `chineseFont == null` 缺陷**：
   - 对 `notoOrig` 执行 `notoOrig.isMultiAtlasTexturesEnabled = true;` 并将 `cnFallback` 加入 `notoOrig.fallbackFontAssetTable`。
   - 在场景加载回调（`SceneManager.sceneLoaded`）或各播放器的 `UpdateSubtitles` / `Start` Hook 中，若 `chineseFont == null` 或等于 `notoOrig`，统一替换为 `cnFallback`，彻底消除 `VoicePlayerThree (level4 pid=32824)` 等类的空字体赋值风险。
5. **旧版 `UnityEngine.UI.Text` 兜底**：
   - 对所有被翻译的 `UnityEngine.UI.Text`（含 `SimpleVideoPlayerUI.playPauseLabel`、`SimpleVideoPlayerUIScrubFix.playPauseLabel` 及动态加载的预制体），检查 `uiText.font`：若为内置 `Arial` 或缺失 CJK 字形，直接替换为上述同一份 `sourceFont`（内置 10.56 MB `NotoSansSC-Regular` 的 `UnityEngine.Font` 对象）或 `Font.CreateDynamicFontFromOSFont` 动态字体。

---

## 3. 特殊系统交互

### 3.1 `NotepadTyper`（真实 Windows 记事本打字恐吓）

- **继承与路径**：`NotepadTyper : ScareSafety`（`level2` 1 个实例）。
- **原生本地化为死代码**：源码（L243-250）用 `#if I2LOC` 包裹 `LocalizationManager.TryGetTranslation(m.term, out ...)`；游戏发行版**未定义 `I2LOC` 宏**，因此反编译结果中 `_localize` 与 `ScareMessage.term` 完全未被读取，`Localize(ScareMessage m)` 直接返回 `ApplyParams(m.text)`。
- **硬编码默认值与占位符**：
  - `_message.text = "I CAN SEE YOU.\nGET OUT."`
  - `_messages` 默认 4 条：`"I SEE YOU."`, `"BEHIND YOU."`, `"GET OUT."`, `"TOO LATE."`
  - 占位符：`{name}` -> 替换为 `SafeUserName()`（L271-282：直接取 `Environment.UserName`，异常或空值时回退 `"friend"`）。
- **Win32 打字机制与中文兼容性分析**：
  - 声明：`[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "PostMessageW")] private static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);`
  - 发送循环（单窗协程 `private IEnumerator TypeRoutine(string text)` L425-599，`PostMessage(edit, 258u, ...)` 位于 L562；多窗协程 `MultiWindowRoutine()` / `SequentialMulti(List<int>)` 调用 `private IEnumerator TypeInto(IntPtr hwnd, IntPtr rich, string text)`）：逐个 UTF-16 `char c = text[i]` 发送 `WM_CHAR (258u)`，`wParam = (IntPtr)(ushort)c`（`\n` 转为 `\r = 13`），每字符间隔 `_charDelay`（默认 `0.09f` 秒）。
  - **BMP 中文兼容结论**：常用简体汉字（`U+4E00..U+9FFF`）与全角标点均在 UTF-16 基本多文种平面（单 `char`）内，Win10 经典 `Edit` 控件与 Win11 新版 `RichEditD2DPT` 控件（代码 L324-345 均已适配查找）对 `PostMessageW(WM_CHAR)` 单 `ushort` 汉字均正常上屏。
  - **严格禁令**：译文**绝对不能包含非 BMP 字符**（如 Emoji、CJK 扩展 B 区字），因为 `text[i]` 会将 UTF-16 代理对拆成两次间隔 90ms 的 `WM_CHAR`，在记事本中会打出乱码或丢失。
- **最佳 Hook 点**：
  - Harmony Prefix/Postfix 拦截 `private string NotepadTyper.Localize(NotepadTyper.ScareMessage m)`：先按 `m.text` 从 `pack.json` 的 `components.notepadAndTts` / `exactTexts` 查得中文译文（保留 `{name}`），再执行 `ApplyParams(...)` 返回。
  - 优点：`EstimateMultiSeconds()`、`Watchdog`、`Trigger()` 下的单窗 `TypeRoutine(string)` 与多窗 `MultiWindowRoutine()` / `SequentialMulti(...)` 均统一经由 `Localize()` 取值，且时长估算自动按中文字符数重新计算，不会触发超时强杀。

### 3.2 `WindowsTTS`（PowerShell SAPI5 语音朗读）

- **继承与默认值**：`WindowsTTS : ScareSafety`；默认 `VoiceLine.text = "I can see you, {name}."`，`SafeUserName()` 无用户名回退 `"friend"`（L971/975），占位符 `{name}`。
- **三大中文致命 Bug（必须由 `plugin-dev` 全部修复）**：
  1. **Bug #1 — `CountWords(string s)`（L730-738）按空白分词导致 Watchdog 中途强杀**：
     - 源码仅按 `' ', '\n', '\r', '\t'` 拆分词数；一句 15 个汉字的无空格中文被算作 `1` 词，`EstimateSeconds()` 估出约 2 秒，`WatchProcess` / `Watchdog` 会在语音刚念出 2 秒时直接 `Kill()` 掉 `powershell.exe`！
     - **修复**：Harmony Postfix 拦截 `WindowsTTS.CountWords(string s)`，统计字符串中 CJK 字符数，将返回值修正为 `原英文词数 + Mathf.CeilToInt(cjkCount * 0.65f)`（或支持 `pack.json` 中 `ttsOverrides[en].durationSeconds` 显式覆盖时长）。
  2. **Bug #2 — `WriteHauntScript`（L887, L816）无 BOM UTF-8 导致 PowerShell 5.1 乱码/语法错**：
     - `File.WriteAllText(ps1Path, ...)` 与写入 `haunt_line_*.txt` 默认使用无 BOM UTF-8。Windows PowerShell 5.1（`powershell.exe -File`）读取无 BOM `.ps1` 时会按系统 ANSI 代码页（简体中文系统为 GBK/CP936）解码，导致内联中文全部乱码甚至引号闭合失败！
     - **修复**：Harmony Postfix 拦截 `WindowsTTS.WriteHauntScript(...)`（或重用其生成路径），将 `.ps1` 与 `haunt_line_*.txt` 用 `new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)`（UTF-8 with BOM）重新写入；同时 `BuildSequencePs` 经命令行 `-Command` 传参时若含中文，建议在 `LaunchHidden` 中改用 `-EncodedCommand <Base64 UTF-16LE>` 彻底免疫命令行代码页编码损耗。
  3. **Bug #3 — 未选择中文 SAPI5 语音引擎导致静音跳过汉字**：
     - `BuildSequencePs`（L743）与 `WriteHauntScript`（L793）直接 `New-Object -ComObject SAPI.SpVoice` 并调用 `$v.Speak('<pitch absmiddle=''-5''/>...', 8)`（`SVSFIsXML`）。若玩家 Windows 默认 SAPI5 语音为英文（如 Microsoft David/Zira），遇到汉字会直接静音跳过！
     - **修复**：在 `BuildSequencePs` 与 `WriteHauntScript` 生成的 PowerShell 脚本中，紧接 `$v = New-Object -ComObject SAPI.SpVoice` 后注入中文语音探测：
       ```powershell
       $zh = $v.GetVoices('Language=804'); if ($zh.Count -gt 0) { $v.Voice = $zh.Item(0) };
       ```
       （注：简体中文 Windows 默认内置 `Microsoft Huihui Desktop`，LCID = `804`；若玩家精简系统缺失中文语音包，则无报错回退默认语音。）
- **文本翻译最佳 Hook 点**：
  - Harmony Prefix 拦截 `private void WindowsTTS.RunSequence(bool waitForExit)`（覆盖 `Trigger()` 与 `public void HauntAfterQuit()` / `private void DebugHaunt()` 两条路径，遍历 `_lines` 将每条 `text` 查 `ttsOverrides` / `notepadAndTts` 替换并保留 `{name}`）以及 `public void WindowsTTS.Speak(string text, VoicePreset preset)`。

### 3.3 `PDFDownloader` 与 `OpenLink.OpenEbook()`（电子书 PDF 重定向）

- **实测重大发现**：
  - 游戏目录虽然附带 `lily's world XD_Data\StreamingAssets\RadiantPathEbook.pdf`（2,523,940 字节），但**全工程 `Assembly-CSharp.dll` 与全部场景资产（`level0`~`level5`、`sharedassets*`）均零引用该文件**！
  - 实际触发电子书的唯二入口全部指向外网 Google Drive：
    1. **`PDFDownloader`**（`level2` 2 个实例 `pid=39699, 40684`；`level4` 1 个实例 `pid=31736`）：
       - 三个实例的序列化字段完全一致：`pdfUrl = "https://drive.google.com/uc?export=download&id=1986HbNoOXSrSf7wS2jcEKd07KAMpZBfz"`，`fileName = "RadiantPathIntro.pdf"`（C# 默认值 `"downloaded_file.pdf"` 已被场景覆盖）。
       - 点击按钮调用 `public void OnDownloadButtonClick()` -> `StartCoroutine(DownloadPDF(pdfUrl, fileName))`（`private IEnumerator DownloadPDF(string url, string saveFileName)`）：使用 `UnityWebRequest.Get(url)` 下载字节流，写入 `Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", saveFileName)`，再调用 `Process.Start(destPath)`。
    2. **`OpenLink.OpenEbook()`**（`OpenLink.cs` L28-31）：
       - 直接调用 `Application.OpenURL("https://drive.google.com/file/d/14atGs3twchf8NxLttbfmPLyQWCLKLDZq/view?usp=sharing")`。
- **对中文玩家的影响**：国内网络直连 Google Drive 几乎必然超时失败，且即便连上也是英文原版 PDF。
- **最佳双 Hook 重定向方案（给 `plugin-dev`）**：
  1. **Harmony Prefix 拦截 `PDFDownloader.OnDownloadButtonClick()`（返回 `false` 阻止联网下载）**：
     - 定位插件自带汉化 PDF：`BepInEx\plugins\LilysWorldCN\assets\RadiantPathEbook_zh.pdf`（若缺失则回退读 `Path.Combine(Application.streamingAssetsPath, "RadiantPathEbook.pdf")`）。
     - 复制到 `Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", string.IsNullOrEmpty(__instance.fileName) ? "RadiantPathIntro.pdf" : __instance.fileName)`（可选使用中文或保留原文件名），再用 `Process.Start(new ProcessStartInfo(destPath) { UseShellExecute = true })` 打开。
  2. **Harmony Prefix 拦截 `OpenLink.OpenEbook()`（返回 `false`）**：
     - 走同一本地中文 PDF 打开逻辑（直接打开本地文件或复制到 Downloads 后打开），彻底消除对 Google Drive 的依赖。

### 3.4 其他 OS 交互组件补充

- **`SystemNotification`**（`level2` 2 个实例、`level4` 1 个实例）：使用 `MessageBoxW`（`CharSet.Unicode`），天然支持中文。弹窗文案序列化于 `public NotificationSettings[] Notifications`（类型 `SystemNotification+NotificationSettings`，大写 `Notifications`；`ID` 不可翻，`Title`、`Message` 可安全翻译，默认 `"Notification"` / `"Hello!"`）。可 Hook `PlayNotificationByID(string id)` 或在场景加载/Awake 阶段遍历 `Notifications` 翻译并写入 `pack.json` 的 `components.notifications` 桶。
- **`SystemDialog`**：调用 `MessageBox`（`CharSet.Auto`，Windows 下自动走 Unicode），天然支持中文。
- **`WifiTray`**（`wlanapi.dll`）：读取真实无线网卡 SSID（UTF-8 解码）；含硬编码 UI 文案见第 4 节。

---

## 4. 场景加载链（含 `level4`）与 `Assembly-CSharp.dll` 硬编码文本清单

### 4.1 BuildSettings 场景表与 `level4 (GameDuplicate.unity)` 加载机制

`globalgamemanagers` BuildSettings 场景列表：

| 索引 | 资产文件 | 场景路径与名称 | 作用 |
| :---: | :--- | :--- | :--- |
| 0 | `level0` | `Assets/Scenes/Kwalee Splash.unity` | 发行商片头视频（`SplashVideo`） |
| 1 | `level1` | `Assets/Scenes/Start screen.unity` | 初始标题界面 |
| 2 | `level2` | `Assets/Scenes/Game.unity` | 主游戏桌面场景（一周目/重置前） |
| 3 | `level3` | `Assets/Scenes/FinalScene.unity` | 结局场景 |
| 4 | `level4` | `Assets/Scenes/GameDuplicate.unity` | **重置后主游戏桌面场景（二阶段/重置分支，正式启用！）** |
| 5 | `level5` | `Assets/Scenes/ResetMenu.unity` | 重置后专属标题界面 |

**`level4 (GameDuplicate.unity)` 精确加载时机（两条实证路径）**：

1. **触发入口 1 — `RedirectAndLoadButtonProxy.ExecuteRedirectAndLoad()`**（实测挂载于 `level5 pid=354`，字段 `redirectSceneName = "ResetMenu"`, `targetSceneName = "GameDuplicate"`）：
   - 调用 `SaveManager.SetStartScreenRedirect("ResetMenu")` 持久化写入 `saveLedger.es3` 的 `StartScreenRedirect` 键；
   - 随即调用 `SaveManager.Instance.EnterScene("GameDuplicate")`。
2. **触发入口 2 — `StartScreen.Awake()` + `PlayGame()`**（`level1 pid=400` 与 `level5 pid=385`）：
   - 当 `saveLedger.es3` 已记录 `StartScreenRedirect = "ResetMenu"` 时，玩家重新启动进入 `level1 (Start screen)`，`StartScreen.Awake()` 检测到 `SaveManager.HasStartScreenRedirect == true` 立即重定向加载 `level5 (ResetMenu)`；
   - 在 `ResetMenu` 场景中点击开始游戏，走 `RedirectAndLoadButtonProxy` 或 `StartScreen`（当 `resetSceneOverride == true` 时取 `overrideSceneName = "GameDuplicate"`）进入 `GameDuplicate`。
3. **底层加载通道**：`SaveManager.EnterScene("GameDuplicate")` -> `LoadSceneInternal("GameDuplicate")` -> 若存在 `SceneLoadManager.Instance` 则调用 `SceneLoadManager.LoadSceneWithGates("GameDuplicate")`（**Additive 异步加载** + 等待初始化门控 + 卸载旧场景 + 预热图标窗口），否则回退 `SceneManager.LoadScene("GameDuplicate")`。
   - **对 `plugin-dev` 的重要提示**：因 `SceneLoadManager` 采用 **Additive 异步加载**，插件监听 `SceneManager.sceneLoaded` 时必须按 `scene.name`（`"Game"` 与 `"GameDuplicate"` 均须处理）独立执行场景扫描与组件修复，不能假定仅 Single 模式加载。

### 4.2 `Assembly-CSharp.dll` 硬编码玩家可见英文文本总表（非语音字幕类）

| 类名 | 字段 / 方法与行号 | 精确硬编码原文 | 建议 `pack.json` 桶 | Hook / 注意事项 |
| :--- | :--- | :--- | :--- | :--- |
| `ConsoleHackAnimationLocalized` | `promptEnglish` (L11), `promptChinese` (L14), `PlaySequence()` (L24-31) | 英文：`C:\Users\Lily>`, 命令拼串 `radiantpath-server.net`（中文分支 `radiantpath-server.cn`）、` connect --remote=... --target=LILY-PC`、`C:\Users\Lily\`（中文分支 `C:\用户\Lily\`）、` upload --source="..." --destination="...:/lily_backup"`, 状态/传输数组 `[+] Device found: LILY-PC`, `[+] Connecting to Radiant Path server...`, `[+] Connection established.`, `[+] Radiant Path access granted.`, `[+] Preparing to copy local files...`, `[>] Reading Lily’s files...` *(注：含弯引号 `’` U+2019)*, `[>] Photos...`, `[>] Documents...`, `[>] Messages...`, `[>] Sending to Radiant Path...`<br>*(内置已有完整中文版本，见源码 L14/26-31)* | `components.consoleHack` | **L24 原生 Bug：`CurrentLanguage == "Chinese"` 导致中文分支永不触发**；Hook `PlaySequence()` 直接启用或按 `consoleHack` 桶替换。 |
| `ConsoleTransferInterrupted` | `PlaySequence()` (L23-28) | 英文头：`C:\Users\Lily>initiate_transfer.exe --target=mainframe.net --authkey=9X2-7TR-HQ1\n[+] Initializing secure handshake...\n[+] Verifying encryption keys...\n[+] Authentication successful.\n[+] Preparing data stream...\n[+] Transferring emails... (complete)\n\nC:\Users\Lily>transfer_data --source="C:\Users\You\Documents" --recursive --stealth\n`<br>英文数组：`[Transfer] Copying: photo_gallery_01.jpg` / `02.jpg` / `03.jpg`, `[Error] Connection lost. Transfer aborted.`<br>*(内置已有完整中文版本，见源码 L27-28)* | `components.consoleHack` | **L23 原生 Bug：`CurrentLanguage == "Chinese"`**；Hook `PlaySequence()` 修复。 |
| `RadiantPathSystemAwareness` | `ShowSystemInfo()` (L37, 40, 44, 46, 60)<br>`ShowObservedMessage()` (L71) | `"<b>OPERATING SYSTEM:</b> "`<br>`"<b>SESSION LENGTH:</b> 00:00:00\n"`<br>`"<b>LOCAL TIME:</b> "`<br>`"<b>Status:</b> Active"`<br>`"<b>SESSION LENGTH:</b> "` (每秒刷新)<br>`"<b>YOU ARE BEING OBSERVED</b>"` | `components.dllHardcoded` | **高危陷阱**：L39 记录 `sessionLineStartIndex = displayText.text.Length`，L56-60 每秒按该字符下标做 `Substring` 拼接刷新！若从外部篡改 TMP 文本会导致下标错乱/抛出 `ArgumentOutOfRangeException`。**必须用 Harmony 替换整个 `ShowSystemInfo()` 与 `ShowObservedMessage()` 协程！** |
| `ObjectiveManager` | `ShowGunOverlay()` (L309)<br>`ReshowGunOverlayFromSave()` (L547) | `"You're next."` | `components.dllHardcoded` | 同时存在于首次触发与读档恢复两处方法；Hook 或用 `exactTexts` 覆盖 `overlayCaption`。 |
| `PhoneDialer` | `Call()` (L183) | `"We do not recognize this number. Try again."` | `components.phoneDialer` | 拨错号提示；可安全汉化。 |
| `EmailKeywordError` | 字段默认 `errorMessage` (L15) | `"ACCESS DENIED: This address has been flagged."` | `components.emailErrors` | 场景可能覆写，Hook `CheckAndShow()` 查表翻译。 |
| `QuizManager` | `UpdateUI()` (L163) | `"Finish"` / `"Next"` | `components.quizzes` | 按钮文案；勿放全局 `exactTexts` 若怕短词歧义，推荐 Hook `UpdateUI()` Postfix。 |
| `SimpleQuizManager` | `Start()` (L87)<br>`UpdateUI()` (L129) | `"No questions assigned."`<br>`"Finish"` / `"Next"` | `components.quizzes` | Hook `Start()` / `UpdateUI()` Postfix。 |
| `SimpleVideoPlayerUI` & `SimpleVideoPlayerUIScrubFix` | `UpdatePlayPauseVisuals()` (L153 / L149) | `"Pause"` / `"Play"`（写入 `UnityEngine.UI.Text playPauseLabel`） | `components.uiMisc` | 注意目标控件是旧版 `UnityEngine.UI.Text`，需同时保证中文字体。 |
| `SecretChatMemberUpdater` | `ApplyMemberText()` (L57) | `"3 members"` / `"2 members"` | `components.dllHardcoded` | Hook `ApplyMemberText` Postfix。 |
| `ShooterScoreManager` | `Start()` / `Update()` / `UpdateScore()` (L15, 20, 26) | `"Score: " + score` | `components.dllHardcoded` / `patterns` | 建议 Hook 或走 `patterns` 正则 `^Score: (?<n>\d+)$`。 |
| `DisplayDate` | `Start()` (L13-16) | `"<b>On " + text + ", " + text2 + " <color=#0000FF><u><" + text3 + "></u></color> wrote:</b>"`（日期格式 `"MMMM d, yyyy"`；回退名 `"Stephen"`） | `components.dllHardcoded` / `patterns` | 建议 Hook `Start()` 改用中文邮件引用头（如 `<b>于 {date}，{name} <color=#0000FF><u><{email}></u></color> 写道：</b>`）并用 `zh-CN` 日期格式。 |
| `DisplayDateMessenger` | `ApplyDate(DateTime)` (L43) | `date.ToString("MMMM d, yyyy").ToUpper()` | `components.uiMisc` | 受系统 `CultureInfo` 影响；中文系统下本身会输出中文月份，或可 Hook 统一为 `"yyyy年M月d日"`。 |
| `DateUpdater` / `DateUpdaterV2` / `FutureDateUpdater` / `AdminNameUpdater` | `dateFormat` / 回退名 | `"MMMM d, yyyy"`, `"MM/dd/yyyy"`, 回退名 `"Stephen"` | — | 注意保留 `[date]`、`[adminname]` 占位符；`"Stephen"` 属于角色/默认用户名，保持与全篇人名翻译一致或保留。 |
| `TaskbarClock` | `Refresh()` (L44-56) | `"h:mm tt"` / `"h:mm:ss tt"`（强制 `CultureInfo.InvariantCulture`，输出 `AM`/`PM`） | `components.uiMisc` | 若需本土化为 24 小时制或 `上午`/`下午`，可 Hook `Refresh()`。 |
| `Calculator` | 字段 L19, 22；`OnEqualsPressed()` L208 | `"Ohio"`, `"俄亥俄州"`, `"Error"` | `components.uiMisc` | Hook `OnEqualsPressed()` 处理 `"Error"` -> `"错误"`。 |
| `FriendshipTest` | 字段 `congratsMessage` (L36) | `"Congrats! You passed the test \ud83d\udc96"` | `components.quizzes` | 场景可能覆写；避免译文带非 BMP 表情。 |
| `NotepadTyper` | 字段 L72, 82-94；`SafeUserName()` L276/280 | `"I CAN SEE YOU.\nGET OUT."`, `"I SEE YOU."`, `"BEHIND YOU."`, `"GET OUT."`, `"TOO LATE."`, 回退名 `"friend"` | `components.notepadAndTts` | 见第 3.1 节；场景中可能序列化更多条目（由 `extractor` 提取）。 |
| `WindowsTTS` | 字段 L38；`SafeUserName()` L971/975 | `"I can see you, {name}."`, 回退名 `"friend"` | `components.notepadAndTts` / `ttsOverrides` | 见第 3.2 节；场景中实际 `_lines` 由 `extractor` 提取。 |
| `SystemNotification` | `NotificationSettings` 默认 L14, 17 | `"Notification"`, `"Hello!"` | `components.notifications` | 场景中实际 `Notifications[]` 由 `extractor` 提取。 |
| `WifiTray` | L221, 224, 228, 542 | `"Connected"`, `"Local Area Connection"`, `"StephenWifi"`, 4 个默认诱饵热点名 `decoyNetworks`（`"NETGEAR-2.4G"`, `"Linksys_Guest"`, `"PrettyFlyForAWifi"`, `"FBI Surveillance Van 4"`） | `components.uiMisc` | `"Connected"`、`"Local Area Connection"` 可安全汉化；热点 SSID 建议保留原文以维持真实感。 |
| `AspectRatioEnforcer` | L625, 647, 702-731 | `" (Native)"`, `"2160p (4K)"` 等分辨率调试下拉项 | `components.uiMisc` | 低优先级设置 UI。 |
| `Yarn.Unity.Example.PhoneChatDialogueHelper` | `playerName` (L257), L4188/4231 | `playerName = "lilypad89"`（默认昵称）；输入 help 后拼接 `"<color=red><b>" + playerName + "</b></color>: help"` | 保护 `lilypad89` | `lilypad89` 为剧情网名，建议保留原文。 |
| `SpeakerDatabase` / `DisplayAdminNameInText` | `kDefaultMe = "Stephen"`, `kDefaultFriend = "Colin"` | `"Stephen"`, `"Colin"` | 按译名表统一 | 当未开启 Steam/电脑用户名时用作默认聊天人名。 |

### 4.3 六大语音/音频播放器硬编码字幕全量清点（合计 152 条）

以下 6 个脚本在 `Start()` / `Awake()` 中直接用 C# 代码构造字幕数组（**不存于场景资产的 `MonoBehaviour` 字节流里**，`extractor` 若只扫场景资产会遗漏这全部 152 条！）。`plugin-dev` 可在 `Start()` / `Awake()` Postfix 中直接遍历 `subtitleDictionary` / `subtitlesSet1~3`，把每条的 `chineseText` 填充为 `pack.json` 的 `components.subtitleEntries` 译文，并确保 `chineseFont` 指向第 2.6 节的动态多图集中文字体。

> **特别提醒**：
> 1. `AudioPlayer` 第 1 条与 `VoicePlay` 第 1 条自带残缺脏译文 `chineseText = "这里记"`，**必须覆盖**！
> 2. 精确查表时注意以下 4 处源码特殊字符：`AudioPlayer` #18 与 #42、`VoicePlay` #27 末尾有**尾随空格**；`VoicePlayerThree` #04 的 `isn’t` 使用**弯引号 `’`（U+2019）**；`VoicePlay` #32 原文为 `aim for B' s...minus`（撇号后有空格）。
> 3. `MeditationPlayer` #05 中的 `Simonb` 为游戏内网名线索，建议保留原文。

#### (1) `AudioPlayer`（`SubtitleEntry`，`Start()` L135-489，共 58 条：`songs[0]` 28 条 + `songs[1]` 30 条）

- `songs[0]`（28 条）：
  1. `[0..1.7]` `[Lily] ok recording this here because` *(原生脏值 `chineseText="这里记"`)*
  2. `[1.7..3.3]` `I need a place to share my thoughts`
  3. `[3.3..5.4]` `without Seraphine reading my journal`
  4. `[6.3..9.9]` `recently, I found something that has me really confused`
  5. `[10.3..12.3]` `so I've been taking antidepressants`
  6. `[12.3..13.7]` `for a few months now and`
  7. `[13.7..16.5]` `to be honest, it hasn't really made me feel different`
  8. `[16.9..18.5]` `it gives me stomach aches and`
  9. `[18.5..20]` `it's made me lose some weight`
  10. `[20.3..22.4]` `at first I was really happy because`
  11. `[22.4..23.4]` `I wanted to lose weight`
  12. `[23.6..26.3]` `but the stomach aches have really been getting to me`
  13. `[27..30.6]` `well, I was bored, so I started playing with my pill bottle`
  14. `[31.2..33.7]` `and I realized I could peel the label off.`
  15. `[34..36]` `underneath there was another label but`
  16. `[36..38.6]` `it was for this medication called orlistat`
  17. `[39.2..41]` `I looked it up and it's for weight loss`
  18. `[41.4..43.4]` `and one of the side effects is stomach aches ` *(含尾随空格)*
  19. `[44.1..46.7]` `I thought okay, maybe it's just a mistake`
  20. `[47.2..49.3]` `but I took all of my other my pill bottles and`
  21. `[49.4..51.9]` `each one had a label underneath for orlistat`
  22. `[52.6..53.6]` `I don't know what to do`
  23. `[54..56.8]` `a part of me is like finally I'm losing weight`
  24. `[56.9..60.5]` `but also does that mean I haven't been taking antidepressants?`
  25. `[61.3..64]` `I really trust Seraphine and Dr. Whitmore`
  26. `[64..65.6]` `and I know they want to help me`
  27. `[66.5..68.7]` `I haven't told anyone about this yet because`
  28. `[68.7..71]` `I can't tell if I'm just being crazy`
- `songs[1]`（30 条）：
  29. `[0.1..1.8]` `[Lily] I did something really bad`
  30. `[2.3..4.4]` `so the retreat was last week`
  31. `[4.4..7.6]` `which so much happened. I'll need to write more about it later`
  32. `[8.1..9.3]` `the whole thing was a blur`
  33. `[9.3..11.4]` `but I felt sick the entire time`
  34. `[11.4..13.9]` `like literally I threw up multiple times`
  35. `[13.9..15]` `it was that bad`
  36. `[15.5..18.1]` `mid retreat, Seraphine asked me to get her`
  37. `[18.1..19.4]` `jacket from her office`
  38. `[19.7..21]` `it was on her desk, but`
  39. `[21..24.2]` `I noticed her desk had a drawer that was left open`
  40. `[24.8..26.5]` `I couldn't help but think about the mix up`
  41. `[26.5..27.7]` `with my medication and`
  42. `[27.7..30.3]` `the retreat just being really crazy ` *(含尾随空格)*
  43. `[30.9..32.8]` `I don't know why, but I looked inside`
  44. `[33.1..36.6]` `I saw a folder with my name and these other papers`
  45. `[37..39.3]` `I wanted to read it there, but I heard her call my name`
  46. `[39.3..41.9]` `so I just grabbed everything and put it in my bag`
  47. `[42.8..44.4]` `I don't know what's wrong with me`
  48. `[45..48.5]` `I think Seraphine is right, and I really do need help`
  49. `[49.1..50.6]` `she still doesn't know I took it`
  50. `[50.6..52.4]` `and I've been too nervous to read it`
  51. `[52.7..54.2]` `she's going to find out eventually`
  52. `[54.8..57.8]` `I already stole so I may as well read it`
  53. `[58.4..60.7]` `God I'm such a terrible person`
  54. `[61.1..64.2]` `Seraphine and Dr. Whitmore have done nothing but help me`
  55. `[65..67.5]` `trust me, I know it's so so so`
  56. `[67.5..69.3]` `wrong to take someone else's things`
  57. `[70..72.9]` `but okay I need to stop talking and just`
  58. `[73..74]` `read the files`

#### (2) `VoicePlay`（`SubtitleEntries`，`Start()` L136-406，共 44 条：`songs[0]` 25 条 + `songs[1]` 19 条）

- `songs[0]`（25 条）：
  1. `[0..1.8]` `[Iris] what is up` *(原生脏值 `chineseText="这里记"`)*
  2. `[1.9..3.4]` `[Lily] the sky`
  3. `[3.4..5.9]` `[Iris] boo because of that awful joke`
  4. `[6.2..8.3]` `[Iris] I'm going to say why we're recording`
  5. `[8.3..11.4]` `[Lily] Iris please please don't this is so stupid`
  6. `[11.4..12.6]` `[Iris] so Lily`
  7. `[12.6..15.2]` `[Lily] oh my god stop`
  8. `[15.2..17.5]` `[Iris] has a huge crush`
  9. `[17.5..18.6]` `[Lily] no Iris`
  10. `[18.6..19.4]` `[Iris] on Alex`
  11. `[19.4..23]` `[Lily] OMG I do not I'm going to leave right now I swear to`
  12. `[23..25.2]` `[Iris] I saw her smile at one of his messages`
  13. `[25.2..27.6]` `[Lily] friends can smile at other friend's messages`
  14. `[27.6..29.1]` `[Iris] you don't smile at mine`
  15. `[29.4..31.8]` `[Iris] did he send you a love letter`
  16. `[31.8..34.2]` `[Lily] I'm not listening lalalalalalala`
  17. `[34.2..36.6]` `[Iris] did his message end in a heart emoji?`
  18. `[36.6..37.9]` `[Lily] lalalalalala`
  19. `[37.9..40.2]` `[Iris] case closed Lily has a crush`
  20. `[40.2..43.9]` `[Lily] I do not I'm going to die of embarrassment oh my god`
  21. `[43.9..46.4]` `[Iris] just think this can be played at your wedding`
  22. `[47.1..48.5]` `[Iris] I'll be your maid of honor`
  23. `[48.5..50.5]` `[Lily] Iris we're not getting married`
  24. `[50.5..53.3]` `[Iris] not yet muahahahaha`
  25. `[53.4..55.3]` `[Lily] I'm done I'm leaving bye`
- `songs[1]`（19 条）：
  26. `[0..7]` `[Iris] hello 2004 Iris and Lily here are our new year's resolutions`
  27. `[7.3..11.1]` `[Iris] okay mine are one get straight A's ` *(含尾随空格)*
  28. `[11.1..15.1]` `[Lily] I thought we were picking realistic resolutions this year`
  29. `[15.2..16.9]` `[Iris] girl if you don't shut the fuck up`
  30. `[17.8..21.6]` `[Lily] sorry but based off your last report card`
  31. `[21.6..22.6]` `[Lily] you should probably`
  32. `[22.6..24.8]` `[Lily] aim for B' s...minus` *(原文撇号后有空格)*
  33. `[25..30.7]` `[Iris] ahem as I was saying two journal at least once a week`
  34. `[31..35.4]` `[Iris] and three read twelve books this year there your turn`
  35. `[36..39.7]` `[Lily] my new year's resolutions are one lose 15 pounds`
  36. `[39.8..42.5]` `[Iris] you even don't have 15 pounds to lose`
  37. `[42.5..43.6]` `[Lily] I thought it was my turn`
  38. `[43.7..46]` `[Iris] ugh fine continue`
  39. `[46.4..49.3]` `[Lily] two do the shadow exercise every morning and night`
  40. `[49.3..53.1]` `[Lily] no exceptions and three try to spend more time`
  41. `[53.1..55.9]` `[Lily] with my mom if I can manage to tolerate that`
  42. `[56.2..58.7]` `[Iris] do you have any fun goals`
  43. `[58.9..60.8]` `[Lily] what like getting straight C's`
  44. `[60.9..62]` `[Iris] A's`

#### (3) `VoicePlayerThree`（`SubtitleEntriesTwo`，`Start()` L156-347，共 27 条）

1. `[0..7]` `*singing*`
2. `[7.7..9.7]` `okay here we go`
3. `[11.1..15.5]` `Lily Han 16 years old female. 5 feet 6 inches`
4. `[15.5..19.2]` `daughter to Mrs. this stuff isn’t important okay` *(含弯引号 `’` U+2019)*
5. `[20..22.7]` `Miss Han is a bit naive and overly trusting`
6. `[23.2..26.7]` `appears to be lacking friends and shows symptoms of introversion`
7. `[27..32.3]` `needs improvement before assignment to recruit younger members`
8. `[33.3..36.1]` `Miss Han should start the beautification plan now`
9. `[36.7..41.6]` `recommended improvements regular dosage of medication before age 18`
10. `[42.2..45.4]` `Miss Han would benefit from double eyelid surgery`
11. `[45.7..49.1]` `rhinoplasty and moderate facial contouring`
12. `[49.6..55.6]` `Miss Han has expressed suspicion towards the prescribed medication in a secret journal`
13. `[56.3..60.9]` `therefore all future labels need adjustment to prevent raised suspicion and`
14. `[61.9..62.7]` `what the hell`
15. `[63.5..68.1]` `overall Miss Han and her mother are recommended to join the Ohio commune`
16. `[141..158]` `despite glaring physical and psychological flaws there is a high possibility they can be molded to perfection with firm guidelines`
17. `[68.4..73.3]` `Miss Han showed hesitation in the retreat particularly during group therapy`
18. `[73.8..78.8]` `barely noticeable weight loss, potentially needs a higher dosage`
19. `[79.3..83.3]` `Miss Han has strong discipline in maintaining the training regime`
20. `[83.7..88.4]` `noticing a successful and gradual distancing from her friend`
21. `[89.4..90.4]` `Iris?`
22. `[92..95.9]` `continue encouraging further separation with the nonbeliever`
23. `[96..101.6]` `approved action plan prescribe maximum dosage of prescription`
24. `[101.6..105.4]` `start communicating further steps for beautification`
25. `[105.7..109.1]` `encourage daily practice of shadow exercises`
26. `[109.1..113.1]` `and propose a move to the commune as soon as possible`
27. `[114.7..115.3]` `coming`

#### (4) `VoicePlayIris`（`SubtitleEntriesIris`，`Start()` L133-191，共 8 条）

1. `[0..2.5]` `my name is iris wang`
2. `[2.5..5.3]` `and I was wrong about the radiant path`
3. `[6..8.6]` `I was jealous and insecure`
4. `[9.1..12.1]` `and I directed that at an innocent community`
5. `[12.4..14.9]` `the radiant path leaders have nothing`
6. `[14.9..16.8]` `but love for their members`
7. `[17.2..21.4]` `they've helped thousands of people find their authentic selves`
8. `[21.9..24.3]` `I am sorry for slandering them`

*(注：场景中 `VoicePlayIris` 另有序列化音轨名字段，实测含 `"Iris Threat"`、`"Iris Apology"`，由 `extractor` 扫描场景提取。)*

#### (5) `VoiceNotePlayer`（全局 `SubtitleEntry`，`Awake()` L63-125，共 8 条）

- `subtitlesSet1`（4 条）：
  1. `[0.4..1.9]` `hey melanie how's it going`
  2. `[2.7..4.1]` `I just got off of work`
  3. `[4.1..7]` `and I'm making myself dinner`
  4. `[8.4..10]` `got any exciting plans for tonight`
- `subtitlesSet3`（3 条）：
  5. `[0..4.4]` `let me in melanie`
  6. `[6.4..9.8]` `help me`
  7. `[12.7..16.7]` `I need you`
- `subtitlesSet2`（1 条）：
  8. `[0..4.5]` `*gibberish*`

#### (6) `MeditationPlayer`（`SubtitleEntriesNew`，`Start()` L121-172，共 7 条）

1. `[0..0.9]` `(Simon) is this recording`
2. `[1.1..2]` `(Iris) uh yeah`
3. `[2.4..4.2]` `Lily it's recording right`
4. `[4.4..5.4]` `(Simon) wait you have a Palster`
5. `[5.8..7.1]` `friend me I'm Simonb` *(保留网名 `Simonb`)*
6. `[7.5..8.4]` `(Iris) wait don't click on the`
7. `[8.5..14.1]` `*glitch noises*`

---

## 5. 面向各角色的实施检查表

- **给 `@extractor`**：
  1. 除了 `level0`~`level5`（务必包含 `level4 GameDuplicate`！）的 TMP、I2、Yarn（4 个 `YarnProject` 共 739 行）及序列化组件外，必须把第 4.2 节硬编码 UI 文案和第 4.3 节全部 **152 条** C# 硬编码语音字幕纳入提取与翻译词库（分别写入 `components.dllHardcoded`、`components.consoleHack`、`components.subtitleEntries`、`components.phoneDialer`、`components.quizzes`、`components.emailErrors`、`components.notepadAndTts`、`components.notifications`、`components.uiMisc`）。
  2. 将第 1.5~1.6 节所有解谜关键字、密码、邮箱、URL、占位符、`<link="ID">` 和角色前缀写入 `protectedTexts` / `protectedRegexes` 并在校对检查脚本中强制断言未丢失。
  3. 额外提取 `PhoneChatDialogueHelper` / `SecLinkDialogue` 所在 Yarn 编译脚本中的 `SetHintMessage`、`SetCorrectAnswers`、`StripForCorrectAnswers` 命令参数，供翻译提示语和补充中文同义词。
- **给 `@plugin-dev`**：
  1. **字体**：从 `I2Languages.mSource.Assets` 取内置 `NotoSansSC-Regular` 源字体新建 `2048×2048@48pt` 多图集动态 SDF 并挂入 `TMP_Settings.fallbackFontAssets`；同时修复 `notoOrig.isMultiAtlasTexturesEnabled = true` 与 6 个字幕脚本的 `chineseFont == null` 覆盖；为旧版 `UI.Text` 兜底同一份 `UnityEngine.Font`。
  2. **原生通道修复**：Hook `ConsoleHackAnimationLocalized.PlaySequence` 与 `ConsoleTransferInterrupted.PlaySequence` 修复 `== "Chinese"` Bug；Hook `RadiantPathSystemAwareness.ShowSystemInfo/ShowObservedMessage` 避免下标错位崩溃；Hook `TabManager.UpdateTabName` 仅译显示标题不改 `pageName`。
  3. **中文解谜兼容**：Patch `PhoneChatDialogueHelper.ContainsAsWholeWord` 支持 CJK 子串匹配；Hook `PhoneChatDialogueHelper` / `SecLinkDialogue` 的 `SetHintMessage` 和 `"help"` 判定（兼容 `"帮助"`/`"提示"`）；为 `WhereDidYouFind`（及按需为 `ForgotPasswordRadiant`/`FriendshipTest`/`UniversalLogin` 的自由问答）保留英文答案并追加中文同义词。
  4. **OS 与 PDF Hook**：Hook `NotepadTyper.Localize`（禁非 BMP 字符）；修复 `WindowsTTS` 的 `CountWords`、UTF-8 BOM 与 SAPI5 `Language=804` 选音；双点拦截 `PDFDownloader.OnDownloadButtonClick` 与 `OpenLink.OpenEbook` 指向本地中文 PDF。
  5. **多场景加载**：确保 `SceneManager.sceneLoaded` 兼容 `SceneLoadManager` 的 Additive 模式，完整覆盖 `Game`（`level2`）与 `GameDuplicate`（`level4`）以及 `Start screen`（`level1`）与 `ResetMenu`（`level5`）。
- **给 `@verifier`**：
  1. 实测验证简体中文 Windows 启动不会出现 `"你好"`、`"这里记"` 或 `VoicePlayerThree`（`level4`）空字体异常，且连续显示数百个不同汉字不出现单图集爆裂方块。
  2. 回归验证全部解谜输入（`lilysworldxd`、`radiantlilyhan@gmail.com`、`20030325`、`4242399559`、`0140`、`cat`、`<link="ID">` 点击、`WhereDidYouFind` 问答、PhoneChat 自由输入与 `help`/`帮助` 提示）。
  3. 实测验证 `NotepadTyper` 记事本中文打字、`WindowsTTS` 长中文句不被 Watchdog 掐断且不乱码、以及断网环境下点击电子书按钮能直接打开本地中文 PDF。

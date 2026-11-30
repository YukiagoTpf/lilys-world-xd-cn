# 《lily's world XD》汉化覆盖独立审计报告（Claude，只读）

- 审计日期：2026-11-30
- 范围：游戏目录 `E:\SteamLibrary\steamapps\common\lily's world XD`（只读）、已部署插件 `BepInEx\plugins\LilysWorldCN\`（pack.json 生成于 2026-11-30T10:56:59Z）、插件源码 `F:\Project\Localization\plugin\src\`
- 本次未修改任何游戏文件、源码或译文，只新增本报告和 `docs/claude-missing-items.json`。
- 方法：没有引用 `docs/` 下已有报告的结论，全部按实测取证：
  1. 用 UnityPy + TypeTreeGenerator 读取 level0-5、sharedassets0-5、resources.assets、globalgamemanagers(.assets) 中的全部 MonoBehaviour（共 27,225 个）、GameObject 与 Transform 层级。
  2. 用 ILSpy 反编译 `Assembly-CSharp.dll`、`Assembly-CSharp-firstpass.dll` 和 `YarnSpinner.Unity.dll` 的相关类型，逐条核对 I2 Localization 与 Yarn 的真实执行路径。
  3. 用 Python 一比一复刻插件 `TranslationStore` 的查表逻辑（ScenePath、Exact、Normalized、外层富文本剥离、空白折叠、Pattern、Protected、KnownTranslation、占位符/链接安全校验），并模拟 I2 `Localize.OnLocalize`，逐个 TMP 节点推演“运行时最终显示什么”。

## 0. 模拟模型可信度

用复刻逻辑计算“场景加载瞬间未激活、且原文能被 scenePaths/exactTexts 命中”的 TMP 数（`RefreshActiveScene` 计数的正是这一类）：

| 场景 | 模拟值 | LogOutput.log 实测 |
|---|---|---|
| Start screen | 11 | `TMP=11` |
| Game | 2027 | `TMP=2027` |

两个场景都完全一致，说明复刻的查表逻辑、层级路径拼接和 pack 内容与运行时等价。后文所有“会显示英文”的结论都来自这个模型（静态推演，未在实机逐条复现）。

---

## 1. 进桌面（Game 场景）出现大片英文的精确根因

### 1.1 3681 与 2027 的差额从哪来（这部分不是 Bug）

level2（Game）共有 3681 个 TextMeshProUGUI（另有 1137 个 I2 Localize）。按最终显示来源分解：

| 类别 | 节点数 | 说明 |
|---|---:|---|
| 空文本 | 259 | — |
| 场景查表译出（scenePaths/exact/pattern） | 1639 | 未激活的在切场景时由 `RefreshActiveScene` 改写；已激活的 14 个由 Awake/OnEnable Hook 先改写，所以不计入 2027 |
| I2 词条译出 | 742 | 节点激活时由 `Localize.OnLocalize` → `TryGetTranslation` Postfix 按 term 替换。刷新时不计数：原文本来就不在 exactTexts 里 |
| 数字/时间/URL/保护码 | 718 | 按设计不译 |
| 译文与原文相同（专名，有意保留英文） | 128 | 例如用户名 irislovesdogs、歌名、品牌名 seekle/5star |
| 输入框正文（用户输入区） | 35 | 按设计跳过（全是零宽空格占位） |
| RadiantPathSystemAwareness 子树被跳过 | 10 | 见 RB-03，其中 2 个是 Bug |
| **真正的缺漏（会显示英文）** | **133** | 见 1.2 和 1.3 |
| 其它（`[adminname]`/`[date]` 运行时占位、空 I2 词条） | 17 | 由脚本运行时替换，正常 |

刷新计数 2027 里包含 405 个挂了已启用 Localize 的节点：刷新时先按原文译一次，激活时 I2 会再覆盖一次。所以 2027 只是“切场景瞬间改写了多少个未激活节点”，并不等于覆盖率。

已逐项核实、可以排除的嫌疑：

- **I2 是否切到中文不影响文本结果**：`I2LocalizationManagerTryGetTranslationPatch` 按 term 查 `i2Terms`，与当前语言无关。语言为“Chinese (Simplified)”时，I2 原表中文列为空，会 Fallback 到英文列，再被 Postfix 替换为中文。这条路径在模拟中成立，742 个节点全部命中。I2 是否真的切换成功，静态无法证实（**未验证**）。即便没切成，也只影响字幕等脚本里 `CurrentLanguage.Contains("Chinese")` 的分支，不影响 TMP 文本。
- **Term 查表没有占位符被拒的问题**：316 条 `i2Terms` 全部通过 `RichTextProtector.ValidateTranslation`。
- **换行/空格/富文本匹配没有系统性失败**：模拟中 `unsafe_exact`、`unsafe_norm` 为 0。
- **没有发现游戏脚本在 Start/OnEnable 把文本刷回英文**：反编译全部 224 处 `.text=`/`SetText` 写入点，模板类脚本（AdminNameUpdater、DateUpdater、FutureDateUpdater、TypewriterEffect、SaveCompleteUI 等）都是在插件翻译之后才抓取模板，或者只改 `maxVisibleCharacters`。唯一的残留是日期格式（RB-05）。
- **Yarn 没有问题**：`TextLineProvider.GetLocalizedLine` → `Localization.GetLocalizedString` 被插件 Postfix 拦截；4 个项目共 739 行全部覆盖，0 条不安全。

### 1.2 主因：禁用的 I2 Localize 被提取器误判为“已由 I2 覆盖”（RB-01，致命）

- 代码位置：`tools/extract_all.py:439-451` 建立 `i2_by_go` 时没有读取 Localize 的 `m_Enabled`；`:496-507` 只要 mTerm 在 I2 文本词条里就判 `covered_by_i2`，该节点随即被排除出 `needs_translation`，`build_pack.py` 也就不会为它生成 exactTexts/scenePaths。
- 运行时事实：`I2.Loc.Localize.OnLocalize`（反编译 `Localize.cs:140`）在 `!Force && !enabled` 时直接 return。唯一能绕过的是 `LocalizeAll(Force:true)`，而本作中：
  - `GoogleUpdateFrequency = Never`，不会做 Google 同步；
  - 任何场景都没有 `LanguageSource`、`LocalizationParamsManager` 或 `RegisterGlobalParameters` 组件；
  - 全局 `LanguageSourceAsset` 通过 `RegisterSourceInResources` 注册时不调用 `Awake`；
  - `SetLanguageAndCode` 默认 `Force=false`。
  因此禁用的 Localize 永远不会执行，pack 里又没有原文条目，结果就是英文直出。
- 规模：level2 有 198 个指向 TMP 的 Localize 是禁用状态。由此产生 **86 条唯一英文、203 个节点**（Game 121、GameDuplicate 76、Start screen 1、预制体 5），约 1.36 万字符。
- 进桌面立即可见的部分：Game 场景加载时处于激活状态的只有 19 个 TMP，其中 OpeningCanvas 弹窗的标题“更新完成！”和按钮“确定”已是中文，但**正文 `- Photosensitive Seizure Warning: A very small percentage of people may experience a seizure …` 整段英文和按钮 `View Full Photosensitive Seizure Warning` 都属于这一类**。这就是“一进桌面就有一大片英文”的直接来源。点开后的 SeziureWarningCanvas（标题与正文）同样是英文。
- 同类、打开窗口后会看到的：设置窗口 `Resolution`/`Music Volume`；邮件 `HEY IRIS VIRUS…`、`OMG HE WAT??…`、Emily/Palster 收件箱预览；Palster 四个人物的 Bio、MoreAbout 与评论区；Lily 博客 Post2/3/4 与 About 问答；日记 1 与 Webwatch 日记；回收站；迷宫系列弹窗（`Enable location access?` 等）；邮件更新弹窗；Cult 网站 Seraphine 简介、登录与密保错误提示和 `Next`；GirlsOnly 论坛维护提示与 AmIUgly 帖子；`Your browser is out of date`；GameDuplicate 中的 Expose/Revenge 邮件头和 Cult 登录错误等。
- 为什么 Start screen 看起来“已生效”：level1 只有 1 个禁用 Localize，即 Streamer 设置面板里的说明段 `If checked, lily's world XD will take the input…`。按模型它也是英文，需在实机打开设置面板确认（**未验证**）。

### 1.3 次因：预制体文本的 scenePaths 键在运行时不可达（RB-02，高）

- `tools/build_pack.py:310-314` 对短词（`recommended_key_mode=scene_path`）用 `occ['scene']` 拼键。预制体的 scene 字段是资产文件名，于是生成了 69 条 `sharedassets2.assets::…` 和 3 条 `sharedassets4.assets::…`。
- 预制体由 TabManager、TaskBar、WifiTray、HistoryListPopulator 实例化后，`scene.name` 是 Game/GameDuplicate，根节点名带 `(Clone)` 并挂在父节点下。`TranslationStore.TryTranslateSceneText`（`TranslationStore.cs:451-493`）永远拼不出这些键，而这些英文又不在 exactTexts，所以 **31 条唯一英文、72 个节点**必然显示英文：GirlsOnly 星座页 12 个星座名和 Horoscopes/Back、测验页 Submit/Restart/Home/Next、MissingPeople 页 MISSING/PEOPLE/GET HELP/Our services/Don’t wait.、WiFi 托盘 Network Name/Connected 等。这些条目在 pack 里**都已有译文**，只需改写入 exactTexts。

---

## 2. 运行时插件 Bug 清单（含精确代码位置）

| ID | 严重度 | 位置 | 问题 | 修复建议 |
|---|---|---|---|---|
| RB-01 | 致命 | `tools/extract_all.py:439-451, 496-507` | 禁用的 Localize 被判为 covered_by_i2，203 个节点英文直出（详见 1.2） | 判定时检查 `m_Enabled`；补翻 86 条后重建 pack |
| RB-02 | 高 | `tools/build_pack.py:310-314`；`plugin/src/Core/TranslationStore.cs:451-493` | 预制体 scenePaths 键不可达（详见 1.3） | 预制体 occurrence 改写入 exactTexts，或运行时剥离 `(Clone)` 后做路径后缀匹配 |
| RB-03 | 中 | `plugin/src/Patches/TmpAndUiTextPatches.cs:30`（`TranslationRuntime.cs:224` 同样受影响） | `ShouldSkipManagedTmp` 跳过 RPSA 所在 GameObject 的整个子树，而不只是 `displayText`。`see you soon :)` 与 RPSA 被禁用的 ScaryPopUp 正文 `THIS IS THE RADIANT PATH` 因此显示英文，尽管 pack 里已有译文 | 改为 `r != null && r.isActiveAndEnabled && ReferenceEquals(r.displayText, tmp)` |
| RB-04 | 中 | 游戏 `TaskbarClock.Refresh`（每帧以 InvariantCulture 输出 `h:mm tt`）；pack.patterns 没有对应规则 | pack 只有 `…TimeLabel‖3:42 PM` 这一条 scenePath，首帧后时钟一直是英文 AM/PM | 补两条 AM/PM 正则，或对 Refresh 加 Postfix |
| RB-05 | 低 | 游戏 `AdminNameUpdater`、`DateUpdater`、`FutureDateUpdater`（`dateFormat="MMMM d, yyyy"`） | 正文模板已是中文，但 `[date]` 被替换成英文或混合格式日期，共 52 处 | Prefix 中把 dateFormat 改为 `yyyy'年'M'月'd'日'` |
| RB-06 | 低 | `plugin/src/Plugin/TextureReplacer.cs:419-500` | 不可读纹理的 hash8 经 `Graphics.Blit`→sRGB RT→`ReadPixels` 计算，未必与离线算法逐字节一致（**未验证**）。目前 Group 181 的 8 个已知 Image 都由更高优先级的路径键命中，实际影响很小 | 新增 `@@hash8` 规则时用 DebugLogging 打印运行时哈希核对 |
| RB-07 | 低 | `plugin/src/Patches/TextureHookPatches.cs` | 没有 Hook `Image.overrideSprite`（按钮 SpriteSwap 状态）；`SpriteRenderer.sprite` 的 setter 是 icall，Harmony 能否真正生效**未验证** | 目前的 91 条替换不受影响；以后要替换按钮状态图时再补 |

另外两条观察，不列为 Bug：
- AdminNameUpdater 与已启用 Localize 同挂时（`Thanks, [adminname]`、Kenny 邮件预览），由于组件顺序，I2 最后写回的译文里 `[adminname]` 是字面量。原版英文行为相同，不是汉化引入的问题。
- 日记窗口标题 `Notes.txt`、`1-5.txt` 等 7 个 I2 词条有意没有进包，所以窗口标题保留英文。桌面图标已译为“便签”，标题仍是 `Notes.txt`，是否统一需要人工决定。

---

## 3. 全游戏穷举差集统计

### 3.1 场景与预制体文本（TMP_Text / UI.Text / TextMesh / InputField / Dropdown）

| 资产 | TMP 总数 | 会显示英文的缺漏节点 | 其中 RB-01（禁用 I2） | 其中 RB-02（预制体键） | 其中 RB-03 |
|---|---:|---:|---:|---:|---:|
| level1 Start screen | 25 | 1 | 1 | 0 | 0 |
| level2 Game | 3681 | 133 | 121 | 0 | 2 |
| level3 FinalScene | 17 | 0 | 0 | 0 | 0 |
| level4 GameDuplicate | 2943 | 82 | 76 | 0 | 0 |
| level5 ResetMenu | 25 | 0 | 0 | 0 | 0 |
| sharedassets2（预制体） | 253 | 74 | 5 | 69 | 0 |
| sharedassets4（预制体） | 5 | 3 | 0 | 3 | 0 |

各场景剩余的缺漏是 7 个日记 `.txt` 窗口标题（i2_term_present_but_not_packed）以及 `Holes.png` 图标名等文件名。

- 其它组件类型：全部资产中 UnityEngine.UI.Text 只出现在 resources.assets（Unity 调试 UI，116 个）；原生 TextMesh 为 0；TMP_Dropdown 只有 2 个（ResolutionDropdown，选项 `1440p (Native)` 由 pattern 覆盖）；TMP_InputField 的 placeholder 按普通 TMP 处理，已计入上表。
- 唯一字符串合计（去重后）：禁用 I2 86 条，预制体键 31 条，RPSA 跳过 2 条，未进包的 I2 文件名 7 条，其它 2 条（`Holes.png` 等）。

### 3.2 I2Languages（resources.assets pid=1504）

- 共 367 条：文本 352 条，非文本 15 条（字体/对象 14 条、其它 1 条）。pack.i2Terms 有 316 条，全部能对上原表 term，0 条不安全。
- 未入包的 36 条全部是 URL、文件名、数字或时间（`GirlsOnly.Com`、`lilysworldxd.com`、`3:57`、`1-5.txt` 等），属于有意不译。
- 场景中已启用的 Localize，其 mTerm 不在原表中的只有 1 个：`A new way to chat privately`（3 处），原文由场景查表译出。
- 原表的语言名为 `English (United States)` / `Chinese (Simplified)`（code 错设为 `av`，插件已修正）/ `Description`；`OnMissingTranslation = Fallback`；`GoogleUpdateFrequency = Never`。

### 3.3 Yarn Spinner（sharedassets2 的 4 个项目）

- SeclinkChat 199、SteamChatProject 8、Phone Chat Program 460、AlexSeclink 72，合计 **739 行全部覆盖**，0 条不安全，0 条译文缺中文。
- 字节码命令：`SetHintMessage` 10 次（9 条唯一）全部命中 yarnHints；`SetCorrectAnswers`/`StripForCorrectAnswers` 的英文答案词都配有中文同义词，只有数字、日期、邮箱、用户名类没有，这些不需要。其余 `wait`、`ping`、`modifyConditionalByName`、`EnableWebsiteLink` 等都是控制命令，不显示。
- StreamingAssets/aa 里的 Unity Localization 字符串表（en/ja）是空的示例表；`defaultlocalgroup` 里有一份 SeclinkChat 的 Yarn 源文本，但代码中没有任何 Addressables 加载点，均未使用。

### 3.4 自定义 MonoBehaviour 序列化字符串字段

- 共 329 个自定义类（Assembly-CSharp、firstpass、YarnSpinner.Unity，不含 I2、ES3 和 TMP）在资产中有实例。逐字段遍历全部 string，只要像英文就用复刻查表的全部通道（含 components 各桶和 i2Terms）核对。
- 未覆盖的英文样字段共 199 个，逐个复核后**都不显示给玩家**：条件名、动作名、ID、存档键、场景名、UnityEvent 方法名、Inspector 标签，以及 `Website.pages[].pageTitle` 和 `AddressSystemHookup.offsitePagesNew[].pageTitle`（反编译确认只出现在 Debug.Log 中）。
- 可见字段（字幕 text/chineseText、测验题、FlavorText、日记、通知、PhoneDialer、TaskBar appName、TabManager pageName 等）全部已覆盖。

### 3.5 DLL 硬编码字符串

- 两个程序集共提取 5,986 个含字母的字符串字面量。过滤日志、ES3、调试控制台、CodeAuditor 等之后，816 条人类可读候选逐条追踪数据流：**只有 12 条会被玩家看到**。其中 7 条已有补丁（DisplayDate、DisplayDateMessenger、ConsoleHackAnimationLocalized ×4、FriendshipTest）。未处理的 5 条：
  - `TaskbarClock` 的 `h:mm tt` 和 `h:mm:ss tt`（RB-04）；
  - `AdminNameUpdater` 和 `DateUpdater` 的 `MMMM d, yyyy`（RB-05）；
  - `SimpleQuizManager` 的 `No questions assigned.`：只在测验没配置题目时出现，正常流程看不到。
- 其余可见的硬编码串都已被 pattern 或补丁覆盖：`Score: `、`2/3 members`、`You're next.`、`We do not recognize this number. Try again.`、`Finish`/`Next`、`Pause`/`Play`、`Error`。

### 3.6 带字贴图 / Sprite

- 全资产共 1,333 张 Texture2D、1,076 个 Sprite。经 MonoBehaviour 引用链（Image/RawImage/脚本字段 → Sprite → Texture）实际被引用的有 1,097 张。
- **91 条 textureOverrides 全部可解析**，83 张 PNG 都存在：
  - 名称或名称加尺寸键都能对上真实贴图；
  - 8 条 `Group 181` 路径键对应的 GameObject 均存在，且 Image 正好引用 sprite 1642/1919；两张同名同尺寸的 Group 181 在两个场景中的 4+4 个使用点全部由路径键命中，不依赖运行时哈希；
  - 没有孤立 PNG。
- 被引用、未被覆盖、且边长 ≥96px 的贴图共 901 张。全部做成拼图逐张目视审阅（26 张拼图，21 张放大到 1200px 细看）：**没有发现需要翻译的高优先级带字贴图**。标记出 18 张带英文的：
  - 中优先级 3 张（都在 sharedassets2，被 level2 和 level4 引用）：
    - `Group 1000007203`（pid 790, 983×252）：画作里手写的小字说明 “[FISHING HUT OF THE LONELY FISHERMAN]”，属于装饰性艺术字；
    - `pexels-ron-lach-10365935`（pid 1141）：图库照片里的 “MISSING / JACOB PETERS” 寻人单；
    - `newimage`（pid 881）：图库照片里写字板表单上的 “How Am I Doing? / What Are My Goals?”。
  - 低优先级 15 张：照片中的附带文字，如磁带标签、店招、药瓶、酒标、HOLLISTER 门店、报纸一角，以及 Palster、Unity 等品牌 Logo，建议保留原样。
- 结论：之前被标为 P2、未替换的贴图中，没有影响剧情理解的漏网带字图。上面 3 张中优先级的可按美术资源情况选择性补图。注意 2048 宽的 `IMG_01xx` 精灵图集只在 300px 缩略图层面审阅过，小于约 10px 的字可能看不出（**未逐像素验证**）。

---

## 4. 给后续补翻/修复的执行顺序建议

1. 修 RB-01：按 `claude-missing-items.json` 中 `scene_text_disabled_i2_localize` 的 86 条补翻并重建 pack。其中人名（Jessie、Julia、CLARK、Dan、Simon、Scarlett）、作曲者署名、文件名（`seraphine_truth.zip`、`ArtShowInvite.png` 等）可以按术语表决定是否保留英文。修完后进桌面第一屏的英文段落就会消失。
2. 修 RB-02：把 `prefab_scenepath_key_unreachable` 的 31 条（已附 `existing_zh`）写入 exactTexts，不需要重新翻译。
3. 修 RB-03（一行代码）和 RB-04（两条 pattern）。
4. 按优先级补 `texture_with_english_text` 中的贴图。
5. 实机回归：进桌面首个弹窗、设置窗口、邮件、Palster、GirlsOnly 星座页、任务栏时钟。

## 5. 未验证事项

- 所有“会显示英文”的结论都来自静态复刻模拟。模型与两条日志计数精确吻合，但没有在实机逐条截图确认。
- I2 当前语言在运行时是否为“Chinese (Simplified)”：静态无法证实，不影响 TMP 文本结论。
- RB-06（运行时哈希一致性）和 RB-07（SpriteRenderer icall Hook 是否生效）需要实机日志确认。
- Start screen Streamer 设置说明段是否为英文，需要实机打开设置面板确认。

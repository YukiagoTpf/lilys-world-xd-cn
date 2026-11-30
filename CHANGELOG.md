# 更新日志（CHANGELOG）

本项目遵循语义化版本号规范（Semantic Versioning）。

## [v1.0.0] - 2026-11-30

《lily's world XD》简体中文完全无损汉化补丁首个正式公开发布版本，实现全游戏文本、电子书 PDF、带字贴图与特殊系统交互的 100% 覆盖与离线/实机审计闭环。

### 新增功能（Added）

- **BepInEx 5 无损汉化插件（`LilysWorldCN.dll` v1.0.0）**
  - 实现 8 个职责模块的 **88 个**精确 Harmony Hook，覆盖 `I2.Loc`、`Yarn Spinner`、`TextMeshPro`、旧版 `UI.Text`、视频/音频字幕、自定义组件、DLL 硬编码文本、贴图替换与 PDF 重定向；全量目标签名与 63 个反射字段对照游戏真实程序集 100% 交叉验证。
  - 实现纯 C# 核心层（`plugin/src/Core/`）与 .NET 8 xUnit 单元测试套件（88 项测试）。
  - 支持新旧双 Unity Input System 的游戏内快捷键：`F9` 实时热重载翻译包/外部字体/替换贴图、`F10` 导出运行时未译文本。
  - 支持 `translations/overrides.json` 最高优先级增量覆盖与 `fonts/` 外部 TTF/OTF 自定义字体替换。
- **全模块统一精翻中文文本（2,811 条可译条目）**
  - 制定 191 条权威术语规则（`docs/glossary.json`）与双时代文风规范（`docs/style-guide.md`）。
  - 全量覆盖 `I2Languages`（316 条）、`Yarn Spinner` 4 大聊天项目（739 句对话 + 9 条字节码提示）、场景与预制体 `TMP_Text`（1,229 条唯一文本 / 3,708 处实例 / 21 条顶层场景路径消歧 / 73 条 `prefab::` 规则）、自定义组件（296 条，含 138 条视频字幕）与 DLL 硬编码文本（222 条，含 6 大音频播放脚本全部 152 条硬编码语音字幕）。
  - 新增 31 条动态正则规则、7 条 `WindowsTTS` 专用中文朗读配置、53 条 `ChatKeyword||` 聊天解谜中文同义词与 470 条解谜保护字面量白名单。
- **中文字体多图集动态回退**
  - 自动复用游戏 `resources.assets` 内置 `NotoSansSC-Regular` 构建多图集 Dynamic SDF 回退字体并挂载至全局 `TMP_Settings` 与全部 89 种 TMP 字体资产；同时为旧版 `UI.Text` 提供系统中文回退。
- **中文媒体与贴图高保真重制**
  - 完成 5 页矢量简体中文电子书 `RadiantPathEbook_zh.pdf`（精确 384×600 pt，复用无字高清百合底图与无损透明莲花 Logo，保留加粗强调句与折扣码 `IAMREADY`），在 `PDFDownloader` 与 `OpenLink.OpenEbook` 双点自动离线重定向。
  - 完成 **83 张**简体中文重制贴图 PNG（91 条 `textureOverrides` 映射规则），具备五级防碰撞消歧，完整保留所有贴图内解谜密码、网址、邮箱与数字线索。
- **中文特殊机制深度适配**
  - `NotepadTyper` 外部记事本 Unicode (`WM_CHAR`) 中文派发与非 BMP 拦截保护。
  - `WindowsTTS` 中文 UTF-8 朗读、SAPI5 简体中文语音优先选择与中英混排朗读时长估算（避免被 Watchdog 提前掐断）。
  - 聊天解谜支持中英文“帮助/提示”指令及中文答案同义词输入。
  - 任务栏 12 小时制中文时钟（`上午/下午 h:mm[:ss]`）与 52 处动态 `[date]` 中文日期（`yyyy年M月d日`）适配。
- **自动化工具链与无损分发脚本**
  - 提供只读资产提取（`extract_all.py`）、严格规则校验（`validate_translations.py`）、翻译包编译（`build_pack.py`）、场景合表与跨模块审计（`merge_and_audit.py`）、发布包组装与 `MANIFEST.json` SHA-256 生成（`assemble_dist.py`）以及端到端回归测试套件（`test_tools.py`，27 项测试）。
  - 发布包内置带路径守卫与 SHA-256 全量核验的一键安装脚本（`install.ps1`）与无损卸载脚本（`uninstall.ps1`）。

### 实机与独立审计修复（Fixed）

- **切场景插件保活修复**：解决 `BepInEx.cfg` 默认 `HideManagerGameObject = false` 在 Unity 2022.3 从 `Kwalee Splash` 切换到 `Start screen` 时销毁 BepInEx Manager 对象并误触发 `OnDestroy` 卸载全部 Harmony Hook 的问题；插件重构为静态初始化守卫、静态 `SceneManager.sceneLoaded` 监听与独立隐藏 `DontDestroyOnLoad` 驱动对象（配合下一帧补刷），为全部动态创建的字体/材质/贴图设置 `HideFlags.HideAndDontSave`，同时在 `install.ps1` 中自动优化 `HideManagerGameObject = true` 构成双保险。
- **I2 初始化递归栈溢出修复**：定位并修复 `LocalizationManager.InitializeIfNeeded` Postfix 中经由 `CurrentLanguage` 属性触发无限递归导致的崩溃（`StackOverflowException` / `ntdll 0xc0000005`）；改为反射直读私有字段 `mCurrentLanguage`，并引入单线程非重入引导状态机 `I2BootstrapState` 与 `TermCycleReentryGate` 彻底杜绝重入环路。
- **外部零盲区覆盖率审计问题全量归零（RB-01 至 RB-05）**：
  - **RB-01（致命）**：修复 `extract_all.py` 未检查 `I2.Loc.Localize.m_Enabled` 导致 86 条唯一英文（203 个节点，含进桌面 `OpeningCanvas` 光敏癫痫警告、`SeziureWarningCanvas`、设置窗口、Palster/博客/邮件等）误判为已由 I2 覆盖而漏翻的问题，完成全量补翻并重建翻译包。
  - **RB-02（高）**：修复预制体实例化后带 `(Clone)` 后缀导致 31 条唯一英文（72 个节点，含 GirlsOnly 星座/测验、MissingPeople、Wi-Fi 托盘等）`scenePaths` 键不可达的问题，引入 `prefab::` 段边界去 `(Clone)` 后缀匹配与 `exactTexts` 双通道保障。
  - **RB-03（中）**：收窄 `ManagedTmpSkipGuard`，仅跳过激活态 `RadiantPathSystemAwareness.displayText` 节点而非整棵子树，修复 `see you soon :)` 与禁用态弹窗 `THIS IS THE RADIANT PATH` 英文残留。
  - **RB-04（中）**：新增任务栏时钟 `TaskbarClock` 的 O(1) 中文化 Hook 与 `patterns.json` 动态正则双通道，解决首帧后恢复英文 AM/PM 的问题。
  - **RB-05（低）**：新增 `AdminNameUpdater`、`DateUpdater`、`FutureDateUpdater` 自然语言日期格式（`MMMM d, yyyy` -> `yyyy'年'M'月'd'日'`）中文化，同时严格保护纯数字密码日期格式（如 `MM/dd/yyyy`、`yyyyMMdd`）。
- **第一/二阶段独立审计缺陷闭环**：
  - 修正逆向报告 18 处符号偏差并完成双端一致对齐。
  - 收紧保护词白名单，彻底消除 `New Tab`/`History`/`Blog`/`Evelyn Tan`/`Holistic Living` 等正常 UI 词的误拦截。
  - 修复 `validate_translations.py` 多行换行符控制字符误报、`validate_pack` 忽略 `exclude_ids` 以及 `build_pack.py` 漏写 `dllHardcoded` 桶内短串键的问题。
  - 修复 Python 与 C# 双端对 `\r` 换行键归一化不一致导致小游戏通关页及 5 个组件键漏命的问题。
  - 修复 `Group 1000007288` 裸名贴图跨包碰撞，改用 `Group 1000007288@@1441x2048.png` 精确消歧，避免误覆写 `sharedassets2` 内 `646×836` 无字照片。

### 验证摘要（Verification）

- `validate_translations.py`（严格模式 + 191 条术语表）：2,811/2,811 条通过，`0 ERROR`。
- `tools/test_tools.py`：27/27 全部通过。
- `dotnet build` & `dotnet test`（Release）：0 警告 0 错误，88/88 全部通过。
- 真实编译产物 `LilysWorldCN.dll` 加载 `pack.json` 端到端全量压测：0 异常、0 真实漏命，RB-01 至 RB-05 100% 闭环。
- 终版补丁包 `MANIFEST.json`：89/89 文件（78,087,760 字节）SHA-256 100% 校验一致。

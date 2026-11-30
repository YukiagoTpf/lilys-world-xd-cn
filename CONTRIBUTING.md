# 贡献指南（CONTRIBUTING）

感谢你对《lily's world XD》简体中文汉化项目的关注与支持。无论是修正错别字、润色台词、补充术语，还是改进 BepInEx 5 插件与工具链，都欢迎提交 Pull Request 或 Issue。

---

## 一、必须遵守的核心规范

在修改任何译文或新增术语前，请先完整阅读以下两份权威规范文档：

1. **[docs/glossary.json](docs/glossary.json)**（191 条权威术语规则）
   - 锁定全部核心人名、地名、组织名、UI 高频词与解谜保护词（如 `The Radiant Path -> 光耀之路`、`Holistic Living -> 全人生活`、`Shadow Exercise -> 阴影练习`）。
   - 修改译文时严禁违背 `zh` / `acceptable_zh` 或触发 `forbidden` 禁译词。
2. **[docs/style-guide.md](docs/style-guide.md)**（双时代文风与技术红线）
   - **时代反差**：2003–2004 高中博客/即时通采用自然青涩的早期中文网聊语感，严禁混入 2020 年代短视频热梗；2024–2026 成年艾瑞丝/亚历克斯保持克制沉稳；邪教对外宣传与内部文档保持两面反差。
   - **解谜保护**：6 组关键人名与 `Holistic Living`、`spoon buddy`、`The Kite Runner` 等线索位置按规范保留/括注英文原名；8 首 `RED DRESS` 藏头歌单曲目与密码/网址/邮箱/账号句柄保持原文。
   - **技术红线**：
     - 全库严禁出现彩色 Emoji 或非 BMP 字符（码位 `> U+FFFF`，防止 `NotepadTyper` Win32 `WM_CHAR` 乱码与字库缺字）；保留原版 ASCII 颜文字（`:)`、`XD`、`<3` 等）。
     - 严禁修改 `<link="ID">` 中的 `ID` 属性、`<sprite name="...">` 标签、动态占位符（`[adminname]`、`[date]`、`{name}`、`{0}`、`{$answer}` 等）以及 Yarn 行首说话人前缀（`Me:`、`Them:`、`Friend:`）。
     - `JournalController` 逐字打字机条目严禁注入原版不存在的 TMP 富文本标签。

---

## 二、本地开发环境准备

由于公开仓库通过 `.gitignore` 排除了从游戏原始资产提取的全量英文源文件（仅保留统计文件 `data/extracted/summary.json`），参与翻译校验或代码测试前，请先使用本机正版游戏目录只读生成本地基线：

```powershell
# 1. 创建工具链虚拟环境并安装依赖
python -m venv tools\.venv
tools\.venv\Scripts\pip.exe install -r tools\requirements.txt

# 2. 从个人正版游戏目录只读提取基线到 data/extracted/
tools\.venv\Scripts\python.exe tools\extract_all.py `
  --game-data "<你的游戏目录>\lily's world XD_Data"
```

> 请勿取消 `.gitignore` 对 `data/extracted/*.json`、`data/build/`、`dist/` 或二进制媒体产物的忽略，切勿将游戏原版资产或全量未加工提取文件提交至 Git。

---

## 三、如何修改翻译或术语

### 1. 翻译源文件分工

所有可编辑中文译文均位于 `data/translations/`：

| 文件 | 对应内容 |
| :--- | :--- |
| `i2_languages.json` | I2.Loc 全局词条（316 条） |
| `yarn_dialogues.json` | 4 大聊天项目剧情对话（739 句）与 9 条字节码提示语 |
| `scene_tmp_texts.json` | 场景与预制体文本合表（1,229 条）及 `by_scene_path` 歧义消解 |
| `_parts/scene_tmp_part1.json` ~ `part3.json` | 场景文本分片源（与 `scene_tmp_texts.json` 必须保持逐条同步） |
| `custom_components.json` | 视频字幕、测验、日记、通知、电话拨号与自定义组件文本（296 条） |
| `dll_hardcoded.json` | DLL 硬编码文本、6 大音频播放器 152 条语音字幕与 `ChatKeyword\|\|` 同义词（222 条） |
| `patterns.json` | 动态文本正则替换规则（31 条，含任务栏时钟与动态提示） |
| `tts_overrides.json` | WindowsTTS 朗读专用中文覆盖与语速/时长配置（7 条） |
| `texture_overrides.json` | 贴图路径与消歧映射表（与 `assets-media/textures/texture_overrides.json` 保持一致） |

### 2. 修改单条译文的标准步骤

1. 在对应的 `data/translations/*.json` 中定位条目并修改 `zh` 字段（如需说明刻意保留原文，请规范使用 `keep_original` 字段）。
2. 如果修改了 `scene_tmp_texts.json` 中的条目，请同步修改 `_parts/scene_tmp_part1~3.json` 中对应的同 ID 条目（或先修改分片文件，再运行合表与跨模块审计命令）：
   ```powershell
   tools\.venv\Scripts\python.exe tools\merge_and_audit.py --merge --audit
   ```
3. 如果需要调整全项目统一术语，请在 `docs/glossary.json` 中更新对应规则（检查 `forbidden` 与 `exclude_ids` 不与现有规则冲突），并同步更新所有受影响模块的译文。
4. 如需在游戏内实时预览单条改动效果，可将修改后的条目写入游戏目录 `BepInEx/plugins/LilysWorldCN/translations/overrides.json`，切回游戏按 `F9` 热重载即时查验。

---

## 四、提交前必跑回归验证流程

任何译文、术语、工具脚本或插件源码修改，提交 Pull Request 前必须完整通过以下 4 项验证（全部退出码为 `0` 且 `0 ERROR`）：

### 1. 严格模式翻译与术语表校验

```powershell
tools\.venv\Scripts\python.exe tools\validate_translations.py `
  --translations-dir data\translations
```

验收标准：`passed=True`、`errors=0`（现有 3 条 `WARNING` 为已知非密码解谜词 `blog`/`History` 的预期人工复核提示，请勿引入新增异常警告）。

### 2. Python 工具链与安装脚本回归测试

```powershell
tools\.venv\Scripts\python.exe tools\test_tools.py
```

验收标准：全部测试用例 `PASS`（当前 27/27，涵盖提取完整性、术语校验、RB-01/02/04 回归与 PowerShell 5.1 模拟安装/卸载测试）。

### 3. C# 插件编译与全量单元测试

```powershell
dotnet build plugin\LilysWorldCN.sln -c Release `
  -p:GameManagedDir="<你的游戏目录>\lily's world XD_Data\Managed"

dotnet test plugin\tests\LilysWorldCN.Tests.csproj -c Release `
  -p:GameManagedDir="<你的游戏目录>\lily's world XD_Data\Managed"
```

验收标准：`0 警告 0 错误`，全部单元测试与 `MetadataLoadContext` 真实游戏 DLL 签名交叉测试 `PASS`（当前 88/88）。

### 4. 发布包编译与装配验证

```powershell
# 若本地已生成中文贴图与 PDF，执行完整组装验证：
tools\.venv\Scripts\python.exe tools\assemble_dist.py

# 若仅修改译文或插件、本地未放置重制贴图与 PDF，可执行演练模式验证：
tools\.venv\Scripts\python.exe tools\assemble_dist.py --dry-run --allow-missing-media
```

验收标准：`pack.json` 前后置校验均 `0 ERROR`，`MANIFEST.json` 装配计划无报错。

---

## 五、Pull Request 与提交约定

- **提交信息规范**：使用清晰简洁的英文或中文提交信息（如 `fix(translation): refine Alex chat tone in Seclink`、`fix(plugin): handle dynamic date edge case`），**严禁在提交信息、代码、文档与译文中出现任何 emoji**。
- **隐私与路径规范**：切勿在代码、配置或文档中硬编码个人系统路径（如 `C:\Users\<用户名>`）或任何令牌/密钥。
- **最小改动原则**：仅暂存并提交与本次贡献直接相关的文件；PR 描述中请说明修改背景、涉及模块以及上述 4 项验证的运行结果。

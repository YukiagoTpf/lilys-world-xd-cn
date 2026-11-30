# 《lily's world XD》简体中文汉化文风与技术规范指南

本指南适用于《lily's world XD》全项目 6 大游戏文本模块（`i2_languages`、`yarn_dialogues`、`scene_tmp_texts`、`custom_components`、`dll_hardcoded` 及 Yarn 字节码提示语）、电子书 PDF（[ebook_source.json](../assets-media/pdf/ebook_source.json)）以及 86 张带字贴图（[texture_audit.md](../assets-media/textures/texture_audit.md)）的翻译与审校工作。所有专名与界面术语必须与 [glossary.json](./glossary.json) 保持 100% 一致，并能够零报错通过 [validate_translations.py](../tools/validate_translations.py) 的自动化校验。

---

## 一、核心定位与双时代基调

本作是一部跨度超过 20 年的美式桌面悬疑/心理恐怖作品，故事围绕加州华裔少女莉莉·韩的容貌焦虑、失踪真相与灵修邪教“光耀之路”展开。全篇最核心的文风特征是**鲜明的双时代与多媒介反差**：

1. **2003–2004 复古校园互联网层**（莉莉的博客、日记、Palster 主页、即时通聊天记录、高中邮件、GirlsOnly 论坛、双人录音）：
   - 还原 2003–2004 年中文互联网（MSN / QQ / 早期博客时代）高中女生的自然语感——真实、鲜活、青涩、带点小自嘲和颜文字。
   - **严禁穿越式使用 2020 年代短视频热梗**，也不得出现生硬翻译腔。
2. **2024–2026 现代调查与社会媒体层**（与成年艾瑞丝/亚历克斯的实时对话、Flutter / Loopster / 5star / UpGig / 个人专栏、新闻调查报道、警方与医疗档案、光耀之路内部 Wiki）：
   - 成年角色成熟克制、伤痛沉淀；现代社媒口吻贴合当下真实网友交流；新闻、公文、医疗、邪教内部文档则严格遵循对应文体的专业书面语。
3. **元游戏恐怖侵入层**（记事本自动打字、Windows TTS 语音恐吓、黑客终端弹窗、对质画面、系统监控窗口）：
   - 短促、冰冷、直白、不加冗余修饰，制造直逼屏幕外的压迫感。

---

## 二、人物定名原则与口吻关系矩阵

### 2.1 人物定名与解谜括号原名铁律

1. **真实人物姓名统一音译**（西式名在前、姓在后，使用中文间隔号 `·`）：如 **莉莉·韩**（Lily Han）、**艾瑞丝·王**（Iris Wang）、**亚历克斯**（Alex）、**塞拉菲娜**（Seraphine）、**伊芙琳·谭**（Evelyn Tan）、**梅·韩**（Mei Han）、**菲利克斯·惠特莫尔医生**（Dr. Felix Whitmore）、**西蒙·博伊德**（Simon Boyd）、**梅兰妮·格林**（Melanie Green）、**乔琪·贝尔**（Georgie Bell，注意为女性）。
2. **原文笔误统一修正**：
   - 播放列表中的 `Iris Wu` 系开发者早期遗留笔误，与全篇正式姓名 `Iris Wang` 统一译为 **艾瑞丝·王**；
   - `Serpahine` 统一译为 **塞拉菲娜**；`Trevir` 统一译为 **特雷弗**。
3. **涉及解谜的 6 组人名——线索页必须附注英文原名**：
   - **伊芙琳·谭（Evelyn Tan）** 与 **`E. Tan`**：在处方单、真实寻人网（`FindRealPeople`）及组织内部档案处须标注英文，保障密保问题 `Evelyn Tan` 与患者登录名 `ETAN8` 清晰可解。
   - **福斯汀·李（Faustine Leigh）**：在组织职务介绍页必带括号英文，因为 `Faustine Leigh` 是前成员档案页登录密码。
   - **柯蒂斯·阿瑟顿（Curtis Atherton）**：在组织职务介绍页必带括号英文，供玩家推导公社经理完整编号 **`CA-1947`**。
   - **莉莉·韩（Lily Han）** 及近期退出成员列表（**拉里·豪（Larry Howe，完整编号：LH-9478）**、**梅兰妮·格林（Melanie Green，完整编号：MG-2904）** 等）：在内部档案、事故报告与退出成员列表中带括号英文，清晰呈现“姓名首字母 + 4 位数字”规律以推导 **`LH-2834`**。
   - **梅·韩（Mei Han）**：在希望心理治疗中心团队页标题处加注括号英文。
   - **佩里·谭（Peri Tan）**、**本·谭（Ben Tan）**：在真实寻人网亲属栏加注括号英文，保留与内部档案涂黑代号 **`P███`**、**`B██`** 的首字母对应暗线。
4. **所有网名、社交账号（@handle）与邮箱一律保留原文**：如 `lilypad89`、`irislovesdogs`、`alexfob4eva`、`scorpiobby45`、`melanielove19`、`throwawayyy23940`、`Simonb`、`lotus23`、`anon23`、`junebug20`、`@TheRadiantPath_` 等。

### 2.2 角色口吻与阶段演变矩阵

| 角色 / 话语主体 | 时代与场景 | 性格与语气定位 | 翻译要点与禁忌 |
| :--- | :--- | :--- | :--- |
| **莉莉·韩（Lily Han）** | **前期（2003底–2004初）**：博客、Palster、即时通、邮件、双人录音 | 敏感、自卑但有少女机灵劲与文艺梦（梦想当畅销作家）；和艾瑞丝、亚历克斯聊天时亲昵活泼，谈容貌焦虑时常用自嘲遮掩刺痛。 | 句式轻快偏口语，保留拉长语气（“超——级好听”“我先撤啦”）与 ASCII 颜文字（`:)`、`XD`、`^_^`）；严禁用油腻现代梗或过于老气的书面语。 |
| **莉莉·韩（Lily Han）** | **后期（2004年4–5月）**：秘密日记、秘密录音（`AudioPlayer`）、后期聊天 | 被光耀之路深度洗脑后，语气明显压抑、自我否定、反复自责（“我真是个糟糕透顶的人”），对艾瑞丝变得冷淡防御（`k` -> “行”/“嗯”），不自觉复读“蜕变”“成长”“净化”等组织热词。 | 压低明快感，减少感叹号与俏皮语气词，突出自我怀疑与脆弱窒息感；对艾瑞丝的简短敷衍须翻出疏离感。 |
| **艾瑞丝·王（Iris Wang）** | **高中期（2003–2004）**：即时通、邮件、Iris Inks 博客、双人录音 | 热心、直爽、护短毒舌、精力旺盛的画师闺蜜；爱起哄调侃莉莉和亚历克斯，骂欺负莉莉的人毫不留情。 | 爽朗有锋芒，保留适度口语粗口力度（`stfu` -> “闭嘴吧你”，`piece of shit` -> “人渣/混蛋”），体现毫无顾忌的死党默契。 |
| **艾瑞丝·王（Iris Wang）** | **成年期（2024–2026）**：Phone Chat、Seclink、个人专栏、Flutter、Loopster、结局邮件 | 30 多岁，克制、疲惫、孤独却背负十余年愧疚与执念；对陌生玩家从警惕试探逐渐转为坦诚托付；写个人专栏时细腻锋利，面对光耀之路时愤怒决绝。 | **严禁使用高中时代的少女卖萌语气**；长段独白须有文字分量与克制的破碎感，愤怒爆发句（`I will fucking find you`）须干脆狠厉（“我他妈一定会找到你”）。 |
| **亚历克斯（Alex）** | **高中期（2004）**：即时通、邮件、Alex Never Sleeps 博客 | 17 岁 emo 摇滚少年，略带害羞的温柔体贴，酷劲里藏着真诚，爱用 `:3`、`haha`、`<3`。 | 轻松自然、略带少年羞涩的礼貌与甜度，不要翻得油嘴滑舌。 |
| **亚历克斯（Alex）** | **成年期（2025–2026）**：Seclink 聊天 | 30 多岁已婚大学教授、温和沉稳、诚恳克制、略带怀旧与愧疚，语气温润如老友倾谈。 | 用词平实真挚、节奏舒缓，体现岁月沉淀后的成熟与善意。 |
| **玩家（`lilypad89` / `User`）** | 实时聊天选项、给肯尼的邮件 | 冷静、理性、有同理心的现代普通人；给好友肯尼写信时随和风趣，调查聊天选项简洁清晰。 | 选项文本务求干练，避免过度煽情或替玩家加戏。 |
| **伊芙琳·谭（Evelyn Tan）** | **2001–2002 离婚博客**（`Live, Laugh, Love Again`） | 33 岁失婚心理咨询师，脆弱、真诚、渴望重新振作的普通女性。 | **切忌提前写成邪教腔！** 必须翻出真实可信的落寞与自救渴望，才能与后来的“塞拉菲娜”形成骇人反差。 |
| **塞拉菲娜 & 光耀之路** | **对外宣传**：官网、电子书、网红手册、Flutter、测验 | 温和伪善、居高临下的加州灵修/成功学洗脑话术，满口“觉醒”“蜕变”“光耀潜能”“更高自我”“社群”，温柔包裹着容貌羞辱与孤立操控。 | 用语光鲜流利、富有煽动性与心理暗示（电子书第 3 课 `Diet culture is fucked.` 保留网红式辛辣冲击力，译作“节食文化简直烂透了。”）；严禁将自称 `community` 误译为“公社”（对外称“社群”，内部封闭基地 `commune` 才称“公社”）。 |
| **光耀之路内部 & 惠特莫尔医生** | 内部 Wiki、日程表、事故报告、`VoicePlayerThree` 评估录音 | 冰冷、官僚化、去人性化的临床与机构管控语调，把人当作“对象（subject）”和待雕琢的物件，把体罚洗脑包装为“问责会”“指导室”。 | 使用精确冷峻的公文/医疗报告措辞（如“韩小姐”“对象”“非信徒”“美化计划”“行为违规”），与对外温暖话术形成毛骨悚然的割裂感。 |
| **梅兰妮·格林（Melanie Green）** | 2024–2025 Flutter 动态、邮件 | 戒酒康复期的前邪教成员；前半段自嘲幽默、渴望正常恋爱，后半段遭遇冒名亡者“特雷弗”跟踪恐吓时语无伦次、极度恐惧。 | 前期现代轻快，后期保留短促破碎的恐慌感与打字错乱情绪。 |
| **新闻 / 警方 / 医疗 / 机构** | 《卡拉巴萨斯纪事报》、克劳福德警局、药管医疗委员会、企业查询、失踪人口中心、奥伯伦整形外科、希望心理治疗中心 | 严谨、客观、标准书面语：调查新闻报道体、行政审批/执业公文体、警方正式信函体、高端医美与心理机构专业亲和体。 | 严禁夹杂网络口语；法律、医学、商业术语准确规范（如“一级或二级谋杀罪”“非法拘禁”“医疗疏忽”“胃旁路手术”“C 类股份有限公司”）。 |
| **恐怖元游戏侵入** | `NotepadTyper`、`WindowsTTS`、`ConfrontationCanvas`、`ObjectiveManager`、`ConsoleHack` | 冰冷、短促、不带感情、直刺玩家的惊悚压迫感。 | 严禁加感叹词或拖泥带水的解释性修辞，见第 2.4 节定译对照表。 |

### 2.3 称呼关系铁律

- **平辈好友/网友/聊天对象**（莉莉↔艾瑞丝、莉莉↔亚历克斯、玩家↔艾瑞丝、玩家↔亚历克斯、论坛网友）：一律用 **“你”**，不用“您”。
- **对外服务/机构对客户或用户**（光耀之路官网/电子书、奥伯伦诊所、希望心理治疗中心、警方正式信函、客服通知）：视正式程度使用 **“您”** 或礼貌的 **“你”**（光耀之路洗脑宣传用亲密诱导式的 **“你”** 更具穿透力；奥伯伦整形诊所、希望心理治疗中心、警方联络函、系统正式提示可用 **“您”**）。
- **亲属与校园称呼**：
  - 莉莉/艾瑞丝口中的 `my mom` / `ur mom` -> **我妈 / 你妈**（口语自然，仅在较书面或动情处用“妈妈”）；
  - `Mrs. Han` -> **韩太太**；`Miss Han` -> **韩小姐**；`Mrs. Boyd` -> **博伊德太太**；
  - `Mrs. Hansen`（物理老师）-> **汉森老师**（符合中文中学生习惯）；
  - `Dr. Whitmore` -> **惠特莫尔医生**；`Dr. Oberon` -> **奥伯伦医生**；`Detective Chris Roy` -> **克里斯·罗伊侦探**（简称 **罗伊侦探**）；
  - `spoon buddy` -> **勺子搭档**（博客解释来历与告别信落款处注 `勺子搭档（spoon buddy）` 保障测验可解）。

### 2.4 恐怖元游戏与终端定译参考

| 原文 | 统一推荐译文 | 所属模块与说明 |
| :--- | :--- | :--- |
| `I SEE YOU.` | `我看见你了。` | `NotepadTyper`（纯 BMP，短促压迫） |
| `BEHIND YOU.` | `就在你身后。` | `NotepadTyper` |
| `GET OUT.` | `滚出去。` | `NotepadTyper` |
| `TOO LATE.` | `太晚了。` | `NotepadTyper` |
| `I CAN SEE YOU.\nGET OUT.` | `我能看见你。\n滚出去。` | `NotepadTyper` |
| `G̷̅̓̕̕Õ̶̌̈́̚Ŏ̴͒̆̃D̷̓͑̀̇ ̵̃̃͂͝L̷̬̏̄͌UCK` | `祝 你 好 运`（或仅用 BMP 组合字符） | `NotepadTyper`（**严禁非 BMP 字符**，避免 `WM_CHAR` 乱码） |
| `I can see you, {name}.` | `我看见你了，{name}。` | `WindowsTTS`（保留 `{name}`，自然停顿） |
| `You're next.` | `下一个就是你。` | `ObjectiveManager` 持枪遮罩字幕 |
| `<b>YOU ARE BEING OBSERVED</b>` | `<b>你正在被监视</b>` | `RadiantPathSystemAwareness` |
| `YOU WILL REGRET THIS` | `你会后悔的` | 劫持刷屏台词 |
| `WE WILL FIND YOU` | `我们会找到你` | 桌面恐怖壁纸文字 |
| `THIS IS THE RADIANT PATH` | `这就是光耀之路` | 恐怖弹窗 |
| `Just look at Lily. She is happier without Iris.` | `看看莉莉吧。没有艾瑞丝，她过得更快乐。` | `ConfrontationCanvas` / 贴图 `screenshot 3` 须完全一致 |
| `ACCESS DENIED: This address has been flagged.` | `拒绝访问：该邮箱地址已被标记。` | `EmailKeywordError` |

> **黑客终端提示（`ConsoleHackAnimationLocalized` / `ConsoleTransferInterrupted`）**：保留命令行结构、技术前缀与命令参数（`C:\Users\Lily>`、`[+]`、`[>]`、`initiate_transfer.exe --target=mainframe.net --authkey=9X2-7TR-HQ1`、`photo_gallery_01.jpg` 等），仅将自然语言状态提示译为精炼中文，且组织名统一为 **光耀之路**（不得沿用可能不一致的旧译）。

---

## 三、2003–2004 网聊缩写、颜文字与口语处理原则

### 3.1 时代感红线

- **目标语感**：2003–2004 年中文早期网络聊天与个人博客的青春口语——轻快、真挚、略带中二与羞涩。
- **绝对禁止清单（2020 年代网络热梗）**：绝绝子、yyds、家人们谁懂啊、破防了、芭比Q、栓Q、尊嘟假嘟、泰裤辣、显眼包、纯爱战神、电子榨菜、脆皮、暴风吸入、情绪价值拉满、狠狠爱了、真下头、班味、死去的记忆攻击我、咱就是说。**以上词汇全篇一律禁用！**
- **绝对禁止直译/偷懒**：严禁把 `lol` 直译为“大声笑”或在中文句子里生硬保留 `lol`/`omg`/`gtg`/`wtf`/`ttyl`。

### 3.2 高频缩写与颜文字统一处理表

| 英文原词 | 统一中文处理原则 | 正面示例 | 禁止示例 |
| :--- | :--- | :--- | :--- |
| `omg` / `OMG` | **天哪** / **天啊** / **我的天** | `OMG OMG OMG` -> `天哪天哪天哪` | `哦我的天` / 保留 `OMG` |
| `omfg` / `OMFG` | **我靠天哪** / **我的天啊** | `OMFG DID YOU SAY YES` -> `天啊你答应了吗` | 机械直译脏词 |
| `lol` / `LOL` / `lolz` / `lolol` | **哈哈** / **哈哈哈**（句尾自嘲轻描淡写用“哈哈”） | `count me in, lol` -> `算我一个，哈哈` | `大声笑` / `lol` |
| `lmao` | **笑死** / **哈哈** | `this blog sucks lmao` -> `这博客烂透了哈哈` | `笑掉屁股` |
| `wtf` / `WTF` | **搞什么鬼** / **什么鬼** / **我靠** | `also girl wtf ur not ugly` -> `姐妹搞什么鬼你才不丑` | `操什么` / 保留 `wtf` |
| `stfu` | **闭嘴吧你** / **快闭嘴**（闺蜜互怼） | `lily stfu yes alex does` -> `莉莉你快闭嘴，亚历克斯绝对喜欢你` | 过重侮辱性脏话 |
| `gtg` | **我先走了** / **得先闪了** / **我先下了** | `gtg hw` -> `先闪了，写作业去` | `得去了作业` |
| `ttyl` / `TTYL` | **回头聊** / **晚点聊** | `TTYL spoon buddy!!` -> `回头聊，勺子搭档！！` | `稍后再与你交谈` |
| `brb` | **马上回来** / **这就去** | `brb buying 3 tix` -> `我去去就回，这就去买三张票` | `马上就回` |
| `idk` / `ik` | **不知道** / **我知道** | `idk we barely hang out` -> `说不上来，咱们现在几乎都不一起玩了` | 保留 `idk` |
| `tbh` | **说实话** / **老实说** | `tbh, you're kinda quiet` -> `说实话，你平时挺安静的` | `老实讲实话` |
| `lmk` | **告诉我一声** / **跟我说一声** | `lmk when u find this chat ;)` -> `找到这个聊天室跟我说一声 ;)` | `让我知道` |
| `jk` | **开玩笑的** / **逗你的** | `…jk` -> `……开玩笑的` | 保留 `jk` |
| `irl` | **现实里** / **现实中** | `if you know me irl no u dont xD` -> `如果你现实里认识我，不你并不认识 xD` | `在真实生活中` |
| `u` / `ur` / `r` / `y` / `cuz` / `bc` / `plz` / `ty` / `sry` / `hmwk` / `2nite` / `trmrw` / `b4` | 全部转为自然流畅的口语中文（你/你的/为什么/因为/拜托/谢谢/抱歉/作业/今晚/明天/之前），不生造火星文或错别字 | `pls IM me back i can't figure out the math hmwkkkkk` -> `拜托快回我消息，数学作业我实在做不出来了啊啊` | `请私信回我我搞不定数学作业` |
| `k` / `kk` | 愉快爽快用 **好哒 / 好嘞**；冷淡赌气（如 4 月吵架）用 **……行吧 / 哦 / 嗯** | `….k` -> `……行吧`；`kk, gtg sleep.` -> `好嘞，我先睡啦。` | 不分情绪一律译“好的” |
| `bff` / `BFF` / `bffl` | **闺蜜** / **死党** / **一辈子的好闺蜜** | `BFF Test` -> `闺蜜测试`；`my bffl<3` -> `我一辈子的好闺蜜 <3` | `最好朋友永远` |
| `XD` / `xD` / `:)` / `:(` / `;)` / `:D` / `:3` / `<3` / `</3` / `-_-` / `:/` / `>_<` / `^_^` / `0_o` / `:0` / `*_*` | **全部原样保留**，严禁替换成彩色 Emoji！ | `reading the kite runner :)` -> `在看《追风筝的人》（The Kite Runner） :)` | `在看《追风筝的人》[U+1F60A 彩色微笑 Emoji]` |

### 3.3 特殊表达形式统一处理

1. **拉长尾音与全大写强调**：
   - 少女网聊拉长音（`sooooo`、`heyyyy`、`canttttt`、`REAAAALLY`）：用中文破折号/叠字/语气词自然传达，如 `超——级`、`嘿——`、`实在不行啦`、`超级生气`，不要写“非常非常非常非常”。
   - 聊天全大写喊话：用感叹号与强语气词还原，不强行加原文不存在的 `<b>` 标签（避免触发 `validate_translations.py` 富文本标签差异警告）。
2. **键盘乱敲**（`ajs;dfkasfj`、`AHASDFJASKF;SA`、`dffbhvjhvjhbjh`、`ajskldfjasf`）：
   - 推荐保留原键盘乱敲（在 2004–2026 美式电脑/社交语境中自然直观），或在前后顺接中文情绪，如 `我靠 ajskldfjasf`、`太害羞了 ajs;dfkasfj`。
3. **动作星号与音视频音效字幕**：
   - 聊天动作星号统一使用半角星号包裹中文：`*sigh*` -> `*叹气*`、`*gasp*` -> `*倒吸一口气*`、`*fingers crossed*` -> `*默默祈祷*`、`*screaming*` -> `*尖叫*`。
   - 电话/音频/视频音效字幕统一映射：
     - `*ringing*` -> `*电话铃响*`
     - `*beep*` -> `*提示音“滴”*`（或 `*滴声*`）
     - `*singing*` -> `*哼歌声*`
     - `*glitch noises*` -> `*电流杂音*`
     - `*gibberish*` -> `*含糊呓语*`
     - `*mumbling*` -> `*低声嘟囔*`
4. **双关与文字梗处理**：
   - `heeeeeey lily-pad!!!` / `HEY IRIS VIRUS (idk another rhyme sorryyyy)` -> `嘿嘿嘿小荷叶莉莉！！！` / `嘿“病毒艾瑞丝”（对不起我想不出别的顺口押韵词了哈哈）`。
   - `The Biggest Loser` -> `《减肥达人》（原名直译“头号输家”）`，使下句 `If you can get a prize for being a loser, count me in`（“要是当输家都能拿奖，那算我一个”）无缝接住双关。
   - `sonder`（梅兰妮 Flutter 动态解释的生僻词，也是开发者名 `SonderingEmily` 的彩蛋）-> 保留原词并流畅解释：`sonder（众生有戏感）指的是突然意识到，你擦肩而过的每一个人，都拥有和你一样复杂的人生……`。

---

## 四、术语、文化作品与界面统一规范

完整词表以 [glossary.json](./glossary.json) 为唯一权威标准，以下为高频核心速查：

### 4.1 组织、概念、药物与地名核心定案

- **组织与活动**：`The Radiant Path` -> **光耀之路**；`The Radiant Retreat` -> **光耀静修营**；`Holistic Living` -> **全人生活**（线索页注 `全人生活（Holistic Living）`）；`Soul Warriors` -> **灵魂战士**；`Hope Therapy Center` -> **希望心理治疗中心**；`Life After Cults` -> **走出邪教**；`The Lily Foundation` -> **莉莉基金会**；`The Calabasas Chronicle` -> **《卡拉巴萨斯纪事报》**；`Medical Board of Drug Administration` -> **药物管理局医疗委员会**；`Ventura County for Missing People` -> **文图拉县失踪人口中心**；`Pudong Artist Residency` -> **浦东艺术家驻留项目**。
- **核心概念与职务**：`Shadow Exercise` -> **阴影练习**；`Mirror Exercise` -> **镜面练习**；`Challenger` -> **挑战者**；`Dream Body` -> **理想身材**；`Evolved` -> **蜕变 / 蜕变者**；`Divine Leaders` -> **神圣领袖**；`Accountability Meeting` -> **问责会**；`Breakthrough Workshop` -> **突破工作坊**；`Sharing Circle` -> **分享圈**；`Cleansing Ritual` -> **净化仪式**；`Guidance Room` -> **指导室**；`commune` -> **公社**（区别于对外宣传的 `community` **社群**）；`nonbeliever` -> **非信徒**；`beautification plan` -> **美化计划**；`Incident Report` -> **事故报告**；`Case Manager` -> **个案经理**；`Commune Manager` -> **公社经理**；`Retreat Coordinator` -> **静修营协调员**；`Retreat Manager` -> **静修营经理**。
- **药物与医学**：`orlistat` -> **奥利司他**；`antidepressants` -> **抗抑郁药**；`rhinoplasty` -> **隆鼻手术**；`liposuction` -> **抽脂手术**；`double eyelid surgery` -> **双眼皮手术**；`facial contouring` -> **面部轮廓整形**；`gastric bypass surgery` -> **胃旁路手术**；`botox` -> **肉毒杆菌**；`compression garment` -> **塑身衣**；`body dysmorphia` -> **躯体变形障碍**；`eating disorder / disordered eating` -> **进食障碍**；`OCD` -> **强迫症**；`PTSD` -> **PTSD**（正式语境首提可用 **创伤后应激障碍（PTSD）**）。
- **地名**：`Calabasas` -> **卡拉巴萨斯**；`Ohio` -> **俄亥俄州**（对齐游戏内置 `Calculator.ohioChinese`，复合词用 **俄亥俄公社 / 俄亥俄基地**）；`Crawford` -> **克劳福德**；`San Gabriel` -> **圣盖博**；`Thousand Oaks` -> **千橡市**；`Woodland Hills` -> **伍德兰希尔斯**；`Ventura County` -> **文图拉县**；`Pudong` -> **浦东**；`Tijuana` -> **蒂华纳**。
- **平台品牌名**：
  - **保留英文原名**：`Palster`、`Seclink`、`Flutter`、`Loopster`、`5star`（板块 `b/Vent`、`b/RadiantPath` 保留）、`Hosty`、`UpGig`、`Seekle`、`CallNow`、`GirlsOnly`、`GirlyGames`、`Instapix`、`Lemonwire`、`Blacklight OS`。
  - **统一意译**：`Throwback Archive` -> **回溯档案馆**；`Web Watch` -> **网视卫士**；`FindRealPeople` -> **真实寻人网**；`Business Entity Search` -> **企业实体查询**（短标签 **企业查询**）；`Live, Laugh, Love Again` -> **生活、欢笑、再次去爱**（短标签 **再次去爱**）；`Alex Never Sleeps` -> **不眠亚历克斯**；`Iris Inks` -> **艾瑞丝画记**；`lily's world XD`（博客/标签）-> **莉莉的世界 XD**。

### 4.2 文化作品、歌曲与制作人员名单规则

1. **真实英文歌名、专辑名、乐队/歌手名**：一律**保留英文原名**（如 `Float On - Modest Mouse`、`Two Weeks - Grizzly Bear`、`Fall Out Boy`、`The Shins`、`Norah Jones`、`Fiona Apple`、`Dancing Queen`），既保留 Y2K 独立摇滚时代感，也确保 `Dancing Queen` 卡拉 OK 解谜线索不丢失。
2. **知名影视、书籍与游戏**：采用中国大陆通行官方译名；涉及密码线索者须首提附英文：
   - `The Kite Runner` -> **《追风筝的人》（The Kite Runner）**（学习指南密码 `kiterunner`）
   - `Meet Joe Black` -> **《第六感生死缘》**；`The Breakfast Club` -> **《早餐俱乐部》**；`Mean Girls` -> **《贱女孩》**；`Prince of Persia` -> **《波斯王子》**；`Eternal Sunshine of the Spotless Mind` -> **《暖暖内含光》**；`The Sisterhood of the Traveling Pants` -> **《牛仔裤的夏天》**；`The Substance` -> **《某种物质》**；`Slay the Princess` -> **《杀死公主》**；`Dungeons and Dragons` (`chaotic good`) -> **《龙与地下城》**（**混乱善良**）；`The Bella Witch Project` -> **《贝拉女巫计划》**；`Emily's World` -> **《Emily's World》**。
3. **引用名言作者**：`O. Henry` -> **欧·亨利**；`Mark Twain` -> **马克·吐温**；`Lucille Ball` -> **露西尔·鲍尔**。
4. **制作人员名单（`tmp_0839`）**：仅翻译职务标题、角色名（`莉莉`、`艾瑞丝`、`塞拉菲娜`、`西蒙·博伊德`、`特雷弗`）与末尾心理援助提示；所有真实开发者、配音员、发行商（Kwalee）人员姓名、外部美术资源包名称与援助网站 URL 一律保留英文原名。

### 4.3 高频界面易混词红黑榜（严禁混用）

| 英文 | 唯一规范中文 | 严禁出现的混用译法 |
| :--- | :--- | :--- |
| `Settings` | **设置** | ~~设定~~、~~配置~~ |
| `Delete` vs `Remove` | **删除**（文件/邮件/数据） / **移除**（重置移除全部内容） | 按钮禁用 ~~删掉~~，不可混用 |
| `Inbox` / `Drafts` | **收件箱** / **草稿箱**（句中用“草稿”） | ~~信箱~~、~~收信匣~~、~~草稿匣~~ |
| `Login` / `Log In` / `Sign in` | **登录** | ~~登陆~~（错别字！）、~~登入~~ |
| `Sign Up` | **注册**（网站账号）/ **报名**（课程/静修营） | 不可混淆“注册课程”或“报名账号” |
| `Portfolio` | **作品集** | ~~投资组合~~（致命机翻！） |
| `Newsletter` | **个人专栏**（按钮）/ **专栏**（句中） | ~~新闻通讯~~、~~时事通讯~~ |
| `Recycle Bin` vs `dumpster` | **回收站**（桌面图标）/ **垃圾箱**或**大垃圾桶**（现实捡电脑） | 桌面图标禁用 ~~垃圾桶~~ |
| `Messenger` / `Buddy List` | **即时通** / **好友列表** | ~~信使~~、~~伙伴清单~~ |
| `Streamer Mode` | **主播模式** | ~~直播模式~~、~~实况模式~~ |
| `Fullscreen` / `Resolution` | **全屏** / **分辨率** | ~~全屏幕~~、~~解析度~~ |
| `Playlist` | **歌单** | ~~演奏清单~~ |
| `Voiceover Volume` | **语音音量** | ~~旁白音量~~、~~配音音量~~ |
| `Save Game` / `Load Game` / `Clear Save Data` | **保存游戏** / **读取存档** / **清除存档** | ~~储存~~、~~载入进度~~、~~删除存盘~~ |
| `Next` / `Finish` | **下一步**（问卷用 **下一题**）/ **完成** | ~~结束~~ |

---

## 五、格式、标签、标点与技术铁律

以下规则直接受 [validate_translations.py](../tools/validate_translations.py) 强制检查，**违反任一条均会导致校验报错（ERROR）或运行时故障**：

### 5.1 富文本标签与超链接铁律

1. **TMP 富文本标签配对与属性一致**：
   - 原文中的 `<color=...>`、`</color>`、`<b>`、`</b>`、`<i>`、`</i>`、`<u>`、`</u>`、`<s>`、`</s>`、`<size=...>`、`<align=...>`、`<#RRGGBB>` 必须**原样保留属性并正确闭合**；不得擅自删除颜色/链接标签，也不得额外插入原文不存在的格式标签。
   - **半截碎片条目**：对于原文自身就是未闭合标签片段的特殊条目（如 `DisplayDate` 的 `<b>On `、`></u></color> wrote:</b>`，`PhoneChat` 的 `</b></color>: help`，以及多色拼接标题如 `<color=#2F61A3>Find<color=#899EB9>Real<color=#B1C5DE>People`），必须**精确保留与原文完全一致的原始标签序列与数量**。
2. **`<link="ID">显示文本</link>` 绝对保护 `ID`**：
   - `<link=AnythingCanGoHere>`、`<link=OpenPhotoGallery>` 及全部 `<link="url...">` 的属性 ID **严禁任何增删改或改大小写**，只翻译中间的显示文本。
   - 当中间显示文本本身就是可访问网址（如 `throwbackarchive.com`、`5star.com/b/vent`、`seclink.com`）时，**必须保留原网址**。
   - 当中间显示文本是聊天附件文件名（如 `LetterPageOne.png`、`ToSeraphine.mp4`、`irisapology.mp3`、`flyer.png`、`prescription.png`、`SpyPenLetter.png`）时，可译为直观中文文件名并保留后缀（如 `信件第一页.png`、`致塞拉菲娜.mp4`、`艾瑞丝的道歉.mp3`、`传单.png`、`处方单.png`、`隐形墨水信.png`）。
3. **`<sprite name="...">` 严格原样保留**：
   - 博客与日记里的 `<sprite name="party">`、`<sprite name="watermelon">`、`<sprite name="alien">`、`<sprite name="cry">`、`<sprite name="heart">`、`<sprite name="sweat">`、`<sprite name="despair">`、`<sprite name="happy">`、`<sprite name="blush">` 必须**逐字符保留**（注意部分 `<sprite>` 在莉莉博客中嵌在单词中间充当彩蛋/加密符号，如 `s<sprite name="party">metimes`，翻译时须将该 `<sprite>` 保留在同一句对应位置，切勿删除！）。
4. **Markdown 与 BBCode 提示语（9 条 `yarn_hints`）**：
   - 必须原样保留 `[color=blue]`、`[/color]`、`**irislovesdogs**` 及 Markdown 链接 `[显示文本](url)` 中的 `(url)`。

### 5.2 Yarn 说话人前缀与运行时占位符铁律

1. **Yarn 说话人前缀严禁翻译**：
   - 所有 `yarn_dialogues` 行首的 `Me:`、`Them:`、`Friend:` 必须**逐字符原样保留**（保留英文与半角冒号，不得改为 `我：`、`对方：` 或全角冒号 `：`）！
   - 紧随前缀后的聊天显示名规则：
     - `Phone Chat Program` 中 `<color=red><b>lilypad89</b></color>` 与 `<color=blue><b>irislovesdogs</b></color>` 为网名，**保留原文**；
     - `SeclinkChat` / `AlexSeclink` 中 `<color=red><b>Lily</b></color>`、`<color=blue><b>Iris</b></color>`、`<color=purple><b>Alex</b></color>`、`<color=purple><b>Lily2</b></color>`、`<color=orange><b>User</b></color>` / `<color=green><b>User</b></color>` 统一译为 **莉莉 / 艾瑞丝 / 亚历克斯 / 莉莉2 / 用户**。
2. **动态占位符严禁翻译或改动格式**：
   - `[adminname]`、`[admin name]`（注：`tmp_0931` 原文含空格，按原文保留）、`[date]`、`{name}`、`{0}`、`{1}`、`{$adminName}`、`{$answer}`、`{$stripCorrectAnswer}`、`[party]`、`[watermelon]`、`[alien]`、`[i2nt]...[/i2nt]` 必须原样保留。

### 5.3 特殊系统交互组件的运行时红线

1. **`NotepadTyper`（`components.notepadAndTts`）严禁非 BMP 字符**：
   - 该组件通过 Win32 `PostMessageW(WM_CHAR)` 逐个 `char` 向真实 Windows 记事本打字，UTF-16 代理对会被拆裂导致乱码。
   - **铁律**：该桶下所有译文字符码位必须 `<= U+FFFF`（严禁 Emoji、生僻扩展 B 区汉字）。
2. **`JournalController` 打字机条目严禁注入 TMP 富文本标签**：
   - `uses_typewriter == true` 的条目采用 `textMeshPro.text += c` 逐字拼接，注入 `<color=...>` 或 `<b>` 会在打字过程中暴露源码标签。
   - **铁律**：原文无 TMP 标签时，译文绝对不可添加任何 `<...>` 标签。
3. **`WindowsTTS`（语音恐吓）**：
   - 译文须口语自然、标点清晰断句，保留 `{name}`，严禁使用无法朗读的纯符号或非 BMP 表情。
4. **`FriendshipTest.congratsMessage`**：
   - 原文含非 BMP 彩色爱心表情（`U+1F496`），译文改用 `<3` 或省略（如 `恭喜！你通过测试啦 <3`），确保字库无缺字方块。
5. **帮助命令提示语**：
   - 原文提到 `saying "help"` 时，建议译作 `输入“帮助”或“help”`（与插件同时兼容中英文提示触发对齐，即便玩家输入英文 `help` 或中文 `帮助` 均可顺利唤出提示）。

### 5.4 中文标点、空格、日期与换行规范

1. **全角中文标点**：
   - 所有中文句子一律使用全角标点：`，。！？：；、“”‘’（）《》……——`。
   - 省略号统一用标准中文六点 `……`（技术命令行日志与 URL 除外）；破折号统一用双字 `——`。
   - 仅当冒号属于代码前缀（`Me:`、`Them:`、`Friend:`）、URL（`https://`）、时间（`09:23`）或颜文字（`:)`、`:3`）时保留半角冒号。
2. **中西文混排空格**：
   - 汉字与英文字母/阿拉伯数字之间加 **1 个半角空格**（例：`在 Palster 上`、`使用折扣码 IAMREADY 享 9 折`、`20 岁`），汉字与全角中文标点之间**不加空格**。
   - 紧凑型日期与序号不额外加空格：`2004年5月10日`、`12月15日`、`第1页`、`3天`。
3. **解谜数字日期格式保护**：
   - 凡涉及解谜输入、处方单、账单或密码线索的数字日期（如 `20030325`、`04/08/1968`、`04/10/2004`、`05/16/2008`、`12/05/2012`），**保留原数字日期格式**，不要把关键数字线索改写成难以核对的汉字日期。
4. **换行与排版长度控制**：
   - 保留原文段落分隔 `\n\n` 与列表换行结构；UI 按钮、桌面图标、浏览器标签页尽量精炼（桌面图标 ≤ 6 字，标签页 ≤ 7 字，音视频单条字幕控制在 24 汉字以内，避免超出窄框或遮挡视频画面）。

---

## 六、电子书（PDF）与带字贴图专项翻译要求

1. **电子书（[ebook_source.json](../assets-media/pdf/ebook_source.json)）**：
   - 术语完全遵循 `glossary.json`：`光耀之路`、`塞拉菲娜`、`挑战者`、`阴影练习`、`光耀之路入门课程`。
   - 第 3 页加粗核心强调句（`Even in the brightest of days, there will always be a shadow that follows us.` -> `即使在最明亮的日子里，也总有一道阴影如影随形。`）必须保持加粗排版。
   - 第 5 页 9 折优惠码 **`IAMREADY`** 必须原样保留大写无空格英文。
2. **86 张带字贴图（[texture_audit.md](../assets-media/textures/texture_audit.md)）**：
   - 凡存在“方形缩略图 + 完整原图”成对出现的贴图（如 `invoice saquare` 与 `Group 1000007262`、`screenshot 1~3`、`GL-PitchDeck_Slide11` 等），成对贴图中的中文文案必须 **100% 逐字一致**。
   - 贴图内所有解谜线索原字**严禁翻译或抹除**：`FTANS`、`oberonplasticsurgery.com`、`findthisiris.com`、`35.739-284`、`04/08/1968`、`E. TAN` / `EVELYN TAN`、`Burt Oberon`、`28515048`、`(424) 239-9559`、`(805) 806-9860`、`@theradiantpath_`、`radiantlilyhan@hotmail.com`、`secretletter`、`theradiantpath.com`、`IrisWang.Com`、`palster.com/profiles/lilyh/dumpling`、`seclink.com/`、`0140`、`lifeaftercults.com`、`lotus23`、`anon23`、`2834`、`spoons4life@hotmail.com`、`oberonplasticsurgery.com/postop/dk38g`。
   - 实拍谜题原图 `retouch_2024120913494017`（倒置计算器 `01134`）、`image 101 (1)` 与 `Group 1000007291`（以及 `NEW FINAL FLIER` 左上角 `Calabasas` 石碑照片）**严禁涂改原图文字**。
   - 桌面截图 `screenshot 3` 上的故障弹窗文案必须与游戏内 `ConfrontationCanvas` 译文完全一致（`看看莉莉吧。没有艾瑞丝，她过得更快乐。`）。

---

## 七、译后自动化校验与自查命令

每完成一批译文（或合并 `pack.json`）后，必须使用项目虚拟环境运行自动化校验脚本，确保 `errors=0`：

```powershell
# 校验翻译目录（含强制术语表检查）
F:\Project\Localization\tools\.venv\Scripts\python.exe F:\Project\Localization\tools\validate_translations.py `
  --extracted-dir F:\Project\Localization\data\extracted `
  --translations-dir F:\Project\Localization\data\translations `
  --glossary F:\Project\Localization\docs\glossary.json

# 校验已编译的 pack.json
F:\Project\Localization\tools\.venv\Scripts\python.exe F:\Project\Localization\tools\validate_translations.py `
  --pack F:\Project\Localization\data\build\pack.json `
  --glossary F:\Project\Localization\docs\glossary.json
```

交付前人工抽检 5 项：
1. 角色口吻是否严格区分 2003–2004 高中生 vs 2024–2026 成年人 vs 邪教对外/对内两面腔？
2. 是否混入了 2020 年代网络热梗或英文缩写直译？
3. 6 处解谜关联人名与 `Holistic Living`、`spoon buddy`、`The Kite Runner` 等线索处是否已按规范保留/加注英文？
4. 所有 `<link="ID">`、`<sprite>`、`Me:`/`Them:`/`Friend:`、`[adminname]`、`[date]`、`{name}` 与网址邮箱是否完整无损？
5. `NotepadTyper` 是否 100% 纯 BMP、`JournalController` 打字机条目是否零新增富文本标签？

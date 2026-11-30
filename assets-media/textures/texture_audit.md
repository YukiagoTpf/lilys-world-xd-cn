# 《lily's world XD》全量带字贴图 / Sprite 分级审计报告

## 1. 扫描范围与总体统计

本报告基于对游戏只读数据目录 `E:\SteamLibrary\steamapps\common\lily's world XD\lily's world XD_Data\` 的字节精确解析（Unity `2022.3.62f2` 序列化格式 100% 零错误解析），并对全部非字库/非纯噪声彩色贴图生成带 `path_id` 标签的缩略图总览表逐一视觉审查，同时对所有核心解谜文档、手写信、聊天与桌面截图导出高分辨率原图逐字核验。

| 资产文件 | Texture2D 总数 | Sprite 总数 | Font/Alpha8/噪声 | **P0 必须汉化** | **P1 建议汉化** | **P2 无需汉化** | 说明 |
|---|---:|---:|---:|---:|---:|---:|---|
| `sharedassets1.assets` | 42 | 43 | 0 | **0** | **0** | 42 | 仅含界面框线、鼠标光标、Steam 图标、换装故障图与童年照 |
| `sharedassets2.assets` | 1,056 | 918 | 136 | **37** | **20** | 999 | 主场景核心资产（含绝大部分网页、海报、文档、短信、手写信与社交图） |
| `sharedassets4.assets` | 85 | 85 | 0 | **29** | **0** | 56 | `level4 (GameDuplicate)` 专属核心剧情文档、紫外线密信、事故报告与桌面截图 |
| `resources.assets` | 148 | 28 | 43 | **0** | **0** | 148 | 含 43 张字库图集、47 张抖动贴图、VHS 故障噪点与插件/校准示例图 |
| `sharedassets0/3/5.assets` | 2 | 2 | 0 | **0** | **0** | 2 | `sharedassets3/5` 各仅 1 张 Pexels 风景/背景照 |
| `globalgamemanagers.assets` | 178 | 2 | 88 | **0** | **0** | 178 | Glitch 故障帧、噪声 LUT、开发者署名图与 Unity 启动 Logo |
| `level0` ~ `level5` | 0 | 0 | 0 | **0** | **0** | 0 | 场景文件不含内嵌贴图，全部经外部引用指向上述 `.assets` |
| **合计（核心 4 包）** | **1,331** | **1,074** | **179** | **66** | **20** | **1,245** | **全游戏需关注带字贴图共 86 张（66 P0 + 20 P1）** |

> **关键结构发现**：游戏内图库/文件夹界面普遍采用“**方形缩略图 + 完整原图**”双份贴图设计（如 `invoice saquare` 与 `Group 1000007262`、`screenshot 1` 的 `1079×1079` 与 `1919×1079`）。两张均在场景中被实际 Sprite 引用，汉化替换时**必须成对制作并替换**，避免缩略图仍显示英文而点开变中文的割裂感。

---

## 2. 给 `plugin-dev` 的贴图替换关键约束（重名碰撞清单）

审计与场景引用核查发现，游戏内多组带字贴图存在**同名不同分辨率**甚至**同名同分辨率不同内容**的情况，若运行时仅以 `Texture2D.name` 为唯一键进行替换，会导致**误覆盖无字人像照**或**把两张不同角色资料覆写成同一张图**。以下 12 组碰撞均已验证在 `level2` / `level4` 中存在实际 Sprite 引用：

| 碰撞类型 | 精确 `Texture2D.name` | 实例详情（资产文件 / `path_id` / 分辨率 / 内容） | 推荐消歧键（已与 `plugin-dev` #12 五级消歧对齐） |
|---|---|---|---|
| **同名同分辨率不同内容** | `Group 181` | `sharedassets2` `pid=414` (`1080×1946`) = **Trevor 28** 约会页<br>`sharedassets2` `pid=716` (`1080×1946`) = **Trevor 26** 约会页 | `Group 181@@1080x1946@@584dacce`（Trevor 28）<br>`Group 181@@1080x1946@@0317620b`（Trevor 26）<br>*(基于 Unity 原始 bottom-up RGBA32 mip0 像素流 SHA-256 前 8 位；也可使用 `Scene::HierarchyPath@@Group 181`)* |
| 同名不同分辨率 | `GL-PitchDeck_Slide11` | `sharedassets2` `pid=547` (`1920×1080`) 宽屏<br>`sharedassets4` `pid=31` (`1080×1080`) 方形裁切 | `GL-PitchDeck_Slide11@@1920x1080` vs `@@1080x1080` |
| 同名不同分辨率 | `GL-PitchDeck_Slide11 (1)` | `sharedassets2` `pid=459` (`1920×1080`) 宽屏<br>`sharedassets4` `pid=82` (`1080×1080`) 方形裁切 | `name@@WxH` |
| 同名不同分辨率 | `GL-PitchDeck_Slide11 (2)` | `sharedassets2` `pid=829` (`1920×1080`) 宽屏<br>`sharedassets4` `pid=5` (`1080×1080`) 方形裁切 | `name@@WxH` |
| 同名不同分辨率 | `screenshot 1` | `sharedassets4` `pid=65` (`1919×1079`) 宽屏大图<br>`sharedassets4` `pid=33` (`1079×1079`) 方形缩略图 | `screenshot 1@@1919x1079` vs `@@1079x1079` |
| 同名不同分辨率 | `screenshot 2` | `sharedassets4` `pid=14` (`1919×1079`) 宽屏大图<br>`sharedassets4` `pid=51` (`1079×1079`) 方形缩略图 | `screenshot 2@@1919x1079` vs `@@1079x1079` |
| 同名不同分辨率 | `screenshot 3` | `sharedassets4` `pid=73` (`1597×891`) 宽屏大图<br>`sharedassets4` `pid=75` (`891×891`) 方形缩略图 | `screenshot 3@@1597x891` vs `@@891x891` |
| **高危误伤碰撞** | `Untitled design (12)` | `sharedassets2` `pid=967` (**`241×187`**) = GirlsOnly 网页标签缩略图（P1）<br>`sharedassets2` `pid=728` (`1024×1024`) = 无字人像照（P2） | **必须限定 `@@241x187`**，否则误伤人像 |
| **高危误伤碰撞** | `Untitled design (13)` | `sharedassets2` `pid=492` (**`241×187`**) = Lily 博客标签缩略图（P1）<br>`sharedassets2` `pid=235` (`2048×479`) / `pid=1090` (`1024×1024`) = 无字风景/人像（P2） | **必须限定 `@@241x187`**，否则误伤照片 |
| **高危误伤碰撞** | `Untitled design (15)` | `sharedassets2` `pid=482` (**`241×187`**) = Radiant Path 标签缩略图（P1）<br>`sharedassets2` `pid=593` (`1024×1024`) = 无字人像照（P2） | **必须限定 `@@241x187`**，否则误伤人像 |
| **高危跨包碰撞** | `Group 1000007288` | `sharedassets4` `pid=39` (**`1441×2048`**) = `GROW THE MOVEMENT`（Bailey Sorel）招募海报（P0）<br>`sharedassets2` `pid=668` (`646×836`) = 艾瑞丝在画室作画的无字照片（P2） | **必须限定 `@@1441x2048`**，否则误覆写画室照片 |
| 同名同内容副本 | `Sonderingemily-app-game-icons-final-2b` | `sharedassets2` `pid=653` & `pid=764`（均为 `2048×2048` 相同 Palster 图标） | 可共用同一份替换图（按术语表保留原品牌，不替换） |

---

## 3. P0 必须汉化清单（共 66 张：含解谜线索或重要剧情文字）

> 标有 `【严禁翻译线索】` 的网址、邮箱、密码、激活码、电话、ID、编号在重绘中文贴图时**必须原样保留**，以免破坏游戏解谜机制。

### 3.1 `sharedassets2.assets`（37 张 P0）

| # | `Texture2D` 精确名称 | `path_id` | 分辨率 | 格式 | 大致内容与关键解谜/剧情信息 |
|---:|---|---:|---|---|---|
| 1 | `business card paper` | 645 | `2048×1170` | RGB24 | Dr. Oberon 整形外科名片（`Dr. Oberon / Plastic Surgery & Reconstructive Surgery`）；**【严禁翻译线索】** `Activation Code: ETAN8`、`oberonplasticsurgery.com` |
| 2 | `prescription correct age` | 815 | `1583×2048` | RGBA32 | Dr. Felix Whitmore `Medication Refill` 处方单（`E. TAN`，`Age: 36`，`Date: 04/10/2004`，`Date of birth: 04/08/1968`，`ORLISTAT 120mg CAPS / 1 CAPSULE TID / 90 CAPSULES`）；**【严禁翻译线索】** 手写网址 `findthisiris.com`、执照号 `35.739-284`、出生日期 `04/08/1968` |
| 3 | `letter page one typo fixeed` | 791 | `1638×2048` | RGB24 | Lily 写给 Iris 的手写告别信第 1 页（`"Dear Iris, This is the last time I will be able to message you..."`） |
| 4 | `letter part two` | 510 | `1638×2048` | RGB24 | Lily 写给 Iris 的手写告别信第 2 页（`"I am going to miss you so much... Your spoon buddy, Lily"`） |
| 5 | `Yes, it’s true that I left The radaitn` | 842 | `651×573` | RGB24 | 前成员 Melanie（`melaniegreenwork@gmail...`）邮件截图，揭露 3 天 Radiant Retreat 洗脑流程与 $10,000 费用；**【严禁翻译线索】** 电话 `(424) 239-9559`、邮箱前缀 |
| 6 | `invoice saquare` | 569 | `2048×2048` | DXT1 | Dr. Oberon 整形手术账单方形缩略图（`Invoice No: 924`、`Date: 12/05/2012`、`Evelyn Tan`：Rhinoplasty `$10,600`、Botox Injection `$900`、Post-Op Kit `$170`、Total `$11,670`） |
| 7 | `Group 1000007262` | 554 | `1440×2048` | DXT5 | Dr. Oberon 整形手术账单完整竖版（同上，底部含关键付款信息：**【严禁翻译线索】** `Account Name: Burt Oberon`、`Account No: 28515048`） |
| 8 | `money square` | 918 | `2048×2048` | DXT1 | `TOTAL COMPENSATION STATEMENT` 方形缩略图（`Evelyn Tan`、`Fiscal year 2025`：Base Salary `$225,000`、Consulting Fee `(Radiant Path LLC)` `$75,000`、Retreat Bonus `$115,000`、Total `$415,000` 及 401(k)/医保） |
| 9 | `Group 1000007264` | 823 | `2048×1844` | DXT1 | `TOTAL COMPENSATION STATEMENT` 完整大图版（内容同 #8） |
| 10 | `Fantastical` | 1010 | `1440×900` | DXT1 | `August 2026` 周日程完整宽屏截图（含 `Shadow Exercise Walkthrough`、`Lunch with Dr. Whitmore`、`Accountability Meeting with Freya`、`Construction Review - New Dormitories`、`Crisis Management Meeting`、`Meeting with Lawyers`、`Loyalty Examination`） |
| 11 | `calendar square` | 990 | `900×900` | DXT1 | `August 2026` 周日程方形缩略图版（内容同 #10） |
| 12 | `finale` | 1129 | `2048×2048` | DXT1 | `THE RADIANT PATH: DO'S AND DON'TS` 内部招新话术规范方形缩略图（严禁称 "cult" 改称 "community"、禁用 "obey/brainwash" 等洗脑话术证据） |
| 13 | `Group 1000007257` | 329 | `1448×2048` | DXT1 | `THE RADIANT PATH: DO'S AND DON'TS` 完整竖版（内容同 #12） |
| 14 | `GL-PitchDeck_Slide11` | 547 | `1920×1080` | DXT1 | 网红合作手册 `DELIVERABLES` 宽屏版（前 10 秒口播品牌、禁用 "sponsor" 改用 "collaborate"、引流 `theradiantpath.com`）**【同名碰撞：限定 `@@1920x1080`】** |
| 15 | `GL-PitchDeck_Slide11 (1)` | 459 | `1920×1080` | DXT1 | 网红合作手册 `MUST-HIT MESSAGING` 宽屏版（定位声明与核心卖点）**【同名碰撞：限定 `@@1920x1080`】** |
| 16 | `GL-PitchDeck_Slide11 (2)` | 829 | `1920×1080` | DXT1 | 网红合作手册 `CONTENT THOUGHT STARTERS` 宽屏版（痛点话术与语调指导）**【同名碰撞：限定 `@@1920x1080`】** |
| 17 | `GL-PitchDeck_Slide11 (3)` | 662 | `1920×1080` | DXT1 | 网红合作手册封面宽屏版（`THE RADIANT PATH / Discover your best self. / Influencer brief`） |
| 18 | `IB page1` | 611 | `1080×1080` | DXT1 | 网红合作手册封面方形缩略图（内容同 #17） |
| 19 | `iphone-ZwoY` | 792 | `480×852` | DXT1 | 与 `Whitmore` 的 iPhone 短信完整截图（讨论 `Isaac` 再次申请退出、安排问责会并将其移至 `Unit 14`） |
| 20 | `text squiare` | 486 | `480×480` | DXT1 | 与 `Whitmore` 的 iPhone 短信方形缩略图（内容同 #19） |
| 21 | `NEW FINAL FLIER` | 1034 | `1448×2048` | DXT1 | `RADIANT RETREAT` 3 天灵修营传单（活动清单与网址 `theradiantpath.com`、`flutter.com/theradiantpath`）；**【保护】** 左上角 `CITY of CAL... WELCOM...` 石碑照片为 Calabasas 地名线索，严禁涂抹 |
| 22 | `RadiantPathPosterV7` | 983 | `1536×2048` | DXT1 | `THE RADIANT PATH` 宣传海报完整竖版（`"WANT TO BE A BETTER YOU? ... Find us online and come to our next in person event. @theradiantpath_"`）；**【严禁翻译线索】** `@theradiantpath_` |
| 23 | `recruiting poster` | 1015 | `1448×2048` | DXT1 | `GROW THE MOVEMENT` 拉新排行榜完整竖版（1. `Bailey Hevish`、2. `Jack Callahan`、3. `Hazel Li`，奖品清单与 `www.theradiantpath.com`） |
| 24 | `recruting square` | 864 | `2048×2048` | DXT1 | `GROW THE MOVEMENT`（`Bailey Hevish` 版）方形缩略图（内容同 #23） |
| 25 | `Green White Illustrated Floral Obituary Poster` | 436 | `1536×2048` | DXT1 | `IN LOVING MEMORY — Trevor Li` 讣告完整竖版（标题为 `Trevor Li`，正文首句写 `Trevor Davidson passed away...`，提及曾为恐怖游戏 `Emily's World` 配音，日期 `June 23, 1996 - August 18, 2024`） |
| 26 | `obituary copy` | 1101 | `1728×1904` | DXT1 | `Trevor Li` 讣告方形缩略图（内容同 #25） |
| 27 | `Trevor Davidson obi` | 646 | `1536×2048` | DXT1 | `IN LOVING MEMORY — Trevor Davidson` 讣告完整竖版（另一张人物照片，正文与生卒日期同上，揭示冒名顶替线索） |
| 28 | `Group 181` | **414** | `1080×1946` | RGBA32 | 约会软件资料页 **`Trevor 28`**（白墙照片、`6 ft 1in`、`Photographer`、`8 miles away`、`About me` 两真一假介绍）**【消歧键：`Group 181@@1080x1946@@584dacce`】** |
| 29 | `Group 181` | **716** | `1080×1946` | RGBA32 | 约会软件资料页 **`Trevor 26`**（海滨摩天轮照片，相同自我介绍文案）**【消歧键：`Group 181@@1080x1946@@0317620b`】** |
| 30 | `trevor dating profile cropped` | 380 | `1080×1549` | RGB24 | `Trevor 26` 约会资料页裁切版（内容同 #29） |
| 31 | `trevor medium crop` | 462 | `480×586` | RGB24 | 与冒名 `Trevor` 的短信对质完整截图（`"Who are you? / I know this isn't Trevor. / You're disgusting... or I'm calling the cops. / do you like your present?"`） |
| 32 | `trevor text 1` | 480 | `480×444` | DXT1 | 同上短信对质裁切版（内容同 #31） |
| 33 | `retouch_2026040612522979` | 647 | `1920×1080` | DXT1 | 全屏解谜引导提示第 1 帧：`"THERE'S SOMETHING ON THIS COMPUTER YOU HAVEN'T NOTICED"` |
| 34 | `retouch_2026040612542586` | 937 | `1920×1080` | DXT1 | 全屏解谜引导提示第 2 帧：`"YOU DIDN'T NOTICE THE CORNERS, DID YOU?"` |
| 35 | `retouch_2026040612565717` | 406 | `1920×1080` | DXT1 | 全屏解谜引导提示第 3 帧：`"THERE'S SOMETHING IN THE BOTTOM RIGHT"` |
| 36 | `retouch_2026040613011031` | 473 | `1920×1080` | DXT1 | 全屏解谜引导提示第 4 帧：`"can you find it?"` |
| 37 | `Untitled design (14) 1` | 188 | `2048×1536` | DXT1 | 剧情儿童蜡笔画（彩虹下的粉色小人，带手写字 `"Beautiful fairy"` 与右上角 `"BYE"`） |

### 3.2 `sharedassets4.assets`（29 张 P0）

| # | `Texture2D` 精确名称 | `path_id` | 分辨率 | 格式 | 大致内容与关键解谜/剧情信息 |
|---:|---|---:|---|---|---|
| 38 | `1dd2c768-b8d3-47f3-a941-dcdab087bf51` | 74 | `1536×2048` | DXT1 | `Medication Refill` 处方单实拍图（`Dr. Felix Whitmore M.B.B.S.`、`EVELYN TAN`、`Age: 38`、`Date: 04/10/2004`、`ORLISTAT 120mg CAPS`）；**【严禁翻译线索】** `findthisiris.com`、`35.739-284` |
| 39 | `art poster` | 36 | `1830×1984` | RGB24 | `IRIS WANG EXHIBITION` 画展海报（`Downtown Gallery / Doors open at 6pm / IrisWang.Com`）；**【严禁翻译线索】** `IrisWang.Com` |
| 40 | `retouch_2025062612385156 - Edited` | 45 | `1638×2048` | RGB24 | Lily 写给 Iris 的手写告别信第 1 页（level4 对应版） |
| 41 | `b8261641-0c50-451d-ad51-609e16945a3c` | 77 | `1638×2048` | RGB24 | Lily 写给 Iris 的手写告别信第 2 页（level4 对应版） |
| 42 | `letter secret message FINAL FINAL` | 62 | `1638×2048` | RGB24 | 紫外线灯照亮的手写信第 2 页，右下角显现荧光隐藏登录线索；**【核心严禁翻译线索】** `radiantlilyhan@hotmail.com`、`password: secretletter`、`theradiantpath.com` |
| 43 | `email v2` | 9 | `613×536` | RGB24 | 前成员 `Melanie` 邮件截图（level4 版，描述 week-long 灵修营）；**【严禁翻译线索】** 电话 `(805) 806-9860` |
| 44 | `GL-PitchDeck_Slide11` | 31 | `1080×1080` | DXT1 | 网红合作手册 `DELIVERABLES` 方形版 **【同名碰撞：限定 `@@1080x1080`】** |
| 45 | `GL-PitchDeck_Slide11 (1)` | 82 | `1080×1080` | DXT1 | 网红合作手册 `MUST-HIT MESSAGING` 方形版 **【同名碰撞：限定 `@@1080x1080`】** |
| 46 | `GL-PitchDeck_Slide11 (2)` | 5 | `1080×1080` | DXT1 | 网红合作手册 `CONTENT THOUGHT STARTERS` 方形版 **【同名碰撞：限定 `@@1080x1080`】** |
| 47 | `GL-PitchDeck_Slide11 1` | 28 | `1920×1080` | DXT1 | 网红合作手册 `DELIVERABLES` 宽屏版（level4 独立副本） |
| 48 | `Group 1000007268` | 59 | `2048×2048` | DXT1 | 核心剧情文档 `Iris Investigation Tracker` 方形缩略图（追踪 Iris 取得 Lily 电脑后访问的机密、入室搜查发现及转移计划） |
| 49 | `Group 1000007268 1` | 43 | `2048×1862` | RGB24 | `Iris Investigation Tracker` 完整大图版（内容同 #48） |
| 50 | `Group 1000007288` | 39 | `1441×2048` | RGBA32 | `GROW THE MOVEMENT` 排行榜完整竖版（1. `Bailey Sorel`、2. `Jack Callahan`、3. `Hazel Li`，含 `www.theradiantpath.com`）**【高危跨包碰撞：必须限定 `@@1441x2048`】** |
| 51 | `poster crop 2` | 10 | `2048×2048` | DXT1 | `GROW THE MOVEMENT`（`Bailey Sorel` 版）方形缩略图（内容同 #50） |
| 52 | `incident report top` | 85 | `2048×1320` | DXT1 | 核心真相文档 `Incident Report Form` 上半部分（`Lily Han`、`Building F`、`05/16/2008`、`Goals Plastic Surgery`，记录鼻整形术后逃跑受罚继而身亡） |
| 53 | `Lily han incident report top` | 3 | `1599×1599` | RGB24 | `Incident Report Form` 上半部分方形缩略图（内容同 #52） |
| 54 | `LIly report final full` | 12 | `2048×1569` | RGB24 | `Incident Report Form` 下半部分（伤情、`医疗救治` 栏留白、`Leadership Assessment` 与 `Communication Guideline`——指示封口并欺骗 `Mei`） |
| 55 | `s1` | 35 | `643×490` | RGB24 | 记事本窗口截图 `4-1.txt`（Lily 记录给 Iris 庆生及回家后母亲谈话的日记片段） |
| 56 | `s2.5` | 4 | `1237×870` | RGB24 | 桌面与浏览器截图，含 `Audio Player` 与猫照片；**【严禁翻译线索】** 地址栏 `palster.com/profiles/lilyh/dumpling` |
| 57 | `s3` | 22 | `1098×891` | RGB24 | `TOP SECRET CHAT!!!` 聊天截图（Lily 与 Iris 聊起 Seraphine 与灵修营）；**【严禁翻译线索】** `seclink.com/`、背景计算器数字 `0140` |
| 58 | `s4` | 24 | `792×770` | RGB24 | `Life After Cults` 论坛紧急求助帖截图（`March 2, 2008`，`lotus23` 与 `anon23` 对话）；**【严禁翻译线索】** `lifeaftercults.com`、`lotus23`、`my id: 2834`、`anon23` |
| 59 | `s5` | 63 | `795×763` | RGB24 | `Life After Cults` 注册表单截图（`Lily Han`）；**【严禁翻译线索】** `lotus23`、`lilypad088@hotmail.com` |
| 60 | `s6` | 26 | `804×302` | RGB24 | 浏览器搜索栏截图，显示查询词 `"is radiant path a cult"` |
| 61 | `screenshot 1` | 65 | `1919×1079` | RGB24 | 桌面完整截图（图标、`Audio Player` 字幕 `"I noticed her desk had a drawer that was left open"`、Palster 主页 `palster.com/profiles/lilyh` 与广告）**【限定 `@@1919x1079`】** |
| 62 | `screenshot 1` | 33 | `1079×1079` | RGB24 | `screenshot 1` 方形缩略图 **【限定 `@@1079x1079`】** |
| 63 | `screenshot 2` | 14 | `1919×1079` | RGB24 | 桌面完整截图（左：Dr. Oberon `PATIENT LOGIN / Download PDF`；右：`Post-Operative Instructions for Liposuction` 完整术后指南）；**【严禁翻译线索】** `oberonplasticsurgery.com/postop/dk38g` **【限定 `@@1919x1079`】** |
| 64 | `screenshot 2` | 51 | `1079×1079` | RGB24 | `screenshot 2` 方形缩略图 **【限定 `@@1079x1079`】** |
| 65 | `screenshot 3` | 73 | `1597×891` | RGB24 | 故障桌面弹窗截图：`"Just look at Lily. She is happier without Iris."`（`Cancel`）**【限定 `@@1597x891`】** |
| 66 | `screenshot 3` | 75 | `891×891` | RGB24 | `screenshot 3` 方形缩略图 **【限定 `@@891x891`】** |

---

## 4. P1 建议汉化清单（共 20 张：网站横幅、标题艺术字、社媒宣传图与标签缩略图）

全部 20 张 P1 贴图均位于 `sharedassets2.assets`：

| # | `Texture2D` 精确名称 | `path_id` | 分辨率 | 格式 | 大致内容与汉化建议 |
|---:|---|---:|---|---|---|
| 1 | `WelcomeLily` | 567 | `181×96` | RGBA32 | Lily 博客粉色复古浮雕艺术字标题：`welcome to lily's world`（强视觉焦点，建议优先重绘） |
| 2 | `The Radiant Path_SSa-R00a_Mil` | 667 | `1468×529` | RGBA32 | 组织官网横版莲花+文字 Logo：`THE RADIANT PATH`（待术语表锁定后同步重绘） |
| 3 | `Logo Yoga minimalista dorado 1` | 326 | `167×178` | RGBA32 | 组织金色剪影+文字 Logo：`THE RADIANT PATH` |
| 4 | `8 scary` | 501 | `1024×870` | RGBA32 | 霓虹蓝紫恐怖标语图：`WATCH OUT`（竖向重复 6 次） |
| 5 | `i survived croped` | 548 | `2048×956` | DXT1 | 拼字方块网站横幅：`I SURVIVED` |
| 6 | `post 1 square` | 736 | `1080×1080` | DXT1 | Radiant Path 社交宣传方形图：`YOU DESERVE A BETTER YOU` |
| 7 | `Group 1000007259` | 1045 | `1080×1351` | RGB24 | 同上完整竖版海报：`YOU DESERVE A BETTER YOU / TheRadiantPath.com` |
| 8 | `post 2 square` | 292 | `1080×1080` | DXT1 | Radiant Path 社交宣传方形图：`THE RADIANT PATH / A COMMUNITY OF LIKE-MINDED PEOPLE WHO TRANSFORM, HEAL AND SHINE TOGETHER` |
| 9 | `Group 1000007260` | 834 | `1080×1352` | DXT1 | 同上完整竖版海报 |
| 10 | `post 3 square` | 451 | `2048×2048` | DXT1 | Radiant Path 社交宣传方形图：`THE RADIANT PATH / WANT TO BE A BETTER YOU? / Welcome to The Radiant Path, where a more beautiful life is just around the corner.` |
| 11 | `blair witch vhs1 1` | 255 | `1252×1728` | DXT5 | 恶搞恐怖片录像带封面：`THE BELLA WITCH PROJECT` |
| 12 | `White Purple Y2K Photo Collage Instagram Post` | 1161 | `1080×1350` | RGB24 | Y2K 身材焦虑拼贴贴图，含手写字 `love yourself` 与蓝盘字母 `BURN FAT` |
| 13 | `new palster tab` | 1038 | `241×187` | RGB24 | 浏览器新标签页缩略图（Palster 个人主页预览） |
| 14 | `Untitled design (12)` | 967 | `241×187` | RGB24 | 浏览器新标签页缩略图（`GirlsOnly.Com` 问答页预览）**【高危碰撞：必须限定 `@@241x187`】** |
| 15 | `Untitled design (13)` | 492 | `241×187` | RGB24 | 浏览器新标签页缩略图（`welcome to lily's world` 博客预览）**【高危碰撞：必须限定 `@@241x187`】** |
| 16 | `Untitled design (15)` | 482 | `241×187` | RGB24 | 浏览器新标签页缩略图（`THE RADIANT PATH` 首页预览）**【高危碰撞：必须限定 `@@241x187`】** |
| 17 | `PalsterTabIcon` | 398 | `2048×2048` | DXT5 | 社交站 `Palster` 气泡艺术字图标（`docs/glossary.json` 锁定 `Palster` `keep_original=true`，**按术语表刻意保留原图，不替换**） |
| 18 | `Sonderingemily-app-game-icons-final-2b` | 653 | `2048×2048` | DXT5 | `Palster` 桌面应用图标主引用（同 #17，**按术语表刻意保留原图，不替换**） |
| 19 | `Sonderingemily-app-game-icons-final-2b` | 764 | `2048×2048` | DXT5 | `Palster` 桌面应用图标第二副本（同 #17，**按术语表刻意保留原图，不替换**） |
| 20 | `final mp3` | 819 | `747×1165` | RGBA32 | 贴纸风 MP3 播放器插画，带微小文字 `Loving YOU` 与 `MENU`（低优先级） |

---

## 5. P2 无需汉化归类汇总（及特殊不可改动原图警示）

### 5.1 严禁涂改的视觉谜题/地名实拍原图（归入 P2，切勿误翻）
1. **`retouch_2024120913494017`**（`sharedassets2.assets`，`pid=632`，`1512×2048`）：倒置的德州仪器 BA II Plus 计算器实拍，屏幕数字 `01134` 旋转 180° 拼出 `hELL0`，属视觉彩蛋/数字线索，**不可改图**。
2. **`image 101 (1)`**（`sharedassets2.assets`，`pid=308`，`638×1141`）与 **`Group 1000007291`**（`sharedassets2.assets`，`pid=1039`，`2048×628`）：公路欢迎石碑裁切照片，含残缺英文地名 `...LCOME / ...ASAS` 与 `...ABASAS / ...ME`，与 `NEW FINAL FLIER` 共同拼出组织所在地 **Calabasas**，属实拍线索照，**严禁抹除原字**。

### 5.2 其余 P2 无需汉化贴图分类（核心 4 包共 1,245 张）
1. **纯无字 UI 按钮与空白底框（已逐一视觉确认文字由 TMP 动态叠加）**：
   - `about`、`art`、`business`、`communications`、`design`、`disc`、`employment`、`engin`、`finance`、`guestbook`、`legal`、`marketing`、`music`、`question`、`research`、`sales`、`BlogButton`、`ClickButton`、`ContinueButton`、`CalcButton`、`IrisPlaylist`、`ActiveTab`/`InactiveTab`、`CategoryAccessories..Shoes`（10 张，仅为纯图标）、`Rectangle *`（32 张）、`Text Input*`、`Textfield*`、`Toaster*`、`Tooltip`、`Badge`、`Card (1)`、`Skeumorphic Button*`、`Button`、`pressed/unpressed button` 等。
2. **字库图集与字体贴图（179 张）**：`sharedassets2.assets`（136 张）与 `resources.assets`（43 张）中的 `Alpha8` / `Font Texture` / `* Atlas`，由插件字体回退机制动态接管。
3. **单字母/缩写徽标与外部插件标识**：
   - `calabasas chronicle logo`（单字母 `C`）、`red upgig logo`（`UG`）、`Group 146`（`I`）、`Group 149`（`L`）、`radiantpathjustlogo` / `radiant path logo1` / `radiant path yellow logo`（纯莲花无字）；
   - `resources.assets` 中的 `original`（`RETRO LOOK` 后处理插件商图标）、`DropCap Numbers`（TMP 数字示例）、`SamplePot*` / `Calibration*`（Unity 官方校准示例）；
   - `globalgamemanagers.assets` 中的 `SonderingEmily_w_oWire`（开发者署名启动图）、`Splash Screen Unity Logo`。
4. **纯图标、贴纸、头像、换装素材、动画帧与视频静帧**：
   - 桌面/应用图标（`Sonderingemily-app-game-icons-*` 除 `final-2b` 外全部无字、`sonderingemily-bigsize1..9`、`1000012357..12382` 故障版图标）、换装衣物与人物图层（`Dress/Shirt/Skirt/Shoes/Pants/Shorts/Girl`）、星座符号（`IMG_0243..0259`、`taurus`）、像素房间部件（`IMG_0118..0188`）、眨眼静帧（`Still 2025-08-07 *` 30 帧）、小游戏精灵与爆炸帧（`explodeanim*`、`eyenc*`、`enemync*`）、表情与头像（`Emoji*`、`pfp1..15`、`reddit pfp *`、`CursorSonderingemily*`）。
5. **纯摄影照片、背景与噪声滤镜**：
   - 全部 `pexels-*`（含 `sharedassets2/3/4/5`）、实拍人物与恐怖惊吓图（`1~7 scary`、`jumpscare*`、`scary *`）、杂项生活实拍照（含微小环境杂字的药瓶 `retouch_2025022809310463`、纸箱 `20250516_142418`、VHS 日文摄像机滤镜层 `retouch_2025042719333125`、心形糖果 `1000012423`）、以及 `resources.assets` / `globalgamemanagers.assets` 中的全部 `DF Dithering`、`Himselfx`、`natieditions00`、`Glitch00..38`、`LDR_RGB1_*` 等噪点与 LUT 贴图。

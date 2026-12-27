# 卡牌系统使用手册

[系统总览](architecture.svg) · [原子效果执行详图](atoms.svg) · [单卡程序索引](index.html)

将仓库中的 `index.html` 用浏览器打开即可离线查看。搜索支持中文卡名、卡号以及 `Draw`、`SearchToHand` 等操作名。选择一个能力、召唤手续或素材配方，可查看对应的配置和源文件。索引反映导出时的卡库，编辑器始终从工程目录读取源数据。

## 修改一张卡

1. 在 Unity 中打开 **Tools → 卡牌 → 卡牌管理器**。用卡号或中英文卡名选卡。卡号保留八位和前导零。
2. 在「属性」中编辑基础值，在「效果编排」中添加能力、复制步骤或导入模板。不同能力使用不同编号，同一能力中的多个结算步骤使用同一编号。
3. 在「召唤策略与素材」中配置允许的召唤方式、次数、素材条件和特殊手续。在「原画与动画」中关联原画、异画和召唤演出。在「构筑与卡池」「多语言」中填写禁限、卡池和卡文。
4. 「保存」写入源文件。「保存并导出全部」执行本地编译，更新二进制表、卡图目录和召唤演出绑定。**Tools → 卡牌 → 校验全部卡牌源数据** 可检查全库。导出要求命令行能运行 Python 3。导出与上传是分开的操作。
5. 用「决斗调试」选择场景。新开对局使用新快照，正在进行的对局继续使用开局时的规则。多人开发时，各自编辑不同的单卡文件，合并后统一导出。

### 维护策划工具的中文名称

在管理器顶部点 **中英文映射表**，或使用 **Tools → 卡牌 → 中英文映射表**，在 Inspector 中按分组或中英文搜索 [CardTermTable.asset](../../Assets/Scripts/Editor/CardAuthoring/CardTermTable.asset)。同一个英文在不同场景可以有不同含义，例如 `Monster（怪兽区）` 属于来源区域，`Monster（怪兽）` 属于卡牌筛选。用“新增映射”也可以为完整的组合表达式指定专用译名。

下拉框和折叠标题显示英文及括号中的中文。编辑表达式时输入框只保留原文，移开焦点后恢复中文说明。例如 `Monster;Level=8` 仍按原样写入卡牌 JSON。修改译名不需要重新导出卡牌配置。

### 常见更改

| 想修改的内容 | 编辑位置 | 影响 |
| --- | --- | --- |
| 基础攻防、属性、卡框、系列 | [GameConfig/Cards](../../GameConfig/Cards) | 一次生成展示数据和战斗数据。主卡组、额外卡组归属随类型推导 |
| 主动、诱发和永续效果 | [GameConfig/Effects](../../GameConfig/Effects) 的 `programs` | 一个程序生成一个稳定编号的处理器 |
| 召唤限制、特殊手续 | 同一 JSON 的 `policy`、`procedures` | 约束召唤方式与入场，手续走引擎的查询、校验和执行接口 |
| 素材配方 | [GameConfig/Summon](../../GameConfig/Summon) | `alternatives` 中任意一组完整匹配即可 |
| 卡名和卡文、禁限、卡池、经济 | [TableData](../../TableData) | `Translations.csv`、`card-banlist.csv`、`pool-entries.csv` 等作为源表保留 |
| 图号和卡面效果 | `all-cards.csv`、`card-art-variants.csv`、`card-special-materials.csv` | 图源目录与抽卡池分别管理 |
| Spine 召唤演出 | [BattleCutins.json](../../GameConfig/Visuals/BattleCutins.json) | 编辑器将关联写入战斗 HUD |
| 各界面显示选项 | [CardVisualCatalog.asset](../../Assets/AddressableCatalogs/CardVisualCatalog.asset) | 统一材质、属性图标、禁限、数量、选中、置灰与卡图质量 |

`TableData/Cards.csv`、`card-deck-sections.csv`、`duel-*.csv` 和 `Assets/GameConfiguration/*.bytes` 均由工具生成。历史 `cards.cdb` 只供显式导入缺失卡号。印刷卡面的中英文 JPG 仍包含原有文字，卡文修改后若要更新图片文字，需同步相应美术资源。

## 原子如何组合

以 [闪刀起动-交闪](../../GameConfig/Effects/63166096.json) 为例。以下是这张卡实际使用的三个动作，省略选择提示字段。

```json
[
  { "Op": "SearchToHand", "Subject": "OwnDeck", "Filter": "Set=277;ExcludeOwnName" },
  { "Op": "AskIfCount", "Subject": "OwnGraveyard", "Filter": "Spell", "Value": 3, "Condition": "Moved" },
  { "Op": "Draw", "Subject": "Self", "Value": 1, "Condition": "Accepted" }
]
```

| 阶段 | 配置 | 引擎的处理 |
| --- | --- | --- |
| 来源与时机 | `Kind`、`Trigger`、`Zones`、`Speed` | 限定来源区域、响应窗口和诱发事件 |
| 可发动检查 | `Conditions`、`Limit`、`UsageKey` | 检查候选、费用和共享次数。交闪要求自己的主要怪兽区域为空 |
| 发动 | `Targets`、`Costs` | 锁定对象的卡牌实例与世代，入链前支付代价。费用不会因之后无效而退还 |
| 响应 | 行为分类与 `ChainAny` | 检索产生从卡组加入手牌的分类，灰流丽可据此响应 |
| 结算 | `Actions`、`Condition`、`ValueFrom` | 按动作顺序执行。先完成检索，再检查墓地魔法卡数量，接受后才抽卡 |
| 暂停和继续 | `DuelChainLink.Step`、`Values`、`DuelDecision` | 记录本次链节的选择和分支结果，等玩家应答后继续 |
| 永续 | `Kind = Continuous` | 从当前场面收集适用记录。日出侠的 `OwnAttributeCount × 200` 会随控制的属性种类变化 |
| 动态赋予 | `GrantEffect`、`CopyEffect`、`RemoveEffect` | 引用完整程序编号，按来源和目标实例区分多次赋予，移除时保留其他来源 |

筛选表达式以分号组合必须同时满足的条件，例如 `Monster;Level=8`。发动时选择的目标用 `Target`，结算时选择的卡用 `Selected`。使用分支结果前必须存在相应的生产步骤。编译器负责拒绝不支持的组合。

普通效果编号跟随中文卡文的 ① 至 ⑳。删除②后保留③的编号，修改动作顺序也不必重排编号。`.0` 专供永续、场地卡本身的发动。模板支持复用既有操作。新增底层机制时在 [AtomCompiler](../../Assets/Scripts/Duel/Shared/Effects/Atoms) 扩展编译和执行逻辑，并同步编辑器的操作词表。

## 外观如何流转

组牌可把候选画拖到同一张卡所在的卡位，替换单张外观。存档按 `CardId + ArtId + Rarity` 合并。库存按 `CardId + Rarity` 共用，禁限跨画和材质统计。商店预览用原画，抽卡用实际结果，详情和放大继承来源版本。未公开牌只显示卡背。旧卡组按旧版选图规则读取，旧画面回放缺外观信息时显示原画。

列表使用四分之一尺寸的图集，战斗默认使用二分之一尺寸。详情与放大可独立请求高清资源。UI 和战斗使用 `CardAppearanceKey` 传递版本，缩放后的图集从 Sprite 的实际 UV 取图。

## 导出与版本

以下命令从工程根目录执行。第一条检查生成表是否与 JSON 一致，第二条重建本手册的图和索引。需要生成运行时资源时使用 Unity 的「保存并导出全部」。

```powershell
python -B Tools/Duel/export_cards.py --check
python -B Tools/CardDocs/render_architecture.py
```

Unity 通过 Addressables 的 `GameConfig` 标签加载。后端项目将同一份 `duel-catalog.bytes`、`duel-effects.bytes`、`duel-summon.bytes` 复制到输出目录的 `GameConfig` 文件夹，进程启动时装配。更新服务端规则需要同步三张表并重启对应服务。程序和素材配方参与版本指纹，联机准备时双方需要匹配。

观看已存的席位画面与按命令重新推演属于两条流程。严格重演需要录制时的引擎及规则包。发布前保留相应版本，不能以当前规则代替历史规则。

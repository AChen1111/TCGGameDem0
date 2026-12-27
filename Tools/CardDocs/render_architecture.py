"""Render the standalone diagram and its searchable, offline per-ability companion."""
import csv
from html import escape
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "Docs/CardSystem"
OUT.mkdir(parents=True, exist_ok=True)
INK = "#142D41"
MUTED = "#465F73"
TEAL = "#006C64"
BLUE = "#234EB1"
OCHRE = "#994809"
VIOLET = "#68429C"
svg = ['''<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1760 1424" width="1760" height="1424"
 role="img" aria-labelledby="title desc"><title id="title">卡牌系统与原子效果执行架构</title>
 <desc id="desc">策划源文件经统一导出与规则装配，进入发动、永续和召唤三个执行路径。行为经决斗引擎修改状态，按席位投影到对战和回放。</desc>
 <defs><style>text{font-family:"Microsoft YaHei","Noto Sans CJK SC","PingFang SC",sans-serif}.code{font-family:Consolas,"DejaVu Sans Mono",monospace}</style>''']
for color in (INK, MUTED, TEAL, BLUE, OCHRE, VIOLET):
    svg.append(f'<marker id="a{color[1:]}" markerWidth="8" markerHeight="8" refX="7" refY="4" orient="auto"><path d="M0 0L8 4L0 8Z" fill="{color}"/></marker>')
svg.append("</defs>")


def box(x, y, w, h, bg, stroke="none", rx=15):
    svg.append(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{rx}" fill="{bg}" stroke="{stroke}" stroke-width="1.5"/>')


def label(x, y, text, size=21, color=INK, weight=400, code=False, align="start"):
    mode = ' class="code"' if code else ""
    svg.append(f'<text x="{x}" y="{y}" font-size="{size}" font-weight="{weight}" text-anchor="{align}" fill="{color}"{mode}>{escape(text)}</text>')


def arrow(points, color=MUTED, dash=False):
    pattern = ' stroke-dasharray="7 7"' if dash else ""
    svg.append(f'<path d="{points}" stroke="{color}" stroke-width="2.6" stroke-linejoin="round" fill="none"{pattern} marker-end="url(#a{color[1:]})"/>')


def node(x, y, w, title, line, token, color=TEAL, bg="#FFFFFF", h=119):
    box(x, y, w, h, bg, "#CDDBE2")
    label(x + 20, y + 35, title, 23, color, 700)
    label(x + 20, y + 69, line, 19, INK)
    label(x + 20, y + 99, token, 17, MUTED, 400, True)


def chain(xs, w, y, color):
    for a, b in zip(xs, xs[1:]):
        arrow(f"M{a+w+2} {y}H{b-6}", color)


box(0, 0, 1760, 1424, "#F5F8F9", rx=0)
box(0, 0, 1760, 125, INK, rx=0)
label(54, 52, "卡牌系统  /  原子效果执行架构", 37, "#FFFFFF", 700)
label(56, 95, "从单卡配置到对局状态，再到玩家能看到的卡面", 22, "#B8D4E7")
label(1702, 51, "TCG   /   DUEL CORE", 22, "#8FE4D2", 700, True, "end")
label(1702, 93, "实线表示执行或传递    ·    虚线表示恢复或条件依赖", 18, "#D5E4F3", 400, False, "end")
label(56, 170, "01    制作与装配", 26, INK, 700)
label(319, 169, "单卡身份用 CardId 关联，能力身份用稳定的 AbilityId 关联", 20, MUTED)
xs = [56, 478, 900, 1322]
node(xs[0], 191, 382, "卡牌管理器", "属性、效果、素材配方和外观", "Cards / Effects / Summon", INK)
node(xs[1], 191, 382, "配置编译", "合并禁限、卡文和图号映射", "export_cards.py  +  AddToBytes", INK)
node(xs[2], 191, 382, "共享数据包", "卡库、效果和素材三张二进制表", "duel-{catalog,effects,summon}", INK)
node(xs[3], 191, 382, "规则快照", "客户端与后端按相同版本开局", "DuelCardCatalog.FromTables", INK)
chain(xs, 382, 251, INK)
box(34, 380, 1692, 711, "#E6F2EF", "#BFD8D2", 23)
arrow("M1513 310V354H1238V396", TEAL)
label(60, 424, "02    原子系统", 27, TEAL, 700)
label(289, 422, "AtomProgram 只描述规则。编译后的处理器共享，执行进度保存在当前对局。", 20, TEAL)
node(56, 449, 382, "程序与节点", "区域、时机、条件、代价、目标、动作", "AtomProgram  /  AtomNode")
node(478, 449, 382, "原子编译器", "校验参数、结果依赖和效果分类", "AtomCompiler")
node(900, 449, 382, "每卡规则", "合并能力、素材配方和专属手续", "ConfiguredCardRules")
node(1322, 449, 382, "规则目录", "按卡号和能力编号查找执行入口", "CardRuleCatalog / DuelAbilityRegistry")
chain(xs, 382, 509, TEAL)
arrow("M1513 568V590H330V646", BLUE)
arrow("M1382 590V646", VIOLET)
label(56, 626, "A    主动、快速与诱发效果", 22, BLUE, 700)
label(1098, 626, "B    永续效果", 22, VIOLET, 700)
node(56, 652, 308, "检查与选取", "时机、次数、筛选和费用", "CanActivate / Validate", BLUE, "#F7FAFF")
node(405, 652, 308, "支付代价并入链", "记录对象、分类和发动者", "PayCost / DuelChainLink", BLUE, "#F7FAFF")
node(754, 652, 308, "逆序结算", "检查无效，再依次执行步骤", "Resolve / AtomStep[]", BLUE, "#F7FAFF")
chain([56, 405, 754], 308, 711, BLUE)
node(1098, 652, 606, "按当前场面收集", "检查来源是否有效，按对象和动态数值生成记录", "CompileContinuous  →  Collect", VIOLET, "#FBF8FF")
node(56, 819, 308, "等待玩家决定", "选择卡牌、模式或是否继续", "DuelDecision", BLUE, "#F7FAFF")
node(405, 819, 308, "保存执行位置", "外层步骤、子步骤和选择结果", "link.Step / link.Values", BLUE, "#F7FAFF")
node(754, 819, 308, "执行原子", "移动、抽卡、破坏或设置状态", "EffectContext", BLUE, "#F7FAFF")
node(1098, 819, 606, "重新计算属性与限制", "合并动态记录与有期限的记录，从基础值重算", "ApplicableEffects  /  RefreshCharacteristics", VIOLET, "#FBF8FF")
arrow("M908 772V813", BLUE)
arrow("M754 878H719", BLUE)
arrow("M405 878H370", BLUE)
arrow("M210 819V795H823V778", BLUE, True)
box(353, 781, 332, 28, "#E6F2EF", rx=4)
label(519, 802, "玩家应答后，从暂停的步骤恢复", 17, BLUE, 600, False, "middle")
arrow("M1401 772V813", VIOLET)
arrow("M1062 876H1092", VIOLET, True)
arrow("M908 938V968", BLUE)
arrow("M1401 938V968", VIOLET)
box(56, 975, 1648, 91, INK)
label(76, 1010, "DuelEngine", 25, "white", 700, True)
label(76, 1043, "执行规则并产生事件", 18, "#B7CDDC")
for x, a, b in [(383, "状态与临时效果", "DuelState  /  DuelEffectRecord"), (889, "动态能力按副本绑定", "GrantEffect  /  CopyEffect  /  RemoveEffect"), (1392, "素材与召唤限制", "Recipe  /  Policy")]:
    label(x, 1010, a, 21, "#9CF1D7", 700)
    label(x, 1041, b, 16, "#EDF5FA", 400, True)
label(56, 1142, "03    对局与表现", 26, INK, 700)
arrow("M909 1066V1127H668V1160", TEAL)
node(56, 1166, 382, "保存卡组外观", "每张独立选画，同材质跨画共用库存", "CardId  +  ArtId  +  Rarity", OCHRE)
node(478, 1166, 382, "按席位投影", "只传可见版本，隐藏牌使用卡背", "SeatProjection", OCHRE)
node(900, 1166, 382, "对战与回放", "保留当局版本和可见信息", "DuelNetworkProjection", OCHRE)
node(1322, 1166, 382, "共用展示预设", "缩略图、标准图与独立高清原图", "CardVisualCatalog", OCHRE)
chain(xs, 382, 1225, OCHRE)
box(56, 1312, 1648, 79, "#E6EDF3")
label(77, 1344, "实例   /   闪刀起动-交闪   63166096.1", 20, INK, 700)
label(77, 1374, "条件 Empty  →  检索 SearchToHand  →  移动成功后 AskIfCount 检查墓地魔法卡 ≥ 3  →  玩家同意才 Draw 1", 20, INK)
svg.append("</svg>")
overview = "\n".join(svg)
(OUT / "architecture.svg").write_text(overview + "\n", encoding="utf-8")

# Keep this walkthrough tied to the authored example.
sample = json.loads((ROOT / "GameConfig/Effects/63166096.json").read_bytes())["programs"][0]
assert [n["Op"] for n in sample["Actions"]] == ["SearchToHand", "AskIfCount", "Draw"]
assert sample["Actions"][1]["Value"] == 3 and sample["Actions"][2]["Value"] == 1
svg = [overview[:overview.index("</defs>") + 7].replace("卡牌系统与原子效果执行架构", "原子程序与结算现场")]
box(0, 0, 1760, 1424, "#F6F8FB", rx=0)
box(0, 0, 1760, 124, INK, rx=0)
label(56, 52, "原子程序怎样结算一张卡", 37, "white", 700)
label(56, 94, "读图示例    闪刀起动-交闪  63166096.1    /    灰流丽  14558127.1    /    元素英雄 日出侠  22908820.2", 20, "#B8D4E7")
label(1704, 52, "TCG   /   ATOM PROGRAM", 22, "#8FE4D2", 700, True, "end")
label(56, 168, "01    装配阶段   ·   规则按版本共享", 25, TEAL, 700)
node(56, 191, 382, "时机与限制", "来源区域、速度、诱发事件、次数", "Zones / Trigger / Limit")
node(478, 191, 382, "节点参数", "对象范围、筛选规则、数值和期限", "Subject / Filter / Value / Duration")
node(900, 191, 382, "步骤间依赖", "先写入结果，再允许后续步骤引用", "Condition / ValueFrom")
node(1322, 191, 382, "编译后的能力", "对引擎暴露发动、诱发或永续接口", "AtomCompiler / ActivationPlan")
for x in (247, 669, 1091):
    arrow(f"M{x} 312V335H1513V316", TEAL)
label(56, 384, "02    发动阶段   ·   一个能力占一个链节", 25, BLUE, 700)
node(56, 408, 382, "判断能否发动", "主要怪兽区为空，存在可检索卡", "Empty / OwnMainMonsters", BLUE)
node(478, 408, 382, "锁定对象与支付代价", "本例没有发动对象，也没有代价", "Targets / PayCost", BLUE)
node(900, 408, 382, "建立链节", "检索行为标明可能从卡组加入手牌", "Categories.AddFromDeckToHand", BLUE)
node(1322, 408, 382, "响应窗口", "灰流丽可丢弃自身，使该效果无效", "ChainAny / NegateEffect", BLUE)
chain(xs, 382, 468, BLUE)
arrow("M1513 528V562H247V637", BLUE)
box(513, 546, 688, 32, "#F6F8FB")
label(857, 569, "逆序结算。若该效果已被无效，跳过下面三个步骤。", 19, BLUE, 600, False, "middle")
label(56, 611, "03    结算阶段", 25, BLUE, 700)
label(350, 611, "一条 DuelChainLink 持有外层 Step 和当前 Values，选择应答后继续当前步骤。", 20, MUTED)
box(34, 641, 1692, 411, "#E8EFFC", "#C4D5FA", 20)
node(56, 665, 503, "Step 0   ·   SearchToHand", "从自己卡组选择本卡以外的闪刀卡", "OwnDeck / Set=277;ExcludeOwnName", BLUE)
node(627, 665, 503, "Step 1   ·   AskIfCount", "检索成功且墓地魔法卡至少三张，询问玩家", "Moved / OwnGraveyard / Spell / 3", BLUE)
node(1198, 665, 506, "Step 2   ·   Draw", "只有接受了抽卡选择，才从自己卡组抽一张", "Condition=Accepted / Self / 1", BLUE)
chain([56,627,1198],503,726,BLUE)
for x, upper, lower in [(307,"打开选卡决定","应答后执行移动与公开"),(878,"打开是否抽卡的决定","玩家选择同意或拒绝")]:
    arrow(f"M{x-136} 786V887", BLUE)
    arrow(f"M{x+136} 893V790", BLUE, True)
    label(x, 830, upper, 19, BLUE, 600, False, "middle")
    label(x, 859, lower, 17, MUTED, 400, False, "middle")
node(56, 895, 503, "选择结果", "等待期间不推进 Step，完成后写入实到数量", 'link.Values["atom.move.success"]', BLUE)
node(627, 895, 503, "分支结果", "未满足条件或拒绝时，后续抽卡跳过", 'link.Values["atom.accepted"]', BLUE)
node(1198, 895, 506, "完成此链节", "记录抽卡、移动与结算事件，继续下一链节", "DuelState / DuelEvent", BLUE)
arrow("M1451 786V889", BLUE)
label(1469, 848, "无待处理的决定", 18, BLUE, 600)
label(56, 1105, "04    永续与动态能力   ·   两种不同的生命周期", 25, VIOLET, 700)
node(56, 1131, 382, "永续规则", "日出侠按己方属性种类数计算加攻", "OwnAttributeCount × 200", VIOLET)
node(478, 1131, 382, "场面刷新", "重新收集适用记录，条件消失即停用", "Collect / AddAttack", VIOLET)
node(900, 1131, 382, "授予或复制", "将指定程序绑定到目标的本次在场实例", "GrantEffect / CopyEffect", OCHRE)
node(1322, 1131, 382, "撤销或到期", "移除对应记录，已入链的效果仍可恢复", "RemoveEffect / ExpiresTurn", OCHRE)
arrow("M440 1190H472", VIOLET)
arrow("M1284 1190H1316", OCHRE)
box(56, 1280, 1648, 101, INK)
label(78, 1320, "三个不同的标识", 22, "white", 700)
label(78, 1355, "AbilityId 识别规则    /    CardRef 绑定实例与世代    /    ArtId 和 Rarity 只参与外观展示，不决定规则和结算", 20, "#B8D4E7")
svg.append("</svg>")
(OUT / "atoms.svg").write_text("\n".join(svg) + "\n", encoding="utf-8")


def load_cards():
    with (ROOT / "TableData/Translations.csv").open(encoding="utf-8-sig", newline="") as f:
        texts = {r["Key"]: r["Chinese"] for r in csv.DictReader(f)}
    cards = []
    for path in sorted((ROOT / "GameConfig/Effects").glob("*.json")):
        card = json.loads(path.read_bytes())
        card["id"] = path.stem
        card["name"] = texts[f"card.{path.stem}.name"]
        recipe = ROOT / "GameConfig/Summon" / path.name
        if recipe.exists():
            card["recipe"] = json.loads(recipe.read_bytes())
        cards.append(card)
    return cards


template = Path(__file__).with_name("architecture.html.in").read_text(encoding="utf-8")
payload = json.dumps(load_cards(), ensure_ascii=False, separators=(",", ":")).replace("<", "\\u003c")
page = template.replace("<!--MAP-->", overview).replace("/*CONFIG*/", payload)
(OUT / "index.html").write_text(page, encoding="utf-8")

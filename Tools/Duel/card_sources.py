"""The authoring model uses CardTypes.cs names. Only this boundary translates to rule bit masks."""
import csv
import json
import re


KINDS = ("None", "Monster", "Spell", "Trap")
FRAMES = ("None", "Normal", "Effect", "Ritual", "Fusion", "Synchro", "Xyz", "Link", "Spell", "Trap")
EXTRA = frozenset(("Fusion", "Synchro", "Xyz", "Link"))
SUBTYPES = ("None", "Normal", "QuickPlay", "Continuous", "Equip", "Field", "Ritual", "Counter")
ATTRIBUTES = ("None", "Light", "Dark", "Fire", "Water", "Wind", "Earth", "Divine")
ATTRIBUTE_MASKS = (0, 16, 32, 4, 2, 8, 1, 64)
RACES = ("None", "Warrior", "Spellcaster", "Fairy", "Fiend", "Zombie", "Machine", "Aqua",
         "Pyro", "Rock", "WingedBeast", "Plant", "Insect", "Thunder", "Dragon", "Beast",
         "BeastWarrior", "Dinosaur", "Fish", "SeaSerpent", "Reptile", "Psychic", "DivineBeast",
         "CreatorGod", "Wyrm", "Cyberse", "Illusion")
FLAGS = ("Effect", "Tuner", "Flip", "Spirit", "Gemini", "Union", "Toon", "Pendulum", "SpecialSummon")
FIELDS = set("""cardId kind frame level attribute race attack defense flags spellTrapType setCodes
    originalNameId linkArrows canNormalSummon japaneseName officialSourceUrl reviewStatus materialLine""".split())


def table(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        reader = csv.DictReader(stream)
        next(reader)  # TableData's second line declares column types.
        return list(reader)


def index_table(path, key):
    result = {}
    for row in table(path):
        value = row[key]
        if not value or value in result:
            raise ValueError(f"{path.name}: {key} 缺失或重复 {value!r}")
        result[value] = row
    return result


def require(condition, message):
    if not condition:
        raise ValueError(message)


def unique_fields(pairs):
    data = {}
    for key, value in pairs:
        require(key not in data, f"重复字段 {key}")
        data[key] = value
    return data


def validate(card, card_id):
    require(isinstance(card, dict), "卡牌内容必须是 JSON 对象")
    require(card.keys() == FIELDS, f"缺少或未知字段 {sorted(FIELDS ^ card.keys())}")
    require(re.fullmatch("[0-9]{8}", card_id) and card["cardId"] == card_id, "cardId 必须与八位文件名相同")
    require(re.fullmatch("[0-9]{8}", card["originalNameId"]), "originalNameId 必须是八位卡号")
    for field in ("canNormalSummon", "materialLine"):
        require(type(card[field]) is bool, f"{field} 必须为布尔值")
    for field in ("officialSourceUrl", "reviewStatus", "japaneseName"):
        require(isinstance(card[field], str), f"{field} 必须为文本")
    require(card["japaneseName"].strip(), "japaneseName 不能为空")
    for field, names in (("kind", KINDS[1:]), ("frame", FRAMES[1:]), ("attribute", ATTRIBUTES),
                         ("race", RACES), ("spellTrapType", SUBTYPES)):
        require(card[field] in names, f"{field} 无效 {card[field]!r}")
    for field in ("attack", "defense", "level", "linkArrows"):
        minimum = -1 if field in ("attack", "defense") else 0
        require(type(card[field]) is int and minimum <= card[field] <= 2147483647, f"{field} 数值无效")
    for field in ("flags", "setCodes"):
        items = card[field]
        require(isinstance(items, list) and len(set(items)) == len(items), f"{field} 必须是无重复元素的数组")
    require(all(flag in FLAGS for flag in card["flags"]), "未知 flags")
    require(all(type(code) is int and 0 < code <= 65535 for code in card["setCodes"]), "setCodes 必须是 1~65535 的整数")
    frame = card["frame"]
    if card["kind"] == "Monster":
        require(frame in FRAMES[1:8] and card["spellTrapType"] == "None", "怪兽卡框或魔陷类型错误")
        require(card["attribute"] != "None" and card["race"] != "None", "怪兽缺少属性或种族")
        require(frame in ("Normal", "Effect") or not card["canNormalSummon"], "该卡框不能通常召唤")
        require((frame == "Normal" and "Effect" not in card["flags"]) or
                (frame == "Effect" and "Effect" in card["flags"]) or frame not in ("Normal", "Effect"),
                "怪兽卡框与 Effect 标志不一致")
    else:
        require(frame == card["kind"] and card["spellTrapType"] != "None", "魔陷卡框或类型错误")
        require(not card["flags"] and not card["canNormalSummon"] and card["attribute"] == card["race"] == "None"
                and card["level"] == card["attack"] == card["defense"] == 0, "魔法或陷阱不应具有怪兽属性")
    if frame == "Link":
        require(card["defense"] == 0 and not card["linkArrows"] & ~0x1ef, "连接怪兽的守备力或箭头无效")
    else:
        require(card["linkArrows"] == 0, "非连接怪兽不能设置连接箭头")
    require(not card["materialLine"] or frame in EXTRA, "仅额外卡组怪兽可提取素材行")


def load_cards(root, imported=()):
    records = list(imported)
    for path in sorted((root / "GameConfig/Cards").glob("*.json")):
        try:
            card = json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique_fields)
            validate(card, path.stem)
        except (ValueError, TypeError) as error:
            raise ValueError(f"{path}: {error}") from error
        records.append(card)
    require(records, "GameConfig/Cards 中没有卡牌定义")
    return sorted(records, key=lambda record: record["cardId"])


def ui_row(card):
    return (card["cardId"], KINDS.index(card["kind"]), FRAMES.index(card["frame"]), card["level"],
            ATTRIBUTES.index(card["attribute"]), RACES.index(card["race"]), card["attack"], card["defense"],
            sum(1 << FLAGS.index(name) for name in card["flags"]), SUBTYPES.index(card["spellTrapType"]))


def rule_card(card, translations, limits):
    card_id, kind, frame, level, attr, race, attack, defense, _, subtype = ui_row(card)
    text_key = "card." + card_id
    title = translations[text_key + ".name"]
    description = translations[text_key + ".desc"]["Chinese"].replace("\r", "")
    require(title["Chinese"].strip() and title["English"].strip() and description.strip(),
            f"Translations.csv: {text_key} 缺少中英名称或中文描述")
    # Keep a card's printed number as the identity even if the order changes or a number is skipped.
    numbers = "①②③④⑤⑥⑦⑧⑨⑩⑪⑫⑬⑭⑮⑯⑰⑱⑲⑳"
    parts = re.split(f"([{numbers}])：", description)
    prefix = parts[0].strip()
    material = ""
    if card["materialLine"]:
        material, _, prefix = prefix.partition("\n")
        prefix = prefix.strip()
        require(material, f"{card_id}: 找不到素材行")
    abilities = []
    if card["frame"] != "Normal":
        for index in range(1, len(parts), 2):
            number = numbers.index(parts[index]) + 1
            abilities.append((f"{card_id}.{number}", parts[index + 1].strip()))
        if not abilities:
            # Some legacy Synchro descriptions contain one unnumbered effect.
            abilities.append((card_id + ".1", prefix))
            prefix = ""
        require(len({key for key, _ in abilities}) == len(abilities) and all(text for _, text in abilities),
                f"{card_id}: 效果编号重复或卡文为空")
    link = card["frame"] == "Link"
    xyz = card["frame"] == "Xyz"
    return dict(id=card_id, kind=kind, normal=card["frame"] == "Normal", level=0 if link or xyz else level,
                attack=attack, defense=None if link else defense, monsterType=frame if kind == 1 else 0,
                tuner="Tuner" in card["flags"], attribute=ATTRIBUTE_MASKS[attr], race=1 << (race - 1) if race else 0,
                rank=level if xyz else 0, linkRating=level if link else 0, linkArrows=card["linkArrows"],
                originalName=card["originalNameId"], limit=limits.get(card_id, 3), sets=card["setCodes"],
                spellType=subtype, name=title["Chinese"], english=title["English"], japanese=card["japaneseName"],
                rules=prefix, material=material, sourceUrl=card["officialSourceUrl"], abilities=abilities,
                canNormalSummon=card["canNormalSummon"])

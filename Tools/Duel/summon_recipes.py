"""Validate the editable material predicates and pack them without generating C#."""
import csv
import hashlib
import io
import json
import re

from card_sources import ATTRIBUTES, EXTRA, FRAMES, RACES, require, unique_fields


def positive(value, maximum=2147483647):
    require(type(value) is int and 0 < value <= maximum, f"需要 1~{maximum} 范围的整数: {value!r}")


def material_filter(data):
    require(isinstance(data, dict) and data, "素材筛选必须是非空对象")
    require(data.get("minLevel", 0) <= data.get("maxLevel", 2147483647), "等级范围无效")
    for key, value in data.items():
        if key in ("level", "minLevel", "maxLevel", "rank"):
            positive(value)
        elif key == "setCode":
            positive(value, 65535)
        elif key in ("tuner", "currentNormal", "printedNormal", "excludeSelf", "monsterOnly"):
            require(type(value) is bool, f"{key} 需要布尔值")
        elif key == "currentNameId":
            require(re.fullmatch("[0-9]{8}", value), "原名必须为八位卡号")
        elif key == "monsterType":
            require(value in FRAMES[1:8], f"怪兽类型无效: {value}")
        elif key in ("currentRace", "printedRace"):
            require(value in RACES[1:], f"种族无效: {value}")
        elif key in ("attribute", "hasAttribute", "exceptAttribute"):
            attrs = value if isinstance(value, list) and key != "exceptAttribute" else [value]
            require(attrs and len(attrs) == len(set(attrs)) and all(v in ATTRIBUTES[1:] for v in attrs), f"属性无效: {value}")
        else:
            raise ValueError(f"未知素材筛选字段 {key}")


def pattern(data):
    positive(data["min"])
    if data["max"] != 0 or type(data["max"]) is not int:
        positive(data["max"])
        require(data["max"] >= data["min"], "素材数量上下限错误")
    require(("anchor" in data) == ("others" in data), "anchor 和 others 必须成对设置")
    for key, value in data.items():
        if key in ("min", "max"):
            continue
        if key in ("all", "anchor", "others"):
            material_filter(value)
        elif key == "anyOfEach":
            require(isinstance(value, list) and value, "anyOfEach 需要至少一个筛选器")
            for item in value:
                material_filter(item)
        elif key in ("distinctAttributes", "distinctInstances", "matchTotalLevel"):
            require(type(value) is bool, f"{key} 需要布尔值")
        else:
            raise ValueError(f"未知配方字段 {key}")


def compile_recipes(root, cards):
    by_id = {card["cardId"]: card for card in cards}
    valid_names = {card["originalNameId"] for card in cards}
    rows = io.StringIO(newline="")
    writer = csv.writer(rows, lineterminator="\n")
    writer.writerows([["CardId", "Definition"], ["string", "string"]])
    definitions = []
    for path in sorted((root / "GameConfig/Summon").glob("*.json")):
        try:
            data = json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique_fields)
            require(isinstance(data, dict) and data.keys() <= {"cardId", "namedFusionMaterials", "alternatives"},
                    "配方根字段无效")
            card_id = data["cardId"]
            require(card_id == path.stem and card_id in by_id, "配方必须使用存在的卡号并与文件名一致")
            frame = by_id[card_id]["frame"]
            require(frame in EXTRA, "素材配方仅适用于额外卡组")
            named = data.get("namedFusionMaterials", [])
            require(isinstance(named, list) and (not named or frame == "Fusion")
                    and len(set(named)) == len(named) and set(named) <= valid_names, "指定的融合素材名称无效")
            require(isinstance(data["alternatives"], list) and data["alternatives"], "配方必须至少有一种组合")
            for branch in data["alternatives"]:
                pattern(branch)
            raw = json.dumps(data, sort_keys=True, separators=(",", ":"))
            writer.writerow((card_id, raw))
            definitions.append(raw)
        except (ValueError, KeyError, IndexError, TypeError) as error:
            raise ValueError(f"{path}: {error}") from error
    identity = "[" + ",".join(definitions) + "]"
    return rows.getvalue().encode(), hashlib.sha256(identity.encode()).hexdigest()

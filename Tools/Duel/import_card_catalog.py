"""Compile the single-card JSON library into the two TableData views and the shared duel catalog.

python Tools/Duel/import_card_catalog.py                 # validate and compile
python Tools/Duel/import_card_catalog.py --check         # report stale generated files
python Tools/Duel/import_card_catalog.py --validate      # validate sources without writing
python Tools/Duel/import_card_catalog.py --cdb-root PATH # explicitly seed missing definitions
"""
import argparse
import csv
import hashlib
import io
import json
from pathlib import Path
import struct
import sys

from card_sources import EXTRA, index_table, load_cards, require, rule_card, ui_row
from catalog_fingerprint import fingerprint as generated_fingerprint
from summon_recipes import compile_recipes


def sha(data):
    return hashlib.sha256(data).hexdigest()


def declaration_identity(definitions):
    # Same ordered, length-prefixed encoding as DuelCardDataDigest.ComputeNames.
    names = {}
    for row in definitions:
        names.setdefault(row["originalName"], row)
    data = bytearray()
    for name_id, row in sorted(names.items()):
        for value in (name_id, str(row["kind"]), row["name"], row["japanese"], row["english"]):
            raw = value.encode("utf-8")
            data.extend(struct.pack("<i", len(raw)))
            data.extend(raw)
    return len(names), sha(data)


def catalog_table(definitions, aliases, fingerprint, source_fingerprint, banlist):
    # Keep the exact same BinaryTable inputs on Unity and the headless host.
    result = io.StringIO(newline="")
    writer = csv.writer(result, lineterminator="\n")
    writer.writerows([["CardId", "Definition"], ["string", "string"]])
    meta = dict(aliases=aliases, fingerprint=fingerprint, source=source_fingerprint, banlist=banlist)
    writer.writerow(["@catalog", json.dumps(meta, sort_keys=True, separators=(",", ":"))])
    for card in definitions:
        writer.writerow([card["id"], json.dumps(card, ensure_ascii=False, sort_keys=True, separators=(",", ":"))])
    return result.getvalue().encode()


def build(root, imported=()):
    cards = load_cards(root, imported)
    tables = root / "TableData"
    ids = {card["cardId"] for card in cards}
    listed = index_table(tables / "all-cards.csv", "CardId")
    require(ids == listed.keys(), f"all-cards.csv 与 GameConfig/Cards 卡号不一致 {sorted(ids ^ listed.keys())}")
    limits = {}
    for key, row in index_table(tables / "card-banlist.csv", "CardId").items():
        require(key in ids and row["MaxCopies"] in ("0", "1", "2", "3"),
                f"card-banlist.csv: 卡号或限制无效 {key}")
        limits[key] = int(row["MaxCopies"])
    aliases = {}
    for key, row in index_table(tables / "card-art-variants.csv", "ArtId").items():
        require(key not in ids and row["CardId"] in ids and row["SourcePool"].strip(),
                f"card-art-variants.csv: 卡图 {key} 的关联无效")
        aliases[key] = row["CardId"]
    translations = index_table(tables / "Translations.csv", "Key")
    definitions = [rule_card(card, translations, limits) for card in cards]
    ui = ["CardId,Kind,Frame,Level,Attribute,Race,Atk,Def,Flags,SpellTrapType",
          "string,int,int,int,int,int,int,int,int,int"]
    sections = ["CardId,Section", "string,string"]
    for card in cards:
        ui.append(",".join(map(str, ui_row(card))))
        sections.append(card["cardId"] + (",Extra" if card["frame"] in EXTRA else ",Main"))
    outputs = {
        "TableData/Cards.csv": ("\n".join(ui) + "\n").encode(),
        "TableData/card-deck-sections.csv": ("\n".join(sections) + "\n").encode(),
    }
    # Legacy releases hashed a CRLF banlist. Normalize explicitly so checkouts on Linux match Windows.
    sources = {}
    for filename in ("Translations.csv", "card-banlist.csv", "card-art-variants.csv"):
        content = (tables / filename).read_text(encoding="utf-8-sig")
        if filename == "card-banlist.csv":
            content = content.replace("\n", "\r\n")
        sources[filename] = sha(content.encode())
    # Only an identical rule payload may retain its pre-migration replay identity. Formatting,
    # UI-only translations and JSON field order cannot change the rule version.
    payload = generated_fingerprint(definitions, aliases, "")
    compatibility = json.loads(Path(__file__).with_name("catalog-compatibility.json").read_bytes())
    source_fingerprint = compatibility["ruleSourceByPayload"].get(payload, payload)
    fingerprint = generated_fingerprint(definitions, aliases, source_fingerprint)
    outputs["TableData/duel-catalog.csv"] = catalog_table(
        definitions, aliases, fingerprint, source_fingerprint, sources["card-banlist.csv"])
    recipes_path = "TableData/duel-summon.csv"
    outputs[recipes_path], recipe_hash = compile_recipes(root, cards)
    name_count, name_fingerprint = declaration_identity(definitions)
    manifest = {
        "schemaVersion": 4, "fingerprint": fingerprint, "sourceFingerprint": source_fingerprint,
        "nameFingerprint": name_fingerprint, "rulePayloadHash": payload, "summonRecipeFingerprint": recipe_hash,
        "generatedOutputHashes": {path: sha(content) for path, content in outputs.items()},
        "ruleCardCount": len(cards), "declarableNameCount": name_count,
        "sourceHashes": {"GameConfig/Cards": sha(json.dumps(cards, sort_keys=True, separators=(",", ":")).encode())},
        "projectSourceHashes": sources,
        "sources": [{key: card[key] for key in ("cardId", "japaneseName", "officialSourceUrl", "reviewStatus")}
                    for card in cards],
        "declarationRulings": [
            "https://www.db.yugioh-card.com/yugiohdb/faq_search.action?fid=12551&ope=5&request_locale=ja&tag=-1",
            "https://www.db.yugioh-card.com/yugiohdb/faq_search.action?fid=277&ope=5&request_locale=ja"],
    }
    outputs["Tools/Duel/card-catalog-manifest.json"] = (json.dumps(manifest, ensure_ascii=False, indent=2) + "\n").encode()
    return outputs


def update(root, outputs, check):
    changed = []
    for key, content in outputs.items():
        path = root / key
        if path.exists() and path.read_bytes().replace(b"\r\n", b"\n") == content:
            continue
        changed.append(key)
        if not check:
            path.parent.mkdir(parents=True, exist_ok=True)
            staged = path.with_name(path.name + ".tmp")
            staged.write_bytes(content)
            staged.replace(path)
    require(not check or not changed, "卡库产物需更新: " + ", ".join(changed))


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--project-root", type=Path, default=Path(__file__).resolve().parents[2])
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--check", action="store_true")
    mode.add_argument("--validate", action="store_true")
    mode.add_argument("--cdb-root", type=Path, help="Read ja-JP/cards.cdb to seed missing JSON records only")
    args = parser.parse_args()
    imported = []
    if args.cdb_root:
        from cdb_import import seed_cards
        imported = seed_cards(args.project_root, args.cdb_root)
    outputs = build(args.project_root, imported)
    for card in imported:
        path = args.project_root / "GameConfig/Cards" / (card["cardId"] + ".json")
        path.parent.mkdir(parents=True, exist_ok=True)
        with path.open("x", encoding="utf-8", newline="\n") as stream:
            json.dump(card, stream, ensure_ascii=False, indent=2)
            stream.write("\n")
    if not args.validate:
        update(args.project_root, outputs, args.check)


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError, KeyError, csv.Error) as error:
        sys.exit(f"Card catalog: {error}")

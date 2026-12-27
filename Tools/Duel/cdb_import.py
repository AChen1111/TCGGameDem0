"""Optional one-way import. No sqlite dependency is loaded by the normal build path."""
from contextlib import closing
import sqlite3
from urllib.parse import quote

from card_sources import ATTRIBUTE_MASKS, ATTRIBUTES, EXTRA, RACES, index_table, require, validate


def read_card(db, card_id, description):
    data = db.execute("SELECT * FROM datas WHERE id=?", (int(card_id),)).fetchone()
    require(data is not None, f"cards.cdb 缺少卡牌 {card_id}")
    flags = data["type"]
    kind = "Monster" if flags & 1 else "Spell" if flags & 2 else "Trap"
    frame = next((name for mask, name in ((0x4000000, "Link"), (0x800000, "Xyz"), (0x2000, "Synchro"),
                                          (0x40, "Fusion"), (0x80, "Ritual"), (0x10, "Normal"),
                                          (0x20, "Effect")) if flags & mask), kind)
    subtype = "None" if kind == "Monster" else next((name for mask, name in (
        (0x10000, "QuickPlay"), (0x20000, "Continuous"), (0x40000, "Equip"),
        (0x80000, "Field"), (0x100000, "Counter"), (0x80, "Ritual")) if flags & mask), "Normal")
    original = data["id"]
    alias = data["alias"]
    seen = {original}
    while alias:
        require(alias not in seen, f"{card_id}: 原名引用形成循环")
        seen.add(alias)
        original = alias
        stored = db.execute("SELECT alias FROM datas WHERE id=?", (alias,)).fetchone()
        require(stored is not None, f"{card_id}: 原名卡号无效 {original}")
        alias = stored[0]
    name = db.execute("SELECT name FROM texts WHERE id=?", (data["id"],)).fetchone()[0]
    require(data["race"].bit_count() <= 1, f"{card_id}: 需要人工指定单一种族")
    card = dict(
        cardId=card_id, kind=kind, frame=frame, level=data["level"] & 255,
        attribute=ATTRIBUTES[ATTRIBUTE_MASKS.index(data["attribute"])], race=RACES[data["race"].bit_length()],
        attack=data["atk"], defense=0 if frame == "Link" else data["def"],
        flags=[key for bit, key in ((0x20, "Effect"), (0x1000, "Tuner"), (0x200000, "Flip"),
                                    (0x200, "Spirit"), (0x800, "Gemini"), (0x400, "Union"),
                                    (0x400000, "Toon"), (0x1000000, "Pendulum")) if flags & bit],
        spellTrapType=subtype,
        setCodes=[(data["setcode"] >> shift) & 0xffff for shift in range(0, 64, 16)
                  if (data["setcode"] >> shift) & 0xffff],
        originalNameId=f"{original:08d}", linkArrows=data["def"] if frame == "Link" else 0,
        canNormalSummon=frame in ("Normal", "Effect") and not flags & 0x2000000, japaneseName=name,
        officialSourceUrl="https://www.db.yugioh-card.com/yugiohdb/card_search.action?ope=1&stype=1&request_locale=ja&keyword=" + quote(name),
        reviewStatus="Official ruling review required",
        materialLine=frame in EXTRA and any(word in description.partition("\n")[0] for word in ("×", "＋", "只")))
    validate(card, card_id)
    return card


def seed_cards(root, cdb_root):
    """Only seed missing IDs already listed in all-cards. Never rewrite an authored record."""
    source = cdb_root / "ja-JP/cards.cdb"
    folder = root / "GameConfig/Cards"
    ids = index_table(root / "TableData/all-cards.csv", "CardId")
    names = index_table(root / "TableData/Translations.csv", "Key")
    result = []
    with closing(sqlite3.connect(source.resolve().as_uri() + "?mode=ro", uri=True)) as db:
        db.row_factory = sqlite3.Row
        for card_id in ids:
            if not (folder / f"{card_id}.json").exists():
                result.append(read_card(db, card_id, names[f"card.{card_id}.desc"]["Chinese"]))
    return result

"""Export authoring data. All writes are deterministic. Never infer a disabled effect on export."""
from __future__ import annotations

import argparse
import csv
import io
import json
from pathlib import Path
import subprocess
import sys


ROOT = Path(__file__).resolve().parents[2]
EFFECTS = ROOT / "GameConfig/Effects"


def unique_fields(pairs):
    fields = dict(pairs)
    if len(fields) != len(pairs):
        raise ValueError("Duplicate JSON field")
    return fields


def compile_effects(card_ids):
    paths = {p.stem: p for p in EFFECTS.glob("*.json")}
    if card_ids != paths.keys():
        raise ValueError(f"GameConfig/Effects and Cards disagree: {sorted(card_ids ^ paths.keys())}")
    table = io.StringIO(newline="")
    writer = csv.writer(table, lineterminator="\n")
    writer.writerows([["CardId", "Definition"], ["string", "string"]])
    active_ids = set()
    links = set()
    for key, path in sorted(paths.items()):
        entry = json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique_fields)
        if "programs" not in entry or set(entry) - {"programs", "policy", "procedures"}:
            raise ValueError(f"{path}: expected programs and optional policy / procedures")
        if not isinstance(entry["programs"], list) or not isinstance(entry.get("procedures", []), list):
            raise ValueError(f"{path}: programs and procedures must be arrays")
        ids = [p["Id"] for p in entry["programs"] + entry.get("procedures", [])]
        unique_set = entry.get("policy", {}).get("UniqueMonsterSetId", "")
        if unique_set:
            ids.append(unique_set)
        if len(set(ids)) != len(ids) or any(not i.startswith(key + ".") for i in ids):
            raise ValueError(f"{path}: duplicate or foreign ability id")
        for program in entry["programs"]:
            active_ids.add(program["Id"])
            for node in program["Actions"]:
                if node["Op"] in ("GrantEffect", "RemoveEffect", "CopyEffect"):
                    links.add((program["Id"], node["Program"]))
        writer.writerow([key, json.dumps(entry, ensure_ascii=False, sort_keys=True, separators=(",", ":"))])
    for owner, target in sorted(links):
        if target not in active_ids:
            raise ValueError(f"{owner}: unknown program reference {target}")
    return {ROOT / "TableData/duel-effects.csv": table.getvalue()}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true", help="reject stale generated output without writing")
    args = parser.parse_args()
    ids = {p.stem for p in (ROOT / "GameConfig/Cards").glob("*.json")}
    artifacts = compile_effects(ids)
    subprocess.run([sys.executable, str(ROOT / "Tools/Duel/import_card_catalog.py")]
                   + (["--check"] if args.check else []), cwd=ROOT, check=True)
    for path, text in artifacts.items():
        if path.exists() and path.read_text(encoding="utf-8-sig") == text:
            continue
        if args.check:
            raise ValueError(f"stale output: {path}")
        path.write_bytes(text.encode("utf-8"))


if __name__ == "__main__":
    main()

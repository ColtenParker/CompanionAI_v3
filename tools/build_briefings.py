"""Builds Data/EnemyBriefings.json (embedded in the mod DLL) from the checked briefing packet files.

usage: python -I tools/build_briefings.py <packets.json> [<packets.json> ...]
Each input is a merge_check.py output ({"format": 1, "packets": [...]}). A GUID may appear only once overall.
"""
import json
import sys
from pathlib import Path

packets, seen = [], {}
for path in sys.argv[1:]:
    for p in json.loads(Path(path).read_text(encoding="utf-8"))["packets"]:
        for g in p["unit_guids"]:
            if g in seen:
                sys.exit(f"GUID {g} is in both {seen[g]} and {p['name']}")
            seen[g] = p["name"]
        packets.append(p)
packets.sort(key=lambda p: (p["name"], p.get("variant") or ""))
out = Path(__file__).resolve().parent.parent / "Data" / "EnemyBriefings.json"
out.write_text(json.dumps({"format": 1, "source": "game blueprints via tools/enemy_facts.py", "packets": packets},
                          ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
print(f"{out}: {len(packets)} briefings, {len(seen)} unit blueprints, {out.stat().st_size // 1024} KB")

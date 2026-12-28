"""Writes tests/los_reference_<map>.json: random eye-height point pairs + awpy's visibility verdict.
Used by tests/UtilityFinder.Checks to verify UtilityFinder's raycaster against awpy on real map geometry."""
import json, random, sys
from pathlib import Path
from awpy import NavMesh, VisibilityChecker

AWPY = Path.home() / ".awpy"
REL = max((p for p in AWPY.iterdir() if p.is_dir() and p.name.isdigit()), key=lambda p: int(p.name))

root = Path(__file__).resolve().parent.parent
for m in sys.argv[1:] or ["de_mirage"]:
    nav = NavMesh(REL / "navs" / f"{m}.nav")
    vis = VisibilityChecker(REL / "geometry" / f"{m}.mesh")
    ids = nav.areas["area_id"].to_list()
    rng = random.Random(7)
    pairs = []
    for _ in range(400):
        a = nav.area(rng.choice(ids))["centroid"]; b = nav.area(rng.choice(ids))["centroid"]
        p = (a[0], a[1], a[2] + 64.0); q = (b[0], b[1], b[2] + 64.0)
        pairs.append({"a": p, "b": q, "visible": bool(vis.is_visible(p, q))})
    (root / "tests" / f"los_reference_{m}.json").write_text(json.dumps({"map": m, "pairs": pairs}))
    print(m, sum(p["visible"] for p in pairs), "of", len(pairs), "visible")

"""Update the four built-in TRELLIS examples from the seller demo manifest."""
import argparse
import hashlib
import json
import struct
from pathlib import Path

APP = Path(__file__).resolve().parents[2]
ASSETS = APP.parent / "server/demo_assets"
TOOLS = APP / "Tools/visual-meshes"
VERSION = "2026-11-23-trellis-v1"
# Keys come from the 2026-11-19 clean experiment and are tied to the original GLB.
CASES = {
    "CHAIR-003": ("alt50", "c9e051408aa20b9c9706cce9eb54c12d747d34ba01e8f3b120de64986d144f96"),
    "DESK-001": ("sam25", "5ee7edb38d7ad18b0e0d229501af334c9fa68203dd4bc4587869a811069907b9"),
    "BED-003": ("sam50_cfg7p5", "99daa39dbd411d6be1fa5329f3d9ae119e90aa6f56dc876d2cdf85ba90179f07"),
    "WARDROBE-001": ("sam50", "20eee603b8d4fe4bd756f38ccaa6afff6f07147e2562564c6652cd1ed2fc0dc0"),
}

QUALITY_NOTES = {
    "CHAIR-003": "TRELLIS 형상 · 등받이 기울기와 쿠션 두께는 실측 검증 전입니다.",
    "DESK-001": "TRELLIS 형상 · 상판 두께와 다리 단면은 실측 검증 전입니다.",
    "BED-003": "TRELLIS 형상 · 헤드보드를 포함하며 수납부는 고정된 외형으로 표시합니다.",
    "WARDROBE-001": "TRELLIS 형상 · 문과 내부 수납칸은 개별 부품으로 분리하지 않았습니다.",
}

def load(path):
    return json.loads(path.read_text(encoding="utf-8"))

def encoded(data):
    return (json.dumps(data, ensure_ascii=False, indent=2) + "\n").encode()

def synchronize(check=False):
    catalog = APP / "Assets/Resources/FurnitureCatalog.json"
    overlay = TOOLS / "catalog_overlay.json"
    audit = TOOLS / "import_manifest.json"
    products, overlays, manifest = load(catalog), load(overlay), load(audit)
    by_id = [{p["id"]:p for p in rows} for rows in (products["products"], overlays["products"], manifest["entries"])]
    writes = {}
    samples = load(ASSETS / "products.json")["products"]
    if {x["file"] for x in samples} != {i+".bytes" for i in CASES} or len(samples) != len(CASES):
        raise ValueError("Expected the four reviewed demo products")
    for sample in samples:
        product_id = Path(sample["file"]).stem
        catalog_row, overlay_row, record = [items[product_id] for items in by_id]
        snapshot = sample["snapshot"]
        dims = tuple(snapshot[k] for k in ("widthMm", "depthMm", "heightMm"))
        mesh = (ASSETS / sample["file"]).read_bytes()
        magic, vertices, faces = struct.unpack_from("<4sII", mesh)
        if (magic != b"RMV1" or faces != sample["triangles"] or len(mesh) != 12*(1+vertices+faces)
                or hashlib.sha256(mesh).hexdigest() != sample["sha256"]):
            raise ValueError("Mesh integrity check failed: "+product_id)
        case, source_hash = CASES[product_id]
        if sample["sourceGlbSha256"] != source_hash or sample["sourceModel"] != "TRELLIS-image-large":
            raise ValueError("Unexpected generation provenance: "+product_id)
        if sample["source"] != snapshot["source"] or sample["source"] != record["source_url"]:
            raise ValueError("Snapshot URL does not match: "+product_id)
        for row in (catalog_row, overlay_row):
            if (row["source"] != sample["source"] or row["visualMesh"] != "FurnitureMeshes/"+product_id
                    or tuple(row[k] for k in ("widthMm", "depthMm", "heightMm")) != dims):
                raise ValueError("Product identity or dimensions changed: "+product_id)
            row.update(visualMeshSha256=sample["sha256"], visualMeshVersion=VERSION, geometryNote=QUALITY_NOTES[product_id])
        if record["model"] != sample["sourceModel"]:
            record["replaces"] = {k: record[k] for k in ("model", "preprocessing", "source_glb_sha256", "unity_mesh_sha256")}
        record.update(model=sample["sourceModel"], preprocessing=case, source_glb_sha256=source_hash,
                      unity_mesh_sha256=sample["sha256"], source_triangles=sample["sourceTriangles"],
                      triangles=faces, vertices=vertices, source_run="2026-11-19 clean runtime", visual_mesh_version=VERSION)
        writes[APP / "Assets/Resources/FurnitureMeshes" / sample["file"]] = mesh
    manifest["source_run"] = "2026-11-16 reconstruction; entries with source_run override their origin"
    writes.update({catalog:encoded(products), overlay:encoded(overlays), audit:encoded(manifest)})
    stale = [p for p, content in writes.items() if p.read_bytes() != content]
    if check and stale:
        raise ValueError("Outdated generated assets: "+", ".join(str(p) for p in stale))
    for p in stale:
        p.write_bytes(writes[p])
    return len(stale)

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true")
    print("Changed outputs:", synchronize(parser.parse_args().check))

"""Rebuild the catalog finishes from the original product photos and design libraries."""
import argparse
import base64
import hashlib
import json
from pathlib import Path
import struct

import numpy as np
from PIL import Image

RESOURCES = Path(__file__).resolve().parents[1] / "app/Assets/Resources"
# Sampling rectangles and face boundaries below were reviewed on these exact
# photo/mesh pairs. A replacement must be inspected before inheriting them.
REVIEWED = {
    "CHAIR-003": ("993be73d3b07afec895cc7967819fbe1faba182da4f7d534d8c42afcbc7b0e47",
                  "54f643715583c48025c235928757dcf00ec32a003b94f4a740f5de7ad4b82e4f"),
    "DESK-001": ("3984ab089ebba5fdd0a315a4a67a6776de5b4127a4fdd9b016582cb820864b3c",
                  "43df539ec06f989821d936fe6d5456baae82c1410eab617ed5cab90b6face50e"),
    "BED-003": ("ffaaf1ed91012d5c20ddc2fd57da7004a8304351c2244f1b3e3e31ee49e5f2cc",
                  "9f744ac611f2f051970f8660eddf4a71d81b75602e5f2536f68c5a3ce865af9c"),
    "WARDROBE-001": ("d303e341a867b142cdcddbb68e862da3b2a35408791e05d4dd858466dbfa620f",
                  "19da7a299b7461a6ff10e6a998adfea2703c4520b478d9925ce8a46c4abb2bca"),
}

# Sample inner surfaces on the original studio hero view, outside background,
# highlight borders, seams, gaps and shadows. Coordinates use a 470 x 470 reference.
PRODUCTS = {
    "CHAIR-003": ("블랙/군나레드 미디엄그레이", {
        "seat and back cover": [(234, 47, 334, 183), (174, 230, 293, 258)],
        "black legs": [(123, 328, 130, 404), (304, 333, 312, 427)]}),
    "DESK-001": ("화이트", {
        "white top and legs": [(132, 65, 254, 87), (260, 75, 348, 97)],
        "dark adjustable feet": [(374, 419, 388, 422), (35, 370, 47, 372)]}),
    "BED-003": ("화이트", {
        "white frame and headboard": [(238, 118, 357, 155), (112, 279, 260, 317)],
        "white mattress depicted in the photo (sold separately)": [(178, 207, 280, 223), (315, 190, 396, 205)]}),
    "WARDROBE-001": ("화이트", {
        "white cabinet and door fronts": [(107, 69, 144, 189), (182, 81, 242, 187), (276, 85, 328, 186)]}),
}


def swatch(image, boxes):
    patches = []
    for box in boxes:
        x, y, r, b = (np.array(box) * image.shape[0] / 470).astype(int)
        patches.append(image[y:b, x:r].reshape(-1, 3))
    rgb = np.rint(np.quantile(np.vstack(patches), .65, axis=0)).astype(int)
    return "#" + "".join(f"{c:02x}" for c in rgb)


def face_assignments(product, vertices, faces):
    xyz = (vertices - vertices.min(axis=0)) / np.ptp(vertices, axis=0)
    centres = xyz[faces].mean(axis=1)
    x, y, z = centres.T
    if product == "CHAIR-003":
        # The four legs meet the broad underside of the seat at ~40% of RMV height.
        return y < .403
    if product == "DESK-001":
        # The four feet end on slightly different planes in the reconstruction.
        mask = np.zeros(len(faces), dtype=bool)
        for right in (False, True):
            for back in (False, True):
                legs = ((x > .5) == right) & ((z > .5) == back)
                corner = ((xyz[:, 0] > .5) == right) & ((xyz[:, 2] > .5) == back)
                mask |= legs & (y <= xyz[corner, 1].min() + .016)
        return mask
    if product == "BED-003":
        # The closed mattress rises from the lip of the frame and ends just in
        # front of the taller headboard. This is a single, fixed display mesh.
        return (y > .414) & (y < .61) & (z < .975)
    return None


def original_retail_entries(data_root, catalog):
    entries = []
    for sku, (option, surfaces) in PRODUCTS.items():
        product = catalog[sku]
        source_dir = data_root / sku
        source = json.loads((source_dir / "product_source.json").read_text())
        photo = next(v for v in source["images"] if v["view_id"] == "view_01")
        image_path = source_dir / "images/view_01.jpg"
        photo_sha, mesh_sha = REVIEWED[sku]
        if (source["product_url"] != product["source"] or photo["sha256"] != photo_sha or
                hashlib.sha256(image_path.read_bytes()).hexdigest() != photo_sha):
            raise ValueError(f"{sku}: option source or original image differs")
        with Image.open(image_path) as im:
            if im.size != (1400, 1400):
                raise ValueError(f"{sku}: expected the original 1400 px hero image")
            image = np.asarray(im.convert("RGB"))
        mesh_path = RESOURCES / (product["visualMesh"] + ".bytes")
        mesh = mesh_path.read_bytes()
        magic, nv, nf = struct.unpack_from("<4sII", mesh)
        if magic != b"RMV1" or product["visualMeshSha256"] != mesh_sha or hashlib.sha256(mesh).hexdigest() != mesh_sha:
            raise ValueError(f"{sku}: mesh changed")
        points = np.frombuffer(mesh, "<f4", 3*nv, 12).reshape(-1, 3)
        faces = np.frombuffer(mesh, "<u4", 3*nf, 12 + 12*nv).reshape(-1, 3)
        mask = face_assignments(sku, points, faces)
        if mask is not None and not 0 < mask.sum() < nf:
            raise ValueError(f"{sku}: empty material group")
        face_materials = "" if mask is None else base64.b64encode(mask.astype(np.uint8).tobytes()).decode("ascii")
        entries.append(dict(id=sku, meshSha256=product["visualMeshSha256"], option=option,
                            article=source["article_number"], sourceUrl=source["product_url"],
                            imageUrl=photo["url"], imageSha256=photo["sha256"],
                            materialNames=list(surfaces), palette=[swatch(image, boxes) for boxes in surfaces.values()],
                            triangleCount=nf, faceMaterials=face_materials))
    return entries


def run(data_root, library_root):
    from design_finishes import build_design_entries
    from retail_finishes import build_retail_entries

    catalog = {item["id"]: item for item in json.loads((RESOURCES / "FurnitureCatalog.json").read_text())["products"]}
    entries = original_retail_entries(data_root, catalog)
    entries.extend(build_retail_entries(data_root, catalog))
    entries.extend(build_design_entries(library_root, catalog))
    finishes = {entry["id"]: entry for entry in entries}
    visual_ids = [product_id for product_id, item in catalog.items() if item.get("visualMesh")]
    if len(finishes) != len(entries) or set(finishes) != set(visual_ids):
        raise ValueError(f"Finish IDs differ from registered models: {set(visual_ids) ^ set(finishes)}")
    for product_id in visual_ids:
        if finishes[product_id]["meshSha256"] != catalog[product_id]["visualMeshSha256"]:
            raise ValueError(f"{product_id}: finish addresses the wrong mesh")
    return json.dumps(dict(items=[finishes[id_] for id_ in visual_ids]), ensure_ascii=False, indent=2) + "\n"


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("photo_data", type=Path, help="Archive with <catalog-id>/images/view_01.jpg and product_source.json")
    parser.add_argument("library_root", type=Path, help="Directory containing the original Sweet Home 3D libraries")
    parser.add_argument("--check", action="store_true", help="Compare the tracked manifest byte for byte")
    args = parser.parse_args()
    result = run(args.photo_data, args.library_root)
    destination = RESOURCES / "FurnitureAppearances.json"
    if args.check:
        if result != destination.read_text():
            raise SystemExit("FurnitureAppearances.json differs from source data")
    else:
        destination.write_text(result)

"""Source-photo finishes for the other ten registered IKEA RMV meshes."""
import base64
from hashlib import sha256
import json
from pathlib import Path
import struct

import numpy as np
from PIL import Image

RESOURCES = Path(__file__).resolve().parents[1] / "app/Assets/Resources"

# A new product option or mesh must be reviewed before reusing these samples.
# The pair is (original 1400px hero photo SHA-256, registered RMV SHA-256).
REVIEWED = {
    "BED-001": ("38dc592a09d9c44102c7ac24eec1ad92e3b597c2426ad5f6fb0c5babf83a0ec1",
                  "9500a24143dee4a512ad91f1d26ac4439c23da6caab58e1d96ca53f609d54a14"),
    "BED-002": ("d0e23ad9ea4320ec5aa717d5e54c3beeb036ccf901026487d2ae72cef0f585b2",
                  "a61f90141ca5fbb87911080d216bc27793a47b3d77b517bc1e0550d050b7e657"),
    "CHAIR-001": ("b7a10fe4b50fc1125089e91b0befdb1e3f3e69a804dc6931f3f6a394b866f5f1",
                  "9b2f2d94d0f1737c5773cb8026b55a7131168f345746db677d2cf59921e27962"),
    "CHAIR-002": ("f24e024760afad74c5aa5cbe334b5bc24a8d6a90206953e0be013352881d194c",
                  "bafe153ab330935e9dfb560191c99b41384d30c3d0f4b409d7b23654bcc771d7"),
    "CHAIR-004": ("8e7cd4e01eb2e1d05781dc3a90cef914f92affa701b2f234e6dab1d860e2fe93",
                  "29290f58faefc13b139d7df468ba412a6c9d046e2f7dc445796a2f669e35232e"),
    "CHAIR-005": ("2cdd5a9bc8661842dc230075444711e1fc02acdfaf27748bd7e15f3399d9e22e",
                  "fd4f0814b969938cbfab9e406c8ea9c5e22bf74e099f11b50d8c98f7f844b2bc"),
    "DESK-002": ("35fef5b408e768cf7d230d3a8f2f2a33192e7f8753661e13cda8fedaa6dd3431",
                  "32b4d94f9e1bf1e2219750e5c5f746e68e420f883d3036ced5f2b10788573c7c"),
    "DESK-003": ("a086cc7931c347626c53a49bf7666a33c04de326ffac034c505d50a0949e73f2",
                  "33e1cdc036e4008cfca8e25437bc1fa4d52ce859a9834b61ebe163b38bc3c1b4"),
    "WARDROBE-002": ("6d9007e1d81e36003f92ccfb5c4e60ac8f04248af74788b2a7a3a12ba01bb480",
                  "f7e578fa21303530b5f2cdf90f86b54bd7332d6908957dda25175f15f4b12b8f"),
    "WARDROBE-003": ("cd1f4cd2e09f1cdd737f2f631db4bbd03bf7951f6e9a1f8aeb1cfbee16d1665b",
                  "20f0f3ff3dd0ca067fc609a6e73f7c35ff1ff92f3a6007bdba2f5c420db1bce0"),
}

# Inner surface rectangles in a 212px square reference view.
SURFACES = {
    "CHAIR-001": ("블랙", {
        "black seat and backrest": [(60, 99, 105, 104), (103, 105, 125, 109)],
        "black coated steel frame": [(128, 150, 130, 182), (159, 121, 161, 152)],
    }),
    "CHAIR-002": ("자작나무", {
        "birch veneer seat and legs": [(70, 10, 143, 26), (93, 66, 99, 126)],
    }),
    "CHAIR-004": ("블랙/비슬레 딥그린", {
        "deep green fabric cushions": [(103, 47, 156, 83), (82, 100, 128, 123)],
        "black bentwood frame and armrests": [(31, 161, 35, 182), (130, 167, 135, 190)],
    }),
    "CHAIR-005": ("블랙", {
        "black stool seat": [(97, 11, 126, 16), (72, 22, 87, 26)],
        "black coated tubular legs": [(132, 130, 136, 189), (83, 97, 87, 143)],
    }),
    "DESK-002": ("화이트", {
        "white desktop, drawers and frame": [(58, 26, 126, 31), (16, 86, 47, 146)],
    }),
    "DESK-003": ("화이트", {
        "white work surface, shelves and frame": [(31, 110, 57, 122), (27, 34, 39, 83), (36, 13, 41, 18)],
    }),
    "BED-001": ("화이트", {
        "white metal bed frame": [(18, 107, 57, 111), (77, 113, 104, 116)],
        "white mattress depicted in hero photo": [(80, 83, 123, 95), (139, 74, 173, 85)],
    }),
    "BED-002": ("비슬레 다크그레이", {
        "dark grey upholstered frame and headboard": [(115, 48, 167, 67), (35, 119, 77, 131)],
        "white mattress depicted in hero photo": [(57, 98, 102, 106), (125, 83, 161, 93)],
        "dark metal legs": [(123, 151, 125, 163)],
    }),
    "WARDROBE-002": ("화이트", {
        "white sliding doors and cabinet": [(70, 37, 103, 88), (128, 52, 159, 126)],
    }),
    "WARDROBE-003": ("그레이/화이트", {
        "grey cabinet sides and surround": [(151, 35, 160, 144)],
        "white doors and drawer fronts": [(57, 17, 85, 55), (102, 33, 136, 139)],
    }),
}


def _face_slots(sku, vertices, faces):
    # All thresholds use the checked mesh in its own unit box (Y up, -Z front).
    xyz = (vertices - vertices.min(axis=0)) / np.ptp(vertices, axis=0)
    x, y, z = xyz[faces].mean(axis=1).T
    if sku == "CHAIR-001":
        # Coated legs and rails extend below the seat and up to the back panel.
        return (y < .54) | ((y > .586) & (y < .80))
    if sku == "CHAIR-004":
        # The bentwood armrests bridge above the seat at the outer sides. The
        # cushion dips toward the back before rising into the sloped backrest.
        bottom = np.interp(z, [0, .12, .42, .58, .65], [.305, .286, .245, .212, .226])
        arm = np.interp(z, [.115, .15, .20, .31, .60, .72, .79, .84, .855],
                            [.34, .40, .438, .453, .48, .49, .508, .56, .59])
        sides = np.abs(x-.5) > .365
        armrest = sides & (z > .11) & (z < .868) & (np.abs(y-arm) < .023)
        outside_cushion = (np.abs(x-.5) > .427) & (z < .865) & (y < arm+.02)
        seat_top = np.interp(z, [.10, .2, .55], [.373, .36, .333])
        front_rail = sides & (z > .095) & (z < .59) & (y > seat_top)
        rear_arm_tip = (np.abs(x-.5) > .427) & (z > .72) & (z < .905) & (y < .642)
        return (y < .155) | ((y < bottom) & (z < .65)) | armrest | outside_cushion | front_rail | rear_arm_tip
    if sku == "CHAIR-005":
        return y < .959
    if sku == "BED-001":
        return y > .654
    if sku == "BED-002":
        slots = np.zeros(len(faces), dtype=np.uint8)
        slots[(y > .398) & (y <= .586) & (z > .011) & (z < .967) & (x > .028) & (x < .972)] = 1
        slots[y < .217] = 2
        return slots
    if sku == "WARDROBE-003":
        # The front panels are just behind the projecting handles. Leave the
        # handles, slim outer surround, side walls and rear in the cabinet finish.
        return (z >= .05) & (z < .083) & (x > .017) & (x < .98) & (y > .01) & (y < .994)
    return None


def _photo_color(image, rectangles):
    pixels = []
    for x, y, right, bottom in rectangles:
        x, right = round(x * image.shape[1] / 212), round(right * image.shape[1] / 212)
        y, bottom = round(y * image.shape[0] / 212), round(bottom * image.shape[0] / 212)
        pixels.append(image[y:bottom, x:right].reshape(-1, 3))
    rgb = np.rint(np.quantile(np.concatenate(pixels), .65, axis=0)).astype(int)
    return "#" + "".join(f"{channel:02x}" for channel in rgb)


def build_retail_entries(photo_root, catalog):
    entries = []
    for sku, (option, surfaces) in SURFACES.items():
        product = catalog[sku]
        folder = Path(photo_root) / sku
        source = json.loads((folder / "product_source.json").read_text())
        hero = next(v for v in source["images"] if v["view_id"] == "view_01")
        image_path = folder / "images/view_01.jpg"
        photo_hash, mesh_hash = REVIEWED[sku]
        mesh = (RESOURCES / (product["visualMesh"] + ".bytes")).read_bytes()
        if (source["product_url"] != product["source"] or hero["sha256"] != photo_hash or
                sha256(image_path.read_bytes()).hexdigest() != photo_hash or
                product["visualMeshSha256"] != mesh_hash or sha256(mesh).hexdigest() != mesh_hash):
            raise ValueError(f"{sku}: source option, photo or mesh differs from the reviewed inputs")
        with Image.open(image_path) as img:
            if img.size != (1400, 1400):
                raise ValueError(f"{sku}: expected full-size square product photo")
            image = np.asarray(img.convert("RGB"))
        magic, nv, nf = struct.unpack_from("<4sII", mesh)
        if magic != b"RMV1" or len(mesh) != 12 + 12*(nv+nf):
            raise ValueError(f"{sku}: invalid RMV1 geometry")
        vertices = np.frombuffer(mesh, "<f4", nv*3, 12).reshape(-1, 3)
        faces = np.frombuffer(mesh, "<u4", nf*3, 12+nv*12).reshape(-1, 3)
        slots = _face_slots(sku, vertices, faces)
        if slots is None:
            if len(surfaces) != 1:
                raise ValueError(f"{sku}: missing material groups")
            encoded = ""
        else:
            if set(np.unique(slots)) != set(range(len(surfaces))):
                raise ValueError(f"{sku}: missing or unexpected material group")
            encoded = base64.b64encode(slots.astype(np.uint8).tobytes()).decode("ascii")
        entries.append(dict(
            id=sku, meshSha256=mesh_hash, option=option, article=source["article_number"],
            sourceUrl=source["product_url"], imageUrl=hero["url"], imageSha256=photo_hash,
            materialNames=list(surfaces), palette=[_photo_color(image, boxes) for boxes in surfaces.values()],
            triangleCount=nf, faceMaterials=encoded,
        ))
    return entries

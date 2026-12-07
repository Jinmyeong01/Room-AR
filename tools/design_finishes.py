"""Recover Sweet Home 3D design finishes on the original registered triangles."""
import base64
from collections import defaultdict
from hashlib import sha256
from io import BytesIO
from pathlib import Path, PurePosixPath
import struct
from zipfile import ZipFile

import numpy as np
from PIL import Image

from import_design_library import RESOURCES, face_triangles


# The early Contributions OBJs use these Java 3D named materials without an MTL.
# Diffuse coefficients from com.sun.j3d.loaders.objectfile.DefaultMaterials:
DEFAULTS_SOURCE = "https://github.com/hharrison/java3d-utils/blob/master/src/com/sun/j3d/loaders/objectfile/DefaultMaterials.java"
DEFAULT_KD = {
    "lighttan": (.7020, .4210, .2206), "black": (.0020, .0020, .0020),
    "flwhite1": (1., 1., 1.), "silver": (.6163,) * 3,
    "flwhite": (.9837, .9309, .8392), "ltbrown": (.2776, .1143, .0531),
    "green": (0., .2500, 0.), "gold": (1., .4898, 0.),
    "lighttannew": (.7878, .6070, .3216), "bone": (.9000, .7626, .4261),
    "white": (1., 1., 1.), "tan": (.6612, .5221, .2186),
    "default": (.7102, .7020, .6531),
}


def statements(raw):
    for line in raw.decode("latin-1").splitlines():
        parts = line.partition("#")[0].strip().split(None, 1)
        if len(parts) == 2:
            yield parts


def obj_index(value, length):
    number = int(value)
    index = number - 1 if number > 0 else length + number
    if not number or not 0 <= index < length:
        raise ValueError("Invalid OBJ index")
    return index


def read_surfaces(raw):
    vertices, texcoords, polygons, libraries = [], [], [], []
    material = "default"
    for key, value in statements(raw):
        if key == "v":
            vertices.append(tuple(map(float, value.split()[:3])))
        elif key == "vt":
            texcoords.append(tuple(map(float, value.split()[:2])))
        elif key == "mtllib":
            libraries.append(value)
        elif key == "usemtl":
            material = value
        elif key == "f":
            refs = [word.split("/") for word in value.split()]
            face = [obj_index(r[0], len(vertices)) for r in refs]
            uv = [obj_index(r[1], len(texcoords)) if len(r) > 1 and r[1] else -1 for r in refs]
            polygons.append((material, face, uv))
    points = np.asarray(vertices, dtype=float)
    triangles, materials, uv_indices = [], [], []
    for material, face, uv in polygons:
        places = dict(zip(face, uv))
        for triangle in face_triangles(face, points):
            triangles.append(triangle)
            materials.append(material)
            uv_indices.append([places[v] for v in triangle])
    return (points, np.asarray(triangles), np.asarray(materials),
            np.asarray(texcoords), np.asarray(uv_indices), libraries)


def load_materials(archive, obj, libraries, files):
    materials = {}
    for library in libraries:
        path = str(obj.parent / library)
        raw = archive.read(path)
        files[path] = sha256(raw).hexdigest()
        current = None
        for key, value in statements(raw):
            if key == "newmtl":
                current = materials[value] = {}
            elif current is not None and key == "Kd":
                current["kd"] = tuple(map(float, value.split()[:3]))
            elif current is not None and key == "map_Kd":
                current["texture"] = str(PurePosixPath(path).parent / value)
    return materials


def hex_rgb(channels):
    return "#" + bytes(np.rint(channels).clip(0, 255).astype(np.uint8)).hex()


def sample_texture(archive, path, uvs, area, files):
    raw = archive.read(path)
    files[path] = sha256(raw).hexdigest()
    with Image.open(BytesIO(raw)) as bitmap:
        pixels = np.asarray(bitmap.convert("RGB"))
    if uvs is None:
        # ext_chair's entire wood section relies on generated UVs. Use the
        # representative color of its actual wood texture.
        return [hex_rgb(pixels.mean(axis=(0, 1)))], np.zeros(len(area), dtype=int)
    # A small equal-area lattice samples each triangle within its own UV region,
    # so several parts sharing one texture atlas can still obtain different colors.
    samples_per_face = 24
    index = np.arange(samples_per_face)
    radius = np.sqrt((index + .5) / samples_per_face)
    fraction = (index * ((np.sqrt(5) - 1) / 2)) % 1
    grid = np.column_stack((1-radius, radius*(1-fraction), radius*fraction))
    points = np.einsum("sc,tcd->tsd", grid, uvs) % 1
    h, w = pixels.shape[:2]
    x = np.minimum((points[..., 0]*w).astype(int), w-1)
    y = h - 1 - np.minimum((points[..., 1]*h).astype(int), h-1)
    samples = pixels[y, x]

    # This duvet has broad red, cream and orange bands on a sufficiently
    # tessellated surface. Preserve the authored UV pattern on its existing faces.
    if path == "scopia/bed1/patron1.jpg":
        indexed = Image.fromarray(pixels).quantize(6)
        colors = np.array(indexed.getpalette()[:18], dtype=float).reshape(-1, 3)
        paint = samples.astype(float).mean(axis=1)
        slots = np.square(paint[:, None, :] - colors).sum(axis=2).argmin(axis=1)
        return [hex_rgb(color) for color in colors], slots

    # Average rather than taking a median: alternating white/blue narrow stripes
    # must retain both colors when they are smaller than a rendered pixel.
    swatch = np.average(samples.mean(axis=1), weights=area, axis=0)
    return [hex_rgb(swatch)], np.zeros(len(uvs), dtype=int)


def design_entry(row, archive):
    obj = PurePosixPath(row["designFile"])
    raw = archive.read(str(obj))
    if sha256(raw).hexdigest() != row["designObjSha256"]:
        raise ValueError("Source OBJ changed: " + row["id"])
    points, triangles, face_materials, uv, face_uv, libraries = read_surfaces(raw)
    mesh = (RESOURCES / (row["visualMesh"] + ".bytes")).read_bytes()
    magic, nv, nf = struct.unpack_from("<4sII", mesh)
    # Repeat the OBJ importer's compaction and reflected-Z winding, then compare
    # every triangle to the actual installed model before associating any color.
    used, remap = np.unique(triangles, return_inverse=True)
    original = remap.reshape(-1, 3)[:, [0, 2, 1]]
    installed = np.frombuffer(mesh, "<u4", offset=12 + nv * 12).reshape(-1, 3)
    if (magic != b"RMV1" or nv != len(used) or nf != len(triangles) or
            sha256(mesh).hexdigest() != row["visualMeshSha256"] or not np.array_equal(original, installed)):
        raise ValueError("Triangle order or mesh changed: " + row["id"])

    files = {}
    materials = load_materials(archive, obj, libraries, files)
    names_by_color = defaultdict(list)
    color_slots, indices = {}, np.empty(len(triangles), dtype=np.uint8)
    defaults, missing = [], []
    for name in dict.fromkeys(face_materials.tolist()):
        mask = face_materials == name
        material = materials.get(name)
        if material is None:
            material = {"kd": DEFAULT_KD[name]}
            defaults.append(name)
        texture = material.get("texture")
        if texture and texture in archive.NameToInfo:
            tex_indices = face_uv[mask]
            if (tex_indices < 0).any() and (tex_indices >= 0).any():
                raise ValueError("Partial texture coordinates: " + row["id"] + "/" + name)
            coordinates = uv[tex_indices] if (tex_indices >= 0).all() else None
            a, b, c = points[triangles[mask]].transpose(1, 0, 2)
            area = np.linalg.norm(np.cross(b-a, c-a), axis=1)
            colors, local = sample_texture(archive, texture, coordinates, area, files)
        else:
            if texture:
                missing.append(name)
            colors = [hex_rgb(np.asarray(material["kd"]) * 255)]
            local = np.zeros(mask.sum(), dtype=int)
        remap_slots = np.zeros(len(colors), dtype=np.uint8)
        for slot in np.unique(local):
            color = colors[slot]
            if color not in color_slots:
                if len(color_slots) == 256:
                    raise ValueError("Model exceeds 8-bit palette: " + row["id"])
                color_slots[color] = len(color_slots)
            remap_slots[slot] = color_slots[color]
            names_by_color[color].append(name)
        indices[mask] = remap_slots[local]
    entry = dict(id=row["id"], meshSha256=row["visualMeshSha256"], option="원본 디자인 색상",
                 sourceUrl=row["modelCredit"].split("; source: ", 1)[1].split("; Room-AR", 1)[0],
                 designLibrary=row["designLibrary"], designFile=str(obj), designObjSha256=row["designObjSha256"],
                 sourceMaterialFiles=files, materialNames=[" / ".join(names_by_color[c]) for c in color_slots],
                 palette=list(color_slots), triangleCount=nf,
                 faceMaterials=base64.b64encode(indices.tobytes()).decode("ascii") if len(color_slots) > 1 else "")
    if defaults:
        entry["namedMaterialSource"] = DEFAULTS_SOURCE
    if missing:
        entry["diffuseColorForMissingTexture"] = missing
    return entry


def build_design_entries(source_root, catalog):
    """Read six .sh3f libraries and return finishes in the original catalog order."""
    rows = list(catalog.values() if isinstance(catalog, dict) else catalog)
    rows = [row for row in rows if row.get("designLibrary")]
    result = {}
    for library in sorted({row["designLibrary"] for row in rows}):
        path = Path(source_root) / library
        if not path.is_file():
            paths = {p.resolve() for p in Path(source_root).rglob(library) if p.is_file()}
            if len(paths) != 1:
                raise ValueError("Expected exactly one source library: " + library)
            path, = paths
        with ZipFile(path) as archive:
            for row in rows:
                if row["designLibrary"] == library:
                    result[row["id"]] = design_entry(row, archive)
    return [result[row["id"]] for row in rows]

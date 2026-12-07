"""Render Unity's bundled RMV1 catalog to an indexed PNG atlas (NumPy and Pillow)."""
import argparse
import base64
from hashlib import sha256
import json
from pathlib import Path
import struct

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont, PngImagePlugin


ROOT = Path(__file__).resolve().parents[1]
RESOURCES = ROOT / "app/Assets/Resources"
NOTICES = ROOT / "app/Assets/StreamingAssets/FurnitureDesignNotices.txt"
TILE, COLUMNS, SUPERSAMPLE = 192, 8, 3
# RoomPrototype.FurnitureTint, normal unselected placement.
TINT = np.array([.55, .57, .53]) * 255


def unit(v):
    return v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-12)


def read_mesh(item):
    data = (RESOURCES / (item["visualMesh"] + ".bytes")).read_bytes()
    magic, n, f = struct.unpack_from("<4sII", data)
    if magic != b"RMV1" or len(data) != 12 + 12 * (n + f) or sha256(data).hexdigest() != item["visualMeshSha256"]:
        raise ValueError(f'Invalid RMV1 resource for {item["id"]}')
    points = np.frombuffer(data, dtype="<f4", count=3*n, offset=12).reshape(-1, 3).astype(float)
    faces = np.frombuffer(data, dtype="<u4", offset=12+12*n).reshape(-1, 3)
    size = np.array([item["widthMm"], item.get("visualHeightMm") or item["heightMm"], item["depthMm"]])
    # Same X/Y/Z axis multipliers as FurnitureVisualMeshes.TryAttach.
    points = (points - points.min(axis=0)) * size / np.ptp(points, axis=0)
    points[:, [0, 2]] -= size[[0, 2]] / 2
    return points, faces


def lighting(points, faces, eye, right):
    a, b, c = points[faces].transpose(1, 0, 2)
    cross = np.cross(b-a, c-a)
    face_normals = unit(cross)
    accumulated = np.zeros_like(points)
    for indices in faces.T:
        np.add.at(accumulated, indices, cross)
    smooth = unit(accumulated)[faces]
    # Smooth curved pieces while retaining the edges of boards and cabinet doors.
    aligned = np.sum(smooth * face_normals[:, None], axis=2) > .79
    normals = np.where(aligned[..., None], smooth, face_normals[:, None])
    sign = np.where(face_normals @ eye < 0, -1, 1)
    normals = normals * sign[:, None, None]
    key = unit(eye * .6 - right * .85 + [0, .98, 0])
    fill = unit(right * .75 + [0, .45, 0])
    return (.52 + .73 * np.maximum(0, normals @ key)
            + .13 * np.maximum(0, normals @ fill) + .07 * np.maximum(0, normals[..., 1]))


def rasterize(screen, faces, shades, side, face_materials):
    """Interpolate depth and light for covered pixel centres. Larger depth wins."""
    triangles = screen[faces]
    a, b, c = triangles.transpose(1, 0, 2)
    u, v = b - a, c - a
    det = u[:, 0]*v[:, 1] - u[:, 1]*v[:, 0]
    lo = np.maximum(0, np.ceil(triangles[:, :, :2].min(axis=1))).astype(int)
    hi = np.minimum(side-1, np.floor(triangles[:, :, :2].max(axis=1))).astype(int)
    width, height = (hi - lo + 1).T
    ids = np.flatnonzero((width > 0) & (height > 0) & (np.abs(det) > 1e-9))
    counts = width[ids] * height[ids]
    ends = np.cumsum(counts)
    depth = np.full(side * side, -np.inf)
    light = np.zeros_like(depth)
    material = np.zeros(side * side, dtype=np.uint8)
    start = 0
    while start < len(ids):
        # Chunk by pixel count so one wide face and thousands of tiny ones both fit.
        max_end = (ends[start-1] if start else 0) + 225000
        stop = max(start+1, np.searchsorted(ends, max_end, side="right"))
        lengths = counts[start:stop]
        t = np.repeat(ids[start:stop], lengths)
        offset = np.arange(len(t)) - np.repeat(np.cumsum(lengths)-lengths, lengths)
        x = lo[t, 0] + offset % width[t]
        y = lo[t, 1] + offset // width[t]
        dx, dy = x-a[t, 0], y-a[t, 1]
        s = (dx*v[t, 1]-dy*v[t, 0]) / det[t]
        r = (u[t, 0]*dy-u[t, 1]*dx) / det[t]
        covered = (s >= -1e-7) & (r >= -1e-7) & (s+r <= 1.0000001)
        t, s, r = t[covered], s[covered], r[covered]
        pixel = y[covered] * side + x[covered]
        z = a[t, 2] + s*u[t, 2] + r*v[t, 2]
        np.maximum.at(depth, pixel, z)
        keep = z == depth[pixel]
        t, s, r = t[keep], s[keep], r[keep]
        light[pixel[keep]] = (1-s-r)*shades[t, 0] + s*shades[t, 1] + r*shades[t, 2]
        if face_materials is not None:
            material[pixel[keep]] = face_materials[t]
        start = stop
    return depth.reshape(side, side), light.reshape(side, side), material.reshape(side, side)


def render(item, appearance=None):
    points, faces = read_mesh(item)
    palette = np.array([TINT])
    face_materials = None
    if appearance is not None:
        if appearance["meshSha256"] != item["visualMeshSha256"] or appearance["triangleCount"] != len(faces):
            raise ValueError(f'Appearance does not match model {item["id"]}')
        palette = np.array([tuple(bytes.fromhex(swatch[1:])) for swatch in appearance["palette"]])
        if appearance["faceMaterials"]:
            face_materials = np.frombuffer(base64.b64decode(appearance["faceMaterials"], validate=True), dtype=np.uint8)
            if len(face_materials) != len(faces) or face_materials.max() >= len(palette):
                raise ValueError(f'Invalid face material for {item["id"]}')
        elif len(palette) != 1:
            raise ValueError(f'Missing face materials for {item["id"]}')
    azimuth, elevation = np.radians([32, 22])
    eye = np.array([np.sin(azimuth)*np.cos(elevation), np.sin(elevation), -np.cos(azimuth)*np.cos(elevation)])
    right = unit(np.cross(eye, [0, 1, 0]))
    up = np.cross(right, eye)
    basis = np.stack([right, -up, eye], axis=1)
    screen = points @ basis
    side = TILE * SUPERSAMPLE
    scale = .83 * (side-1) / np.ptp(screen[:, :2], axis=0).max()
    centre = (screen[:, :2].max(axis=0) + screen[:, :2].min(axis=0)) / 2
    origin = (side-1) * np.array([.50, .485]) - centre * scale
    screen[:, :2] = screen[:, :2] * scale + origin
    depth, light, material = rasterize(screen, faces, lighting(points, faces, eye, right), side, face_materials)
    if appearance is not None:
        # A diffuse white surface should retain its edges against the pale card.
        light = .38 + .50 * light

    # A low-opacity projection of the real footprint grounds feet and legs.
    ground = points.copy()
    ground[:, 0] += ground[:, 1] * .11
    ground[:, 2] += ground[:, 1] * .09
    ground[:, 1] = 0
    projected = np.rint((ground @ basis[:, :2] * scale + origin) / SUPERSAMPLE).astype(int)
    shadow = Image.new("L", (TILE, TILE))
    painter = ImageDraw.Draw(shadow)
    for polygon in projected[faces].reshape(-1, 6).tolist():
        painter.polygon(polygon, fill=52)
    shadow = shadow.filter(ImageFilter.GaussianBlur(3))
    base = Image.new("RGBA", (TILE, TILE), (38, 42, 34, 0))
    base.putalpha(shadow)
    rgba = np.zeros((side, side, 4), dtype=np.uint8)
    visible = np.isfinite(depth)
    rgba[visible, :3] = np.clip(light[visible, None]*palette[material[visible]], 0, 255).astype(np.uint8)
    rgba[visible, 3] = 255
    base.alpha_composite(Image.fromarray(rgba).resize((TILE, TILE), Image.Resampling.LANCZOS))
    return base


def credits():
    info = PngImagePlugin.PngInfo()
    info.add_itxt("Description", "Room-AR thumbnail renders of the registered RMV1 models, with the source product finishes where available.")
    info.add_itxt("Model credits and licenses", NOTICES.read_text(encoding="utf-8"), zip=True)
    return info


def contact_sheet(items, tiles, path):
    kinds = ["의자", "책상", "침대", "옷장"]
    cell_w, cell_h, margin = 180, 175, 24
    group_w, group_h = cell_w*5 + margin*2, cell_h*3 + 78
    sheet = Image.new("RGB", (group_w*2, group_h*2), "#f6f5f1")
    draw = ImageDraw.Draw(sheet)
    font = str(RESOURCES / "Korean.ttf")
    title = ImageFont.truetype(font, 27)
    label = ImageFont.truetype(font, 14)
    meta = ImageFont.truetype(font, 12)
    for group, kind in enumerate(kinds):
        gx, gy = (group % 2)*group_w + margin, (group // 2)*group_h + margin
        selection = [(p, tile) for p, tile in zip(items, tiles) if p["type"] == kind]
        draw.text((gx, gy-3), f"{kind}  ·  {len(selection)}", font=title, fill="#274738")
        for k, (p, tile) in enumerate(selection):
            x, y = gx + k%5*cell_w, gy + 42 + k//5*cell_h
            draw.rounded_rectangle((x,y,x+cell_w-7,y+cell_h-7), radius=9, fill="white")
            thumb = tile.resize((133,133), Image.Resampling.LANCZOS)
            sheet.paste(thumb,(x+(cell_w-7-133)//2,y+1),thumb)
            name = p["name"]
            if draw.textlength(name,font=label) > cell_w-20:
                while draw.textlength(name+"…",font=label) > cell_w-20:
                    name = name[:-1]
                name += "…"
            draw.text((x+8,y+130),name,font=label,fill="#202a22")
            draw.text((x+8,y+149),p["id"],font=meta,fill="#637069")
    path.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(path, pnginfo=credits())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--contact-sheet", type=Path, help="Also save a labeled PNG for presentation")
    args = parser.parse_args()
    catalog = json.loads((RESOURCES/"FurnitureCatalog.json").read_text(encoding="utf-8"))["products"]
    items = [p for p in catalog if p.get("visualMesh")]
    if len({p["id"] for p in items}) != len(items):
        raise ValueError("Duplicate visual catalog IDs")
    appearances = {entry["id"]: entry for entry in json.loads((RESOURCES/"FurnitureAppearances.json").read_text())["items"]}
    rows = (len(items)+COLUMNS-1) // COLUMNS
    atlas = Image.new("RGBA",(COLUMNS*TILE,rows*TILE))
    metadata, tiles = [], []
    for i, p in enumerate(items):
        tile = render(p, appearances.get(p['id']))
        atlas.paste(tile, (i%COLUMNS*TILE, i//COLUMNS*TILE))
        tiles.append(tile)
        metadata.append({"id":p["id"], "sha256":p["visualMeshSha256"], "widthMm":p["widthMm"],
                         "depthMm":p["depthMm"], "heightMm":p.get("visualHeightMm") or p["heightMm"]})
    atlas.save(RESOURCES/"FurniturePreviewAtlas.bytes", format="PNG", pnginfo=credits())
    index = {"columns":COLUMNS, "rows":rows, "items":metadata}
    (RESOURCES/"FurniturePreviewIndex.json").write_text(json.dumps(index, indent=2)+"\n", encoding="utf-8")
    if args.contact_sheet:
        contact_sheet(items, tiles, args.contact_sheet)
    print(f"{len(items)} thumbnails · {atlas.width} × {atlas.height} px")


if __name__ == "__main__":
    main()

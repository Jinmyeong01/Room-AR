#!/usr/bin/env python3
"""Image -> real CubiCasa inference -> cleaned, cropped pixel geometry for Unity.

No SVG/ground truth, precomputed example selection, or assumed metric scale.
The app supplies a measured building width and wall height after inference.
"""
import argparse
import hashlib
import json
from pathlib import Path
import sys
import time

import cv2
import numpy as np
from PIL import Image, ImageOps
from wall_cleanup import cleanup_wall

CHECKPOINT_SHA256 = "dd20b4e1bf1d670f2125107b079df06958b1ccd36e49a464ab739aeb00b8e7a2"
SOURCE_COMMIT = "c34440266665a11f4484eb06cd2e4b7d72ad76c1"
PIPELINE_VERSION = "original-grid-wall-cleanup-v1"
ROOM_NAMES = {3: "주방", 4: "거실", 5: "침실", 6: "욕실", 7: "복도", 9: "수납실", 10: "차고", 11: "기타 공간"}


def digest(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def rectangles(mask):
    """Merge horizontal raster runs; preserve holes and disjoint regions."""
    active, done = {}, []
    height = mask.shape[0]
    for y, row in enumerate(mask):
        changes = np.diff(np.pad(row.astype(np.int8), (1, 1)))
        current = {}
        for x0, x1 in zip(np.flatnonzero(changes == 1), np.flatnonzero(changes == -1)):
            key = (int(x0), int(x1))
            current[key] = active.pop(key, [int(x0), y, int(x1), y])
            current[key][3] = y + 1
        done.extend(active.values())
        active = current
    done.extend(active.values())
    return [{"x": x0, "z": height-y1, "w": x1-x0, "d": y1-y0} for x0, y0, x1, y1 in done]


def restore_original_grid(rooms, icons, original_size):
    """Match test12/run_batch.py: nearest-neighbour labels BEFORE wall cleanup."""
    return tuple(np.asarray(Image.fromarray(labels).resize(original_size, Image.Resampling.NEAREST))
                 for labels in (rooms, icons))


def geometry(rooms, icons):
    if rooms.shape != icons.shape or rooms.ndim != 2:
        raise ValueError("Invalid prediction dimensions")
    # Door/window predictions remain opening footprints; their heights are not inferred.
    wall, guard, settings = cleanup_wall(rooms == 2, icons == 2, icons == 1)
    floor = np.isin(rooms, list(ROOM_NAMES)) & ~wall
    n, components, stats, _ = cv2.connectedComponentsWithStats(floor.astype(np.uint8), 8)
    min_area = max(20, int(rooms.size * .00025))
    floor = np.isin(components, [i for i in range(1, n) if stats[i, cv2.CC_STAT_AREA] >= min_area])
    extent = wall | floor
    if wall.sum() < 20 or floor.sum() < 100:
        raise ValueError("벽과 실내 공간을 충분히 찾지 못했습니다. 선명한 전체 도면을 선택해 주세요.")
    ys, xs = np.where(extent)
    x0, y0, x1, y1 = int(xs.min()), int(ys.min()), int(xs.max()+1), int(ys.max()+1)
    wall = wall[y0:y1, x0:x1]
    floor = floor[y0:y1, x0:x1]
    rooms = rooms[y0:y1, x0:x1]
    icons = icons[y0:y1, x0:x1]
    regions = []
    for label, name in ROOM_NAMES.items():
        mask = floor & (rooms == label)
        n, connected, stats, _ = cv2.connectedComponentsWithStats(mask.astype(np.uint8), 8)
        for i in range(1, n):
            area = int(stats[i, cv2.CC_STAT_AREA])
            if area < min_area:
                continue
            region = connected == i
            # Interior point, not bounding-box centre (which can lie outside an L-shaped room).
            distance = cv2.distanceTransform(np.pad(region.astype(np.uint8), 1), cv2.DIST_L2, 5)[1:-1, 1:-1]
            ay, ax = np.unravel_index(np.argmax(distance), distance.shape)
            regions.append({"id": f"room-{len(regions)+1}", "label": name, "classId": label,
                            "areaPixels": area, "anchorX": float(ax+.5), "anchorZ": float(wall.shape[0]-ay-.5),
                            "rectangles": rectangles(region)})
    if not regions:
        raise ValueError("배치할 실내 영역을 구분하지 못했습니다.")
    regions.sort(key=lambda r: -r["areaPixels"])
    return {"width": wall.shape[1], "depth": wall.shape[0],
            "cropX": x0, "cropY": y0, "wall": rectangles(wall), "rooms": regions,
            "doors": rectangles(icons == 2), "windows": rectangles(icons == 1),
            "cleanup": settings}, wall, rooms, icons


def analyze(image_path, model_dir, output, max_side=1024):
    import torch
    import torch.nn.functional as F
    start = time.perf_counter()
    weights = model_dir / "model_best_val_loss_var.pkl"
    if digest(weights) != CHECKPOINT_SHA256:
        raise ValueError("기존 실험의 공식 모델 가중치와 해시가 일치하지 않습니다.")
    sys.path.insert(0, str(model_dir))
    from floortrans.models.hg_furukawa_original import hg_furukawa_original
    torch.set_num_threads(4)
    model = hg_furukawa_original(n_classes=44)
    # Only this explicitly hash-checked, previously verified checkpoint is unpickled.
    checkpoint = torch.load(weights, map_location="cpu", weights_only=False)
    model.load_state_dict(checkpoint["model_state"], strict=True)
    del checkpoint
    model.eval()
    with Image.open(image_path) as source:
        if source.width * source.height > 16000000:
            raise ValueError("도면은 1,600만 화소 이하로 입력해 주세요.")
        rgba = ImageOps.exif_transpose(source).convert("RGBA")
        original = Image.new("RGBA", rgba.size, "white")
        original.alpha_composite(rgba)
        original = original.convert("RGB")
    processed = original.copy()
    processed.thumbnail((max_side, max_side), Image.Resampling.LANCZOS)
    w, h = processed.size
    pw, ph = max(64, (w+63)//64*64), max(64, (h+63)//64*64)
    padded = Image.new("RGB", (pw, ph), "white")
    padded.paste(processed, (0, 0))
    pixels = np.asarray(padded, dtype=np.float32) / 127.5 - 1
    tensor = torch.from_numpy(pixels.transpose(2, 0, 1).copy())[None]
    print("CubiCasa CPU inference started", flush=True)
    forward = time.perf_counter()
    with torch.inference_mode():
        prediction = model(tensor)
        if prediction.shape[1] != 44 or not bool(torch.isfinite(prediction).all()):
            raise ValueError("Invalid model output")
        prediction = F.interpolate(prediction, (ph, pw), mode="bilinear", align_corners=False)[:, :, :h, :w]
        rooms = prediction[0, 21:33].argmax(0).numpy().astype(np.uint8)
        icons = prediction[0, 33:44].argmax(0).numpy().astype(np.uint8)
    forward_seconds = time.perf_counter() - forward
    # The GPU experiment restored argmax masks to the original pixel grid first.
    # Running cleanup on 1024px masks changes morphology, epsilon and opening cuts.
    rooms, icons = restore_original_grid(rooms, icons, original.size)
    doc, wall, cropped_rooms, cropped_icons = geometry(rooms, icons)
    doc.update(schema="room-ar-floorplan/1", imageSha256=digest(image_path),
               model="CubiCasa5K / hg_furukawa_original", checkpointSha256=CHECKPOINT_SHA256,
               sourceCommit=SOURCE_COMMIT, processedWidth=w, processedHeight=h,
               sourceWidth=original.width, sourceHeight=original.height,
               geometryWidth=original.width, geometryHeight=original.height,
               pipelineVersion=PIPELINE_VERSION,
               maskRestoration="nearest_to_original_before_cleanup",
               forwardSeconds=forward_seconds, totalSeconds=time.perf_counter()-start,
               device="cpu", heightsInferred=False,
               limitations="Single-view segmentation; room regions may split/merge. Openings are full-height gaps; no sill/door-height inference.")
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(doc, ensure_ascii=False), encoding="utf-8")
    Image.fromarray(rooms).save(output.with_suffix(".room-ids.png"))
    Image.fromarray(icons).save(output.with_suffix(".icon-ids.png"))
    rgb = np.asarray(original).copy()[doc["cropY"]:doc["cropY"]+doc["depth"], doc["cropX"]:doc["cropX"]+doc["width"]]
    rgb[wall] = (220, 70, 55)
    rgb[cropped_icons == 2] = (60, 120, 230)
    rgb[cropped_icons == 1] = (30, 165, 100)
    Image.fromarray(rgb).save(output.with_suffix(".overlay.png"))
    print(json.dumps({"status": "ok", "rooms": len(doc["rooms"]), "seconds": doc["totalSeconds"]}), flush=True)
    return doc


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--image", type=Path, required=True)
    parser.add_argument("--model-dir", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    try:
        analyze(args.image, args.model_dir, args.output)
    except Exception as error:
        print(str(error), file=sys.stderr, flush=True)
        sys.exit(1)

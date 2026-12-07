"""Shared sRGB appearance, bound to the original RMV triangle order."""
import base64
import binascii
from functools import lru_cache
import hashlib
import json
from pathlib import Path
import re

NEUTRAL = '#8c9187'


@lru_cache(maxsize=1)
def catalog():
    local = Path(__file__).resolve().parent
    path = local / 'FurnitureAppearances.json'
    if not path.exists():
        path = local.parent / 'app/Assets/Resources/FurnitureAppearances.json'
    with path.open(encoding='utf-8') as source:
        return {row['meshSha256']: row for row in json.load(source)['items']}


def appearance(raw, triangles, supplied=None):
    if supplied is None:
        supplied = catalog().get(hashlib.sha256(raw).hexdigest())
    if supplied is None:
        return None
    if not isinstance(supplied, dict):
        raise ValueError('가구 색 정보를 확인해 주세요.')
    palette = supplied.get('palette')
    if not isinstance(palette, list) or not 1 <= len(palette) <= 256 or any(
            not isinstance(c, str) or not re.fullmatch(r'#[0-9a-fA-F]{6}', c) for c in palette):
        raise ValueError('가구 색상표를 확인해 주세요.')
    encoded = supplied.get('faceMaterials') or ''
    if not isinstance(encoded, str) or (len(palette) == 1 and encoded) or (
            len(palette) > 1 and len(encoded) != ((triangles + 2) // 3) * 4):
        raise ValueError('가구 표면 색 구간이 맞지 않습니다.')
    try:
        slots = base64.b64decode(encoded, validate=True)
    except (ValueError, binascii.Error) as exc:
        raise ValueError('가구 표면 색을 읽을 수 없습니다.') from exc
    if len(palette) > 1 and (len(slots) != triangles or max(slots) >= len(palette)):
        raise ValueError('가구 표면 색 번호를 확인해 주세요.')
    return {'palette': [c.lower() for c in palette], 'faceMaterials': encoded}


def material_parts(wire):
    if not wire:
        return [NEUTRAL], b''
    return wire['palette'], base64.b64decode(wire['faceMaterials'])


def linear_rgb(color):
    rgb = (int(color[i:i+2], 16) / 255 for i in (1, 3, 5))
    return [v / 12.92 if v <= .04045 else ((v + .055) / 1.055)**2.4 for v in rgb]

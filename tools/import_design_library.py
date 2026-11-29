"""Reimport the catalog's individually authored Sweet Home 3D demo designs.

Use a directory containing the original .sh3f libraries listed in the catalog.
Requires Python 3, numpy, and mapbox-earcut. OBJ geometry is converted offline.
"""
import argparse
from decimal import Decimal, ROUND_HALF_UP
from hashlib import sha256
import json
from pathlib import Path
import re
import struct
from zipfile import ZipFile

import mapbox_earcut
import numpy as np


RESOURCES = Path(__file__).resolve().parents[1] / 'app/Assets/Resources'


def catalog_models(archive):
    text = archive.read('PluginFurnitureCatalog.properties').decode('latin-1')
    models = {}
    for field, index, value in re.findall(r'^([a-zA-Z]+)#(\d+)=(.*)$', text, re.M):
        value = re.sub(r'\\u([0-9A-Fa-f]{4})', lambda m: chr(int(m[1], 16)), value.strip())
        models.setdefault(index, {})[field] = value
    return {row['model'].lstrip('/'): row for row in models.values() if 'model' in row}


def face_triangles(face, points):
    if len(face) == 3:
        return [face]
    # Earcut expects a planar outline. Project onto the polygon's dominant
    # plane, triangulate concave faces, then restore the OBJ winding.
    xyz = points[face]
    normal = np.cross(xyz, np.roll(xyz, -1, axis=0)).sum(axis=0)
    axis = np.argmax(np.abs(normal))
    if abs(normal[axis]) < 1e-12:
        return []
    xy = np.ascontiguousarray(np.delete(xyz, axis, axis=1))
    indices = mapbox_earcut.triangulate_float64(xy, np.array([len(face)], dtype=np.uint32))
    if not len(indices):
        raise ValueError('OBJ polygon could not be triangulated')
    triangles = np.asarray(face)[indices.reshape(-1, 3)]
    # The signed area of a convex ear must agree with the original polygon.
    a, b, c = points[triangles[0]]
    return triangles[:, [0, 2, 1]] if np.dot(np.cross(b-a, c-a), normal) < 0 else triangles


def convert_obj(raw, model, dimensions):
    vertices, faces = [], []
    for line in raw.decode('latin-1').splitlines():
        tokens = line.split('#', 1)[0].split()
        if not tokens:
            continue
        if tokens[0] == 'v':
            vertices.append(tuple(float(v) for v in tokens[1:4]))
        elif tokens[0] == 'f':
            indices = [int(c.split('/')[0]) for c in tokens[1:]]
            face = [i - 1 if i > 0 else len(vertices) + i for i in indices]
            if len(face) < 3 or not all(0 <= i < len(vertices) for i in face):
                raise ValueError('Invalid OBJ face')
            faces.append(face)
    points = np.array(vertices, dtype=np.float64)
    triangles = np.array([tri for face in faces for tri in face_triangles(face, points)], dtype=np.int32)
    used, remap = np.unique(triangles, return_inverse=True)
    points = points[used]
    rotation = np.array(model.get('modelRotation', '1 0 0 0 1 0 0 0 1').split(), float).reshape(3, 3)
    points = points @ rotation.T
    extent = np.ptp(points, axis=0)
    if np.any(extent <= 0) or not np.all(np.isfinite(extent)):
        raise ValueError('Invalid furniture bounds')
    points = (points - points.min(axis=0)) * (dimensions / 1000 / extent)
    points[:, [0, 2]] -= dimensions[[0, 2]] / 2000
    # SH3D OBJ is right-handed/Y-up. Reflect Z and reverse the winding for Unity.
    points[:, 2] *= -1
    indices = remap.reshape(-1, 3)[:, [0, 2, 1]]
    return (struct.pack('<4sII', b'RMV1', len(points), len(indices)) +
            points.astype('<f4').tobytes() + indices.astype('<u4').tobytes())


def reimport(library_dir):
    catalog_path = RESOURCES / 'FurnitureCatalog.json'
    catalog = json.loads(catalog_path.read_text())
    overlay_path = RESOURCES.parents[1] / 'Tools/visual-meshes/catalog_overlay.json'
    overlay = json.loads(overlay_path.read_text())
    imported = [row for row in overlay['products'] if row.get('designLibrary')]
    for library in sorted({r['designLibrary'] for r in imported}):
        with ZipFile(library_dir / library) as archive:
            models = catalog_models(archive)
            for row in (r for r in imported if r['designLibrary'] == library):
                model = models[row['designFile']]
                raw = archive.read(row['designFile'])
                if sha256(raw).hexdigest() != row['designObjSha256']:
                    raise ValueError(f'Source geometry changed: {row["id"]}')
                dims = [int((Decimal(model[k])*10).quantize(Decimal(1), rounding=ROUND_HALF_UP))
                        for k in ('width', 'height', 'depth')]
                mesh = convert_obj(raw, model, np.array(dims))
                row['widthMm'], row['heightMm'], row['depthMm'] = dims
                row['visualMeshSha256'] = sha256(mesh).hexdigest()
                (RESOURCES / (row['visualMesh']+'.bytes')).write_bytes(mesh)
    by_id = {row['id']: row for row in imported}
    catalog['products'] = [by_id.pop(row['id'], row) for row in catalog['products']]
    catalog['products'].extend(by_id.values())
    overlay_path.write_text(json.dumps(overlay, ensure_ascii=False, indent=2)+'\n')
    catalog_path.write_text(json.dumps(catalog, ensure_ascii=False, indent=2)+'\n')
    print(f'Imported {len(imported)} furniture designs')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('library_dir', type=Path)
    reimport(parser.parse_args().library_dir)

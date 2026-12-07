"""Validation shared by registered and temporarily handed-off furniture meshes."""
import hashlib
import math
import struct

MAX_MESH = 12 + (500_000 + 1_000_000) * 12


def checked_mesh(raw):
    if len(raw) < 12 or len(raw) > MAX_MESH:
        raise ValueError("Invalid RMV1 mesh length")
    magic, vertices, triangles = struct.unpack_from("<4sII", raw)
    if (magic != b"RMV1" or not 3 <= vertices <= 500_000 or not 1 <= triangles <= 1_000_000
            or len(raw) != 12 + 12 * (vertices + triangles)):
        raise ValueError("Invalid RMV1 mesh header")
    end = 12 + vertices * 12
    lo = [math.inf] * 3
    hi = [-math.inf] * 3
    for point in struct.iter_unpack("<fff", memoryview(raw)[12:end]):
        for axis, val in enumerate(point):
            if not math.isfinite(val) or abs(val) > 100:
                raise ValueError("Invalid vertex coordinates")
            lo[axis] = min(lo[axis], val)
            hi[axis] = max(hi[axis], val)
    if any(high - low < 1e-5 for high, low in zip(hi, lo)):
        raise ValueError("Mesh is flat or empty")
    if any(i >= vertices for (i,) in struct.iter_unpack("<I", memoryview(raw)[end:])):
        raise ValueError("Invalid triangle index")
    return hashlib.sha256(raw).hexdigest()


def bounds_mm(raw):
    """Width, depth, height of a validated Y-up RMV1 in metres, rounded to mm."""
    count = struct.unpack_from("<I", raw, 4)[0]
    spans = list(zip(*struct.iter_unpack("<fff", memoryview(raw)[12:12+12*count])))
    return [max(1, round(1000*(max(spans[i])-min(spans[i])))) for i in (0, 2, 1)]

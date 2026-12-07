"""Convert a raw Z-up TRELLIS mesh GLB (single geometry) to the Unity RMV1 demo format."""
import argparse
import struct
from pathlib import Path

def convert(source, target, dims_mm, face_limit=18000):
    import numpy as np
    import trimesh
    import fast_simplification
    model = trimesh.load(source, force="scene", process=False)
    if len(model.geometry) != 1 or len(model.graph.nodes_geometry) != 1:
        raise ValueError("Expected a single raw TRELLIS mesh")
    transform, name = model.graph[list(model.graph.nodes_geometry)[0]]
    raw = model.geometry[name].copy()
    raw.apply_transform(transform)
    if not np.isfinite(raw.vertices).all() or not len(raw.faces) or (dims_mm is not None and min(dims_mm) <= 0):
        raise ValueError("Invalid vertices or dimensions")
    if len(raw.faces) > face_limit:
        vertices, faces = fast_simplification.simplify(np.asarray(raw.vertices), np.array(raw.faces,dtype="int32"), target_count=face_limit)
    else:
        vertices, faces = raw.vertices.copy(), raw.faces.copy()
    # Fit an oriented footprint: make the longer footprint axis match the longer published side.
    # Keep Z-up until after this rotation, then reflect handedness for Unity.
    from scipy.spatial import ConvexHull
    xy = vertices[:,:2]
    hull = xy[ConvexHull(xy).vertices]
    angles = np.arctan2(*(np.roll(hull,-1,axis=0)-hull)[:,::-1].T)
    best = None
    for angle in angles:
        c,s = np.cos(angle),np.sin(angle)
        matrix = np.array([[c,-s],[s,c]])
        sides = np.ptp(hull @ matrix,axis=0)
        if (sides[0] >= sides[1]) != (dims_mm is None or dims_mm[0] >= dims_mm[1]):
            matrix = matrix @ np.array([[0,-1],[1,0]])
        if matrix[0,0] < 0:
            matrix *= -1
        area = sides.prod()
        if best is None or area < best[0]:
            best = (area, matrix)
    xy = xy @ best[1]
    xyz = np.column_stack((xy[:,0], vertices[:,2], xy[:,1]))
    extent = np.ptp(xyz,axis=0)
    xyz -= (xyz.max(axis=0)+xyz.min(axis=0))/2
    xyz[:,1] -= xyz[:,1].min()
    if min(extent) < 1e-7:
        raise ValueError("Model is flat or empty")
    if dims_mm is None:
        # A single photo has no metric scale. Use a one-metre longest axis
        # without distorting the reconstructed proportions.
        xyz /= max(extent)
    else:
        xyz *= np.array([dims_mm[0],dims_mm[2],dims_mm[1]]) / (1000 * extent)
    faces = np.asarray(faces[:,::-1],dtype="<u4",order="C")
    target.write_bytes(struct.pack("<4sII",b"RMV1",len(xyz),len(faces))+np.asarray(xyz,dtype="<f4",order="C").tobytes()+faces.tobytes())
    return len(raw.faces),len(faces)

if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("source",type=Path)
    p.add_argument("output",type=Path)
    p.add_argument("--dimensions-mm",type=int,nargs=3,metavar=("WIDTH","DEPTH","DISPLAY_HEIGHT"),required=True)
    a=p.parse_args()
    print(convert(a.source,a.output,a.dimensions_mm))


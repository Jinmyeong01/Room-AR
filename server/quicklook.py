"""Single registered furniture option, in metres, as a self-contained USDZ."""
import io
import itertools
import json
import struct
import zipfile
from pathlib import Path

from phone_materials import appearance, linear_rgb, material_parts


def _write_member(archive, filename, data):
    member = zipfile.ZipInfo(filename)
    offset = archive.fp.tell()
    padding = (-offset - 30 - len(filename.encode("ascii")) - 4) % 64
    member.extra = struct.pack("<HH", 0x1986, padding) + bytes(padding)
    archive.writestr(member, data)


def _vectors(values):
    return ", ".join("({:.8g}, {:.8g}, {:.8g})".format(*v) for v in values)


def model_geometry(raw, width_mm, depth_mm, height_mm):
    """Input is a validated RMV1 as accepted by Registry.put_mesh."""
    _, vertices, triangles = struct.unpack_from("<4sII", raw)
    end = 12 + 12 * vertices
    payload = memoryview(raw)
    points_buffer = payload[12:end]
    ranges = [[float("inf"), float("-inf")] for _ in range(3)]
    for point in struct.iter_unpack("<fff", points_buffer):
        for val, span in zip(point, ranges):
            span[0] = min(val, span[0])
            span[1] = max(val, span[1])
    extents = [width_mm / 1000, height_mm / 1000, depth_mm / 1000]
    center = [(ranges[0][0] + ranges[0][1]) / 2, ranges[1][0], (ranges[2][0] + ranges[2][1]) / 2]
    scale = [size / (high - low) for size, (low, high) in zip(extents, ranges)]
    scale[2] *= -1
    points = (((x-center[0])*scale[0], (y-center[1])*scale[1], (z-center[2])*scale[2])
              for x,y,z in struct.iter_unpack("<fff", points_buffer))
    # Mirroring Z changes handedness and reverses each triangle's orientation.
    faces = ((a,c,b) for a,b,c in struct.iter_unpack("<III", payload[end:]))
    w, h, d = extents
    return points, faces, [(-w/2, 0, -d/2), (w/2, h, d/2)]


def package_mesh(raw, width_mm, depth_mm, height_mm, model_credit="", colors=None):
    _, _, triangles = struct.unpack_from("<4sII", raw)
    points, faces, bounds = model_geometry(raw, width_mm, depth_mm, height_mm)
    points = _vectors(points)
    indices = ", ".join(f"{a}, {b}, {c}" for a,b,c in faces)
    counts = ", ".join(itertools.repeat("3", triangles))
    bounds = _vectors(bounds)
    palette, slots = material_parts(appearance(raw, triangles, colors))
    materials, subsets = [], []
    groups = [[] for _ in palette]
    for face, slot in enumerate(slots):
        groups[slot].append(str(face))
    for i, color in enumerate(palette):
        materials.append(f'''    def Material "Finish{i}"
    {{
        token outputs:surface.connect = </Furniture/Finish{i}/Surface.outputs:surface>
        def Shader "Surface"
        {{
            uniform token info:id = "UsdPreviewSurface"
            color3f inputs:diffuseColor = {_vectors([linear_rgb(color)])}
            float inputs:roughness = 0.78
            token outputs:surface
        }}
    }}''')
        if groups[i]:
            subsets.append(f'''        def GeomSubset "Part{i}" (prepend apiSchemas = ["MaterialBindingAPI"])
        {{
            uniform token elementType = "face"
            uniform token familyName = "materialBind"
            int[] indices = [{", ".join(groups[i])}]
            rel material:binding = </Furniture/Finish{i}>
        }}''')
    bindings = "\n".join(subsets)
    if slots:
        bindings = '        uniform token subsetFamily:materialBind:familyType = "partition"\n' + bindings
    credit_metadata = ""
    if model_credit:
        quoted = json.dumps(model_credit, ensure_ascii=False)
        credit_metadata = f'    customLayerData = {{ string modelCredit = {quoted} }}\n'
    layer = f"""#usda 1.0
(
{credit_metadata}    defaultPrim = "Furniture"
    upAxis = "Y"
    metersPerUnit = 1
)

def Xform "Furniture" (
    kind = "component"
)
{{
{chr(10).join(materials)}
    def Mesh "Model" (
        prepend apiSchemas = ["MaterialBindingAPI"]
    )
    {{
        uniform token subdivisionScheme = "none"
        uniform token orientation = "rightHanded"
        bool doubleSided = true
        float3[] extent = [{bounds}]
        point3f[] points = [{points}]
        int[] faceVertexCounts = [{counts}]
        int[] faceVertexIndices = [{indices}]
        rel material:binding = </Furniture/Finish0>
{bindings}
    }}
}}
"""
    out = io.BytesIO()
    with zipfile.ZipFile(out, "w", compression=zipfile.ZIP_STORED) as package:
        _write_member(package, "model.usda", layer.encode("utf-8"))
    return out.getvalue()


def floor_marker_package(package, depth_mm):
    # Use centimetres in this layer. The referenced furniture layer is authored in metres.
    # The nearest edge of the group sits 20 cm beyond the centre of the printed target.
    offset_cm = 20 + depth_mm / 20
    scene = f'''#usda 1.0
(
    defaultPrim = "FloorPlacement"
    metersPerUnit = 0.01
    upAxis = "Y"
)
def Xform "FloorPlacement" (prepend apiSchemas = ["Preliminary_AnchoringAPI"])
{{
    uniform token preliminary:anchoring:type = "image"
    rel preliminary:imageAnchoring:referenceImage = </FloorPlacement/Target>
    def Preliminary_ReferenceImage "Target"
    {{
        uniform asset image = @floor-card.png@
        uniform double physicalWidth = 16
    }}
    def Xform "Layout" (prepend references = @model.usda@</Furniture>)
    {{
        double3 xformOp:translate = (0, 0, {-offset_cm:.6f})
        double3 xformOp:scale = (100, 100, 100)
        uniform token[] xformOpOrder = ["xformOp:translate", "xformOp:scale"]
    }}
}}
'''
    out = io.BytesIO()
    with zipfile.ZipFile(io.BytesIO(package)) as source, zipfile.ZipFile(out, "w") as target:
        _write_member(target, "placement.usda", scene.encode())
        _write_member(target, "floor-card.png", Path(__file__).with_name("floor-card.png").read_bytes())
        _write_member(target, "model.usda", source.read("model.usda"))
    return out.getvalue()


def package_glb(raw, width_mm, depth_mm, height_mm, model_credit="", colors=None):
    _, nv, nt = struct.unpack_from('<4sII', raw)
    points, faces, bounds = model_geometry(raw, width_mm, depth_mm, height_mm)
    palette, slots = material_parts(appearance(raw, nt, colors))
    binary = bytearray()
    for p in points:
        binary.extend(struct.pack('<3f', *p))
    views = [{'buffer': 0, 'byteOffset': 0, 'byteLength': len(binary), 'target': 34962}]
    accessors = [{'bufferView': 0, 'componentType': 5126, 'count': nv, 'type': 'VEC3',
                  'min': bounds[0], 'max': bounds[1]}]
    buckets = [bytearray() for _ in palette]
    for i, face in enumerate(faces):
        buckets[slots[i] if slots else 0].extend(struct.pack('<III', *face))
    primitives = []
    for slot, buf in enumerate(buckets):
        if not buf:
            continue
        views.append({'buffer': 0, 'byteOffset': len(binary), 'byteLength': len(buf), 'target': 34963})
        binary.extend(buf)
        accessors.append({'bufferView': len(views)-1, 'componentType': 5125, 'count': len(buf)//4, 'type': 'SCALAR'})
        primitives.append({'attributes': {'POSITION': 0}, 'indices': len(accessors)-1, 'material': slot})
    asset = {'version': '2.0'}
    if model_credit:
        asset['copyright'] = model_credit
    doc = {'asset': asset, 'scene': 0, 'scenes': [{'nodes':[0]}], 'nodes': [{'mesh':0}],
           'buffers':[{'byteLength':len(binary)}], 'bufferViews':views, 'accessors':accessors,
           'meshes':[{'primitives':primitives}], 'materials':[
               {'name':color, 'doubleSided':True, 'pbrMetallicRoughness':{
                   'baseColorFactor':linear_rgb(color)+[1], 'metallicFactor':0, 'roughnessFactor':.78}}
               for color in palette]}
    header = json.dumps(doc, ensure_ascii=False, separators=(',',':')).encode()
    header += b' '*(-len(header)%4)
    return (struct.pack('<4sIIII',b'glTF',2,28+len(header)+len(binary),len(header),0x4E4F534A)
            +header+struct.pack('<II',len(binary),0x004E4942)+binary)

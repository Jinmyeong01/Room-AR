"""Single registered furniture option, in metres, as a self-contained USDZ."""
import io
import itertools
import json
import struct
import zipfile


def _vectors(values):
    return ", ".join("({:.8g}, {:.8g}, {:.8g})".format(*v) for v in values)


def package_mesh(raw, width_mm, depth_mm, height_mm, model_credit=""):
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
    points = _vectors(((x-center[0])*scale[0], (y-center[1])*scale[1], (z-center[2])*scale[2])
                      for x,y,z in struct.iter_unpack("<fff", points_buffer))
    # Mirroring Z changes handedness and reverses each triangle's orientation.
    indices = ", ".join(f"{a}, {c}, {b}" for a,b,c in struct.iter_unpack("<III", payload[end:]))
    counts = ", ".join(itertools.repeat("3", triangles))
    w, h, d = extents
    bounds = _vectors([(-w/2, 0, -d/2), (w/2, h, d/2)])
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
    def Material "Clay"
    {{
        token outputs:surface.connect = </Furniture/Clay/Surface.outputs:surface>
        def Shader "Surface"
        {{
            uniform token info:id = "UsdPreviewSurface"
            color3f inputs:diffuseColor = (0.58, 0.55, 0.49)
            float inputs:roughness = 0.78
            token outputs:surface
        }}
    }}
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
        rel material:binding = </Furniture/Clay>
    }}
}}
"""
    out = io.BytesIO()
    member = zipfile.ZipInfo("model.usda")
    # Padded ZIP extra field aligns the root layer start to 64 bytes. No compression.
    padding = (-30 - len(member.filename.encode("ascii")) - 4) % 64
    member.extra = struct.pack("<HH", 0x1986, padding) + bytes(padding)
    with zipfile.ZipFile(out, "w", compression=zipfile.ZIP_STORED) as package:
        package.writestr(member, layer.encode("utf-8"))
    return out.getvalue()

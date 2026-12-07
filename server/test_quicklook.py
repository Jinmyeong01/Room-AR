import ast
import io
import re
import struct
import unittest
import zipfile
from pathlib import Path

from quicklook import floor_marker_package, package_mesh
from test_registry import model
from registry_store import NotFound


class QuickLookTests(unittest.TestCase):
    def test_image_anchored_layout_keeps_the_same_geometry_and_scale(self):
        normal = package_mesh(model(), 600, 900, 1000)
        marker = floor_marker_package(normal, 900)
        with zipfile.ZipFile(io.BytesIO(normal)) as original, zipfile.ZipFile(io.BytesIO(marker)) as archive:
            self.assertEqual(archive.namelist(), ['placement.usda', 'floor-card.png', 'model.usda'])
            self.assertEqual(archive.read('model.usda'), original.read('model.usda'))
            self.assertEqual(archive.read('floor-card.png'), Path(__file__).with_name('floor-card.png').read_bytes())
            for entry in archive.infolist():
                name, extra = struct.unpack_from('<HH', marker, entry.header_offset + 26)
                self.assertEqual((entry.header_offset + 30 + name + extra) % 64, 0)
                self.assertEqual(entry.compress_type, zipfile.ZIP_STORED)
            stage = archive.read('placement.usda').decode()
            for expected in ('preliminary:anchoring:type = "image"', 'physicalWidth = 16',
                             'xformOp:scale = (100, 100, 100)', 'metersPerUnit = 0.01',
                             'xformOp:translate = (0, 0, -65.000000)'):
                self.assertIn(expected, stage)

    def test_aligned_stored_layer_and_normalized_geometry(self):
        raw = model()  # Unit tetrahedron with one vertex above the floor.
        # Offset all coordinates; export must cancel arbitrary capture origin.
        moved = bytearray(raw)
        for i in range(12):
            value, = struct.unpack_from("<f", moved, 12 + 4*i)
            struct.pack_into("<f", moved, 12 + 4*i, value + [3,-4,8][i%3])
        packed = package_mesh(moved, 600, 900, 1000)
        with zipfile.ZipFile(io.BytesIO(packed)) as z:
            self.assertEqual(z.namelist(), ["model.usda"])
            item = z.infolist()[0]
            self.assertEqual(item.compress_type, zipfile.ZIP_STORED)
            name_len, extra_len = struct.unpack_from("<HH", packed, item.header_offset+26)
            self.assertEqual((item.header_offset+30+name_len+extra_len)%64, 0)
            text = z.read(item).decode()
        for annotation in ('metersPerUnit = 1', 'upAxis = "Y"', 'orientation = "rightHanded"'):
            self.assertIn(annotation, text)
        points = ast.literal_eval(re.search(r"point3f\[\] points = (\[.*?\])", text)[1])
        faces = ast.literal_eval(re.search(r"int\[\] faceVertexIndices = (\[.*?\])", text)[1])
        self.assertEqual(points[0], (-.3, 0, .45))
        self.assertEqual(points[3], (-.3, 0, -.45))
        self.assertEqual([max(c)-min(c) for c in zip(*points)], [.6,1,.9])
        self.assertEqual(faces[:3], [0,2,1])

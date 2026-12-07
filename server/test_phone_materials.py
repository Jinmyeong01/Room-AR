"""Check the exact source triangle ↔ finish correspondence in the two mobile download formats."""
import ast
from base64 import b64decode, b64encode
from io import BytesIO
import json
from pathlib import Path
import re
import struct
import tempfile
import unittest
from zipfile import ZipFile

from phone_ar import Handoffs
from phone_materials import appearance, catalog, linear_rgb
from registry_store import Registry

RES = Path(__file__).resolve().parents[1] / 'app/Assets/Resources'


class PhoneMaterials(unittest.TestCase):
    def test_each_registered_option_preserves_mesh_finish_and_face_order(self):
        rows = {row['id']:row for row in json.loads((RES/'FurnitureCatalog.json').read_text())['products']}
        self.assertEqual({row['id'] for row in rows.values() if row.get('visualMesh')},
                         {spec['id'] for spec in catalog().values()})
        for spec in catalog().values():
            row = rows[spec['id']]
            with self.subTest(row['id']):
                raw = (RES/(row['visualMesh']+'.bytes')).read_bytes()
                count, nt = struct.unpack_from('<II',raw,4)
                handoffs = Handoffs()
                session = handoffs.get(handoffs.create({'name':row['name'],'widthMm':row['widthMm'],'heightMm':row['heightMm'],
                    'depthMm':row['depthMm'],'meshBase64':b64encode(raw).decode()}))
                self.assertEqual(session.colors['palette'], [color.lower() for color in spec['palette']])
                slots = b64decode(spec['faceMaterials']) or bytes(nt)
                groups = [[] for _ in spec['palette']]
                for i,slot in enumerate(slots):
                    groups[slot].append(i)
                with ZipFile(BytesIO(session.package)) as z:
                    usda = z.read('model.usda').decode()
                colors = re.findall(r'inputs:diffuseColor = (\(.+?\))',usda)
                self.assertEqual(len(colors),len(groups))
                if len(groups)>1:
                    actual = re.findall(r'def GeomSubset "Part(\d+)".*?int\[\] indices = (\[.*?\])',usda,re.S)
                    self.assertEqual({int(i):ast.literal_eval(faces) for i,faces in actual},dict(enumerate(groups)))
                glb = session.glb
                magic,version,total,json_len,chunk = struct.unpack_from('<4sIIII',glb)
                self.assertEqual((magic,version,total,chunk),(b'glTF',2,len(glb),0x4E4F534A))
                scene = json.loads(glb[20:20+json_len]); binary = 28+json_len
                for i,color in enumerate(spec['palette']):
                    linear = linear_rgb(color)
                    for a,b in zip(ast.literal_eval(colors[i]),linear):
                        self.assertAlmostEqual(a,b)
                    material = scene['materials'][i]['pbrMetallicRoughness']
                    self.assertEqual(material['baseColorFactor'],linear+[1])
                    primitive = next(p for p in scene['meshes'][0]['primitives'] if p['material']==i)
                    accessor = scene['accessors'][primitive['indices']]
                    self.assertEqual(accessor['count'],3*len(groups[i]))
                    offset = binary + scene['bufferViews'][accessor['bufferView']]['byteOffset']
                    original = 12+count*12
                    for local,face in enumerate(groups[i]):
                        a,b,c = struct.unpack_from('<III',raw,original+face*12)
                        if struct.unpack_from('<III',glb,offset+local*12)!=(a,c,b):
                            self.fail(f'{row["id"]} material {i} changed face {face}')

    def test_rejects_invalid_wire_palette(self):
        for sample in ({'palette':[],'faceMaterials':''},{'palette':['#eeeeee','bad'],'faceMaterials':''},
                       {'palette':['#aaaaaa','#ffddaa'],'faceMaterials':'AA=='},
                       {'palette':['#aaaaaa','#ffddaa'],'faceMaterials':b64encode(bytes([0,0,2])).decode()}):
            with self.assertRaises(ValueError): appearance(b'',3,sample)

    def test_stale_approved_usdz_is_rebuilt_without_publishing_a_new_revision(self):
        spec = next(row for row in catalog().values() if len(row['palette']) > 1)
        row = next(r for r in json.loads((RES/'FurnitureCatalog.json').read_text())['products'] if r['id']==spec['id'])
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp)/'catalog.db'
            db = Registry(path)
            raw = (RES/(row['visualMesh']+'.bytes')).read_bytes()
            payload = {'name':'의자','type':'의자','option':'사진 기준','source':'https://example.com/catalog/chair',
                       'widthMm':500,'depthMm':500,'heightMm':850,'photos':['https://example.com/chair.jpg']}
            draft = db.draft(payload)
            db.put_mesh(draft['id'],raw)
            result = db.approve(draft['id'])
            with db.writing() as sql:
                sql.execute("UPDATE quicklooks SET bytes=?,appearance_key=NULL",(b'old single-color archive',))
            restored = Registry(path).quicklook(result['id'],str(result['version']))
            with ZipFile(BytesIO(restored)) as z:
                self.assertIn(b'def Material "Finish1"',z.read('model.usda'))


if __name__ == '__main__':
    unittest.main()

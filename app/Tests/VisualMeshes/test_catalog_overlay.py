import importlib.util,json,unittest
from pathlib import Path
APP=Path(__file__).resolve().parents[2]
spec=importlib.util.spec_from_file_location('catalog',APP/'Tools/catalog/catalog.py');module=importlib.util.module_from_spec(spec);spec.loader.exec_module(module)
OVERLAY=APP/'Tools/visual-meshes/catalog_overlay.json'
class OverlayTests(unittest.TestCase):
 def test_preserves_source_dimensions_and_reimport(self):
  base=[{'id':'BED-001','name':'team bed','source':'https://www.ikea.com/kr/ko/p/vevelstad-bed-frame-white-80518273/','widthMm':1260,'depthMm':2070,'heightMm':270,'group':'팀 데이터'}]
  merged=module.with_visual_models(base,OVERLAY);bed=merged[0]
  self.assertEqual((bed['widthMm'],bed['depthMm'],bed['heightMm']),(1260,2070,270));self.assertGreater(bed['visualHeightMm'],270)
  self.assertEqual(bed['name'],'team bed');self.assertEqual(len(merged),60)
  runtime=json.loads((APP/'Assets/Resources/FurnitureCatalog.json').read_text())['products']
  self.assertEqual({r['id']:r['visualMeshSha256'] for r in merged},{r['id']:r['visualMeshSha256'] for r in runtime if r.get('visualMesh')})
  self.assertEqual([r for r in merged if r.get('designLibrary')],[r for r in runtime if r.get('designLibrary')])
  self.assertEqual(module.with_visual_models(merged,OVERLAY),merged);self.assertEqual(len(merged),60)
 def test_mismatched_product_is_rejected(self):
  with self.assertRaises(ValueError):module.with_visual_models([{'id':'BED-001','source':'https://other.test/bed'}],OVERLAY)
 def test_duplicate_source_ids_rejected(self):
  with self.assertRaises(ValueError):module.with_visual_models([{'id':'x'},{'id':'x'}],OVERLAY)
if __name__=='__main__':unittest.main()

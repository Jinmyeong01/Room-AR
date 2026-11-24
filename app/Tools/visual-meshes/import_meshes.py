#!/usr/bin/env python3
"""Import approved local experiment outputs; no GPU, downloads or official 3D assets.
Usage: python3 app/Tools/visual-meshes/import_meshes.py --source /path/to/experiment
"""
import argparse, hashlib, json, struct, uuid
from pathlib import Path

def meta(path, folder=False):
    dest=Path(str(path)+'.meta')
    if not dest.exists():
        text='fileFormatVersion: 2\nguid: '+uuid.uuid4().hex+'\n'
        if folder: text+='folderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n'
        else: text+='TextScriptImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n'
        dest.write_text(text)

def run(source):
    app=Path(__file__).resolve().parents[2]; target=app/'Assets/Resources/FurnitureMeshes';target.mkdir(parents=True,exist_ok=True);meta(target,True)
    catalog_path=app/'Assets/Resources/FurnitureCatalog.json'
    catalog=json.loads(catalog_path.read_text());products={p['id']:p for p in catalog['products']}
    rows=json.loads((source/'catalog.json').read_text())['items'];audit=[]
    types={'chair':'의자','desk':'책상','bed':'침대','wardrobe':'옷장'}
    for row in rows:
        pid=row['id'];geom=json.loads((source/'models'/pid/'visual_unity.json').read_text());xyz=geom['vertices'];indices=geom['triangles']
        assert len(xyz)%3==len(indices)%3==0
        packed=struct.pack('<4sII',b'RMV1',len(xyz)//3,len(indices)//3)+struct.pack('<%sf'%len(xyz),*xyz)+struct.pack('<%sI'%len(indices),*indices)
        asset=target/(pid+'.bytes');asset.write_bytes(packed);meta(asset)
        published=row['dimensions_input_mm'];ext=row['display_extents_m']
        product=products.get(pid)
        if product is None:
            product={'id':pid,'name':row['name'],'type':types[row['category']],'group':'AI 시각 모델'};catalog['products'].append(product)
        product.update({'source':row['url'],'visualMesh':'FurnitureMeshes/'+pid,'visualMeshSha256':hashlib.sha256(packed).hexdigest(),'visualMeshVersion':'2026-11-16-v1','geometryNote':'사진 기반 AI 형상 · 재질과 숨은 구조는 실제 제품과 다를 수 있습니다.','sizeNote':'공개 전체 치수 적용 · 부위별 정확도 미검증','visualHeightMm':0})
        product['widthMm']=published.get('width',published.get('width_max')) or round(ext[0]*1000)
        product['depthMm']=published.get('depth') or round(ext[2]*1000)
        product['heightMm']=published.get('height') or round(ext[1]*1000)
        if pid=='BED-001':
            # Keep published frame-only height (270) intact. Placement includes mattress.
            product['visualHeightMm']=round(ext[1]*1000)
            product['sizeNote']='폭·깊이는 공개 치수 / 매트리스 포함 전체 높이는 AI 추정. 프레임 단독 높이 270 mm.'
        elif pid=='CHAIR-005': product['sizeNote']='폭만 공개 치수 / 깊이·높이는 AI 추정값. 실측 확인이 필요합니다.'
        if pid=='DESK-003':product['geometryNote']='품질 보류: 코너 상판과 하부 구조 오류가 남아 있습니다.'
        audit.append({'id':pid,'source_url':row['url'],'source_glb_sha256':hashlib.sha256((source/'models'/pid/'visual_low.glb').read_bytes()).hexdigest(),'unity_mesh_sha256':product['visualMeshSha256'],'triangles':len(indices)//3,'vertices':len(xyz)//3,'model':row['model'],'preprocessing':row['mask_source'],'dimensions_input_mm':published,'placement_dimensions_mm':[product['widthMm'],product.get('visualHeightMm') or product['heightMm'],product['depthMm']],'collision_model':False})
    catalog_path.write_text(json.dumps(catalog,ensure_ascii=False,indent=2)+'\n')
    overlay=[p for p in catalog['products'] if p.get('visualMesh')]
    (app/'Tools/visual-meshes/catalog_overlay.json').write_text(json.dumps({'products':overlay},ensure_ascii=False,indent=2)+'\n')
    (app/'Tools/visual-meshes/import_manifest.json').write_text(json.dumps({'source_run':'2026-11-16 missing-parts and simplification experiment','format':'RMV1 little-endian; Unity metres/Y-up; pivot normalized at runtime','manual_geometry':False,'human_candidate_selection':True,'entries':audit},ensure_ascii=False,indent=2)+'\n')
    # Reapply the reviewed 11/23 replacements after restoring the 11/16 baseline.
    from sync_seller_demos import synchronize
    synchronize()
    print('Imported',len(rows),'visual meshes;',len(catalog['products']),'catalog products')
if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('--source',type=Path,required=True);run(parser.parse_args().source.resolve())

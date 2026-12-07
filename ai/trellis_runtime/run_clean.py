"""Pinned original TRELLIS: recorded masks, mesh-only inference, no manual geometry."""
import argparse,gc,hashlib,importlib.abc,importlib.metadata,json,os,random,sys,time,traceback
from pathlib import Path
ROOT=Path(__file__).resolve().parent
PREVIOUS=ROOT
BANNED={'diffoctreerast','diff_gaussian_rasterization','mip_gaussian_rasterization','nvdiffrast','rembg','kaolin'}
class CommercialRouteGuard(importlib.abc.MetaPathFinder):
 def find_spec(self,fullname,path=None,target=None):
  if fullname.split('.')[0] in BANNED or fullname.startswith(('dinov2.hub.cell_dino','dinov2.hub.xray_dino')):raise ImportError('Excluded module requested: '+fullname)
sys.meta_path.insert(0,CommercialRouteGuard())
os.environ.update(ATTN_BACKEND='xformers',SPARSE_ATTN_BACKEND='xformers',SPARSE_BACKEND='spconv',SPCONV_ALGO='native',
 HF_HUB_OFFLINE='1',TRANSFORMERS_OFFLINE='1',HF_HUB_DISABLE_IMPLICIT_TOKEN='1',OMP_NUM_THREADS='3',OPENBLAS_NUM_THREADS='3')
def sha(p):
 h=hashlib.sha256()
 with Path(p).open('rb') as f:
  for b in iter(lambda:f.read(8*1024**2),b''):h.update(b)
 return h.hexdigest()
def write(p,d):
 p.parent.mkdir(parents=True,exist_ok=True);p.write_text(json.dumps(d,ensure_ascii=False,indent=2))

def main(args):
 import numpy as np
 import torch,trimesh
 from PIL import Image
 if not torch.cuda.is_available():raise RuntimeError('GPU allocation required')
 torch.set_num_threads(3)
 manifest=json.loads((ROOT/'runtime_manifest_clean.json').read_text())
 for rel,h in manifest['files'].items():
  if sha(ROOT/'mesh_runtime_clean'/rel)!=h:raise RuntimeError('Runtime source changed: '+rel)
 sys.path.insert(0,str(ROOT/'mesh_runtime_clean'))
 from trellis.pipelines import TrellisImageTo3DPipeline
 lock=json.loads((PREVIOUS/'weights/weights_lock.json').read_text())
 original_hub=torch.hub.load
 def local_dino(repo,model,*a,**kw):
  if repo!='facebookresearch/dinov2' or model!=lock['dino_entrypoint']:raise RuntimeError('Unexpected hub dependency')
  from dinov2.hub.backbones import dinov2_vitl14_reg
  if model!='dinov2_vitl14_reg':raise RuntimeError('Unexpected DINOv2 backbone')
  net=dinov2_vitl14_reg(pretrained=False)
  net.load_state_dict(torch.load(PREVIOUS/'weights'/lock['dino_checkpoint'],map_location='cpu',weights_only=True),strict=True)
  return net
 started=time.monotonic()
 torch.hub.load=local_dino
 try:pipe=TrellisImageTo3DPipeline.from_pretrained(str(PREVIOUS/'weights'))
 finally:torch.hub.load=original_hub
 pipe.cuda()
 setup={'model_id':'microsoft/TRELLIS-image-large','model_revision':lock['model_revision'],'source':manifest,
  'model_load_seconds':time.monotonic()-started,'gpu':torch.cuda.get_device_name(0),'gpu_bytes':torch.cuda.get_device_properties(0).total_memory,
  'mesh_only':True,'banned_modules':sorted(BANNED),'runner_sha256':sha(__file__),'results':[],
  'packages':{n:importlib.metadata.version(n) for n in ['torch','torchvision','xformers','spconv-cu120','numpy','trimesh','safetensors','Pillow']}}
 out=ROOT/'clean_results';out.mkdir(exist_ok=True)
 # Reproduce one old preprocessed input to ensure import pruning did not alter geometry.
 if args.parity:
  im=Image.open(ROOT/'parity/preprocessed.png').convert('RGB');torch.manual_seed(42);np.random.seed(42);random.seed(42)
  o=pipe.run(im,seed=42,formats=['mesh'],preprocess_image=False)
  mesh=o['mesh'][0];v=mesh.vertices.cpu().numpy();f=mesh.faces.cpu().numpy();reference=np.load(ROOT/'parity/raw_geometry.npz')
  result={'vertices_same_shape':v.shape==reference['vertices'].shape,'faces_identical':f.shape==reference['faces'].shape and bool(np.array_equal(f,reference['faces']))}
  if result['vertices_same_shape']:
   result['max_vertex_absolute_difference']=float(np.max(np.abs(v-reference['vertices'])))
   result['vertices_allclose_1e_5']=bool(np.allclose(v,reference['vertices'],rtol=0,atol=1e-5))
  write(out/'parity.json',result);print('PARITY '+json.dumps(result),flush=True)
  if not (result.get('vertices_allclose_1e_5') and result['faces_identical']):raise RuntimeError('Mesh-only package parity failed')
  del o,mesh,v,f;gc.collect();torch.cuda.empty_cache()
 inputs=json.loads((ROOT/'inputs.json').read_text());experiment=json.loads((ROOT/'experiment.json').read_text())
 experiment['variants']+=json.loads((ROOT/'experiment_followup.json').read_text())['variants']
 selection=json.loads((ROOT/'clean_cases.json').read_text())
 lookup={(r['product'],r['view']):r for r in inputs['records']}
 products=[p for p in inputs['products'] if not args.products or p['id'] in args.products.split(',')]
 variants=[v for v in experiment['variants'] if not args.variants or v['id'] in args.variants.split(',')]
 for p in products:
  for variant in variants:
   if variant['id'] not in selection.get(p['id'],[]):continue
   dest=out/variant['id']/p['id'];rp=dest/'result.json'
   if rp.exists() and json.loads(rp.read_text()).get('status')=='completed':continue
   views=p['multi_views'] if variant['input']=='multi' else [p['multi_views'][1]] if variant['input']=='alternate' else [p['primary']]
   if variant['input']=='multi' and len(views)<2:
    write(rp,{'product':p['id'],'variant':variant,'status':'not_applicable','reason':'No second existing image passed the generic quality gate'});continue
   dest.mkdir(parents=True,exist_ok=True)
   result={'product':p['id'],'variant':variant,'views':views,'status':'running','input_hashes':[],'manual_geometry':False,'physical_scale_applied':False,'textured':False}
   write(rp,result);t=time.monotonic()
   try:
    ims=[]
    for view in views:
     item=lookup[p['id'],view]
     image_path=ROOT/('legacy_inputs/'+p['id']+'.png' if variant['input']=='legacy' else item['image']);h=sha(image_path)
     expected=experiment['legacy_input_sha256'][p['id']] if variant['input']=='legacy' else item['prepared_sha256']
     if h!=expected:raise RuntimeError('Input hash mismatch')
     ims.append(Image.open(image_path).convert('RGB'));result['input_hashes'].append(h)
    random.seed(variant['seed']);np.random.seed(variant['seed']);torch.manual_seed(variant['seed']);torch.cuda.manual_seed_all(variant['seed'])
    torch.cuda.empty_cache();torch.cuda.reset_peak_memory_stats();torch.cuda.synchronize();t0=time.monotonic()
    params={'steps':variant['steps'],'cfg_strength':variant['cfg']}
    kw={'seed':variant['seed'],'sparse_structure_sampler_params':params,'slat_sampler_params':params,'formats':['mesh'],'preprocess_image':False}
    if variant['input']=='multi':outputs=pipe.run_multi_image(ims,mode=variant['mode'],**kw)
    else:outputs=pipe.run(ims[0],**kw)
    torch.cuda.synchronize();result['inference_seconds']=time.monotonic()-t0
    mesh=outputs['mesh'][0]
    if not mesh.success:raise RuntimeError('Empty mesh decoder output')
    v=mesh.vertices.detach().cpu().numpy();f=mesh.faces.detach().cpu().numpy()
    if not np.isfinite(v).all() or not len(f):raise RuntimeError('Invalid mesh')
    np.savez_compressed(dest/'raw_geometry.npz',vertices=v,faces=f)
    tri=trimesh.Trimesh(vertices=v,faces=f,process=False);tri.export(dest/'raw_model.glb')
    result.update(status='completed',vertices=len(v),faces=len(f),bounds=tri.bounds.tolist(),watertight=bool(tri.is_watertight),peak_gpu_gib=torch.cuda.max_memory_allocated()/1024**3,
      mesh_sha256=sha(dest/'raw_model.glb'),excluded_modules_loaded=sorted(BANNED.intersection(k.split('.')[0] for k in sys.modules)))
    if result['excluded_modules_loaded']:raise RuntimeError('Excluded runtime dependency loaded')
    del outputs,mesh,v,f,tri
   except Exception as e:
    result.update(status='failed',error=str(e),traceback=traceback.format_exc());print(result['traceback'],flush=True)
   result['elapsed_seconds']=time.monotonic()-t;write(rp,result)
   setup['results'].append({'product':p['id'],'variant':variant['id'],'status':result['status']})
   print('RESULT '+json.dumps({k:result.get(k) for k in ['product','variant','status','inference_seconds','faces','peak_gpu_gib']}),flush=True)
   gc.collect();torch.cuda.empty_cache()
   if result['status']=='failed' and not args.continue_on_error:raise RuntimeError(result['error'])
 setup['excluded_modules_loaded']=sorted(BANNED.intersection(k.split('.')[0] for k in sys.modules))
 setup['restricted_extra_modules_loaded']=[k for k in sys.modules if k.startswith(('dinov2.hub.cell_dino','dinov2.hub.xray_dino'))]
 assert not setup['excluded_modules_loaded'] and not setup['restricted_extra_modules_loaded']
 setup['loaded_module_paths']={k:str(getattr(v,'__file__','')) for k,v in sorted(sys.modules.items()) if getattr(v,'__file__',None)}
 write(out/f"run_{os.environ.get('SLURM_JOB_ID',str(int(time.time())))}.json",setup)
 print('FINISHED '+str(len(setup['results'])),flush=True)

if __name__=='__main__':
 p=argparse.ArgumentParser();p.add_argument('--products');p.add_argument('--variants');p.add_argument('--parity',action='store_true');p.add_argument('--continue-on-error',action='store_true');main(p.parse_args())

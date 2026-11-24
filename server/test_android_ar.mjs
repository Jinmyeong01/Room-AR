// Exercise the WebXR page with a recorded-size mesh and simulated device events.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import vm from 'node:vm';
const page=fs.readFileSync(new URL('./android_ar.html',import.meta.url),'utf8');
const source=page.match(/<script>([\s\S]+?)<\/script>/)[1];
const raw=fs.readFileSync(new URL('./demo_assets/DESK-001.bytes',import.meta.url));
const identity=[1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1];
function browser(secure=true){
  const elements=new Map(),events={},calls=[];
  const gl=new Proxy({ COMPILE_STATUS:1, LINK_STATUS:1, getShaderParameter:()=>true,
    getProgramParameter:()=>true, getExtension:()=>null },{get:(o,k)=>o[k]??((...args)=>{calls.push([k,...args]);return {};})});
  const elem=id=>{if(!elements.has(id))elements.set(id,{textContent:'',disabled:true,hidden:true,
    addEventListener:()=>{},getContext:()=>gl});return elements.get(id);};
  const xr={requestAnimationFrame:()=>{},addEventListener:(n,f)=>{events[n]=f;},
    updateRenderState:()=>{},requestReferenceSpace:async()=>({}),requestHitTestSource:async()=>({cancel(){}}),end:async()=>events.end(),
    renderState:{baseLayer:{framebuffer:1,getViewport:()=>({x:0,y:0,width:320,height:480})}}};
  const context=vm.createContext({document:{getElementById:elem,createElement:elem},window:{isSecureContext:secure,addEventListener(){}},
    location:{port:'8766',pathname:'/ar/test/android'},navigator:{xr:{isSessionSupported:async()=>true,requestSession:async mode=>{
      assert.equal(mode,'immersive-ar');return xr;}}},XRWebGLLayer:class{},fetch:async url=>({ok:true,json:async()=>({name:'책상',widthMm:1000,heightMm:740,depthMm:600}),
    arrayBuffer:async()=>raw.buffer.slice(raw.byteOffset,raw.byteOffset+raw.byteLength)}),Float32Array,Uint32Array,DataView});
  vm.runInContext(source,context);return {elem,xr,events,context,calls};
}
const b=browser();await new Promise(resolve=>setImmediate(resolve));
assert.equal(b.elem('start').disabled,false);assert.equal(b.elem('name').textContent,'책상');
const size=vm.runInContext('Array.from({length:3},(_,k)=>{let l=Infinity,h=-Infinity;for(let i=k;i<points.length;i+=3){l=Math.min(l,points[i]);h=Math.max(h,points[i]);}return [l,h]})',b.context);
assert.ok(Math.abs(size[0][1]-size[0][0]-1)<1e-6 && Math.abs(size[1][0])<1e-6 && Math.abs(size[1][1]-.74)<1e-6 && Math.abs(size[2][1]-size[2][0]-.6)<1e-6);
await b.elem('start').onclick();
assert.ok(b.events.select);assert.equal(b.elem('hud').hidden,false);
const m=Float32Array.from(identity);m[12]=.8;m[14]=-1.3;
const rotation=Float32Array.from(identity);rotation[5]=0;
b.context.frameData={session:b.xr,getViewerPose:()=>({views:[{projectionMatrix:identity,transform:{inverse:{matrix:identity}}}]}),
  getHitTestResults:()=>[{getPose:()=>({transform:{matrix:rotation}})},{getPose:()=>({transform:{matrix:m}})}]};
vm.runInContext('frame(0,frameData)',b.context);b.events.select();
assert.equal(vm.runInContext('placed[12]',b.context),m[12]);
b.elem('rotate').onclick();assert.equal(vm.runInContext('angle',b.context),Math.PI/4);
b.context.frameData.getHitTestResults=()=>[];vm.runInContext('frame(1,frameData)',b.context);
assert.equal(vm.runInContext('target',b.context),null);assert.equal(vm.runInContext('placed[14]',b.context),m[14]);
await b.elem('end').onclick();assert.equal(vm.runInContext('session',b.context),null);
const insecure=browser(false);assert.equal(insecure.elem('start').disabled,true);assert.equal(insecure.elem('usb').hidden,false);
console.log('PASS Android WebXR simulation: secure-context gate, real mesh dimensions, immersive session, horizontal floor hit, tap, retained pose, rotation, exit.');

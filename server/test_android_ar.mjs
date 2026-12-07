// Exercise the WebXR page with a recorded-size mesh and simulated device events.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
const page=fs.readFileSync(new URL('./android_ar.html',import.meta.url),'utf8');
const source=page.match(/<script>([\s\S]+?)<\/script>/)[1];
const appearances=JSON.parse(fs.readFileSync(new URL('../app/Assets/Resources/FurnitureAppearances.json',import.meta.url),'utf8')).items;
const finish=appearances.find(a=>a.id==='DESK-001');
const raw=fs.readFileSync(new URL('./demo_assets/DESK-001.bytes',import.meta.url));
const identity=[1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1];
function browser(secure=true,allowOrientation=true,item={name:'책상',widthMm:1000,heightMm:740,depthMm:600},mesh=raw){
  const elements=new Map(),events={},calls=[];
  const gl=new Proxy({ COMPILE_STATUS:1, LINK_STATUS:1, getShaderParameter:()=>true,
    getProgramParameter:()=>true, getExtension:()=>null, getUniformLocation:(_,key)=>key },{get:(o,k)=>o[k]??((...args)=>{calls.push([k,...args]);return {};})});
  const makeElement=id=>({textContent:'',disabled:true,hidden:true,children:[],attrs:{},
    value:id==='camera-direction'?'auto':'',listeners:{},addEventListener(name,handler){this.listeners[name]=handler;},
    setAttribute(name,value){this.attrs[name]=value;},appendChild(child){this.children.push(child);},getContext:()=>gl});
  const elem=id=>{if(!elements.has(id))elements.set(id,makeElement(id));return elements.get(id);};
  const xr={requestAnimationFrame:()=>{},addEventListener:(n,f)=>{events[n]=f;},
    updateRenderState:()=>{},requestReferenceSpace:async name=>({addEventListener:(n,f)=>{events[name+'-'+n]=f;}}),requestHitTestSource:async()=>({cancel(){}}),end:async()=>events.end(),
    renderState:{baseLayer:{framebuffer:1,getViewport:()=>({x:0,y:0,width:320,height:480})}}};
  const directionRequests=[];
  const orientation={type:'portrait-primary',addEventListener(){},
    async lock(type){directionRequests.push(type);if(!allowOrientation)throw new Error('denied');this.type=type+'-primary';},
    unlock(){directionRequests.push('unlock');}};
  const doc={getElementById:elem,createElement:makeElement,fullscreenElement:null,
    documentElement:{async requestFullscreen(){doc.fullscreenElement=this;}},
    async exitFullscreen(){this.fullscreenElement=null;}};
  const context=vm.createContext({atob,document:doc,window:{isSecureContext:secure,screen:{orientation},addEventListener(){}},
    location:{port:'8766',pathname:'/ar/test/android'},navigator:{xr:{isSessionSupported:async()=>true,requestSession:async mode=>{
      assert.equal(mode,'immersive-ar');return xr;}}},XRWebGLLayer:class{},fetch:async url=>({ok:true,json:async()=>item,
    arrayBuffer:async()=>mesh.buffer.slice(mesh.byteOffset,mesh.byteOffset+mesh.byteLength)}),Float32Array,Uint32Array,DataView});
  vm.runInContext(source,context);return {elem,xr,events,context,calls,directionRequests,doc};
}
const b=browser(true,true,{name:'책상',widthMm:1000,heightMm:740,depthMm:600,appearance:finish});await new Promise(resolve=>setImmediate(resolve));
assert.equal(b.elem('start').disabled,false);assert.equal(b.elem('name').textContent,'책상');
assert.deepEqual(JSON.parse(vm.runInContext('JSON.stringify(finish.palette)',b.context)),
 finish.palette.map(c=>[1,3,5].map(i=>parseInt(c.slice(i,i+2),16))));
assert.deepEqual(Buffer.from(vm.runInContext('finish.slots',b.context)),Buffer.from(finish.faceMaterials,'base64'));
const size=vm.runInContext('Array.from({length:3},(_,k)=>{let l=Infinity,h=-Infinity;for(let i=k;i<points.length;i+=3){l=Math.min(l,points[i]);h=Math.max(h,points[i]);}return [l,h]})',b.context);
assert.ok(Math.abs(size[0][1]-size[0][0]-1)<1e-6 && Math.abs(size[1][0])<1e-6 && Math.abs(size[1][1]-.74)<1e-6 && Math.abs(size[2][1]-size[2][0]-.6)<1e-6);
assert.equal(b.elem('orientation-options').hidden,false);
b.elem('camera-direction').value='landscape';
await b.elem('camera-direction').onchange();
assert.deepEqual(b.directionRequests,['landscape']);
assert.equal(b.doc.fullscreenElement,b.doc.documentElement);
await b.elem('start').onclick();
assert.ok(b.events.select);assert.equal(b.elem('hud').hidden,false);
const m=Float32Array.from(identity);m[12]=.8;m[14]=-1.3;
const rotation=Float32Array.from(identity);rotation[5]=0;
b.context.frameData={session:b.xr,getViewerPose:()=>({views:[{projectionMatrix:identity,transform:{inverse:{matrix:identity}}}]}),
  getHitTestResults:()=>[{getPose:()=>({transform:{matrix:rotation}})},{getPose:()=>({transform:{matrix:m}})}]};
vm.runInContext('frame(0,frameData)',b.context);b.events.select();
assert.equal(vm.runInContext('placed[12]',b.context),m[12]);
await b.elem('turn').onclick();
assert.equal(b.elem('camera-direction').value,'portrait');
assert.equal(b.directionRequests.at(-1),'portrait');
assert.equal(vm.runInContext('placed[12]',b.context),m[12]);
assert.equal(vm.runInContext('angle',b.context),0);
let prevented=false;b.elem('turn').listeners.beforexrselect({preventDefault:()=>{prevented=true;}});assert.ok(prevented);
b.elem('rotate').onclick();assert.equal(vm.runInContext('angle',b.context),Math.PI/4);
b.context.frameData.getHitTestResults=()=>[];vm.runInContext('frame(1,frameData)',b.context);
assert.equal(vm.runInContext('target',b.context),null);assert.equal(vm.runInContext('placed[14]',b.context),m[14]);
await b.elem('end').onclick();assert.equal(vm.runInContext('session',b.context),null);
assert.equal(b.directionRequests.at(-1),'unlock');assert.equal(b.doc.fullscreenElement,null);
const unsupported=browser(true,false);await new Promise(resolve=>setImmediate(resolve));
unsupported.elem('camera-direction').value='landscape';await unsupported.elem('camera-direction').onchange();
assert.match(unsupported.elem('orientation-info').textContent,/자동 회전.*가로/);
await unsupported.elem('start').onclick();assert.ok(unsupported.events.select);
await unsupported.elem('end').onclick();
const insecure=browser(false);assert.equal(insecure.elem('start').disabled,true);assert.equal(insecure.elem('usb').hidden,false);
console.log('PASS Android WebXR simulation: secure-context gate, real mesh dimensions, immersive session, horizontal floor hit, tap, retained pose, model rotation, portrait/landscape switching without losing anchors, rejected orientation fallback, exit.');

// Use two copies of the registered desk mesh, transformed and merged as the Mac exporter does.
function pairedDesk(){
 const vertices=raw.readUInt32LE(4),triangles=raw.readUInt32LE(8),size=[1,.74,.6],stride=vertices*3;
 const points=Array.from({length:stride},(_,i)=>raw.readFloatLE(12+4*i));
 const lo=[0,1,2].map(k=>Math.min(...points.filter((_,i)=>i%3===k)));
 const hi=[0,1,2].map(k=>Math.max(...points.filter((_,i)=>i%3===k)));
 const pivot=[(lo[0]+hi[0])/2,lo[1],(lo[2]+hi[2])/2];
 const mesh=Buffer.alloc(12+2*12*(vertices+triangles));
 mesh.writeUInt32LE(0x31564d52);mesh.writeUInt32LE(vertices*2,4);mesh.writeUInt32LE(triangles*2,8);
 const items=[];
 for(let copy=0;copy<2;copy++){
  const x=copy?1:-1;
  for(let i=0;i<stride;i++){
   const k=i%3,v=size[k]*(points[i]-pivot[k])/(hi[k]-lo[k])+(k===0?x:0);
   mesh.writeFloatLE(v,12+4*(i+copy*stride));
  }
  for(let i=0;i<triangles*3;i++)mesh.writeUInt32LE(raw.readUInt32LE(12+4*(stride+i))+copy*vertices,12+4*(2*stride+copy*triangles*3+i));
  items.push({name:'같은 책상',x,z:0,width:1,depth:.6,yaw:0,firstTriangle:copy*triangles,triangleCount:triangles});
 }
 return {mesh,details:{name:'가구 배치 · 2개',widthMm:3000,heightMm:740,depthMm:600,
  layout:{items,floor:{outline:[{x:-3,z:-2},{x:3,z:-2},{x:3,z:2},{x:-3,z:2}]}}}};
}
const pair=pairedDesk(),baseSlots=Buffer.from(finish.faceMaterials,'base64');
pair.details.appearance={palette:finish.palette,faceMaterials:Buffer.concat([baseSlots,baseSlots]).toString('base64')};
const g=browser(true,true,pair.details,pair.mesh);
await new Promise(r=>setImmediate(r));assert.equal(g.elem('start').disabled,false);
const buttons=g.elem('item-list').children;
assert.deepEqual(buttons.map(x=>x.textContent),['배치 전체','같은 책상 1','같은 책상 2']);
await g.elem('start').onclick();
const at=Float32Array.from(identity);at[12]=2;at[14]=-3;
g.context.frameData={session:g.xr,getViewerPose:()=>({views:[{projectionMatrix:identity,transform:{inverse:{matrix:identity}}}]}),
 getHitTestResults:()=>[{getPose:()=>({transform:{matrix:at}})}]};
const evaluate=code=>vm.runInContext(code,g.context);
let timestamp=0;const redraw=(dt=16)=>evaluate('frame('+(timestamp+=dt)+',frameData)');
const snapshot=()=>JSON.parse(evaluate('JSON.stringify(edited)'));
redraw();g.events.select();
assert.ok(g.elem('confirm-floor').disabled);assert.ok(!evaluate('placed'));
redraw(410);assert.ok(!g.elem('confirm-floor').disabled);
g.events.select();assert.ok(!evaluate('placed'));
g.elem('confirm-floor').onclick();
at[13]=.54;redraw();g.events.select();assert.ok(!evaluate('placed'));
at[13]=.04;redraw();g.events.select();assert.equal(evaluate('placed[13]'),0);
assert.equal(g.elem('item-tools').hidden,false);
const initial=snapshot();
// Move the group as a rigid frame and then move just the second desk inside that group.
g.elem('rotate').onclick();assert.equal(evaluate('angle'),Math.PI/4);
g.elem('choose-item').onclick();buttons[2].onclick();
assert.equal(g.elem('choose-item').textContent,'편집 대상 · 같은 책상 2');
function aim(x,z,y=0){
 const theta=evaluate('angle');
 at[12]=2+x*Math.cos(theta)-z*Math.sin(theta);at[13]=y;at[14]=-3-x*Math.sin(theta)-z*Math.cos(theta);
 redraw();
}
g.elem('move-item').onclick();aim(-1,0);
assert.ok(g.elem('move-item').disabled);assert.match(g.elem('hint').textContent,/겹칩니다/);g.events.select();
assert.deepEqual(snapshot(),initial);
aim(3,0);assert.ok(g.elem('move-item').disabled);assert.match(g.elem('hint').textContent,/방 안/);
aim(.5,1,.5);assert.ok(g.elem('move-item').disabled);
aim(.5,1);assert.ok(!g.elem('move-item').disabled);
assert.deepEqual(snapshot(),initial);g.elem('move-item').onclick();
const after=snapshot();
assert.deepEqual(after[0],initial[0]);assert.ok(Math.abs(after[1].x-.5)<1e-5&&Math.abs(after[1].z-1)<1e-5);
assert.equal(evaluate('placed[12]'),2);assert.equal(evaluate('placed[14]'),-3);
g.elem('rotate').onclick();assert.equal(snapshot()[1].yaw,45);assert.deepEqual(snapshot()[0],initial[0]);
const committed=snapshot();g.elem('move-item').onclick();aim(1.5,.3);g.elem('cancel-move').onclick();assert.deepEqual(snapshot(),committed);
// An untouched triangle range and the selected one render as separate calls sharing one vertex buffer.
g.calls.length=0;redraw();
const draws=g.calls.filter(c=>c[0]==='drawArrays');const count=pair.details.layout.items[0].triangleCount*3;
assert.deepEqual(draws.map(c=>c.slice(-2)),[[0,count],...Array.from({length:5},()=>[count,count])]);
assert.deepEqual(g.calls.filter(c=>c[0]==='uniform1f'&&c[1]==='solid').map(c=>c[2]),[0,1,1,1,1,0]);
assert.deepEqual(g.calls.filter(c=>c[0]==='depthMask').map(c=>c[1]),[false,true]);
const transformed=evaluate('Array.from(editTransform(layout.items[1],edited[1]))');
assert.ok(Math.abs(transformed[0]+transformed[12]-.5)<1e-5&&Math.abs(transformed[2]+transformed[14]+1)<1e-5);
g.elem('choose-item').onclick();buttons[0].onclick();g.elem('move-item').onclick();
aim(-1,.5,.55);g.events.select();assert.equal(evaluate('placed[12]'),2);assert.ok(g.elem('move-item').disabled);
aim(-1,.5,.04);g.elem('move-item').onclick();assert.equal(evaluate('placed[13]'),0);
assert.deepEqual(snapshot(),committed);
g.elem('reset-floor').onclick();assert.equal(evaluate('placed'),null);assert.deepEqual(snapshot(),committed);
at[13]=-.40;redraw();redraw(500);g.elem('confirm-floor').onclick();redraw();g.events.select();
assert.ok(Math.abs(evaluate('placed[13]')+.40)<.0001);
g.events['local-reset']();assert.equal(evaluate('floorReference'),null);assert.ok(!evaluate('placed'));
// A device-provided anchor may refine its estimate; the room follows it without re-anchoring to a bed.
g.context.XRRigidTransform=class {constructor(position,orientation){Object.assign(this,{position,orientation});}};
let deleted=0;const physicalAnchor={anchorSpace:{},delete(){deleted++;}};
g.context.frameData.createAnchor=async()=>physicalAnchor;
const trackedFloor=Float32Array.from(identity);trackedFloor[13]=-.38;
g.context.frameData.getPose=()=>({transform:{matrix:trackedFloor}});
redraw();redraw(500);g.elem('confirm-floor').onclick();redraw();
await new Promise(r=>setImmediate(r));
redraw();g.events.select();assert.ok(Math.abs(evaluate('placed[13]')+.38)<1e-5);
at[13]=.50;trackedFloor[13]=-.37;redraw();
assert.equal(evaluate('target'),null);assert.ok(Math.abs(evaluate('placed[13]')+.37)<1e-5);
g.context.frameData.getPose=()=>null;redraw();assert.equal(evaluate('tracking'),false);
g.elem('reset-floor').onclick();assert.equal(deleted,1);assert.equal(evaluate('placed'),null);
await g.elem('end').onclick();assert.deepEqual(snapshot(),initial);
// Concave notch and gaps in a union of floor rectangles must reject a footprint even if its corners look valid.
const u=[[-2,-2],[2,-2],[2,2],[.25,2],[.25,-1],[-.25,-1],[-.25,2],[-2,2]].map(([x,z])=>({x,z}));
g.context.testFloor={outline:u};
assert.match(evaluate('layout.floor=testFloor;issue(1,{x:0,z:0,yaw:0})'),/방 안/);
g.context.testFloor={rects:[{x:-2,z:-2,width:1.75,depth:4},{x:.25,z:-2,width:1.75,depth:4}]};
assert.match(evaluate('layout.floor=testFloor;issue(1,{x:0,z:0,yaw:0})'),/방 안/);
assert.equal(evaluate('issue(1,{x:.75,z:0,yaw:0})'),'');
const malformed=structuredClone(pair.details);malformed.layout.items[1].firstTriangle++;
const rejected=browser(true,true,malformed,pair.mesh);await new Promise(r=>setImmediate(r));
assert.equal(rejected.elem('start').disabled,true);assert.match(rejected.elem('message').textContent,/배치 편집 정보/);
console.log('PASS camera layout: two duplicate product meshes, per-instance transforms after group rotation, explicit bare floor confirmation, mattress rejected for all moves, recalibration, anchor refinement/loss, overlaps and floor holes, retained neighbors, rigid group move and session reset.');


// An exported gallery exercises the same details.json and RMV files that Android actually opens.
if (process.argv[2]) {
  const gallery = process.argv[2];
  let checked = 0;
  for (const folder of fs.readdirSync(gallery, {withFileTypes:true})) {
    if (!folder.isDirectory()) continue;
    const dir = path.join(gallery, folder.name);
    const info = JSON.parse(fs.readFileSync(path.join(dir, 'details.json'), 'utf8'));
    const raw = fs.readFileSync(path.join(dir, 'mesh.rmv'));
    const page = browser(true, true, info, raw);
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(page.elem('start').disabled, false, folder.name);
    await page.elem('start').onclick();
    const rgb = page.calls.find(([method, target, data]) =>
      method === 'bufferData' && data?.BYTES_PER_ELEMENT === 1)?.[2];
    const faces = raw.readUInt32LE(8);
    assert.equal(rgb?.length, faces * 9, folder.name + ' vertex colors');
    const palette = info.appearance.palette.map(c => Buffer.from(c.slice(1), 'hex'));
    const slots = Buffer.from(info.appearance.faceMaterials, 'base64');
    for (let i=0; i<faces; i++) {
      const expected = palette[slots.length ? slots[i] : 0];
      for (let j=0; j<9; j++) {
        if (rgb[9*i+j] !== expected[j%3]) assert.fail(folder.name + ' RGB mismatch at face ' + i);
      }
    }
    await page.elem('end').onclick();
    checked++;
  }
  assert.ok(checked > 0, 'No Android AR models found');
  console.log('PASS Android WebXR vertex color buffers for ' + checked + ' exported models.');
}

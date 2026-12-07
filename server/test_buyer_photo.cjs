// Drive the actual buyer controls across retries, revision races, approval and device relaunch.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {JSDOM} = require('jsdom');

async function main() {
    const owner = '6'.repeat(64), first = '1'.repeat(64), second = '2'.repeat(64);
    const read = name=>fs.readFileSync(path.join(__dirname,name),'utf8');
    const html=read('buyer_photo.html').replace('<script src="/buyer/mesh-preview.js"></script>',
        ()=>'<script>'+read('mesh-preview.js')+'</script>');
    const mesh=Buffer.alloc(12+12*4+12*2);
    mesh.write('RMV1');mesh.writeUInt32LE(4,4);mesh.writeUInt32LE(2,8);
    [0,0,0,0,1,0,1,0,0,0,0,1].forEach((v,i)=>mesh.writeFloatLE(v,12+i*4));
    [0,1,2,0,2,3].forEach((v,i)=>mesh.writeUInt32LE(v,60+i*4));
    let model, received=0, attempts=0, unavailable=true, cooldown=false, arCount=0, confirms=0, drawn=0;
    let latestNote='', returnStaleMesh=false;
    function open(fragment) {
        const dom=new JSDOM(html, {
            url:'https://room.example/buyer/photo'+fragment,runScripts:'dangerously',pretendToBeVisual:true,
            beforeParse(w) {
                w.localStorage.setItem('room-ar-buyer-owner-v1', fragment?'a'.repeat(64):owner);
                w.URL.createObjectURL=()=>'blob:preview';w.URL.revokeObjectURL=()=>{};
                w.HTMLElement.prototype.scrollIntoView=()=>{};
                w.HTMLCanvasElement.prototype.getContext=()=>({clearRect(){},beginPath(){},moveTo(){},lineTo(){},fill(){drawn++;}});
                w.fetch=async(url,opts)=>{
                    assert.equal(w.location.hash,'');
                    assert.equal(opts.headers.Authorization,'Bearer '+owner);
                    const route=url.slice('/api/buyer/models'.length), method=opts.method;
                    const json=(v,status=200)=>Response.json(v,{status});
                    if (!route) return json({models:model?[model]:[]});
                    const [,id,action] = route.split('/');
                    if(method==='PUT') {
                        const fields=JSON.parse(opts.body);
                        assert.equal(model,undefined);
                        assert.deepEqual(fields,{name:'테스트 의자',widthMm:440,depthMm:500,heightMm:800});
                        model={...fields,id,state:'idle',revision:0,visualMeshSha256:'',measured:true};
                        return json(model);
                    }
                    assert.equal(id,model.id);
                    if (!action) return json(model);
                    if (action==='photo' && method==='POST') {
                        attempts++;
                        assert.ok(opts.body instanceof w.Blob);
                        assert.equal(opts.headers['Content-Type'],'image/png');
                        if(unavailable) return json({error:'GPU 연결이 필요합니다.'},503);
                        received++;model.state='queued';return json(model,202);
                    }
                    if (action==='photo') return {ok:true,blob:async()=>new w.Blob(['photo'],{type:'image/png'})};
                    if (action.startsWith('mesh?')) {
                        assert.equal(action,'mesh?revision='+model.revision);
                        return new Response(mesh, {headers:{ETag:'"'+(returnStaleMesh?first:model.visualMeshSha256)+'"'}});
                    }
                    const payload=JSON.parse(opts.body);
                    if(cooldown) {
                        cooldown=false;
                        assert.equal(payload.revision,1);
                        model.state='review';model.revision=2;model.visualMeshSha256=second;model.developerNote='좌판 두께를 줄였습니다.';
                        return json({error:'새 버전이 도착했습니다.'},409);
                    }
                    assert.equal(payload.revision,model.revision);
                    assert.equal(payload.visualMeshSha256,model.visualMeshSha256);
                    if (action==='ar') {
                        arCount++;
                        return json({url:'http://192.168.1.8:8100/ar/xyz',qrUrl:'http://192.168.1.8:8100/ar/xyz/qr.png'});
                    }
                    if(action==='correction') {
                        model.state='correction_requested';model.note=latestNote=payload.note;return json(model);
                    }
                    if(action==='confirm') {confirms++;model.state='confirmed';return json(model);}
                    throw Error('unexpected route '+url);
                };
            }
        });
        return dom.window;
    }
    const until=async(fn,desc)=>{
        for(let i=0;i<120;i++) {if(fn())return;await new Promise(r=>setTimeout(r,5));}
        throw Error('Timeout · '+desc);
    };
    let w=open('#owner='+owner);
    let el=id=>w.document.getElementById(id), busy=()=>w.eval('active');
    const submit=id=>el(id).dispatchEvent(new w.Event('submit',{cancelable:true}));
    try {
        await until(()=>!busy(),'initial list');
        const file=new w.File(['chair'],'의자.png',{type:'image/png'});
        Object.defineProperty(el('file'),'files',{value:[file]}); el('file').required=false;
        el('name').value='테스트 의자';el('width').value='44';
        el('file').dispatchEvent(new w.Event('change'));
        await until(()=>!busy(),'partial dimensions');
        assert.equal(model,undefined);assert.match(el('error').textContent,/모두/);
        el('depth').value='50';el('height').value='80';
        submit('upload');
        await until(()=>!busy(),'unavailable GPU');
        assert.match(el('error').textContent,/GPU/);
        assert.equal(received,0);
        unavailable=false;el('resume').click();el('resume').click();
        await until(()=>!busy(),'retry queued');
        assert.equal(received,1);assert.equal(attempts,2);
        model.state='failed';model.message='작업 실행 실패';await w.poll();
        assert.match(el('substate').textContent,/실패/);
        w.close();w=open('');
        await until(()=>!busy(),'restored history');
        assert.equal(el('resume').hidden,false);
        el('resume').click();await until(()=>!busy(),'failed retry using stored photo');
        assert.equal(received,2);
        model.state='review';model.revision=1;model.visualMeshSha256=first;
        await w.poll();
        assert.ok(drawn>0);assert.equal(el('canvas').hidden,false);assert.equal(el('confirm').disabled,false);
        assert.match(el('sizeInfo').textContent,/44 × 깊이 50/);
        el('ar').click();await until(()=>!busy(),'phone link');
        assert.equal(arCount,1);assert.match(el('qr').src,/192.168.1.8.*qr.png$/);
        el('correct').click();el('note').value='좌판을 더 얇게 해주세요.';
        await w.poll();assert.equal(el('note').value,'좌판을 더 얇게 해주세요.');
        submit('revisionForm');await until(()=>!busy(),'correction');
        assert.equal(latestNote,'좌판을 더 얇게 해주세요.');assert.equal(el('confirm').hidden,true);
        // A stale tab tries to confirm v1 after the developer has delivered v2.
        model.state='review';await w.poll();cooldown=true;returnStaleMesh=true;
        el('confirm').click();await until(()=>!busy(),'stale approval');
        assert.equal(confirms,0);assert.equal(el('confirm').disabled,true);
        assert.equal(el('phone').hidden,true);
        returnStaleMesh=false;await w.poll();
        assert.match(el('developerNote').textContent,/좌판 두께/);
        el('confirm').click();await until(()=>!busy(),'approval of displayed v2');
        assert.equal(confirms,1);assert.equal(model.state,'confirmed');
        assert.equal(el('confirm').hidden,true);assert.equal(el('ar').disabled,false);
        el('new').click();assert.equal(el('review').hidden,true);
        el('models').querySelector('button').click();
        await until(()=>!busy(),'reopen confirmed model');
        assert.match(el('state').textContent,/확정됨/);
        console.log('Buyer photo UI: native owner, upload recovery, actual mesh draw, versioned AR, revision request, updated approval and history passed.');
    } finally {w.close();}
}
main().catch(e=>{console.error(e);process.exitCode=1;});

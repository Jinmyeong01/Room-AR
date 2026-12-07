// Developer notification and correction flow, including stale updates and private credentials.
const {JSDOM} = require('jsdom');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

async function main() {
    const token = 'developer-test-key';
    const api = '/api/developer/corrections';
    const first = {id:'1'.repeat(32),name:'책상 <img>',state:'correction_requested',revision:1,
        visualMeshSha256:'3'.repeat(64),note:'앞다리 간격을 좁혀 주세요.',developerNote:'',
        measured:true,widthMm:1000,depthMm:700,heightMm:750,updatedAt:'2026-12-04 04:55:34'};
    const second = {...first,id:'2'.repeat(32),name:'테이블',state:'confirmed',note:'',kind:'confirmed'};
    let requests = [first,second], uploads=0, unauthorized=false, pendingPhoto;
    const banners=[];
    const ticket={id:'9'.repeat(32),name:'KIVIK',type:'의자',option:'그레이',question:'등받이를 확인해 주세요.',reply:null};
    const uploaded = new Uint8Array([82,77,86,49]);
    const page = fs.readFileSync(path.join(__dirname,'developer.html'),'utf8');
    const dom = new JSDOM(page,{url:'http://127.0.0.1:8765/developer#token='+token,runScripts:'dangerously',
        pretendToBeVisual:true,beforeParse(w) {
            w.Notification = class {
                static permission = 'default';
                static async requestPermission() {this.permission='granted';return this.permission}
                constructor(title, options) {banners.push({title,...options})}
            };
            w.RoomMeshPreview = () => ({setMesh(){},clear(){}});
            w.URL.createObjectURL = () => 'blob:http://127.0.0.1/test';
            w.URL.revokeObjectURL = () => {};
            w.fetch = async (url,{headers,method='GET',body,credentials}) => {
                assert.equal(credentials,'omit');
                assert.equal(headers.Authorization,'Bearer '+token);
                assert(!url.includes(token));
                if (unauthorized) return Response.json({error:'Invalid key'},{status:401});
                if (url==='/api/developer/seller-inquiries') return Response.json({inquiries:[ticket]});
                if (url==='/api/developer/seller-inquiries/'+ticket.id+'/reply' && method==='POST'){
                    ticket.reply=JSON.parse(body).reply; return Response.json({answered:true});
                }
                if (url===api) return Response.json({requests});
                const entry=requests.find(r=>url.startsWith(api+'/'+r.id+'/'));
                assert(entry,'route includes correct item');
                if (url.endsWith('/photo')) {
                    if (pendingPhoto && entry.id === first.id) await pendingPhoto;
                    return new Response('image',{headers:{'Content-Type':'image/png'}});
                }
                if (url.endsWith('/mesh') && method==='GET')
                    return new Response(uploaded,{headers:{ETag:'"'+entry.visualMeshSha256+'"'}});
                if (url.endsWith('/mesh') && method==='PUT') {
                    assert.equal(entry.id,first.id);
                    assert.equal(headers['X-Expected-Revision'],'1');
                    assert.equal(headers['X-Expected-Mesh'],first.visualMeshSha256);
                    assert.equal(decodeURIComponent(headers['X-Developer-Note']),'다리 간격을 조정했습니다.');
                    assert.equal(headers['Content-Type'],'model/gltf-binary');
                    assert.equal(body.name,'edited.glb');
                    uploads++;
                    requests=[{...first,state:'review',revision:2,visualMeshSha256:'5'.repeat(64),developerNote:'다리 간격을 조정했습니다.'},second];
                    return Response.json(requests[0]);
                }
                throw Error('Unexpected route '+url);
            };
        }});
    try {
        const w=dom.window, el=id=>w.document.getElementById(id);
        async function until(predicate) {
            for(let i=0;i<100;i++){if(predicate())return;await new Promise(resolve=>setTimeout(resolve,5))}
            assert.fail('timed out: '+el('status').textContent);
        }
        await until(()=>!el('photo').hidden && !el('model').hidden);
        assert.equal(el('sellerQuestion').textContent,ticket.question);
        el('replyText').value='사진과 비교했습니다.';
        el('sellerReply').dispatchEvent(new w.Event('submit',{cancelable:true}));
        await until(()=>el('sellerAnswer').textContent.includes('사진과 비교했습니다.'));
        assert.equal(w.location.hash,'');
        assert.equal(w.localStorage.length+w.sessionStorage.length,0);
        assert.equal(el('itemName').textContent,first.name);
        assert.equal(el('itemName').children.length,0);
        assert.equal(el('note').textContent,first.note);
        assert.equal(el('notifications').children.length,2);
        assert.match(w.document.title,/\(1\)/);
        el('notifications').querySelectorAll('button')[1].click();
        await until(()=>el('itemName').textContent===second.name);
        assert(el('correction').hidden);
        let release;
        pendingPhoto=new Promise(resolve=>{ release=resolve; });
        el('notifications').querySelectorAll('button')[0].click();
        await until(()=>el('itemName').textContent===first.name);
        el('notifications').querySelectorAll('button')[1].click();
        release(); pendingPhoto=undefined;
        await until(()=>!el('photo').hidden);
        assert.equal(el('itemName').textContent,second.name);
        el('notifications').querySelectorAll('button')[0].click();
        await until(()=>!el('model').hidden && !el('correction').hidden);
        el('response').value='다리 간격을 조정했습니다.';
        const file=new w.File([uploaded],'edited.glb',{type:'model/gltf-binary'});
        Object.defineProperty(el('replacement'),'files',{value:[file]});
        el('replacement').dispatchEvent(new w.Event('change'));
        assert.equal(el('send').disabled,false);
        const submit = () => el('correction').dispatchEvent(new w.Event('submit',{cancelable:true}));
        submit(); submit();
        await until(()=>el('reply').textContent.includes('조정') && el('correction').hidden);
        assert.equal(uploads,1);
        assert.match(el('itemMeta').textContent,/버전 2/);
        assert.match(el('status').textContent,/구매자가 같은 화면에서/);
        assert(!w.document.title.includes('(1)'));
        assert.equal(banners.length,0,'no unsolicited desktop prompts');
        el('alerts').click();
        await until(()=>el('alerts').textContent.includes('끄기'));
        Object.defineProperty(w.document,'hidden',{value:true,configurable:true});
        requests=[{...requests[0],state:'confirmed'},second];
        await w.refresh();
        assert.equal(banners.length,1);
        assert.match(banners[0].body,/구매자 확정 1건/);
        await w.refresh(); assert.equal(banners.length,1,'repeated refresh must not duplicate alerts');
        el('alerts').click();
        unauthorized=true; el('refresh').click();
        await until(()=>el('workspace').hidden);
        assert.equal(el('notifications').children.length,0);
        assert(!el('login').hidden);
        assert.equal(el('photo').getAttribute('src'),null);
        assert.equal(el('key').value,'');
        console.log('PASS developer private launch, queue, selection, revision upload, confirmation and credential expiry');
    } finally {dom.window.close()}
}
main().catch(err=>{console.error(err);process.exitCode=1});

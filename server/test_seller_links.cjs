// Product pages pasted into the photo field must be recoverable without losing the selected file.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const {JSDOM} = require('jsdom');

async function main() {
    const product = 'https://www.ikea.com/kr/ko/p/kivik-1-seat-sofa-bed-tresund-anthracite-s69470244/';
    const other = 'https://www.ikea.com/kr/ko/p/linnmon-adils-table-white-s09246408/';
    const jpg = 'https://images.example/furniture.jpg';
    const extra = 'https://images.example/furniture-detail.jpg';
    const calls = [];
    let offline = false;
    const dom = new JSDOM(fs.readFileSync(path.join(__dirname, 'seller.html'), 'utf8'), {
        url: 'https://registry.example/seller', runScripts: 'dangerously', beforeParse(w) {
            w.fetch = async (url, opts) => {
                const data = JSON.parse(opts.body);
                calls.push({url, data});
                if (url === '/api/seller/inspect') {
                    assert.equal(data.url, product);
                    if (offline) return Response.json({error:'판매 페이지 연결 실패'}, {status:400});
                    return Response.json({source: product, type:'침대', name:'KIVIK', option:'테스트 옵션', widthMm:900,
                        depthMm:970, heightMm:860, categoryChoices:['의자','침대'],seatMm:430,
                        photos:[jpg, extra], dataSource:'판매 페이지'});
                }
                assert.equal(url,'/api/seller/drafts');
                return Response.json({id:'1'.repeat(32)}, {status:201});
            };
        }
    });
    try {
        const w=dom.window, get=id=>w.document.getElementById(id);
        const enter=(id,value,event='change')=>{get(id).value=value;get(id).dispatchEvent(new w.Event(event));};
        async function click(id) { get(id).click(); await new Promise(resolve=>setImmediate(resolve)); }
        const active=()=>w.document.activeElement.id;
        get('token').value='test-key';
        const file=new w.File(['local input'], 'KIVIK.jpg', {type:'image/jpeg'});
        Object.defineProperty(get('inputPhoto'), 'files', {value:[file]});
        enter('photos',product+'\n'+jpg+'\n'+product);
        assert.equal(get('productLinkHelp').hidden,false);
        assert.equal(get('useProductLink').hidden,false);
        assert.deepEqual([...get('gallery').children].map(image=>image.src),[jpg]);
        await click('generate');
        assert.equal(calls.length,0);
        assert.equal(active(),'useProductLink');
        get('name').value='내 키비크';
        enter('unit','cm');
        get('depthMm').value='92';
        await click('useProductLink');
        assert.equal(get('inputPhoto').files[0],file);
        assert.equal(get('source').value,product);
        assert.equal(get('productLinkHelp').hidden,true);
        assert.equal(get('type').value,'');
        await click('save');
        assert.equal(active(),'type');
        enter('type','침대');
        assert.ok(get('underBedClearanceMm'));assert.equal(get('seatMm'),null);
        assert.equal(get('bedHeight').hidden,false);
        enter('type','의자');
        assert.equal(get('seatMm').value,'43');assert.equal(get('underBedClearanceMm'),null);
        assert.equal(get('bedHeight').hidden,true);
        assert.equal(get('name').value,'내 키비크');
        assert.deepEqual(['widthMm','depthMm','heightMm'].map(k=>get(k).value), ['90','92','86']);
        assert.equal(get('measurementSource').value,'seller');
        assert.equal(get('photos').value,jpg);
        assert.deepEqual([...get('gallery').querySelectorAll('img')].map(image=>image.src),[jpg,extra]);
        await click('save');
        assert.deepEqual(calls[1].data.photos,[jpg,extra]);
        assert.equal(calls[1].data.source,product);
        assert.equal(calls[1].data.depthMm,920);
        assert.equal(calls[1].data.seatMm,430);
        assert.equal(calls[1].data.type,'의자');
        await click('reset');
        enter('photos',product+'\n'+other);
        assert.equal(get('useProductLink').hidden,true);
        assert.equal(get('gallery').children.length,0);
        enter('photos',product);enter('source',other);
        assert.equal(get('useProductLink').hidden,true);
        await click('generate');assert.equal(active(),'photos');assert.equal(get('source').value,other);
        enter('source','');enter('photos',jpg);
        await click('generate');assert.equal(active(),'source');
        offline=true;enter('photos',product);await click('useProductLink');
        assert.equal(get('source').value,product);assert.equal(get('fields').disabled,false);
        assert.match(get('msg').textContent,/판매 페이지 연결 실패/);
        assert.equal(get('inputPhoto').files[0],file);
        enter('source','');enter('photos','https://store.ohou.se/goods/123');
        const previous=calls.length;
        await click('useProductLink');assert.equal(calls.length,previous);
        assert.equal(get('source').value,'https://store.ohou.se/goods/123');
        assert.equal(get('photos').value,'');
        console.log('PASS seller misplaced link recovery, actual photo preservation, dimension units, conflicting products, failed import, and manual sellers');
    } finally { dom.window.close(); }
}
async function chooseImportedPhoto() {
    const base='https://www.ikea.com/kr/ko/images/products/';
    const photos=[base+'test__front_s5.jpg',base+'test__side_s5.jpg'];
    const draftId='f'.repeat(32),draftPath='drafts/'+draftId,sha='a'.repeat(64);
    let state='idle',submission;
    const dom=new JSDOM(fs.readFileSync(path.join(__dirname,'seller.html'), 'utf8'), {
        url:'https://registry.example/seller',runScripts:'dangerously',beforeParse(w) {
            w.URL.createObjectURL=()=> 'blob:fixture';w.URL.revokeObjectURL=()=>{};
            w.HTMLElement.prototype.scrollIntoView=()=>{};
            w.fetch=async(url,opts)=>{
                const route=url.slice('/api/seller/'.length);
                if(route==='inspect') return Response.json({photos,name:'테스트',type:'의자',widthMm:400,depthMm:450,heightMm:850});
                if(route==='drafts') {
                    assert.deepEqual(JSON.parse(opts.body).photos,photos);
                    return Response.json({id:draftId});
                }
                if(route===draftPath) return Response.json({state:'draft'});
                if(route===draftPath+'/generation/photo') return new Response('selected bytes',{headers:{'Content-Type':'image/jpeg',ETag:'"'+sha+'"'}});
                assert.equal(route,draftPath+'/generation');
                if(opts.method==='POST') { submission=JSON.parse(opts.body);state='queued'; }
                return Response.json({state,photoSha256:sha});
            };
        }
    });
    try {
        const w=dom.window, el=id=>w.document.getElementById(id);
        const flush=()=>new Promise(resolve=>setImmediate(resolve));
        el('token').value='test';
        el('source').value='https://www.ikea.com/kr/ko/p/test-chair-12345678/';
        el('inspect').click();await flush();
        const buttons=el('gallery').querySelectorAll('button');
        assert.equal(buttons.length,2);assert.equal(buttons[0].getAttribute('aria-pressed'),'true');
        Object.defineProperty(el('inputPhoto'),'files',{configurable:true,value:[new w.File(['local'],'photo.jpg',{type:'image/jpeg'})]});
        el('inputPhoto').dispatchEvent(new w.Event('change'));
        assert.equal(buttons[0].getAttribute('aria-pressed'),'false');
        buttons[1].click();
        assert.equal(buttons[1].getAttribute('aria-pressed'),'true');
        el('generate').click();await flush();
        assert.deepEqual(submission,{photoUrl:photos[1]});
        assert.equal(el('photoChoices').disabled,true);
        assert.equal(el('sourcePhoto').hidden,false);
        console.log('PASS imported photo defaults, manual file override, alternate gallery image submitted for generation and original restored for review');
    } finally { dom.window.close(); }
}
main().then(chooseImportedPhoto).catch(error=>{console.error(error);process.exitCode=1});

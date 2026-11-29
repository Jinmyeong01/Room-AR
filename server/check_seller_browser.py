"""Isolated live HTTP + seller page check. Starts a temporary registry and headless Chrome."""
import argparse
import base64
from functools import partial
from http.server import ThreadingHTTPServer
import json
from pathlib import Path
import secrets
import shutil
import subprocess
import tempfile
import threading
from urllib.error import HTTPError
from urllib.parse import urlencode
from urllib.request import Request, urlopen

from registry import Handler
from registry_store import Registry

ASSETS = Path(__file__).parent / "demo_assets"
DESK = next(x for x in json.loads((ASSETS / "products.json").read_text())["products"] if x["file"] == "DESK-001.bytes")

def check_api(base, token):
    def req(method, path, data=None, seller=False, code=200, binary=False):
        payload = json.dumps(data).encode() if data is not None else None
        headers = {"Content-Type":"application/json"}
        if seller:
            headers["Authorization"] = "Bearer "+token
        request = Request(base+path, data=payload, method=method, headers=headers)
        try:
            response = urlopen(request, timeout=8)
        except HTTPError as error:
            response = error
        with response:
            assert response.status == code, (path,response.status,response.read()[:400])
            raw = response.read()
            return raw if binary else json.loads(raw)
    url = DESK["source"]
    resolve = "/api/products/resolve?"+urlencode({"url":url})
    assert req("GET",resolve)["status"] == "unregistered"
    req("GET","/api/seller/requests",code=401)
    assert req("POST","/api/requests",{"url":url,"requesterId":"test-device-a"})["count"] == 1
    assert req("POST","/api/requests",{"url":url,"requesterId":"test-device-a"})["count"] == 1
    p = req("POST","/api/seller/inspect",{"url":url},seller=True)
    assert (p["widthMm"],p["depthMm"],p["heightMm"])==(1000,600,740)
    d = req("POST","/api/seller/drafts",p,seller=True,code=201)
    h = req("POST","/api/seller/demo-mesh/"+d["id"],{},seller=True)["visualMeshSha256"]
    assert h == DESK["sha256"]
    req("GET","/api/meshes/"+h,code=404)
    assert req("GET",resolve)["status"]=="unregistered"
    assert req("GET","/api/seller/drafts/"+d["id"]+"/mesh",seller=True,binary=True) == (ASSETS/DESK["file"]).read_bytes()
    req("POST","/api/seller/drafts/"+d["id"]+"/approve",{"visualMeshSha256":h},seller=True)
    product = req("GET",resolve)["products"][0]
    assert product["option"]==p["option"] and req("GET",product["meshUrl"],binary=True)==(ASSETS/DESK["file"]).read_bytes()
    assert req("GET","/api/seller/requests",seller=True)["requests"]==[]
    print("PASS live HTTP: seller authentication, inspect, request deduplication, draft isolation, review, publish, exact buyer download",flush=True)

PAGE = """<!doctype html><meta charset=utf-8><iframe src="/seller"></iframe><script>
const iframe=document.querySelector('iframe'),checks=[];
const sleep=ms=>new Promise(r=>setTimeout(r,ms));
const result=async payload=>fetch('/qa-result',{method:'POST',body:JSON.stringify(payload)});
iframe.addEventListener('load',async()=>{try{
const d=iframe.contentDocument,$=id=>d.getElementById(id);
const check=(ok,label)=>{if(!ok)throw Error(label);checks.push(label)};
const until=async fn=>{for(let i=0;i<350;i++){if(fn())return;await sleep(40)}throw Error('Timeout. '+$('msg').textContent)};
const hit=id=>$(id).click();
$('token').value='invalid';hit('example');await sleep(0);hit('inspect');await until(()=>$('msg').classList.contains('err'));
check($('msg').textContent.includes('token')||$('msg').textContent.includes('키'),'unauthorized seller response');
$('token').value=TOKEN;hit('inspect');await until(()=>$('widthMm').value==='1000');
check($('name').value.includes('LINNMON')&&$('option').value.length>0&&$('depthMm').value==='600'&&$('heightMm').value==='740','exact desk metadata and option');
check($('measurementSource').value==='snapshot','sample dimension provenance');
$('unit').value='cm';$('unit').dispatchEvent(new Event('change'));
check($('widthMm').value==='100'&&$('depthMm').value==='60'&&$('heightMm').value==='74','unit conversion preserves measured size');
hit('save');await until(()=>!$('sample').disabled);
const resolve=()=>fetch('/api/products/resolve?url='+encodeURIComponent($('source').value)).then(r=>r.json());
check((await resolve()).status==='unregistered','draft hidden from buyer');
hit('sample');await until(()=>!$('approve').disabled);
const canvas=$('preview'),ctx=canvas.getContext('2d');
const pixels=ctx.getImageData(0,0,canvas.width,canvas.height).data;
let opaque=0;for(let i=3;i<pixels.length;i+=4)if(pixels[i])opaque++;
check(opaque>500,'canvas renders reviewed geometry');
const picture=canvas.toDataURL('image/png').split(',')[1];
hit('approve');await until(()=>$('msg').textContent.includes('공개했습니다'));
const products=(await resolve()).products;check(products.length===1&&products[0].option===$('option').value,'buyer can resolve approved option');
const mesh=await fetch(products[0].meshUrl).then(r=>r.arrayBuffer());
check(new DataView(mesh).getUint32(0,true)===0x31564d52,'buyer downloads published RMV1');
await result({checks,picture,pass:true});
}catch(e){await result({checks,error:String(e),pass:false});}});
</script>"""

def run(endpoint_kind, token, tmp, chrome, out):
    completed=threading.Event()
    browser_result={}
    class TestHandler(Handler):
        def _route(self):
            if self.path=="/qa":
                self._send(200,'text/html; charset=utf-8',PAGE.replace('TOKEN',json.dumps(token)).encode());return
            if self.path=="/qa-result" and self.command=="POST":
                n=int(self.headers["Content-Length"]); assert 0<n<2_000_000
                browser_result.update(json.loads(self.rfile.read(n))); self._json({"ok":True}); completed.set();return
            return super()._route()
        def end_headers(self):
            self.send_header("Content-Security-Policy","img-src 'self' data:") # keep smoke tests offline
            super().end_headers()
    handler=partial(TestHandler,store=Registry(tmp/(endpoint_kind+".sqlite3")),seller_token=token)
    with ThreadingHTTPServer(('127.0.0.1',0),handler) as server:
        thread=threading.Thread(target=server.serve_forever,daemon=True);thread.start()
        base=f"http://127.0.0.1:{server.server_port}"
        try:
            if endpoint_kind=='api':
                check_api(base,token);return
            with (out/'headless.log').open('wb') as log:
                proc=subprocess.Popen([chrome,'--headless=new','--disable-background-networking','--no-first-run','--no-default-browser-check','--user-data-dir='+str(tmp/'chrome-profile'),base+'/qa'],stdout=log,stderr=log)
                try:
                    for tick in range(80):
                        if completed.wait(.5):break
                        if proc.poll() is not None:break
                    if not completed.is_set():raise RuntimeError(f'No browser result, Chrome status {proc.poll()}, see {out}/headless.log')
                finally:
                    if proc.poll() is None:
                        proc.terminate()
                        try:proc.wait(5)
                        except subprocess.TimeoutExpired:proc.kill();proc.wait()
            image=browser_result.pop('picture',None)
            if image:(out/'seller-preview.png').write_bytes(base64.b64decode(image))
            (out/'seller-browser.json').write_text(json.dumps(browser_result,indent=2))
            if not browser_result.get('pass'):raise RuntimeError(browser_result)
            print("PASS real headless seller UI:",", ".join(browser_result["checks"]),flush=True)
        finally:
            server.shutdown();thread.join(5)

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output',type=Path,required=True)
    parser.add_argument('--chrome',default=shutil.which('google-chrome') or shutil.which('chromium') or '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome')
    parser.add_argument('--api-only',action='store_true')
    args=parser.parse_args();args.output.mkdir(parents=True,exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='room-ar-browser-') as td:
        for kind in (('api',) if args.api_only else ('api','browser')):
            run(kind,secrets.token_urlsafe(24),Path(td),args.chrome,args.output)

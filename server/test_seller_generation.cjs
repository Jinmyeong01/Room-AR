// Seller UI regression test with jsdom and a controlled registry/GPU response sequence.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { JSDOM } = require('jsdom');

async function main() {
    const id = '9'.repeat(32), sha = '8'.repeat(64);
    const route = 'drafts/' + id, photoSha256 = 'a'.repeat(64);
    const png = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAAAAAA6fptVAAAACklEQVR42mNkAAAAAwABAScY42YAAAAASUVORK5CYII=', 'base64');
    const mesh = Buffer.alloc(60);
    mesh.write('RMV1'); mesh.writeUInt32LE(3, 4); mesh.writeUInt32LE(1, 8);
    mesh.writeFloatLE(1, 24); mesh.writeFloatLE(1, 40);
    mesh.writeUInt32LE(1, 52); mesh.writeUInt32LE(2, 56);
    let draft, jobs = 0, approved = false, state = 'idle', storedMesh = '', unavailable = true;
    let pauseStatus, staleRequested;
    const json = (value, status = 200) => Response.json(value, { status });
    const dom = new JSDOM(fs.readFileSync(path.join(__dirname, 'seller.html'), 'utf8'), {
        url: 'https://shop.example/seller', runScripts: 'dangerously', pretendToBeVisual: true,
        beforeParse(w) {
            w.URL.createObjectURL = () => 'blob:https://shop.example/test';
            w.URL.revokeObjectURL = () => {};
            w.HTMLElement.prototype.scrollIntoView = () => {};
            w.HTMLCanvasElement.prototype.getContext = () => ({
                clearRect() {}, beginPath() {}, lineTo() {}, moveTo() {}, closePath() {}, fill() {}
            });
            w.fetch = async (url, { method, body, headers }) => {
                assert.equal(headers.Authorization, 'Bearer test-key');
                const endpoint = url.slice('/api/seller/'.length);
                if (endpoint === 'drafts' && method === 'POST') {
                    assert.equal(draft, undefined, 'retry must reuse the original draft');
                    draft = { ...JSON.parse(body), id, state: 'draft', visualMeshSha256: '' };
                    return json({ id }, 201);
                }
                if (endpoint === 'drafts') return json({ drafts: [draft] });
                if (endpoint === 'requests') return json({ requests: [] });
                if (endpoint === route) return json({ ...draft, visualMeshSha256: storedMesh });
                if (endpoint === route + '/generation' && method === 'POST') {
                    assert.equal(headers['Content-Type'], 'image/png');
                    const bytes = await new Promise((resolve, reject) => {
                        const reader = new w.FileReader();
                        reader.onload = () => resolve(Buffer.from(reader.result));
                        reader.onerror = reject;
                        reader.readAsArrayBuffer(body);
                    });
                    assert.deepEqual(bytes, png, 'original uploaded bytes are passed to inference');
                    if (unavailable) return json({ error: 'GPU 연결 필요' }, 503);
                    jobs++; state = 'queued';
                    return json({ state, message: '대기 중', photoSha256 }, 202);
                }
                if (endpoint === route + '/generation') {
                    if (staleRequested) { staleRequested(); await new Promise(resolve => { pauseStatus = resolve; }); }
                    return json({ state, photoSha256, visualMeshSha256: storedMesh, message: state === 'failed' ? 'GPU 오류' : '작업 상태' });
                }
                if (endpoint === route + '/generation/photo') return new Response(png, {
                    headers: { 'Content-Type': 'image/png', ETag: '"' + photoSha256 + '"' }
                });
                if (endpoint === route + '/mesh') return new Response(mesh, { headers: { 'Content-Type': 'application/octet-stream', ETag: '"' + sha + '"' } });
                if (endpoint === route + '/approve') {
                    assert.equal(state, 'ready'); assert.equal(JSON.parse(body).visualMeshSha256, sha);
                    approved = true; return json({ status: 'approved' });
                }
                throw new Error('Unexpected call ' + endpoint);
            };
        }
    });
    try {
        const w = dom.window, el = key => w.document.getElementById(key);
        const hit = key => el(key).click();
        const until = async (predicate, description) => {
            for (let tries = 0; tries < 150; tries++) {
                if (predicate()) return;
                await new Promise(resolve => setTimeout(resolve, 5));
            }
            throw Error(description + ' · ' + el('msg').textContent + ' / ' + el('modelState').textContent);
        };
        el('token').value = 'test-key';
        el('name').value = '새 의자';
        el('widthMm').value = '400'; el('depthMm').value = '440'; el('heightMm').value = '800';
        el('source').value = 'https://shop.example/products/new-chair';
        el('source').dispatchEvent(new w.Event('change'));
        const file = new w.File([png], 'new-chair.png', { type: 'image/png' });
        Object.defineProperty(el('inputPhoto'), 'files', { configurable: true, value: [file] });
        el('inputPhoto').dispatchEvent(new w.Event('change'));
        hit('generate');
        await until(() => el('msg').textContent.includes('GPU 연결 필요'), 'configuration failure is visible');
        assert.equal(jobs, 0); assert.equal(el('approve').disabled, true);
        assert.deepEqual(draft.photos, []); assert.equal(draft.photoInput, 'upload');
        assert.equal(draft.name, '새 의자'); assert.equal(draft.option, '단일 옵션');
        unavailable = false;
        hit('generate'); hit('generate');
        await until(() => el('modelState').textContent.includes('GPU 작업 대기'), 'queued upload');
        assert.equal(jobs, 1);
        state = 'running'; await w.pollModel();
        assert.equal(el('inputPhoto').disabled, true);
        assert.equal(el('approve').disabled, true);
        state = 'failed'; await w.pollModel();
        assert.match(el('draftInfo').textContent, /GPU 오류/);
        hit('reset'); await until(() => !w.eval('active'), 'clear prior draft');
        hit('refresh'); await until(() => el('drafts').querySelector('button'), 'draft list');
        Object.defineProperty(el('inputPhoto'), 'files', { configurable: true, value: [] });
        el('drafts').querySelector('button').click();
        await until(() => el('modelState').textContent.includes('생성 실패'), 'restored failed generation');
        assert.equal(el('sourcePhoto').hidden, false);
        hit('generate');
        await until(() => jobs === 2 && el('modelState').textContent.includes('GPU 작업 대기'), 'retry stored photo after reopening');
        state = 'ready'; storedMesh = sha; await w.pollModel();
        assert.equal(el('preview').hidden, false); assert.equal(el('approve').disabled, false);
        assert.equal(approved, false);
        // A late background response for the former draft must never restore its preview on a new form.
        const request = new Promise(resolve => { staleRequested = resolve; });
        const late = w.pollModel();
        await request; hit('reset'); pauseStatus(); await late;
        assert.equal(el('preview').hidden, true); assert.equal(el('approve').disabled, true);
        staleRequested = undefined;
        hit('refresh'); await until(() => !w.eval('active') && el('drafts').querySelector('button'), 'reopen ready draft');
        el('drafts').querySelector('button').click();
        await until(() => !el('approve').disabled, 'resume ready draft');
        hit('approve'); await until(() => approved, 'seller-approved exact version');
        console.log('PASS seller image upload, GPU outage, single enqueue, private generation, retained-photo retry, verified preview, stale polling and explicit approval');
    } finally {
        dom.window.close();
    }
}
main().catch(error => { console.error(error); process.exitCode = 1; });

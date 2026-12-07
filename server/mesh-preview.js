/* Rotatable preview of the same dimensioned RMV1 that is packaged for phone AR. */
'use strict';
window.RoomMeshPreview = function RoomMeshPreview(canvas) {
    const context = canvas.getContext('2d');
    let mesh = null, frame = 0, drag = null;
    let yaw = -0.55, tilt = 0.22;

    function draw() {
        frame = 0;
        if (!context || !mesh) return;
        const width = canvas.width, height = canvas.height;
        const {points, faces, radius, color} = mesh;
        const scale = Math.min(width, height) * 0.44 / radius;
        const sin = Math.sin(yaw), cos = Math.cos(yaw);
        const up = Math.sin(tilt), front = Math.cos(tilt);
        const projected = new Float32Array(points.length);
        for (let i = 0; i < points.length; i += 3) {
            const x = points[i], y = points[i+1], z = points[i+2];
            const d = x * sin + z * cos;
            projected[i]   = (x * cos - z * sin) * scale + width / 2;
            projected[i+1] = (d * up - y * front) * scale + height / 2;
            projected[i+2] = (d * front + y * up) * scale;
        }
        const count = faces.length / 3;
        const order = new Array(count), depth = new Float32Array(count);
        for (let i = 0; i < count; i++) {
            order[i] = i;
            const t = i * 3;
            depth[i] = projected[faces[t]*3+2] + projected[faces[t+1]*3+2] + projected[faces[t+2]*3+2];
        }
        order.sort((a,b) => depth[a]-depth[b]);
        context.clearRect(0, 0, width, height);
        for (const face of order) {
            const i = 3*face, a = faces[i]*3, b = faces[i+1]*3, c = faces[i+2]*3;
            const ux = projected[b]-projected[a], uy = projected[b+1]-projected[a+1], uz = projected[b+2]-projected[a+2];
            const vx = projected[c]-projected[a], vy = projected[c+1]-projected[a+1], vz = projected[c+2]-projected[a+2];
            const nx = uy*vz-uz*vy, ny = uz*vx-ux*vz, nz = ux*vy-uy*vx;
            const light = Math.abs((nx*.3-ny*.65+nz*.7)/(Math.hypot(nx,ny,nz)||1));
            const shade = Math.round(77 + 117 * light);
            context.fillStyle = color ? 'rgb(' + color.map(channel => Math.round(channel*(.48 + .52*light))).join(',') + ')'
                : 'rgb(' + shade + ',' + (shade+8) + ',' + (shade+4) + ')';
            context.beginPath();
            context.moveTo(projected[a], projected[a+1]);
            context.lineTo(projected[b], projected[b+1]);
            context.lineTo(projected[c], projected[c+1]);
            context.fill();
        }
    }

    function rotate(dx, dy = 0) {
        if (!mesh) return;
        yaw += dx;
        tilt = Math.max(-1.3, Math.min(1.3, tilt+dy));
        if (!frame) frame = requestAnimationFrame(draw);
    }
    canvas.addEventListener('pointerdown', e => {
        if (!mesh || drag || e.button !== 0) return;
        drag = {id:e.pointerId, x:e.clientX, y:e.clientY};
        canvas.setPointerCapture(e.pointerId);
    });
    canvas.addEventListener('pointermove', e => {
        if (!drag || drag.id !== e.pointerId) return;
        rotate((e.clientX-drag.x)/125, (e.clientY-drag.y)/125);
        drag.x = e.clientX;
        drag.y = e.clientY;
    });
    canvas.addEventListener('lostpointercapture', () => { drag = null; });
    canvas.addEventListener('keydown', e => {
        if (!mesh) return;
        const moves = {ArrowLeft:[-.18,0], ArrowRight:[.18,0], ArrowUp:[0,.13], ArrowDown:[0,-.13]};
        if (moves[e.key]) {
            e.preventDefault();
            rotate(...moves[e.key]);
        }
    });

    function clear() {
        mesh = null;
        if (frame) cancelAnimationFrame(frame);
        frame = 0;
        if (context) context.clearRect(0,0,canvas.width,canvas.height);
        canvas.hidden = true;
    }
    function setMesh(buffer, dims = {}) {
        if (!context) throw Error('이 기기에서 3D 미리보기를 열 수 없습니다.');
        const view = new DataView(buffer);
        if (buffer.byteLength < 12 || view.getUint32(0,true) !== 0x31564d52)
            throw Error('3D 모델 형식을 확인해 주세요.');
        const n = view.getUint32(4,true), t = view.getUint32(8,true);
        if (!n || !t || buffer.byteLength !== 12 + 12*n + 12*t)
            throw Error('3D 모델을 온전히 받지 못했습니다.');
        const points = new Float32Array(new Float32Array(buffer,12,n*3));
        const faces = new Uint32Array(buffer, 12+n*12, t*3);
        const lo=[Infinity,Infinity,Infinity], hi=[-Infinity,-Infinity,-Infinity];
        for (let i=0; i<points.length; i++) {
            const k=i%3; lo[k]=Math.min(lo[k],points[i]); hi[k]=Math.max(hi[k],points[i]);
        }
        const span = hi.map((v,k) => v-lo[k]);
        if (span.some(s=>!Number.isFinite(s) || s<=0) || faces.some(i=>i>=n))
            throw Error('3D 모델의 형상 정보를 읽을 수 없습니다.');
        const lengths = [dims.widthMm,dims.heightMm,dims.depthMm];
        const scale = lengths.every(v=>Number.isFinite(v)&&v>0) ? lengths.map((v,k)=>v/span[k]) : [1,1,1];
        // Phone exports convert left-handed RMV1 to right-handed coordinates.
        scale[2] *= -1;
        let radius = 0;
        for (let i = 0; i<points.length; i+=3) {
            for (let k=0; k<3; k++) points[i+k]=(points[i+k]-(lo[k]+hi[k])/2)*scale[k];
            radius=Math.max(radius,Math.hypot(points[i],points[i+1],points[i+2]));
        }
        const color = /^#[0-9a-f]{6}$/i.test(dims.modelColor)
            ? [1,3,5].map(index => parseInt(dims.modelColor.slice(index,index+2),16)) : null;
        mesh = {points, faces, radius, color};
        yaw = -.55; tilt = .22;
        canvas.hidden = false;
        draw();
    }
    return {setMesh, clear, rotate};
};

"""Private, revisioned buyer photo models and the developer's correction inbox."""
import base64
import hashlib
import hmac
from io import BytesIO
import json
from pathlib import Path
import re
import secrets
import struct
import threading
from urllib.parse import parse_qs, unquote

from open_developer import proof
from phone_ar import (LIFETIME, PhoneError, PhoneRelayServer, StandaloneHandler,
                      current_phone_origin, loopback_request)
from phone_qr import qr_png
from quicklook import package_glb
from registry_store import Conflict, NotFound, dimensions, string
from rmv1 import bounds_mm, checked_mesh
from trellis_jobs import LABELS, MAX_PHOTO, PHOTO_TYPES

MAX_GLB = 32 * 1024**2
NOW = "strftime('%Y-%m-%dT%H:%M:%fZ','now')"
COLUMNS = """SELECT b.*, d.mesh,d.metadata,j.state AS job_state,j.error
             FROM buyer_models b JOIN drafts d ON d.id=b.draft
             LEFT JOIN trellis_jobs j ON j.draft=b.draft"""
MESSAGES = {**LABELS, "review": "모델을 확인해 주세요.", "confirmed": "이 모델을 확정했습니다.",
            "correction_requested": "개발자에게 수정 요청을 보냈습니다."}


def describe(row):
    fields = json.loads(row["metadata"])
    state = row["state"] if row["state"] != "generating" else row["job_state"] or "idle"
    return {"id": row["draft"], "name": fields["name"], "state": state, "revision": row["revision"],
            "visualMeshSha256": row["mesh"] or "", "message": row["error"] or MESSAGES.get(state, ""),
            "generationHint": row["error"] if state == "running" else "",
            "widthMm": fields["widthMm"], "depthMm": fields["depthMm"], "heightMm": fields["heightMm"],
            "measured": bool(row["measured"]), "note": row["note"], "developerNote": row["developer_note"],
            "kind": row["event"], "createdAt": row["created"], "updatedAt": row["updated"]}


def buyer_row(db, model_id, owner=None):
    if owner is None:
        row = db.execute(COLUMNS+" WHERE b.draft=? AND b.event IS NOT NULL", (model_id,)).fetchone()
    else:
        row = db.execute(COLUMNS+" WHERE b.draft=? AND b.owner=?", (model_id, owner)).fetchone()
    if row is None:
        raise NotFound("모델을 찾을 수 없습니다.")
    return row


def create(store, model_id, owner, data):
    name = string(data.get("name") or "사진 속 가구", "가구 이름", 120)
    keys = ("widthMm", "depthMm", "heightMm")
    measured = any(data.get(key) is not None for key in keys)
    dims = [dimensions(data.get(key), key) for key in keys] if measured else [0]*3
    with store.writing() as db:
        existing = db.execute("SELECT 1 FROM drafts WHERE id=?", (model_id,)).fetchone()
        if existing:
            current = describe(buyer_row(db, model_id, owner))
            if (current["name"] != name or current["measured"] != measured or
                    (measured and dims != [current[key] for key in keys])):
                raise Conflict("이미 다른 입력으로 생성한 요청입니다.")
            return current
        # The shared inference queue operates on drafts. A private, unresolvable
        # product key isolates a buyer draft from every seller/catalog entry.
        product = "private-" + model_id
        fields = {**dict(zip(keys, dims)), "visualHeightMm": 0, "name": name, "scaleMeasured": measured}
        db.execute("INSERT INTO products(id,link,option_key) VALUES(?,?,'')", (product, product))
        db.execute("INSERT INTO drafts(id,product,base_version,metadata) VALUES(?,?,0,?)",
                   (model_id, product, json.dumps(fields, ensure_ascii=False)))
        db.execute(f"INSERT INTO buyer_models(draft,owner,measured,created,updated) VALUES(?,?,?,{NOW},{NOW})",
                   (model_id, owner, int(measured)))
        return describe(buyer_row(db, model_id, owner))


def review_note(value, required):
    if not isinstance(value, str) or len(value) > 1000 or any(ord(c) < 32 and c not in '\r\n\t' for c in value):
        raise ValueError("수정 사항은 1,000자 이내로 작성해 주세요.")
    value = value.strip()
    if required and not value:
        raise ValueError("어느 부분을 수정할지 입력해 주세요.")
    return value


def check_version(row, revision, digest):
    if type(revision) is not int or revision < 1 or not isinstance(digest, str):
        raise ValueError("확인한 모델의 버전이 필요합니다.")
    if revision != row["revision"] or digest != row["mesh"]:
        raise Conflict("새 버전이 도착했습니다. 모델을 다시 확인해 주세요.")


def decide(store, model_id, owner, action, data):
    correction = action == "correction"
    target = "correction_requested" if correction else "confirmed"
    note = review_note(data.get("note", ""), correction)
    event = "correction" if correction else "confirmed"
    with store.writing() as db:
        row = buyer_row(db, model_id, owner)
        check_version(row, data.get("revision"), data.get("visualMeshSha256"))
        if row["state"] == target and (not correction or row["note"] == note):
            return describe(row)
        if row["state"] != "review":
            raise Conflict("검토할 수 있는 새 모델이 도착했을 때 선택해 주세요.")
        db.execute(f"INSERT INTO buyer_events VALUES(?,?,?,?,?,{NOW})", (model_id,row["revision"],event,row["mesh"],note))
        db.execute(f"UPDATE buyer_models SET state=?,event=?,note=?,updated={NOW} WHERE draft=?",
                   (target,event,note,model_id))
        return describe(buyer_row(db, model_id, owner))


def corrected_mesh(raw, mime):
    if mime == "application/octet-stream" and raw.startswith(b"RMV1"):
        return raw
    import numpy as np
    import trimesh
    import fast_simplification
    if len(raw) < 20 or raw[:4] != b"glTF" or struct.unpack_from("<II", raw, 4) != (2,len(raw)):
        raise ValueError("RMV1 또는 GLB 2.0 모델을 선택해 주세요.")
    length, kind = struct.unpack_from("<II", raw, 12)
    if kind != 0x4e4f534a or length > len(raw)-20:
        raise ValueError("GLB 구조를 확인해 주세요.")
    try:
        header = json.loads(raw[20:20+length])
        if any("uri" in x for group in ("buffers","images") for x in header.get(group, [])):
            raise ValueError("모든 데이터를 한 파일에 포함한 GLB를 선택해 주세요.")
        if sum(part["count"] for part in header.get("accessors", [])) > 12_000_000:
            raise ValueError("더 작은 GLB 모델을 선택해 주세요.")
        scene = trimesh.load(BytesIO(raw), file_type="glb", force="scene", process=False, skip_materials=True)
        geo = scene.to_geometry() if hasattr(scene, "to_geometry") else scene.dump(concatenate=True)
        vertices, faces = np.asarray(geo.vertices), np.asarray(geo.faces)
        if not len(faces) or not np.isfinite(vertices).all() or min(np.ptp(vertices, axis=0)) < 1e-7:
            raise ValueError("입체 메시가 있는 GLB를 선택해 주세요.")
        if len(faces)>18000:
            vertices, faces = fast_simplification.simplify(vertices.copy(), np.array(faces,dtype="int32"),target_count=18000)
        vertices = np.array(vertices, dtype='<f4')
        vertices[:,2] *= -1 # right-handed glTF to left-handed Unity
        faces = np.asarray(faces[:,::-1], dtype='<u4')
        return struct.pack("<4sII", b"RMV1",len(vertices),len(faces))+vertices.tobytes()+faces.tobytes()
    except ValueError:
        raise
    except (AttributeError, OSError, TypeError, IndexError, KeyError, OverflowError, struct.error) as exc:
        raise ValueError("GLB에 포함된 메시를 읽을 수 없습니다.") from exc


def fit_revision(raw, model):
    """Keep review, editable GLB and AR on a single Y-up metre geometry."""
    import numpy as np
    checked_mesh(raw)
    count = struct.unpack_from("<I", raw, 4)[0]
    vertices = np.frombuffer(raw, dtype="<f4", offset=12, count=count * 3).reshape(-1, 3).copy()
    low, high = vertices.min(axis=0), vertices.max(axis=0)
    extent = high - low
    vertices -= [(low[0] + high[0]) / 2, low[1], (low[2] + high[2]) / 2]
    if model["measured"]:
        target = np.array([model["widthMm"], model["heightMm"], model["depthMm"]]) / 1000
        vertices *= target / extent
    else:
        vertices /= max(extent)
    return raw[:12] + vertices.tobytes() + raw[12 + 12 * count:]


def replace(store, model_id, revision, previous, raw, mime, note):
    note = review_note(note, False)
    with store.connection() as db:
        before = buyer_row(db, model_id)
        if before["state"] != "correction_requested" and revision + 1 != before["revision"]:
            raise Conflict("현재 수정 요청이 없습니다.")
    mesh = fit_revision(corrected_mesh(raw, mime), describe(before))
    digest = checked_mesh(mesh)
    with store.writing() as db:
        row = buyer_row(db, model_id)
        if row["revision"] == revision+1 and row["mesh"] == digest and row["developer_note"] == note:
            repeat = db.execute("SELECT mesh FROM buyer_events WHERE draft=? AND revision=? AND kind='correction'",
                                (model_id,revision)).fetchone()
            if repeat and repeat["mesh"] == previous:
                return describe(row)
        check_version(row,revision,previous)
        if row["state"] != "correction_requested":
            raise Conflict("수정 요청을 받은 모델만 교체할 수 있습니다.")
        if digest == previous:
            raise Conflict("수정한 모델 파일을 선택해 주세요.")
        db.execute("INSERT OR IGNORE INTO meshes VALUES(?,?)", (digest,mesh))
        metadata = json.loads(row["metadata"])
        if not row["measured"]:
            metadata.update(zip(("widthMm", "depthMm", "heightMm"), bounds_mm(mesh)))
        db.execute("UPDATE drafts SET mesh=?,metadata=? WHERE id=?", (digest, json.dumps(metadata), model_id))
        db.execute(f"INSERT INTO buyer_events VALUES(?,?, 'revised',?,?,{NOW})", (model_id,revision+1,digest,note))
        db.execute(f"UPDATE buyer_models SET state='review',revision=revision+1,developer_note=?,updated={NOW} WHERE draft=?",
                   (note,model_id))
        return describe(buyer_row(db, model_id))


def owner_key(handler):
    match = re.fullmatch(r"Bearer ([a-f0-9]{64})", handler.headers.get("Authorization",""))
    if not match:
        raise PhoneError(401, "이 기기의 구매자 확인 키가 필요합니다.")
    return hashlib.sha256(match[1].encode("ascii")).hexdigest()


def require_developer(handler):
    if not loopback_request(handler):
        raise PhoneError(403, "개발자 화면은 Mac에서 열어 주세요.")
    token = getattr(handler.server, "developer_token", "")
    if len(token) < 32 or not hmac.compare_digest(handler.headers.get("Authorization","").encode(), ("Bearer "+token).encode()):
        raise PhoneError(401, "개발자 전용 실행 메뉴에서 열어 주세요.")


def asset(store, row, *, glb=False):
    with store.connection() as db:
        # Reference the exact content digest captured with the revision.
        item = db.execute("SELECT bytes FROM meshes WHERE hash=?", (row["mesh"],)).fetchone()
    if item is None:
        raise NotFound("검토할 모델이 아직 없습니다.")
    if not glb:
        return item["bytes"]
    m = describe(row)
    return package_glb(item["bytes"],m["widthMm"],m["depthMm"],m["heightMm"])


def phone_preview(handler, row):
    server = handler.server
    # The desktop registry listens only on loopback. Expose just the existing
    # capability-protected, expiring AR assets, never the registry, on Wi-Fi.
    if server.server_address[0] in ("127.0.0.1","::1"):
        with server.phone_lock:
            if server.buyer_phone_relay is None:
                relay = PhoneRelayServer(("0.0.0.0",0),StandaloneHandler)
                relay.handoff_key = secrets.token_urlsafe(32)
                relay.handoffs = server.handoffs
                threading.Thread(target=relay.serve_forever,daemon=True).start()
                server.buyer_phone_relay = relay
            relay = server.buyer_phone_relay
        origin = current_phone_origin(relay)
    else:
        origin = current_phone_origin(server,handler.connection)
    if not origin:
        raise Conflict("Mac과 휴대폰을 같은 Wi-Fi에 연결한 뒤 다시 눌러 주세요.")
    model = describe(row)
    credit = "" if model["measured"] else "실측 치수 미입력 · 가장 긴 변을 1 m로 맞춘 미리보기입니다."
    token = server.handoffs.create({**model,"modelCredit":credit,
                                    "meshBase64":base64.b64encode(asset(handler.store,row)).decode('ascii')})
    url = origin + "/ar/" + token
    qr = base64.b64encode(qr_png(url)).decode("ascii")
    return {"url": url, "qrUrl": url + "/qr.png", "qrDataUrl": "data:image/png;base64," + qr,
            "expiresInSeconds": LIFETIME}


def handle(handler, path, query):
    pages = {"/buyer/photo":"buyer_photo.html","/buyer/mesh-preview.js":"mesh-preview.js","/developer":"developer.html"}
    method, store = handler.command,handler.store
    if path == "/api/developer/session-proof" and method == "GET":
        nonce = parse_qs(query, max_num_fields=1).get("nonce", [])
        key = getattr(handler.server, "developer_token", "")
        if not loopback_request(handler) or len(key) < 32 or len(nonce) != 1 or not re.fullmatch(r"[a-f0-9]{64}", nonce[0]):
            raise NotFound("Unknown developer session")
        handler._send(200, "text/plain", proof(key, nonce[0]).encode("ascii"))
        return True
    if path in pages and method == "GET":
        if path == "/developer" and not loopback_request(handler):
            raise PhoneError(403,"개발자 화면은 Mac에서 열어 주세요.")
        content = "text/javascript" if path.endswith(".js") else "text/html"
        handler._send(200,content+"; charset=utf-8",Path(__file__).with_name(pages[path]).read_bytes())
        return True
    buyer = path.startswith("/api/buyer/models")
    if not buyer and not path.startswith("/api/developer/corrections"):
        return False
    base = "/api/buyer/models" if buyer else "/api/developer/corrections"
    owner = owner_key(handler) if buyer else None
    if not buyer:
        require_developer(handler)
    if path == base and method == "GET":
        with store.connection() as db:
            if buyer:
                rows = db.execute(COLUMNS+" WHERE b.owner=? ORDER BY b.updated DESC, b.rowid DESC", (owner,))
            else:
                rows = db.execute(COLUMNS+" WHERE b.event IS NOT NULL ORDER BY b.updated DESC, b.rowid DESC")
            payload = [describe(row) for row in rows]
        handler._json({"models" if buyer else "requests":payload})
        return True
    match = re.fullmatch(base+r"/([a-f0-9]{32})(?:/(mesh|photo|confirm|correction|ar|model\.glb))?",path)
    if not match:
        raise NotFound("Unknown route")
    model_id,action = match.groups()
    if buyer and not action and method == "PUT":
        handler._json(create(store,model_id,owner,handler._data()))
        return True
    with store.connection() as db:
        row = buyer_row(db,model_id,owner)
    if method == "GET" and not action:
        handler._json(describe(row))
    elif method == "GET" and action == "photo":
        mime, raw, digest = handler.server.generations.photo(model_id)
        handler._send(200,mime,raw,{"ETag":f'"{digest}"'})
    elif method == "GET" and action in ("mesh","model.glb"):
        version = parse_qs(query,keep_blank_values=True,max_num_fields=4).get("revision")
        if version is not None and version != [str(row["revision"])]:
            raise Conflict("새 버전이 도착했습니다. 모델을 다시 확인해 주세요.")
        glb = action == "model.glb"
        raw = asset(store,row,glb=glb)
        digest = hashlib.sha256(raw).hexdigest() if glb else row["mesh"]
        handler._send(200,"model/gltf-binary" if glb else "application/octet-stream",raw,{"ETag":f'"{digest}"'})
    elif buyer and method == "POST" and action == "photo":
        data = handler._body(MAX_PHOTO,PHOTO_TYPES)
        handler.server.generations.submit(model_id,data,handler.headers.get_content_type())
        with store.connection() as db:
            result = describe(buyer_row(db,model_id,owner))
        handler._json(result,202)
    elif buyer and method == "POST" and action in ("confirm","correction"):
        handler._json(decide(store,model_id,owner,action,handler._data()))
    elif buyer and method == "POST" and action == "ar":
        data = handler._data()
        check_version(row,data.get("revision"),data.get("visualMeshSha256"))
        handler._json(phone_preview(handler,row),201)
    elif not buyer and method == "PUT" and action == "mesh":
        rev = handler.headers.get("X-Expected-Revision","")
        if not re.fullmatch("[1-9][0-9]{0,8}",rev):
            raise ValueError("확인한 모델 버전이 필요합니다.")
        raw = handler._body(MAX_GLB,{"application/octet-stream","model/gltf-binary"})
        handler._json(replace(store,model_id,int(rev),handler.headers.get("X-Expected-Mesh",""),raw,
                              handler.headers.get_content_type(),unquote(handler.headers.get("X-Developer-Note",""))))
    else:
        raise NotFound("Unknown route")
    return True

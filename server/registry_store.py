"""SQLite product registry. Only explicitly published versions can be resolved."""
import contextlib
import hashlib
import ipaddress
import json
from pathlib import Path
import re
import sqlite3
import unicodedata
from urllib.parse import parse_qsl, urlencode, urlsplit, urlunsplit
from uuid import uuid4

from quicklook import package_mesh
from phone_materials import catalog
from rmv1 import MAX_MESH, checked_mesh


class NotFound(ValueError):
    pass


class Conflict(ValueError):
    pass


IKEA = re.compile(r"/([a-z]{2})/([a-z]{2})/p/[^/]+-(s?\d{8})/?", re.I)
OHOU = re.compile(r"/goods/(\d+)/?")


def string(value, label, limit=240, required=True):
    if not isinstance(value, str) or len(value) > limit or any(ord(c) < 32 for c in value):
        raise ValueError(f"Invalid {label}")
    value = unicodedata.normalize("NFC", value.strip())
    if required and not value:
        raise ValueError(f"Missing {label}")
    return value


def public_url(value):
    value = string(value, "URL", 4096)
    if "\\" in value or any(c.isspace() for c in value):
        raise ValueError("Invalid URL")
    url = urlsplit(value)
    host = (url.hostname or "").lower()
    if (url.scheme not in ("http", "https") or url.username is not None or
            url.password is not None or url.port not in (None, 443 if url.scheme == "https" else 80)
            or "." not in host or host.endswith((".local", ".localhost")) or not re.fullmatch(r"[\w.-]+", host)):
        raise ValueError("A public product or photo URL is required")
    try:
        address = ipaddress.ip_address(host)
    except ValueError:
        pass
    else:
        if not address.is_global:
            raise ValueError("A public URL is required")
    return url


def product_link(value):
    """Known marketplace identifiers or conservative exact links for other sellers."""
    url = public_url(value)
    host = url.hostname.lower()
    params = [(k, v) for k, v in parse_qsl(url.query, keep_blank_values=True)
              if not k.lower().startswith("utm_") and k.lower() not in ("gclid", "fbclid")]
    source = urlunsplit((url.scheme, host, url.path, urlencode(params), url.fragment))
    qualifiers = ("?" + urlencode(params) if params else "") + ("#" + url.fragment if url.fragment else "")
    if host in ("www.ikea.com", "ikea.com"):
        m = IKEA.fullmatch(url.path)
        if m:
            country, _, article = m.groups()
            return "ikea:" + country.lower() + ":" + article.lower() + qualifiers, source
        raise ValueError("An IKEA product page link is required")
    if host == "store.ohou.se":
        m = OHOU.fullmatch(url.path)
        if m:
            return "ohou:" + m.group(1) + qualifiers, source
        raise ValueError("An Ohouse product page link is required")
    if url.path in ("", "/") and not params:
        raise ValueError("A product page link is required")
    return source, source


def dimensions(value, label, minimum=1):
    if type(value) is not int or not minimum <= value <= 100_000:
        raise ValueError(f"Invalid {label} in millimetres")
    return value


# Public names match Unity's catalog. The axes bound each physical measurement.
PART_DIMENSIONS = {
    "seatMm": (("의자",), ("heightMm",)),
    "seatWidthMm": (("의자",), ("widthMm",)),
    "seatDepthMm": (("의자",), ("depthMm",)),
    "topMm": (("책상",), ("heightMm",)),
    "legMm": (("책상",), ("widthMm", "depthMm")),
    "clearanceHeightMm": (("책상",), ("heightMm",)),
    "underBedClearanceMm": (("침대",), ("heightMm",)),
    "interiorWidthMm": (("옷장",), ("widthMm",)),
    "drawerWidthMm": (("책상", "침대", "옷장"), ("widthMm",)),
    "drawerDepthMm": (("책상", "침대", "옷장"), ("depthMm",)),
    "drawerHeightMm": (("책상", "침대", "옷장"), ("heightMm",)),
}


CATEGORIES = ("의자", "책상", "침대", "옷장")


def product_fields(data):
    key, source = product_link(data.get("source"))
    fields = {"source": source, "name": string(data.get("name"), "product name"),
              "type": string(data.get("type"), "category"),
              "option": string(data.get("option", ""), "option", required=False)}
    if fields["type"] not in CATEGORIES:
        raise ValueError("Unsupported category")
    if "measurementSource" in data:
        source_kind = data["measurementSource"]
        if source_kind not in ("seller", "page", "spec", "snapshot"):
            raise ValueError("치수 기준을 선택해 주세요.")
        fields["measurementSource"] = source_kind
    for label in ("widthMm", "depthMm", "heightMm"):
        fields[label] = dimensions(data.get(label), label)
    fields["visualHeightMm"] = dimensions(data.get("visualHeightMm", 0), "visualHeightMm", 0)
    for label, (categories, axes) in PART_DIMENSIONS.items():
        value = data.get(label)
        if value is None:
            continue
        value = dimensions(value, label, 0)
        if value == 0:
            continue
        if fields["type"] not in categories or value > min(fields[axis] for axis in axes):
            raise ValueError(f"Measured {label} must match the category and fit within the overall dimensions")
        fields[label] = value
    photos = data.get("photos")
    if not isinstance(photos, list) or len(photos) > 40 or (not photos and data.get("photoInput") != "upload"):
        raise ValueError("At least one product photo URL is required (maximum 40)")
    fields["photos"] = []
    for photo in photos:
        if public_url(photo).scheme != "https":
            raise ValueError("Photo URLs must use HTTPS")
        if photo not in fields["photos"]:
            fields["photos"].append(photo)
    return key, fields



SCHEMA = """
CREATE TABLE IF NOT EXISTS meshes(hash TEXT PRIMARY KEY, bytes BLOB NOT NULL);
CREATE TABLE IF NOT EXISTS products(
 id TEXT PRIMARY KEY, link TEXT NOT NULL, option_key TEXT NOT NULL,
 current_draft TEXT, version INTEGER NOT NULL DEFAULT 0, UNIQUE(link, option_key));
CREATE TABLE IF NOT EXISTS drafts(
 id TEXT PRIMARY KEY, product TEXT NOT NULL REFERENCES products(id), base_version INTEGER NOT NULL,
 metadata TEXT NOT NULL, mesh TEXT REFERENCES meshes(hash), published_version INTEGER);
CREATE INDEX IF NOT EXISTS draft_mesh ON drafts(mesh,published_version);
CREATE TABLE IF NOT EXISTS buyer_models(
 draft TEXT PRIMARY KEY REFERENCES drafts(id), owner TEXT NOT NULL, measured INTEGER NOT NULL,
 state TEXT NOT NULL DEFAULT 'generating', revision INTEGER NOT NULL DEFAULT 0,
 event TEXT, note TEXT NOT NULL DEFAULT '', developer_note TEXT NOT NULL DEFAULT '',
 created TEXT NOT NULL, updated TEXT NOT NULL);
CREATE INDEX IF NOT EXISTS buyer_owner ON buyer_models(owner);
CREATE TABLE IF NOT EXISTS buyer_events(
 draft TEXT NOT NULL REFERENCES buyer_models(draft), revision INTEGER NOT NULL,
 kind TEXT NOT NULL, mesh TEXT NOT NULL, note TEXT NOT NULL, created TEXT NOT NULL,
 PRIMARY KEY(draft,revision,kind));
CREATE TABLE IF NOT EXISTS quicklooks(draft TEXT PRIMARY KEY REFERENCES drafts(id), bytes BLOB NOT NULL);
CREATE TABLE IF NOT EXISTS trellis_jobs(
 draft TEXT PRIMARY KEY REFERENCES drafts(id), state TEXT NOT NULL, error TEXT NOT NULL DEFAULT '',
 photo_hash TEXT NOT NULL, mime TEXT NOT NULL, photo BLOB NOT NULL, expected_mesh TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS trellis_receipts(
 draft TEXT PRIMARY KEY REFERENCES trellis_jobs(draft) ON DELETE CASCADE, report TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS requests(
 link TEXT NOT NULL, source TEXT NOT NULL, requester TEXT NOT NULL, PRIMARY KEY(link,requester));
CREATE TABLE IF NOT EXISTS seller_inquiries(
 id TEXT PRIMARY KEY, draft TEXT NOT NULL REFERENCES drafts(id), question TEXT NOT NULL,
 reply TEXT, created TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP);
"""


class Registry:
    def __init__(self, path):
        self.path = Path(path)
        self.path.parent.mkdir(parents=True, exist_ok=True)
        with self.connection() as db:
            db.execute("PRAGMA journal_mode=WAL")
            db.executescript(SCHEMA)
        # Migrate previously published products once at server start.
        with self.writing() as db:
            if "appearance_key" not in {r["name"] for r in db.execute("PRAGMA table_info(quicklooks)")}:
                db.execute("ALTER TABLE quicklooks ADD COLUMN appearance_key TEXT")
            rows = db.execute("""SELECT d.*, q.appearance_key FROM products p JOIN drafts d ON d.id=p.current_draft
                                 LEFT JOIN quicklooks q ON q.draft=d.id""").fetchall()
            for item in rows:
                if item["appearance_key"] != self._appearance_key(item["mesh"], json.loads(item["metadata"]).get("modelColor")):
                    self._export_ar(db, item)

    @contextlib.contextmanager
    def connection(self):
        db = sqlite3.connect(self.path, isolation_level=None, timeout=15)
        db.row_factory = sqlite3.Row
        db.execute("PRAGMA foreign_keys=ON")
        try:
            yield db
        finally:
            db.close()

    @contextlib.contextmanager
    def writing(self):
        with self.connection() as db:
            db.execute("BEGIN IMMEDIATE")
            try:
                yield db
                db.commit()
            except BaseException:
                db.rollback()
                raise

    def draft(self, data):
        key, fields = product_fields(data)
        option_key = fields["option"].casefold()
        with self.writing() as db:
            db.execute("INSERT INTO products(id,link,option_key) VALUES(?,?,?) ON CONFLICT(link,option_key) DO NOTHING",
                       ("reg-" + uuid4().hex, key, option_key))
            p = db.execute("SELECT id,version FROM products WHERE link=? AND option_key=?", (key, option_key)).fetchone()
            draft_id = uuid4().hex
            db.execute("INSERT INTO drafts(id,product,base_version,metadata) VALUES(?,?,?,?)",
                       (draft_id, p["id"], p["version"], json.dumps(fields, ensure_ascii=False)))
        return {"id": draft_id, "productId": p["id"]}

    @staticmethod
    def _draft_row(db, draft_id):
        row = db.execute("SELECT * FROM drafts WHERE id=?", (draft_id,)).fetchone()
        if not row:
            raise NotFound("Unknown draft")
        return row

    @staticmethod
    def _describe(row):
        return {**json.loads(row["metadata"]), "id": row["id"], "productId": row["product"],
                "state": "approved" if row["published_version"] is not None else "draft",
                "publishedVersion": row["published_version"], "visualMeshSha256": row["mesh"] or ""}

    def draft_info(self, draft_id):
        with self.connection() as db:
            row = self._draft_row(db, draft_id)
            result = self._describe(row)
            source = catalog().get(row["mesh"])
            if source:
                result["sourceAppearance"] = {"palette": source["palette"], "faceMaterials": source.get("faceMaterials", "")}
            return result

    def drafts(self):
        with self.connection() as db:
            rows = db.execute("""SELECT d.*,p.current_draft=d.id AS is_current FROM drafts d
                                 JOIN products p ON p.id=d.product
                                 WHERE d.id NOT IN (SELECT draft FROM buyer_models) ORDER BY d.rowid DESC""")
            return {"drafts": [dict(self._describe(row), isCurrent=bool(row["is_current"])) for row in rows]}

    def ensure_seller_draft(self, draft_id):
        with self.connection() as db:
            if db.execute("SELECT 1 FROM buyer_models WHERE draft=?", (draft_id,)).fetchone():
                raise NotFound("Unknown seller draft")

    def put_mesh(self, draft_id, data, expected=None, *, generation=None, report=None):
        digest = checked_mesh(data)
        with self.writing() as db:
            row = self._draft_row(db, draft_id)
            if row["published_version"] is not None:
                raise Conflict("Create a new draft to change a published option")
            if expected is not None and expected != (row["mesh"] or "none") and digest != row["mesh"]:
                raise Conflict("The draft model changed while this job was running")
            job = db.execute("SELECT state,photo_hash FROM trellis_jobs WHERE draft=?", (draft_id,)).fetchone()
            if generation is not None:
                if not job or job["state"] != "running" or job["photo_hash"] != generation:
                    raise Conflict("이 사진의 생성 작업이 변경되었습니다.")
                db.execute("INSERT OR REPLACE INTO trellis_receipts(draft,report) VALUES(?,?)",
                           (draft_id, json.dumps(report, allow_nan=False)))
                db.execute("UPDATE trellis_jobs SET state='ready',error='' WHERE draft=?", (draft_id,))
                buyer = db.execute("SELECT measured FROM buyer_models WHERE draft=?", (draft_id,)).fetchone()
                if buyer is not None:
                    if not buyer["measured"]:
                        metadata = json.loads(row["metadata"])
                        metadata.update(zip(("widthMm", "depthMm", "heightMm"), report["dimensionsMm"]))
                        db.execute("UPDATE drafts SET metadata=? WHERE id=?", (json.dumps(metadata), draft_id))
                    db.execute("""UPDATE buyer_models SET state='review',revision=revision+1,
                                  updated=strftime('%Y-%m-%dT%H:%M:%fZ','now') WHERE draft=?""", (draft_id,))
            elif job:
                if job["state"] in ("queued", "running"):
                    raise Conflict("사진으로 모델을 생성 중입니다. 완료 후 다시 시도해 주세요.")
                if digest != row["mesh"] or job["state"] == "failed":
                    db.execute("DELETE FROM trellis_jobs WHERE draft=?", (draft_id,))
            db.execute("INSERT OR IGNORE INTO meshes VALUES(?,?)", (digest, data))
            db.execute("UPDATE drafts SET mesh=? WHERE id=?", (digest, draft_id))
            if row["mesh"] and row["mesh"] != digest:
                db.execute("DELETE FROM meshes WHERE hash=? AND NOT EXISTS (SELECT 1 FROM drafts WHERE mesh=?)",
                           (row["mesh"], row["mesh"]))
        return {"visualMeshSha256": digest}

    def draft_mesh(self, draft_id):
        with self.connection() as db:
            row = db.execute("""SELECT m.bytes FROM drafts d LEFT JOIN meshes m ON d.mesh=m.hash
                                WHERE d.id=?""", (draft_id,)).fetchone()
            if row is None:
                raise NotFound("Unknown draft")
            if row["bytes"] is None:
                raise NotFound("No model has been uploaded")
            return row["bytes"]

    @staticmethod
    def _appearance_key(digest, color=None):
        spec = {"palette": [color]} if color else catalog().get(digest, {})
        payload = json.dumps([2, spec.get("palette"), spec.get("faceMaterials")], separators=(",", ":"))
        return hashlib.sha256(payload.encode()).hexdigest()

    @staticmethod
    def _export_ar(db, draft):
        fields = json.loads(draft["metadata"])
        raw = db.execute("SELECT bytes FROM meshes WHERE hash=?", (draft["mesh"],)).fetchone()["bytes"]
        color = fields.get("modelColor")
        archive = package_mesh(raw, fields["widthMm"], fields["depthMm"], fields["visualHeightMm"] or fields["heightMm"],
                               colors={"palette": [color]} if color else None)
        db.execute("INSERT OR REPLACE INTO quicklooks(draft,bytes,appearance_key) VALUES(?,?,?)",
                   (draft["id"], archive, Registry._appearance_key(draft["mesh"], color)))

    def quicklook(self, product_id, version=None):
        with self.connection() as db:
            row = db.execute("""SELECT q.bytes,p.version FROM products p JOIN quicklooks q
                                ON q.draft=p.current_draft WHERE p.id=?""", (product_id,)).fetchone()
        if not row:
            raise NotFound("Unknown published product")
        if version is not None and str(row["version"]) != version:
            raise Conflict("The product version changed. Look up this product again.")
        return row["bytes"]

    @staticmethod
    def _review_metadata(fields, options):
        fields = dict(fields)
        kind = options.get("type", fields["type"])
        if kind not in CATEGORIES:
            raise ValueError("구매자에게 표시할 가구 분류를 선택해 주세요.")
        fields["type"] = kind
        for name, (categories, _) in PART_DIMENSIONS.items():
            if kind not in categories:
                fields.pop(name, None)
        if "modelColor" in options:
            color = options["modelColor"]
            if color is None:
                fields.pop("modelColor", None)
            elif isinstance(color, str) and re.fullmatch(r"#[0-9a-fA-F]{6}", color):
                fields["modelColor"] = color.lower()
            else:
                raise ValueError("대표 색상을 RGB 여섯 자리로 선택해 주세요.")
        return fields

    def update_presentation(self, draft_id, digest, version, options):
        with self.writing() as db:
            row = self._draft_row(db, draft_id)
            product = db.execute("SELECT current_draft,version FROM products WHERE id=?", (row["product"],)).fetchone()
            if product["current_draft"] != draft_id or row["mesh"] != digest or type(version) is not int:
                raise Conflict("현재 공개된 모델을 열고 다시 확인해 주세요.")
            before = json.loads(row["metadata"])
            fields = self._review_metadata(before, options)
            if fields == before:
                return {"version": product["version"]}
            if version != product["version"]:
                raise Conflict("다른 변경이 먼저 저장됐습니다. 상품을 다시 열어 확인해 주세요.")
            next_version = version + 1
            db.execute("UPDATE drafts SET metadata=?,published_version=? WHERE id=?",
                       (json.dumps(fields, ensure_ascii=False), next_version, draft_id))
            db.execute("UPDATE products SET version=? WHERE id=?", (next_version, row["product"]))
            if fields.get("modelColor") != before.get("modelColor"):
                self._export_ar(db, self._draft_row(db, draft_id))
            return {"version": next_version}

    def approve(self, draft_id, expected_hash=None, options=None):
        with self.writing() as db:
            row = self._draft_row(db, draft_id)
            if db.execute("SELECT 1 FROM buyer_models WHERE draft=?", (draft_id,)).fetchone():
                raise Conflict("구매자 개인 모델은 상품으로 공개할 수 없습니다.")
            job = db.execute("SELECT state FROM trellis_jobs WHERE draft=?", (draft_id,)).fetchone()
            if job and job["state"] != "ready":
                raise Conflict("이 사진의 모델 생성과 검토를 완료한 뒤 수락해 주세요.")
            if not row["mesh"]:
                raise Conflict("Upload and review a model before approval")
            if expected_hash is not None and row["mesh"] != expected_hash:
                raise Conflict("The model changed. Review the new version before approving.")
            version = row["published_version"]
            old = json.loads(row["metadata"])
            fields = self._review_metadata(old, options or {})
            if version is not None and fields != old:
                raise Conflict("이미 공개된 상품입니다. 상품을 다시 열어 수정해 주세요.")
            if version is None:
                if fields != old:
                    db.execute("UPDATE drafts SET metadata=? WHERE id=?", (json.dumps(fields, ensure_ascii=False), draft_id))
                    row = self._draft_row(db, draft_id)
                version = row["base_version"] + 1
                cursor = db.execute("UPDATE products SET current_draft=?,version=? WHERE id=? AND version=?",
                                    (draft_id, version, row["product"], row["base_version"]))
                if not cursor.rowcount:
                    raise Conflict("Another version was published. Create a new draft from the latest product.")
                self._export_ar(db, row)
                db.execute("UPDATE drafts SET published_version=? WHERE id=?", (version, draft_id))
                db.execute("DELETE FROM requests WHERE link=(SELECT link FROM products WHERE id=?)", (row["product"],))
        return {"id": row["product"], "status": "approved", "version": version}

    def resolve(self, url):
        key, _ = product_link(url)
        with self.connection() as db:
            rows = db.execute("""SELECT d.* FROM products p JOIN drafts d ON p.current_draft=d.id
                                 WHERE p.link=? ORDER BY p.option_key""", (key,)).fetchall()
        products = [self._public_product(row) for row in rows]
        return {"status": "registered" if products else "unregistered", "products": products}

    @staticmethod
    def _public_product(row):
        fields = json.loads(row["metadata"])
        fields.pop("photos")
        return {**fields, "id": row["product"], "visualMeshVersion": str(row["published_version"]),
                "visualMeshSha256": row["mesh"], "meshUrl": "/api/meshes/" + row["mesh"]}

    def catalog_page(self, category, after=""):
        if category not in CATEGORIES:
            raise ValueError("가구 종류를 선택해 주세요.")
        if after and not re.fullmatch(r"reg-[a-f0-9]{32}", after):
            raise ValueError("Invalid catalog cursor")
        with self.connection() as db:
            rows = db.execute("""SELECT d.* FROM products p JOIN drafts d ON d.id=p.current_draft
                                 WHERE p.id>? AND json_extract(d.metadata,'$.type')=?
                                 ORDER BY p.id LIMIT 51""", (after, category)).fetchall()
        return {"products": [self._public_product(row) for row in rows[:50]],
                "nextCursor": rows[49]["product"] if len(rows) > 50 else ""}

    def mesh(self, digest):
        with self.connection() as db:
            blob = db.execute("""SELECT bytes FROM meshes WHERE hash=? AND EXISTS
                                 (SELECT 1 FROM drafts WHERE mesh=hash AND published_version IS NOT NULL)""",
                              (digest,)).fetchone()
        if not blob:
            raise NotFound("Unknown published mesh")
        return blob["bytes"]

    def request(self, data):
        key, source = product_link(data.get("url"))
        requester = string(data.get("requesterId"), "requesterId", 128)
        if not re.fullmatch(r"[\w-]{8,128}", requester, re.ASCII):
            raise ValueError("Invalid requesterId")
        token = hashlib.sha256(requester.encode("ascii")).hexdigest()
        with self.writing() as db:
            if db.execute("SELECT 1 FROM products WHERE link=? AND current_draft IS NOT NULL", (key,)).fetchone():
                raise Conflict("This product already has a published option")
            db.execute("INSERT OR IGNORE INTO requests VALUES(?,?,?)", (key, source, token))
            count = db.execute("SELECT COUNT(*) FROM requests WHERE link=?", (key,)).fetchone()[0]
        return {"status": "requested", "count": count}

    def requests(self):
        with self.connection() as db:
            rows = db.execute("""SELECT MIN(source) AS source, COUNT(*) AS count FROM requests
                                 GROUP BY link ORDER BY count DESC, source""").fetchall()
        return {"requests": [dict(row) for row in rows]}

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


def product_fields(data):
    key, source = product_link(data.get("source"))
    fields = {"source": source, "name": string(data.get("name"), "product name"),
              "type": string(data.get("type"), "category"),
              "option": string(data.get("option", ""), "option", required=False)}
    if fields["type"] not in ("의자", "책상", "침대", "옷장"):
        raise ValueError("Unsupported category")
    if "measurementSource" in data:
        source_kind = data["measurementSource"]
        if source_kind not in ("seller", "page", "spec", "snapshot"):
            raise ValueError("치수 기준을 선택해 주세요.")
        fields["measurementSource"] = source_kind
    for label in ("widthMm", "depthMm", "heightMm"):
        fields[label] = dimensions(data.get(label), label)
    fields["visualHeightMm"] = dimensions(data.get("visualHeightMm", 0), "visualHeightMm", 0)
    photos = data.get("photos")
    if not isinstance(photos, list) or not 1 <= len(photos) <= 40:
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
CREATE TABLE IF NOT EXISTS quicklooks(draft TEXT PRIMARY KEY REFERENCES drafts(id), bytes BLOB NOT NULL);
CREATE TABLE IF NOT EXISTS requests(
 link TEXT NOT NULL, source TEXT NOT NULL, requester TEXT NOT NULL, PRIMARY KEY(link,requester));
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
            missing = db.execute("""SELECT current_draft FROM products WHERE current_draft IS NOT NULL
                         AND NOT EXISTS (SELECT 1 FROM quicklooks WHERE draft=current_draft)""").fetchall()
            for item in missing:
                self._export_ar(db, self._draft_row(db, item["current_draft"]))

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
                "visualMeshSha256": row["mesh"] or ""}

    def draft_info(self, draft_id):
        with self.connection() as db:
            return self._describe(self._draft_row(db, draft_id))

    def drafts(self):
        with self.connection() as db:
            return {"drafts": [self._describe(row) for row in db.execute("SELECT * FROM drafts ORDER BY rowid DESC")]}

    def put_mesh(self, draft_id, data, expected=None):
        digest = checked_mesh(data)
        with self.writing() as db:
            row = self._draft_row(db, draft_id)
            if row["published_version"] is not None:
                raise Conflict("Create a new draft to change a published option")
            if expected is not None and expected != (row["mesh"] or "none") and digest != row["mesh"]:
                raise Conflict("The draft model changed while this job was running")
            db.execute("INSERT OR IGNORE INTO meshes VALUES(?,?)", (digest, data))
            db.execute("UPDATE drafts SET mesh=? WHERE id=?", (digest, draft_id))
            if row["mesh"] and row["mesh"] != digest:
                db.execute("DELETE FROM meshes WHERE hash=? AND NOT EXISTS (SELECT 1 FROM drafts WHERE mesh=?)",
                           (row["mesh"], row["mesh"]))
        return {"visualMeshSha256": digest}

    def draft_mesh(self, draft_id):
        with self.connection() as db:
            row = self._draft_row(db, draft_id)
            if not row["mesh"]:
                raise NotFound("No model has been uploaded")
            return db.execute("SELECT bytes FROM meshes WHERE hash=?", (row["mesh"],)).fetchone()["bytes"]

    @staticmethod
    def _export_ar(db, draft):
        fields = json.loads(draft["metadata"])
        raw = db.execute("SELECT bytes FROM meshes WHERE hash=?", (draft["mesh"],)).fetchone()["bytes"]
        archive = package_mesh(raw, fields["widthMm"], fields["depthMm"], fields["visualHeightMm"] or fields["heightMm"])
        db.execute("INSERT INTO quicklooks(draft,bytes) VALUES(?,?)", (draft["id"], archive))

    def quicklook(self, product_id, version=None):
        with self.connection() as db:
            row = db.execute("""SELECT q.bytes,p.version FROM products p JOIN quicklooks q
                                ON q.draft=p.current_draft WHERE p.id=?""", (product_id,)).fetchone()
        if not row:
            raise NotFound("Unknown published product")
        if version is not None and str(row["version"]) != version:
            raise Conflict("The product version changed. Look up this product again.")
        return row["bytes"]

    def approve(self, draft_id, expected_hash=None):
        with self.writing() as db:
            row = self._draft_row(db, draft_id)
            if not row["mesh"]:
                raise Conflict("Upload and review a model before approval")
            if expected_hash is not None and row["mesh"] != expected_hash:
                raise Conflict("The model changed. Review the new version before approving.")
            version = row["published_version"]
            if version is None:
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
        products = []
        for row in rows:
            fields = json.loads(row["metadata"])
            fields.pop("photos")
            products.append({**fields, "id": row["product"], "visualMeshVersion": str(row["published_version"]),
                             "visualMeshSha256": row["mesh"], "meshUrl": "/api/meshes/" + row["mesh"]})
        return {"status": "registered" if products else "unregistered", "products": products}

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

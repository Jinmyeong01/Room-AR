"""Questions about a seller's model, shared between the seller and developer."""
import json
import re
from uuid import uuid4

from registry_store import Conflict, NotFound


def message(data, field):
    value = data.get(field)
    if not isinstance(value, str) or not 1 <= len(value.strip()) <= 1000:
        raise ValueError("내용을 1~1000자로 입력해 주세요.")
    return value.strip()


def seller(handler, draft_id):
    store = handler.store
    if handler.command == "GET":
        with store.connection() as db:
            rows = db.execute("""SELECT i.id, question, reply FROM seller_inquiries i
                JOIN drafts d ON d.id=i.draft WHERE d.product=(SELECT product FROM drafts WHERE id=?)
                ORDER BY i.rowid DESC""", (draft_id,)).fetchall()
        return handler._json({"inquiries": [dict(row) for row in rows]})
    if handler.command == "POST":
        question = message(handler._data(), "question")
        with store.writing() as db:
            store._draft_row(db, draft_id)
            db.execute("INSERT INTO seller_inquiries(id,draft,question) VALUES(?,?,?)",
                       (uuid4().hex, draft_id, question))
        return handler._json({"sent": True}, 201)
    raise NotFound("Unknown route")


def developer(handler, route):
    base = "/api/developer/seller-inquiries"
    if handler.command == "GET" and route == base:
        with handler.store.connection() as db:
            rows = db.execute("""SELECT i.id, i.question, i.reply, i.draft, d.metadata
                FROM seller_inquiries i JOIN drafts d ON d.id=i.draft
                ORDER BY (i.reply IS NULL) DESC, i.rowid DESC""").fetchall()
        items = []
        for row in rows:
            fields = json.loads(row["metadata"])
            items.append({key:row[key] for key in ("id", "draft", "question", "reply")} |
                         {key:fields[key] for key in ("name", "type", "option", "source")})
        return handler._json({"inquiries": items})
    match = re.fullmatch(base+r"/([0-9a-f]{32})/reply", route)
    if handler.command == "POST" and match:
        reply = message(handler._data(), "reply")
        with handler.store.writing() as db:
            row = db.execute("SELECT reply FROM seller_inquiries WHERE id=?", (match[1],)).fetchone()
            if not row:
                raise NotFound("문의를 찾지 못했습니다.")
            if row["reply"] is not None and row["reply"] != reply:
                raise Conflict("이미 답변이 등록되었습니다. 문의 목록을 새로고침해 주세요.")
            db.execute("UPDATE seller_inquiries SET reply=? WHERE id=?", (reply, match[1]))
        return handler._json({"answered": True})
    raise NotFound("Unknown route")

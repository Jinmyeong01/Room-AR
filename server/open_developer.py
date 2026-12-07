"""Open the local Mac developer inbox for a Room-AR registry database."""
import argparse
from contextlib import contextmanager
import hashlib
import hmac
from http.client import HTTPConnection, HTTPException
import json
import os
from pathlib import Path
import secrets
import stat
import subprocess
import sys
import threading
from urllib.parse import quote


DEFAULT_DB = Path.home() / "Library/Application Support/AR Team/Room AR Prototype/SellerRegistry/products.sqlite3"


def proof(token, nonce):
    return hmac.new(token.encode(), b"roomar-developer-session-v1:"+nonce.encode("ascii"), hashlib.sha256).hexdigest()


def private_folder(database, create=False):
    database = database.resolve()
    folder = database.parent / ("." + database.name + ".developer-sessions")
    if create:
        folder.mkdir(mode=0o700, exist_ok=True)
    info = folder.lstat()
    if not stat.S_ISDIR(info.st_mode) or stat.S_IMODE(info.st_mode) != 0o700 or info.st_uid != os.getuid():
        raise ValueError("개발자 세션 폴더의 소유자 또는 접근 권한이 올바르지 않습니다.")
    return folder


@contextmanager
def advertise(database, port, token):
    folder = private_folder(database, create=True)
    record = folder / (secrets.token_hex(16) + ".json")
    temporary = record.with_suffix(".tmp")
    try:
        with os.fdopen(os.open(temporary, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600), "w") as file:
            json.dump({"port": port, "key": token, "pid": os.getpid()}, file)
        temporary.rename(record)
        yield
    finally:
        temporary.unlink(missing_ok=True)
        record.unlink(missing_ok=True)


def verified(record):
    # Never trust a saved URL or send the key to a possibly recycled port.
    # A valid response proves this is the server that wrote the private record.
    flags = os.O_RDONLY | os.O_NONBLOCK | os.O_NOFOLLOW
    with os.fdopen(os.open(record, flags), "rb") as file:
        info = os.fstat(file.fileno())
        if (not stat.S_ISREG(info.st_mode) or stat.S_IMODE(info.st_mode) != 0o600
                or info.st_uid != os.getuid() or not 0 < info.st_size <= 2048):
            return None
        session = json.load(file)
    pid = session.get("pid")
    if type(pid) is not int or pid < 1:
        return None
    try:
        os.kill(pid, 0)
    except ProcessLookupError:
        record.unlink(missing_ok=True)
        return None
    port, key = session["port"], session["key"]
    if type(port) is not int or not 0 < port < 65536 or not isinstance(key, str) or not 32 <= len(key) <= 256:
        return None
    nonce = secrets.token_hex(32)
    conn = HTTPConnection("127.0.0.1", port, timeout=1)
    try:
        conn.request("GET", "/api/developer/session-proof?nonce="+nonce)
        with conn.getresponse() as response:
            if response.status != 200 or response.read(65) != proof(key, nonce).encode("ascii"):
                return None
    finally:
        conn.close()
    return port, key


def find_session(database):
    try:
        folder = private_folder(database)
    except FileNotFoundError:
        return None
    for path in folder.glob("*.json"):
        try:
            session = verified(path)
            if session:
                return session
        except (HTTPException, OSError, KeyError, TypeError, ValueError):
            # A previous player may have exited while its session was being read.
            continue
    return None


def open_browser(port, token):
    url = f"http://127.0.0.1:{port}/developer#token=" + quote(token, safe="")
    # Standard input keeps the key out of command lines, terminal history, and the clipboard.
    subprocess.run(["/usr/bin/osascript","-"], input='open location "' + url + '"\n',
                   text=True, check=True, stdout=subprocess.DEVNULL)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--db",type=Path,default=Path(os.environ.get("ROOM_AR_SELLER_DB") or DEFAULT_DB))
    database = parser.parse_args().db
    if not database.is_file():
        raise ValueError("구매자 앱에서 사진 모델을 한 번 연 뒤 개발자 요청함을 열어 주세요.")
    session = find_session(database)
    if session:
        open_browser(*session)
        return
    from registry import make_server
    token = secrets.token_urlsafe(32)
    with make_server("127.0.0.1",0,database,secrets.token_urlsafe(32),developer_only=True) as server:
        server.developer_token = token
        with advertise(database,server.server_port,token):
            runner = threading.Thread(target=server.serve_forever, daemon=True)
            runner.start()
            try:
                open_browser(server.server_port,token)
                print("개발자 요청함을 열었습니다. 수정이 끝날 때까지 이 창을 열어 두세요.",flush=True)
                while runner.is_alive():
                    runner.join(1)
            except KeyboardInterrupt:
                pass
            finally:
                server.shutdown()
                runner.join()


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError, subprocess.CalledProcessError) as exc:
        sys.exit(str(exc))

"""Private, on-demand seller registry for a single Mac desktop demo session."""
import os
import secrets
from pathlib import Path
import sys

if __name__ == "__main__":
    # The Unity player bootstraps with the system Python. A configured venv supplies
    # the optional photo/mesh dependencies for the seller's TRELLIS queue.
    from campus_desktop import packaged
    campus = packaged(__file__) if sys.platform == "darwin" else None
    python = os.environ.pop("ROOM_AR_REGISTRY_PYTHON", "")
    if campus:
        campus.configure()
        python = python or str(campus.root / ".registry-python" / "bin" / "python3")
    # A venv reached through a symlink may report its physical path as
    # sys.executable. Carry the bootstrap state across exec to avoid restarting.
    if python and python != sys.executable and "--registry-python-ready" not in sys.argv[1:]:
        if not Path(python).is_absolute() or not Path(python).is_file() or not os.access(python, os.X_OK):
            raise ValueError("등록 서버에 사용할 Python 실행 파일의 절대 경로를 확인해 주세요.")
        start = "import sys,runpy;sys.path.insert(0,sys.argv[1]);runpy.run_module('desktop_registry',run_name='__main__')"
        os.execv(python, [python, "-I", "-B", "-u", "-c", start, str(Path(__file__).resolve().parent), "--registry-python-ready"])

    from open_developer import advertise
    from registry import make_server
    key = os.environ["ROOM_AR_SELLER_TOKEN"]
    if len(key) < 32:
        raise ValueError("A session key is required")
    parent = os.getppid()
    database = Path(os.environ["ROOM_AR_SELLER_DB"])
    with make_server("127.0.0.1", 0, database, key, authorize_inference=campus.authorize if campus else None) as server:
        if not server.developer_token:
            server.developer_token = secrets.token_urlsafe(32)
        if len(server.developer_token) < 32:
            raise ValueError("개발자 키는 32자 이상이어야 합니다.")
        with advertise(database, server.server_port, server.developer_token):
            print(server.server_port, flush=True)
            server.timeout = 1
            while os.getppid() == parent:
                server.handle_request()

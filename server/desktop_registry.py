"""Private, on-demand seller registry for a single Mac desktop demo session."""
import os
from pathlib import Path
from registry import make_server

if __name__ == "__main__":
    key = os.environ["ROOM_AR_SELLER_TOKEN"]
    if len(key) < 32:
        raise ValueError("A session key is required")
    parent = os.getppid()
    with make_server("127.0.0.1", 0, Path(os.environ["ROOM_AR_SELLER_DB"]), key) as server:
        print(server.server_port, flush=True)
        server.timeout = 1
        while os.getppid() == parent:
            server.handle_request()

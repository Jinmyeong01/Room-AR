"""Start the local seller/buyer demo with three published samples and one seller walkthrough."""
import argparse
import json
import os
import secrets
from pathlib import Path
import webbrowser
from phone_ar import current_phone_origin
from registry import make_server
from seller_source import SAMPLES
from demo_mesh import mesh_for_draft

def seed(store):
    # Preserve previous seller changes and pending requests when restarting the demo.
    if store.drafts()["drafts"]:
        return
    for row in json.loads(SAMPLES.read_text())["products"]:
        if row["file"] == "DESK-001.bytes":
            continue
        data=row["snapshot"]
        draft_id=store.draft(data)["id"]
        reviewed=store.put_mesh(draft_id,mesh_for_draft(data))
        store.approve(draft_id,reviewed["visualMeshSha256"])

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--lan",action="store_true",help="Also listen on Wi-Fi for a phone demo")
    parser.add_argument("--public-base-url", help="LAN origin to advertise when several interfaces are active")
    parser.add_argument("--port",type=int,default=8765)
    parser.add_argument("--db",type=Path,default=Path(__file__).parent/".local/demo.sqlite3")
    parser.add_argument("--open",action="store_true",help="Open the seller dashboard in your browser")
    args=parser.parse_args()
    key=os.environ.get("ROOM_AR_SELLER_TOKEN") or secrets.token_urlsafe(32)
    if len(key)<16:parser.error("Use a seller key of at least 16 characters")
    server=make_server("0.0.0.0" if args.lan else "127.0.0.1",args.port,args.db,key,args.public_base_url)
    server.loopback_seller_only = args.lan
    seed(server.RequestHandlerClass.keywords["store"])
    print(f"판매자 화면  http://127.0.0.1:{args.port}/seller\n구매자 화면  http://127.0.0.1:{args.port}/buyer\nUnity 서버 주소  http://127.0.0.1:{args.port}",flush=True)
    if "ROOM_AR_SELLER_TOKEN" not in os.environ:print("이 실행의 판매자 키  "+key,flush=True)
    if args.lan:
        origin = current_phone_origin(server)
        print("휴대폰 구매자 화면  "+origin+"/buyer" if origin else "Mac과 휴대폰을 같은 Wi-Fi에 연결해 주세요.",flush=True)
    if args.open:webbrowser.open(f"http://127.0.0.1:{args.port}/seller")
    try:server.serve_forever()
    except KeyboardInterrupt:pass
    finally:server.server_close()

if __name__=="__main__":
    main()


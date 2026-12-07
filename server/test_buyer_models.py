"""Buyer upload → private review → developer correction → confirmation."""
from hashlib import sha256
import http.client
import json
from io import BytesIO
from pathlib import Path
import socket
import tempfile
import threading
import time
from types import SimpleNamespace
import unittest
from unittest.mock import patch

from phone_ar import Handoffs
from registry import Handler
from registry_store import Registry
from seller_worker import MANIFEST_HASH, MODEL, REVISION, save, sha
from trellis_jobs import GenerationQueue

try:
    from PIL import Image
    import trimesh
    import fast_simplification
    import scipy
except ImportError:
    Image = None


@unittest.skipIf(Image is None, "Requires the photo registry Python")
class BuyerWorkflow(unittest.TestCase):
    owner = "a"*64
    admin = "dev-"+"b"*32
    ident = "c"*32
    base = "/api/buyer/models/" + ident
    ticket = "/api/developer/corrections/" + ident

    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.store = Registry(Path(temporary.name)/"private.sqlite")
        self.server = SimpleNamespace(server_address=("127.0.0.1",0), server_port=1234,
                                      handoffs=Handoffs(),generations=GenerationQueue(self.store))
        def close():
            self.server.generations.close()
            self.server.generations.thread.join(5)
        self.addCleanup(close)
        self.server.developer_token = self.admin
        config = patch("trellis_jobs.backend_config", return_value="mock")
        config.start()
        self.addCleanup(config.stop)

    def http(self, method, path, data=None, token=None, mime="application/json", extra=None, peer="127.0.0.1"):
        client,serv = socket.socketpair()
        def serve():
            with serv:
                Handler(serv,(peer,1234),self.server,store=self.store,seller_token="seller-test")
        thread=threading.Thread(target=serve)
        thread.start()
        connection = http.client.HTTPConnection("127.0.0.1",timeout=5)
        connection.sock=client
        try:
            headers = {"Content-Type":mime,**(extra or {})}
            if token:
                headers["Authorization"]="Bearer "+token
            if data is not None and not isinstance(data,bytes):
                data = json.dumps(data).encode()
            connection.request(method,path,data,headers)
            with connection.getresponse() as response:
                payload=response.read()
                if "application/json" in response.getheader("Content-Type",""):
                    payload=json.loads(payload)
                return response.status,payload,response.getheader("ETag")
        finally:
            connection.close()
            thread.join(3)

    def test_seller_inquiry_before_and_after_publication(self):
        from test_registry import BODY, model
        draft = self.store.draft(BODY)["id"]
        path = "/api/seller/drafts/"+draft+"/inquiries"
        inbox = "/api/developer/seller-inquiries"
        def ask(text):
            return self.http("POST", path, {"question":text}, token="seller-test")[0]
        self.assertEqual(ask("좌판 높이를 확인해 주세요."), 201)
        self.assertEqual(self.http("GET", inbox, token="seller-test")[0],401)
        self.assertEqual(self.http("GET", path)[0],401)
        row = self.http("GET", inbox, token=self.admin)[1]["inquiries"][0]
        self.assertEqual(row["draft"],draft)
        reply = inbox+"/"+row["id"]+"/reply"
        self.assertEqual(self.http("POST", reply, {"reply":"확인했습니다."}, token=self.admin)[0],200)
        self.assertEqual(self.http("GET", path, token="seller-test")[1]["inquiries"][0]["reply"],"확인했습니다.")
        digest = self.store.put_mesh(draft,model())["visualMeshSha256"]
        self.store.approve(draft,digest)
        self.assertEqual(ask("공개된 색상도 바꿀 수 있나요?"),201)
        self.assertEqual(ask("   "),400)
        proposed = self.store.draft(BODY)["id"]
        later_path = "/api/seller/drafts/"+proposed+"/inquiries"
        self.assertEqual(len(self.http("GET", later_path, token="seller-test")[1]["inquiries"]),2)
        self.assertNotIn("question", self.store.resolve(BODY["source"])["products"][0])

    def fixture(self,path,config):
        glb = path/"raw_model.glb"
        trimesh.creation.box(extents=(1,.5,.25)).export(glb)
        save(path/"result.json",{"jobSha256":sha(path/"job.json"),"glbSha256":sha(glb),
            "inputSha256":sha(path/"input.png"),"model":MODEL,"revision":REVISION,"runtimeManifestSha256":MANIFEST_HASH})

    def generate(self, dims=None):
        photo = Image.new("RGBA",(32,32),(0,0,0,0))
        photo.paste((3,52,48,255),(6,6,26,26))
        data=BytesIO()
        photo.save(data,"PNG")
        self.assertEqual(self.http("PUT",self.base,dims or {},self.owner)[0],200)
        with patch("trellis_jobs.run",side_effect=self.fixture):
            self.assertEqual(self.http("POST",self.base+"/photo",data.getvalue(),self.owner,"image/png")[0],202)
            limit=time.monotonic()+10
            while time.monotonic()<limit:
                _, model,_=self.http("GET",self.base,token=self.owner)
                if model["state"] not in ("running","queued"):
                    break
                time.sleep(.02)
        self.assertEqual(model["state"],"review",model)
        return model

    def test_correction_cycle_and_private_ar(self):
        model = self.generate()
        self.assertFalse(model["measured"])
        self.assertEqual([model[k] for k in ("widthMm","depthMm","heightMm")],[1000,500,250])
        ref = {k:model[k] for k in ("visualMeshSha256","revision")}
        status,mesh,tag=self.http("GET",self.base+"/mesh?revision=1",token=self.owner)
        self.assertEqual((status,tag,sha256(mesh).hexdigest()),(200,'"'+ref["visualMeshSha256"]+'"',ref["visualMeshSha256"]))
        # Use the existing LAN registry path, capture the private handoff and its two conversions.
        self.server.server_address=("0.0.0.0",1234)
        self.server.phone_base_url="http://192.168.4.22:1234"
        status,phone,_=self.http("POST",self.base+"/ar",ref,self.owner)
        self.assertEqual(status,201,phone)
        session=self.server.handoffs.get(phone["url"].split("/")[-1])
        self.assertEqual((session.mesh,session.glb[:4],session.package[:2]),(mesh,b"glTF",b"PK"))
        self.assertNotIn(self.owner,phone["url"])
        self.assertNotIn(self.ident,phone["url"])
        self.assertEqual(self.http("GET",self.base+"/photo",token="d"*64)[0],404)
        self.assertEqual(self.http("GET",self.base+"/mesh")[0],401)
        self.assertEqual(self.http("GET","/api/meshes/"+ref["visualMeshSha256"])[0],404)
        self.assertEqual(self.http("GET","/api/seller/drafts",token="seller-test")[1],{"drafts":[]})
        for action in ("","/mesh","/generation","/generation/photo"):
            self.assertEqual(self.http("GET","/api/seller/drafts/"+self.ident+action,token="seller-test")[0],404)
        self.assertEqual(self.http("POST","/api/seller/drafts/"+self.ident+"/approve",ref,"seller-test")[0],404)
        self.assertEqual(self.http("GET",self.ticket+"/photo",token=self.admin)[0],404)
        note = {**ref,"note":"등받이를\n더 높게 해 주세요."}
        for _ in range(2):
            self.assertEqual(self.http("POST",self.base+"/correction",note,self.owner)[1]["state"],"correction_requested")
        update = trimesh.creation.icosphere().export(file_type="glb")
        admin_q="/api/developer/corrections"
        self.assertEqual(self.http("GET",admin_q,token=self.owner)[0],401)
        self.assertEqual(self.http("GET",admin_q,token="seller-test")[0],401)
        self.assertEqual(self.http("GET",admin_q,token=self.admin,peer="192.168.4.11")[0],403)
        self.assertEqual(self.http("GET",admin_q,token=self.admin)[1]["requests"][0]["note"],note["note"])
        self.assertEqual(self.http("GET",self.ticket+"/model.glb",token=self.admin)[1][:4],b"glTF")
        headers={"X-Expected-Mesh":ref["visualMeshSha256"],"X-Expected-Revision":"1","X-Developer-Note":"changed"}
        for _ in range(2):
            code,revised,_=self.http("PUT",self.ticket+"/mesh",update,self.admin,"model/gltf-binary",headers)
            self.assertEqual(code,200,revised)
            self.assertEqual((revised["state"],revised["revision"],revised["developerNote"]),("review",2,"changed"))
            self.assertEqual([revised[k] for k in ("widthMm","depthMm","heightMm")],[1000,1000,1000])
        self.assertEqual(self.http("POST",self.base+"/confirm",ref,self.owner)[0],409)
        self.assertEqual(self.http("GET",self.base+"/mesh?revision=1",token=self.owner)[0],409)
        new_ref={k:revised[k] for k in ref}
        for _ in range(2):
            self.assertEqual(self.http("POST",self.base+"/confirm",new_ref,self.owner)[1]["state"],"confirmed")
        # Reopen the DB as the next application launch does.
        self.store=Registry(self.store.path)
        self.assertEqual(self.http("GET",admin_q,token=self.admin)[1]["requests"][0]["kind"],"confirmed")
        self.assertEqual(self.http("GET","/api/buyer/models",token=self.owner)[1]["models"][0]["revision"],2)
        self.assertEqual(self.http("GET","/api/meshes/"+new_ref["visualMeshSha256"])[0],404)

    def test_owner_and_input_idempotence_and_measured_scale(self):
        body={"name":"내 의자","heightMm":800,"widthMm":440,"depthMm":400}
        self.assertEqual(self.http("PUT",self.base,{"heightMm":800},self.owner)[0],400)
        self.assertEqual(self.http("PUT",self.base,body,self.owner)[0],200)
        self.assertEqual(self.http("PUT",self.base,body,"d"*64)[0],404)
        self.assertEqual(self.http("PUT",self.base,{},self.owner)[0],409)
        self.assertEqual(self.http("GET","/api/buyer/models",token="d"*64)[1]["models"],[])
        model=self.generate(body)
        self.assertTrue(model["measured"])
        self.assertEqual(model["heightMm"],800)
        self.assertEqual(self.http("POST",self.base+"/correction",{"note":"fix"},self.owner)[0],400)
        self.assertEqual(self.http("POST",self.base+"/correction",dict(model,note=""),self.owner)[0],400)


if __name__=="__main__":
    unittest.main()

package kr.roomar.camera;

import com.sun.net.httpserver.HttpServer;
import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.util.Arrays;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import org.json.JSONArray;
import org.json.JSONObject;

public final class CompanionCheck {
    private static final String TOKEN="0123456789ABCDEFGHIJKLMNOPQRSTUV";
    private static void require(boolean ok,String name) { if(!ok)throw new AssertionError(name);System.out.println("PASS "+name); }
    private static byte[] get(URL url)throws IOException {
        HttpURLConnection c=(HttpURLConnection)url.openConnection(Proxy.NO_PROXY);
        try(InputStream in=c.getInputStream()){return SessionData.read(in,SessionData.MAX_MESH);}
        finally{c.disconnect();}
    }
    public static void main(String[] args)throws Exception {
        byte[] mesh=Files.readAllBytes(Paths.get(args[0])),page=Files.readAllBytes(Paths.get(args[1]));
        byte[] meta="{\"name\":\"Desk\",\"widthMm\":1000,\"depthMm\":600,\"heightMm\":740}".getBytes(StandardCharsets.UTF_8);
        JSONObject metadata=new JSONObject(new String(meta,StandardCharsets.UTF_8));
        byte[] local6=InetAddress.getByName("2001:db8:21:4::22").getAddress();
        byte[] peer6=InetAddress.getByName("2001:db8:21:4::83").getAddress();
        require(SessionData.sameLanPrefix(peer6,local6,64)
            && !SessionData.sameLanPrefix(peer6,local6,128)
            && !SessionData.sameLanPrefix(peer6,local6,0)
            && !SessionData.sameLanPrefix(InetAddress.getByName("2001:db8:21:5::1").getAddress(),local6,64)
            && !SessionData.sameLanPrefix(InetAddress.getByName("ff02::1").getAddress(),local6,64),
            "IPv6 handoff only accepts a directly attached LAN prefix");
        for(String host:new String[]{"127.0.0.1","192.0.0.2","[::1]","[::ffff:7f00:1]","[fe80::1]","example.org"}) {
            try {SessionData.base("http://"+host+":8765/ar/"+TOKEN);throw new AssertionError("Accepted invalid handoff host");}
            catch(IOException expected) {}
        }
        int triangles=ByteBuffer.wrap(mesh).order(ByteOrder.LITTLE_ENDIAN).getInt(8),firstCount=triangles/2;
        JSONObject appearance=new JSONObject().put("palette",new JSONArray().put("#edeee9").put("#262626"))
            .put("faceMaterials",java.util.Base64.getEncoder().encodeToString(new byte[]{1,0,1}));
        if(!SessionData.checkedAppearance(appearance,3).getString("faceMaterials").equals("AQAB"))throw new AssertionError();
        try {SessionData.checkedAppearance(appearance,2);throw new AssertionError("Accepted wrong face count");}
        catch(IOException expected){}
        JSONArray items=new JSONArray();
        for(int i=0;i<2;i++) {
            JSONObject desk=new JSONObject().put("name","Desk").put("firstTriangle",i==0?0:firstCount)
                .put("triangleCount",i==0?firstCount:triangles-firstCount).put("x",i).put("z",0)
                .put("width",1).put("depth",.6).put("yaw",0);
            items.put(desk);
        }
        JSONArray rects=new JSONArray().put(new JSONObject().put("x",-3).put("z",-3).put("width",6).put("depth",6));
        JSONObject layout=new JSONObject().put("items",items).put("floor",new JSONObject().put("rects",rects));
        try {
            items.getJSONObject(1).put("firstTriangle",0);
            SessionData.checkedLayout(layout,triangles);
            throw new AssertionError("accepted overlapping triangle slices");
        } catch(IOException expected) {require(true,"reject overlapping triangle slices");}
        items.getJSONObject(1).put("firstTriangle",firstCount);
        byte[] faceSlots = new byte[triangles];
        for(int i=0;i<triangles;i++) faceSlots[i]=(byte)(i%2);
        appearance.put("faceMaterials",java.util.Base64.getEncoder().encodeToString(faceSlots));
        metadata.put("appearance",SessionData.checkedAppearance(appearance,triangles));
        require(metadata.getJSONObject("appearance").getString("faceMaterials").equals(appearance.getString("faceMaterials")),
            "real mesh face-to-color slots match accepted Android app data");
        if(args.length==3 && args[2].equals("--offline"))return;
        final byte[] details=metadata.put("layout",layout).toString().getBytes(StandardCharsets.UTF_8);
        HttpServer mac=HttpServer.create(new InetSocketAddress(args[2],0),0);
        String prefix="/ar/"+TOKEN+"/";
        mac.createContext(prefix,req->{
            String path=req.getRequestURI().getPath();
            byte[] b=path.equals(prefix+"details.json")?details:path.equals(prefix+"mesh.rmv")?mesh:new byte[0];
            req.sendResponseHeaders(b.length>0?200:404,b.length);
            try(OutputStream out=req.getResponseBody()){out.write(b);}
        });
        mac.start();
        try{
            String base="http://"+args[2]+":"+mac.getAddress().getPort()+prefix;
            for(String u:new String[]{base.replace(args[2],"example.org"),base.replace(args[2],"127.0.0.1"),base+"arbitrary",base+"?extra=true"}) {
                boolean rejected=false;try{SessionData.base(u);}catch(IOException expected){ rejected=true;}
                require(rejected,"reject invalid host/path");
            }
            SessionData data=SessionData.load(base);
            require(Arrays.equals(mesh,data.mesh),"LAN selected mesh fetched without modification");
            try(LoopbackPage local=new LoopbackPage(data,page)){
                URL url=new URL(local.url());
                require(url.getHost().equals("127.0.0.1")&&Arrays.equals(page,get(url)),"WebXR page from trusted bundled asset on loopback");
                require(Arrays.equals(get(new URL(url,"mesh.rmv")),mesh),"local selected model matches source");
                JSONObject served=new JSONObject(new String(get(new URL(url,"details.json")),StandardCharsets.UTF_8));
                require(served.getInt("widthMm")==1000,"physical dimensions served");
                require(served.getJSONObject("appearance").getString("faceMaterials").equals(appearance.getString("faceMaterials")),
                    "per-face colors pass from the grouped handoff to local WebXR");
                JSONArray received=served.getJSONObject("layout").getJSONArray("items");
                require(received.length()==2 && received.getJSONObject(0).getString("name").equals(received.getJSONObject(1).getString("name"))
                    && received.getJSONObject(1).getInt("firstTriangle")==firstCount
                    && served.getJSONObject("layout").getJSONObject("floor").getJSONArray("rects").length()==1,
                    "linked duplicate instance ranges, poses and floor reach the phone's viewer");
                boolean rejected=false;try{get(new URL(url,"../../other/mesh.rmv"));}catch(FileNotFoundException expected){rejected=true;}
                require(rejected,"other session URL rejected");
            }
        }finally{mac.stop(0);}
    }
}

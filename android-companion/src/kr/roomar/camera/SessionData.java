package kr.roomar.camera;

import java.io.*;
import java.net.*;
import java.nio.*;
import java.nio.charset.StandardCharsets;
import java.util.regex.*;
import org.json.JSONObject;

final class SessionData {
    final byte[] details, mesh;
    static final int MAX_MESH = 12 + 12 * (500_000 + 1_000_000);
    private static final Pattern ORIGIN = Pattern.compile("http://([0-9]{1,3})\\.([0-9]{1,3})\\.([0-9]{1,3})\\.([0-9]{1,3}):([0-9]{1,5})/ar/([A-Za-z0-9_-]{32})/?");

    SessionData(byte[] details, byte[] mesh) { this.details=details; this.mesh=mesh; }
    static String base(String source) throws IOException {
        Matcher m=ORIGIN.matcher(source.trim());
        if (!m.matches()) throw new IOException("Mac이 표시한 같은 Wi-Fi의 상품 QR 링크를 입력해 주세요.");
        int[] a=new int[4];
        for(int i=0;i<4;i++) {
            a[i]=Integer.parseInt(m.group(i+1));
            if(a[i]>255 || !String.valueOf(a[i]).equals(m.group(i+1))) throw new IOException("Wi-Fi IP 주소를 확인해 주세요.");
        }
        if(!(a[0]==10 || a[0]==192 && a[1]==168 || a[0]==172 && a[1]>=16 && a[1]<=31))
            throw new IOException("사설 Wi-Fi 주소에서 사용할 수 있습니다. Mac과 휴대폰을 같은 핫스팟에 연결해 보세요.");
        int port=Integer.parseInt(m.group(5));
        if(port<1||port>65535)throw new IOException("서버 포트가 잘못되었습니다.");
        return "http://"+a[0]+"."+a[1]+"."+a[2]+"."+a[3]+":"+port+"/ar/"+m.group(6)+"/";
    }
    static SessionData load(String link) throws Exception {
        String base=base(link);
        JSONObject info=new JSONObject(new String(fetch(base+"details.json",16_384),StandardCharsets.UTF_8));
        JSONObject clean=new JSONObject();
        String name=info.getString("name"); if(name.length()>512)throw new IOException("가구 이름이 너무 깁니다.");
        clean.put("name",name);
        for(String k:new String[]{"widthMm","heightMm","depthMm"}){
            int n=info.getInt(k); if(n<1||n>100_000)throw new IOException("가구 제원을 확인해 주세요."); clean.put(k,n);
        }
        byte[] mesh=fetch(base+"mesh.rmv",MAX_MESH); checkMesh(mesh);
        return new SessionData(clean.toString().getBytes(StandardCharsets.UTF_8),mesh);
    }
    static void checkMesh(byte[] mesh) throws IOException {
        if(mesh.length<12) throw new IOException("가구 모델이 비어 있습니다.");
        ByteBuffer b=ByteBuffer.wrap(mesh).order(ByteOrder.LITTLE_ENDIAN);
        int magic=b.getInt(),nv=b.getInt(),nt=b.getInt();
        if(magic!=0x31564d52 || nv<3 || nv>500_000 || nt<1 || nt>1_000_000 || 12L+12L*(nv+nt)!=mesh.length)
            throw new IOException("가구 모델 형식을 확인해 주세요.");
        for(int i=0;i<nv*3;i++){float v=b.getFloat(); if(!Float.isFinite(v)||Math.abs(v)>100)throw new IOException("잘못된 가구 좌표입니다.");}
        for(int i=0;i<nt*3;i++){int v=b.getInt(); if(v<0||v>=nv)throw new IOException("잘못된 가구 삼각형입니다.");}
    }
    private static byte[] fetch(String url,int limit) throws IOException {
        HttpURLConnection c=(HttpURLConnection)new URL(url).openConnection(Proxy.NO_PROXY);
        try {
            c.setInstanceFollowRedirects(false);c.setConnectTimeout(6000);c.setReadTimeout(12000);
            if(c.getResponseCode()!=200)throw new IOException("가구를 받을 수 없습니다. Mac에서 QR을 다시 열어 주세요.");
            if(c.getContentLengthLong()>limit)throw new IOException("가구 데이터가 너무 큽니다.");
            try(InputStream in=c.getInputStream()){return read(in,limit);}
        }finally{c.disconnect();}
    }
    static byte[] read(InputStream in,int limit)throws IOException{
        ByteArrayOutputStream out=new ByteArrayOutputStream();byte[] block=new byte[8192];
        for(int n;(n=in.read(block))!=-1;){if(n>limit-out.size())throw new IOException("데이터 크기 한도를 초과했습니다.");out.write(block,0,n);}
        return out.toByteArray();
    }
}

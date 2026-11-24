package kr.roomar.camera;

import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.util.UUID;

final class LoopbackPage implements Closeable {
    private final ServerSocket socket;
    private final String prefix="/view/"+UUID.randomUUID().toString()+"/";
    private final SessionData data;
    private final byte[] html;
    LoopbackPage(SessionData data,byte[] html)throws IOException {
        this.data=data;this.html=html;
        socket=new ServerSocket(0,8,InetAddress.getByAddress(new byte[]{127,0,0,1}));
        Thread t=new Thread(this::listen,"room-ar-loopback");t.setDaemon(true);t.start();
    }
    String url(){return "http://127.0.0.1:"+socket.getLocalPort()+prefix+"android";}
    private void listen(){
        while(!socket.isClosed())try(Socket c=socket.accept()){
            c.setSoTimeout(1800);
            byte[] line=new byte[8192];int n=0;InputStream in=c.getInputStream();
            while(n<line.length){int next=in.read();if(next<0)break;line[n++]=(byte)next;
                if(n>=4&&line[n-4]==13&&line[n-3]==10&&line[n-2]==13&&line[n-1]==10)break;}
            String[] headers=new String(line,0,n,StandardCharsets.US_ASCII).split("\\r\\n");
            String[] req=headers[0].split(" ");String host="";
            for(int j=1;j<headers.length;j++)if(headers[j].regionMatches(true,0,"Host:",0,5))host=headers[j].substring(5).trim();
            boolean valid=n<line.length&&req.length==3&&(req[0].equals("GET")||req[0].equals("HEAD"))&&host.equals("127.0.0.1:"+socket.getLocalPort());
            String path=valid?req[1]:"",type="text/plain";byte[] body=null;
            if(path.equals(prefix+"android")){type="text/html; charset=utf-8";body=html;}
            if(path.equals(prefix+"details.json")){type="application/json";body=data.details;}
            if(path.equals(prefix+"mesh.rmv")){type="application/octet-stream";body=data.mesh;}
            boolean ok=body!=null;if(!ok)body=new byte[0];
            String head="HTTP/1.1 "+(ok?"200 OK":"404 Not Found")+"\r\nContent-Type: "+type+"\r\nContent-Length: "+body.length+
                "\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nCache-Control: no-store\r\n"+
                "Content-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; frame-ancestors 'none'\r\n"+
                "Permissions-Policy: xr-spatial-tracking=(self)\r\nConnection: close\r\n\r\n";
            OutputStream out=c.getOutputStream();out.write(head.getBytes(StandardCharsets.US_ASCII));
            if(valid&&req[0].equals("GET"))out.write(body);out.flush();
        }catch(IOException ignored){/* A cancelled browser request leaves the session available. */}
    }
    @Override public void close(){try{socket.close();}catch(IOException ignored){}}
}

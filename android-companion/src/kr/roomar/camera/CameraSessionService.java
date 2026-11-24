package kr.roomar.camera;

import android.app.*;
import android.content.*;
import android.os.*;
import java.io.InputStream;
import java.util.concurrent.*;

public final class CameraSessionService extends Service {
    static final String STOP="kr.roomar.camera.STOP";
    private static final String CHANNEL="camera-session";
    private final Handler main=new Handler(Looper.getMainLooper());
    private final ExecutorService io=Executors.newSingleThreadExecutor();
    private final LocalBinder binder=new LocalBinder();
    private final Runnable expiration=this::stopSession;
    private LoopbackPage page;
    private int request;
    private boolean active, destroyed;
    public final class LocalBinder extends Binder { CameraSessionService service(){return CameraSessionService.this;} }
    interface Listener { void ready(String url); void failure(String message); }
    @Override public IBinder onBind(Intent intent){return binder;}
    @Override public void onCreate(){
        super.onCreate();
        getSystemService(NotificationManager.class).createNotificationChannel(
            new NotificationChannel(CHANNEL,"가구 카메라 AR",NotificationManager.IMPORTANCE_LOW));
    }
    @Override public int onStartCommand(Intent intent,int flags,int startId){
        if(intent!=null && STOP.equals(intent.getAction())){stopSession();return START_NOT_STICKY;}
        Intent home=new Intent(this,MainActivity.class);
        PendingIntent open=PendingIntent.getActivity(this,1,home,PendingIntent.FLAG_IMMUTABLE);
        PendingIntent end=PendingIntent.getService(this,2,new Intent(this,CameraSessionService.class).setAction(STOP),PendingIntent.FLAG_IMMUTABLE);
        Notification notice=new Notification.Builder(this,CHANNEL)
            .setSmallIcon(android.R.drawable.ic_menu_camera).setContentTitle("Room-AR 카메라")
            .setContentText("선택한 가구를 이 휴대폰의 Chrome에 제공하고 있습니다.")
            .setContentIntent(open).addAction(new Notification.Action.Builder(null,"종료",end).build()).setOngoing(true).build();
        startForeground(1,notice);
        main.removeCallbacks(expiration);main.postDelayed(expiration,30*60*1000L);
        return START_NOT_STICKY;
    }
    String current(){return page==null?null:page.url();}
    void open(String link,Listener listener){
        active=true;
        int generation=++request;
        io.execute(()->{
            try{
                SessionData data=SessionData.load(link);
                byte[] html;
                try(InputStream source=getAssets().open("android_ar.html")){html=SessionData.read(source,256*1024);}
                LoopbackPage next=new LoopbackPage(data,html);
                main.post(()->{
                    if(destroyed||generation!=request){next.close();return;}
                    if(page!=null)page.close();
                    page=next;listener.ready(page.url());
                });
            }catch(Exception e){
                main.post(()->{
                    if(!destroyed&&generation==request){
                        if(page==null)stopSession();
                        String message=e.getMessage();
                        listener.failure(message==null?"가구를 열 수 없습니다. Wi-Fi 연결을 확인해 주세요.":message);
                    }
                });
            }
        });
    }
    void stopSession(){
        active=false;++request;
        main.removeCallbacks(expiration);
        if(page!=null){page.close();page=null;}
        stopForeground(STOP_FOREGROUND_REMOVE);stopSelf();
    }
    @Override public void onDestroy(){
        destroyed=true;
        if(active||page!=null)stopSession();
        main.removeCallbacksAndMessages(null);io.shutdownNow();super.onDestroy();
    }
}

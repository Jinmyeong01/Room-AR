package kr.roomar.camera;

import android.app.Activity;
import android.content.*;
import android.graphics.Color;
import android.net.Uri;
import android.os.*;
import android.view.View;
import android.widget.*;

public final class MainActivity extends Activity {
    private EditText address;
    private TextView info;
    private Button view,reopen,stop;
    private CameraSessionService service;
    private boolean bound, foreground, loading;
    private String pendingUrl;
    private final ServiceConnection connection=new ServiceConnection(){
        @Override public void onServiceConnected(ComponentName name,IBinder binder){
            service=((CameraSessionService.LocalBinder)binder).service(); refresh();
        }
        @Override public void onServiceDisconnected(ComponentName name){service=null;loading=false;refresh();}
    };
    private int dp(int n){return Math.round(n*getResources().getDisplayMetrics().density);}
    @Override protected void onCreate(Bundle state){
        super.onCreate(state);
        ScrollView scroll=new ScrollView(this);setContentView(scroll);
        LinearLayout panel=new LinearLayout(this);panel.setOrientation(LinearLayout.VERTICAL);scroll.addView(panel);
        panel.setPadding(dp(24),dp(52),dp(24),dp(32));panel.setBackgroundColor(Color.rgb(246,247,242));
        TextView title=new TextView(this);title.setText("내 방에 가구 놓기");title.setTextSize(26);panel.addView(title);
        TextView guide=new TextView(this);guide.setText("Mac에서 선택한 가구의 QR 링크를 확인하고 Chrome에서 카메라를 여세요.");panel.addView(guide);
        address=new EditText(this);address.setSingleLine();address.setInputType(android.text.InputType.TYPE_CLASS_TEXT|android.text.InputType.TYPE_TEXT_VARIATION_URI);
        address.setHint("Mac에서 받은 상품 QR 링크");address.setId(101);panel.addView(address);
        view=button(panel,"선택한 가구 열기",this::open);
        reopen=button(panel,"카메라 화면 다시 열기",()->{if(service!=null)launch(service.current());});
        stop=button(panel,"이 휴대폰의 AR 세션 종료",()->{if(service!=null)service.stopSession();pendingUrl=null;loading=false;info.setText("AR 세션을 종료했습니다.");refresh();});
        info=new TextView(this);info.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);panel.addView(info);
        readLink(getIntent());refresh();
        bound=bindService(new Intent(this,CameraSessionService.class),connection,BIND_AUTO_CREATE);
    }
    private Button button(LinearLayout p,String label,Runnable action){
        Button b=new Button(this);b.setText(label);b.setOnClickListener(v->action.run());p.addView(b);return b;
    }
    private void readLink(Intent intent){
        if(intent==null)return;
        String link=null;
        if(Intent.ACTION_SEND.equals(intent.getAction()))link=intent.getStringExtra(Intent.EXTRA_TEXT);
        Uri uri=intent.getData();
        if(Intent.ACTION_VIEW.equals(intent.getAction())&&uri!=null&&"roomar".equals(uri.getScheme())&&"open".equals(uri.getHost()))link=uri.getQueryParameter("url");
        if(link!=null&&link.length()<=1024)address.setText(link.trim());
    }
    @Override protected void onNewIntent(Intent intent){super.onNewIntent(intent);setIntent(intent);readLink(intent);}
    private void open(){
        if(service==null||loading)return;
        String link=address.getText().toString();
        try{SessionData.base(link);}catch(Exception e){info.setText(e.getMessage());return;}
        loading=true;refresh();info.setText("선택한 가구를 가져오고 있습니다…");
        startForegroundService(new Intent(this,CameraSessionService.class));
        service.open(link,new CameraSessionService.Listener(){
            public void ready(String url){
                if(isDestroyed())return;
                loading=false;info.setText("Chrome에서 카메라를 켜고 바닥을 비춰 주세요.");refresh();
                if(foreground)launch(url);else pendingUrl=url;
            }
            public void failure(String reason){
                if(isDestroyed())return;
                loading=false;info.setText("가구를 불러오지 못했습니다. "+reason);refresh();
            }
        });
    }
    private void launch(String url){
        if(url==null)return;
        try{startActivity(new Intent(Intent.ACTION_VIEW,Uri.parse(url)).setPackage("com.android.chrome"));}
        catch(ActivityNotFoundException e){info.setText("Google Chrome을 설치하거나 사용 설정한 뒤 다시 열어 주세요.");}
    }
    private void refresh(){
        view.setEnabled(service!=null&&!loading);
        int visible=service!=null&&service.current()!=null?View.VISIBLE:View.GONE;
        reopen.setVisibility(visible);stop.setVisibility(visible);
    }
    @Override protected void onResume(){
        super.onResume();foreground=true;refresh();
        if(pendingUrl!=null){String url=pendingUrl;pendingUrl=null;if(service!=null&&url.equals(service.current()))launch(url);}
    }
    @Override protected void onPause(){foreground=false;super.onPause();}
    @Override protected void onDestroy(){if(bound)unbindService(connection);super.onDestroy();}
}

package com.roomar.demo;

import android.app.Activity;
import android.app.Fragment;
import android.content.Intent;
import android.net.Uri;
import android.os.Bundle;
import com.unity3d.player.UnityPlayer;
import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;

public final class RoomPlanPicker extends Fragment {
    static final int OPEN_IMAGE = 1451;
    static final int MAX_BYTES = 8 * 1024 * 1024;

    public static void open(String receiver, String directory, String token) {
        Activity activity = UnityPlayer.currentActivity;
        activity.runOnUiThread(() -> {
            try {
                Bundle args = new Bundle();
                args.putString("receiver", receiver);
                args.putString("directory", directory);
                args.putString("token", token);
                RoomPlanPicker picker = new RoomPlanPicker();
                picker.setArguments(args);
                activity.getFragmentManager().beginTransaction()
                    .add(picker, "room-ar-plan-" + token).commit();
            } catch (Exception ex) {
                UnityPlayer.UnitySendMessage(receiver, "ReceivePlanSelection", token + "|error");
            }
        });
    }

    @Override public void onCreate(Bundle saved) {
        super.onCreate(saved);
        if (saved != null) return;
        Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT)
            .addCategory(Intent.CATEGORY_OPENABLE).setType("image/*");
        intent.putExtra(Intent.EXTRA_MIME_TYPES, new String[]{"image/png", "image/jpeg"});
        try { startActivityForResult(intent, OPEN_IMAGE); }
        catch (Exception ex) { finish("error"); }
    }

    @Override public void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (request != OPEN_IMAGE) return;
        Uri uri = data == null ? null : data.getData();
        if (result != Activity.RESULT_OK || uri == null) { finish("cancel"); return; }
        final Activity activity = getActivity();
        final String directory = getArguments().getString("directory");
        new Thread(() -> {
            String response;
            try {
                String type = activity.getContentResolver().getType(uri);
                String name = "image/jpeg".equals(type) ? "plan.jpg" : "plan.png";
                try (InputStream input = activity.getContentResolver().openInputStream(uri);
                     FileOutputStream out = new FileOutputStream(new File(directory, name))) {
                    if (input == null) throw new java.io.IOException();
                    byte[] buffer = new byte[16384];
                    int count, total = 0;
                    while ((count = input.read(buffer)) != -1) {
                        total += count;
                        if (total > MAX_BYTES) throw new java.io.IOException();
                        out.write(buffer, 0, count);
                    }
                }
                response = name;
            } catch (Exception ex) { response = "error"; }
            final String completed = response;
            activity.runOnUiThread(() -> finish(completed));
        }, "RoomPlanPicker").start();
    }

    private void finish(String response) {
        Bundle args = getArguments();
        UnityPlayer.UnitySendMessage(args.getString("receiver"), "ReceivePlanSelection", args.getString("token") + "|" + response);
        if (isAdded()) getFragmentManager().beginTransaction().remove(this).commitAllowingStateLoss();
    }
}

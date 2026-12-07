package com.roomar.demo;

import android.app.Activity;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.pm.ResolveInfo;
import android.net.Uri;
import android.os.Bundle;
import android.os.Looper;
import android.widget.Toast;

public final class RoomBuyerReview {
    private static final String SERVICE = "android.support.customtabs.action.CustomTabsService";

    private RoomBuyerReview() {}

    // Only pass the owner's URL to a browser that supports Custom Tabs.
    private static String browserPackage(PackageManager apps) {
        final Intent genericPage = new Intent(Intent.ACTION_VIEW, Uri.parse("https://example.invalid/"));
        genericPage.addCategory(Intent.CATEGORY_BROWSABLE);
        final ResolveInfo preferred = apps.resolveActivity(genericPage, PackageManager.MATCH_DEFAULT_ONLY);
        String fallback = null;
        for (ResolveInfo provider : apps.queryIntentServices(new Intent(SERVICE), 0)) {
            String name = provider.serviceInfo.packageName;
            ResolveInfo browser = apps.resolveActivity(new Intent(genericPage).setPackage(name), PackageManager.MATCH_DEFAULT_ONLY);
            if (browser == null) continue;
            if (preferred != null && name.equals(preferred.activityInfo.packageName)) return name;
            if (fallback == null) fallback = name;
        }
        return fallback;
    }

    public static boolean open(Activity activity, String url) {
        if (activity == null || activity.isFinishing()) return false;
        Uri page = Uri.parse(url);
        if (page.getHost() == null || !("https".equals(page.getScheme()) || "http".equals(page.getScheme()))) return false;
        String browser = browserPackage(activity.getPackageManager());
        if (browser == null) return false;
        Intent tab = new Intent(Intent.ACTION_VIEW, page).setPackage(browser);
        tab.addCategory(Intent.CATEGORY_BROWSABLE);
        Bundle options = new Bundle();
        options.putBinder("android.support.customtabs.extra.SESSION", null);
        options.putInt("android.support.customtabs.extra.TOOLBAR_COLOR", 0xff195942);
        options.putInt("androidx.browser.customtabs.extra.SHARE_STATE", 2); // SHARE_STATE_OFF
        tab.putExtras(options);
        if (Looper.myLooper() == Looper.getMainLooper()) return launch(activity, tab);
        activity.runOnUiThread(() -> {
            if (!launch(activity, tab))
                Toast.makeText(activity, "가구 검토 화면을 열 수 없습니다.", Toast.LENGTH_SHORT).show();
        });
        return true;
    }

    private static boolean launch(Activity activity, Intent tab) {
        if (activity.isFinishing() || activity.isDestroyed()) return false;
        try {
            activity.startActivity(tab);
            return true;
        } catch (ActivityNotFoundException | SecurityException ignored) {
            return false;
        }
    }
}

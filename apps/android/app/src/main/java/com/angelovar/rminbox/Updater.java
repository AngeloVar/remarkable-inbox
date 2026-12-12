package com.angelovar.rminbox;

import android.app.Activity;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageInstaller;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Checks the repo's "apps-latest" release and installs a newer APK through Android's package installer. */
final class Updater {

    static final String ACTION_INSTALL_STATUS = "com.angelovar.rminbox.INSTALL_STATUS";
    private static final String ASSET = "SendToRemarkable.apk";

    private Updater() {}

    static final class Update {
        final int build;
        final String assetUrl;
        Update(int build, String assetUrl) { this.build = build; this.assetUrl = assetUrl; }
    }

    static long currentBuild(Context c) {
        try {
            return c.getPackageManager().getPackageInfo(c.getPackageName(), 0).getLongVersionCode();
        } catch (Exception e) {
            return Long.MAX_VALUE;
        }
    }

    /** Returns the newer release, or null if up to date / offline / anything fails. Call off the UI thread. */
    static Update check(Context c) {
        try {
            String token = Uploader.token(c);
            if (token.isEmpty()) return null;
            HttpURLConnection con = (HttpURLConnection) new URL(
                    "https://api.github.com/repos/" + Uploader.repo(c) + "/releases/tags/apps-latest").openConnection();
            con.setRequestProperty("Authorization", "Bearer " + token);
            con.setRequestProperty("Accept", "application/vnd.github+json");
            con.setConnectTimeout(10000);
            con.setReadTimeout(15000);
            if (con.getResponseCode() != 200) return null;
            JSONObject rel = new JSONObject(new String(Uploader.readAll(con.getInputStream(), 4 << 20), StandardCharsets.UTF_8));

            Matcher m = Pattern.compile("build (\\d+)\\)").matcher(rel.optString("name"));
            if (!m.find()) return null;
            int build = Integer.parseInt(m.group(1));
            if (build <= currentBuild(c)) return null;

            JSONArray assets = rel.optJSONArray("assets");
            if (assets == null) return null;
            for (int i = 0; i < assets.length(); i++) {
                JSONObject a = assets.getJSONObject(i);
                if (ASSET.equals(a.optString("name"))) return new Update(build, a.getString("url"));
            }
            return null;
        } catch (Exception e) {
            return null;
        }
    }

    /** Downloads the APK into the app's cache. Call off the UI thread. */
    static File download(Context c, Update u) throws IOException {
        // The asset URL redirects to a signed storage URL that must be fetched WITHOUT the token.
        HttpURLConnection con = (HttpURLConnection) new URL(u.assetUrl).openConnection();
        con.setInstanceFollowRedirects(false);
        con.setRequestProperty("Authorization", "Bearer " + Uploader.token(c));
        con.setRequestProperty("Accept", "application/octet-stream");
        con.setConnectTimeout(15000);
        int code = con.getResponseCode();
        String next = con.getHeaderField("Location");
        con.disconnect();
        if (code / 100 != 3 || next == null) throw new IOException("Unexpected response " + code);

        HttpURLConnection dl = (HttpURLConnection) new URL(next).openConnection();
        dl.setConnectTimeout(15000);
        dl.setReadTimeout(60000);
        if (dl.getResponseCode() != 200) throw new IOException("Download failed (" + dl.getResponseCode() + ")");
        File f = new File(c.getCacheDir(), "update.apk");
        try (InputStream in = dl.getInputStream(); OutputStream out = new FileOutputStream(f)) {
            byte[] buf = new byte[64 * 1024];
            int n;
            while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
        }
        if (f.length() < 10000) throw new IOException("Downloaded file is too small");
        return f;
    }

    /** Hands the APK to the system installer. Android then asks the user to confirm (status comes back to MainActivity). */
    static void install(Activity a, File apk) throws IOException {
        PackageInstaller pi = a.getPackageManager().getPackageInstaller();
        PackageInstaller.SessionParams params = new PackageInstaller.SessionParams(PackageInstaller.SessionParams.MODE_FULL_INSTALL);
        params.setAppPackageName(a.getPackageName());
        int id = pi.createSession(params);
        PackageInstaller.Session session = pi.openSession(id);
        try {
            try (InputStream in = new FileInputStream(apk); OutputStream out = session.openWrite("update.apk", 0, apk.length())) {
                byte[] buf = new byte[64 * 1024];
                int n;
                while ((n = in.read(buf)) > 0) out.write(buf, 0, n);
                session.fsync(out);
            }
            Intent cb = new Intent(a, MainActivity.class).setAction(ACTION_INSTALL_STATUS);
            PendingIntent pending = PendingIntent.getActivity(a, 0, cb,
                    PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_MUTABLE);
            session.commit(pending.getIntentSender());
        } catch (IOException | RuntimeException e) {
            session.abandon();
            throw e;
        } finally {
            session.close();
        }
    }
}

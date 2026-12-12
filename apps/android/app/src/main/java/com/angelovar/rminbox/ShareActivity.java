package com.angelovar.rminbox;

import android.app.Activity;
import android.content.Intent;
import android.database.Cursor;
import android.net.Uri;
import android.os.Bundle;
import android.provider.OpenableColumns;
import android.widget.Toast;

import java.io.IOException;
import java.io.InputStream;
import java.util.ArrayList;
import java.util.List;

/**
 * Invisible share target. Share a PDF/EPUB (or a paper link) → this uploads it, shows a toast, and closes.
 * MainActivity also hands its picked files and pasted links to this activity, so there's one upload path.
 */
public class ShareActivity extends Activity {

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);

        final String token = Uploader.token(this);
        final String repo = Uploader.repo(this);
        if (token.isEmpty()) {
            toast("Set up Send to reMarkable first (paste your GitHub token).");
            startActivity(new Intent(this, MainActivity.class));
            finish();
            return;
        }

        Intent in = getIntent();
        final List<Uri> uris = new ArrayList<>();
        if (Intent.ACTION_SEND_MULTIPLE.equals(in.getAction())) {
            ArrayList<Uri> list = in.getParcelableArrayListExtra(Intent.EXTRA_STREAM);
            if (list != null) uris.addAll(list);
        } else {
            Uri one = in.getParcelableExtra(Intent.EXTRA_STREAM);
            if (one != null) uris.add(one);
        }
        final String link = uris.isEmpty() ? Uploader.findUrl(in.getStringExtra(Intent.EXTRA_TEXT)) : null;

        if (uris.isEmpty() && link == null) {
            toast("Nothing to send. Share a PDF, an EPUB, or a link to a paper.");
            finish();
            return;
        }

        toast(link != null ? "Fetching paper…" : "Sending " + (uris.size() == 1 ? "to reMarkable…" : uris.size() + " files…"));

        new Thread(() -> {
            List<String> sent = new ArrayList<>();
            String error = null;
            try {
                if (link != null) {
                    sent.add(Uploader.upload(token, repo, Uploader.fetchLink(link)));
                } else {
                    for (Uri u : uris) sent.add(Uploader.upload(token, repo, read(u)));
                }
            } catch (Exception e) {
                error = e.getMessage() != null ? e.getMessage() : e.toString();
            }

            final String msg;
            if (error == null) {
                msg = sent.size() == 1 ? "✓ Sent: " + stripExt(sent.get(0)) + "\nIt'll be on the tablet in about a minute."
                                       : "✓ Sent " + sent.size() + " files to reMarkable";
            } else if (sent.isEmpty()) {
                msg = "✗ Not sent: " + error;
            } else {
                msg = "Sent " + sent.size() + ", then failed: " + error;
            }
            runOnUiThread(() -> {
                Toast.makeText(getApplicationContext(), msg, Toast.LENGTH_LONG).show();
                finish();
            });
        }).start();
    }

    private Uploader.Doc read(Uri uri) throws IOException {
        String name = null;
        try (Cursor c = getContentResolver().query(uri, new String[]{OpenableColumns.DISPLAY_NAME}, null, null, null)) {
            if (c != null && c.moveToFirst()) name = c.getString(0);
        } catch (Exception ignored) { }
        if (name == null) name = uri.getLastPathSegment();
        String type = getContentResolver().getType(uri);
        if (name != null && !name.contains(".")) {
            if ("application/epub+zip".equals(type)) name += ".epub";
            else name += ".pdf";
        }

        InputStream is = getContentResolver().openInputStream(uri);
        if (is == null) throw new IOException("Couldn't open " + name);
        byte[] data = Uploader.readAll(is, Uploader.MAX_BYTES + 1);
        return new Uploader.Doc(name, data);
    }

    private static String stripExt(String n) {
        int d = n.lastIndexOf('.');
        return d > 0 ? n.substring(0, d) : n;
    }

    private void toast(String s) {
        Toast.makeText(getApplicationContext(), s, Toast.LENGTH_LONG).show();
    }
}

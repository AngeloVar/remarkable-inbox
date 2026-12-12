package com.angelovar.rminbox;

import android.app.Activity;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Intent;
import android.content.pm.PackageInstaller;
import android.graphics.Typeface;
import android.net.Uri;
import android.os.Bundle;
import android.provider.Settings;
import android.text.InputType;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import java.io.File;

import java.util.ArrayList;

/** Home screen: one big "Choose files" button, a link box, and the one-time token setup. */
public class MainActivity extends Activity {

    private static final int PICK = 1;
    private static final String NEW_TOKEN_URL = "https://github.com/settings/personal-access-tokens/new";

    private TextView status;
    private EditText linkBox, tokenBox, repoBox;
    private View sendSection;
    private Button updateBtn;
    private Updater.Update pendingUpdate;
    private boolean checkedThisSession;

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);

        LinearLayout col = new LinearLayout(this);
        col.setOrientation(LinearLayout.VERTICAL);
        int pad = dp(20);
        col.setPadding(pad, pad, pad, pad);

        TextView title = new TextView(this);
        title.setText("Send to reMarkable");
        title.setTextSize(TypedValue.COMPLEX_UNIT_SP, 26);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        col.addView(title);

        status = new TextView(this);
        status.setPadding(0, dp(4), 0, dp(16));
        col.addView(status);

        updateBtn = new Button(this);
        updateBtn.setVisibility(View.GONE);
        updateBtn.setOnClickListener(v -> startUpdate());
        col.addView(updateBtn);

        // ---- send section
        LinearLayout send = new LinearLayout(this);
        send.setOrientation(LinearLayout.VERTICAL);
        sendSection = send;

        Button pick = new Button(this);
        pick.setText("Choose PDFs / EPUBs");
        pick.setTextSize(TypedValue.COMPLEX_UNIT_SP, 18);
        pick.setMinHeight(dp(64));
        pick.setOnClickListener(v -> {
            Intent i = new Intent(Intent.ACTION_OPEN_DOCUMENT);
            i.addCategory(Intent.CATEGORY_OPENABLE);
            i.setType("*/*");
            i.putExtra(Intent.EXTRA_MIME_TYPES, new String[]{"application/pdf", "application/epub+zip"});
            i.putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true);
            startActivityForResult(i, PICK);
        });
        send.addView(pick);

        send.addView(label("…or paste a link to a paper (arXiv or any PDF):"));
        linkBox = new EditText(this);
        linkBox.setHint("https://arxiv.org/abs/…");
        linkBox.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_URI);
        linkBox.setSingleLine(true);
        send.addView(linkBox);
        Button sendLink = new Button(this);
        sendLink.setText("Send link");
        sendLink.setOnClickListener(v -> {
            String url = Uploader.findUrl(linkBox.getText().toString());
            if (url == null) { linkBox.setError("Paste a link starting with http"); return; }
            Intent i = new Intent(this, ShareActivity.class);
            i.setAction(Intent.ACTION_SEND);
            i.setType("text/plain");
            i.putExtra(Intent.EXTRA_TEXT, url);
            startActivity(i);
            linkBox.setText("");
        });
        send.addView(sendLink);

        TextView tip = label("Tip: from any app, tap Share → Send to reMarkable. That's the one-tap way.");
        tip.setPadding(0, dp(12), 0, dp(24));
        send.addView(tip);
        col.addView(send);

        // ---- setup section
        TextView setupTitle = new TextView(this);
        setupTitle.setText("Setup");
        setupTitle.setTextSize(TypedValue.COMPLEX_UNIT_SP, 20);
        setupTitle.setTypeface(Typeface.DEFAULT_BOLD);
        col.addView(setupTitle);

        col.addView(label("1. Make a GitHub token: Repository access → Only select repositories → remarkable-inbox. "
                + "Permissions → Contents → Read and write. Set the expiration to whatever you like."));
        Button getToken = new Button(this);
        getToken.setText("Open GitHub token page");
        getToken.setOnClickListener(v -> startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse(NEW_TOKEN_URL))));
        col.addView(getToken);

        col.addView(label("2. Paste it here:"));
        tokenBox = new EditText(this);
        tokenBox.setHint("github_pat_…");
        tokenBox.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_PASSWORD);
        tokenBox.setSingleLine(true);
        col.addView(tokenBox);

        col.addView(label("Repo:"));
        repoBox = new EditText(this);
        repoBox.setSingleLine(true);
        repoBox.setText(Uploader.repo(this));
        col.addView(repoBox);

        Button save = new Button(this);
        save.setText("Save and test");
        save.setOnClickListener(v -> saveAndTest());
        col.addView(save);

        ScrollView sv = new ScrollView(this);
        sv.setFitsSystemWindows(true);
        sv.addView(col);
        setContentView(sv);
        refresh();
        handleInstallStatus(getIntent());
    }

    @Override
    protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        handleInstallStatus(intent);
    }

    @Override
    protected void onResume() {
        super.onResume();
        refresh();
        if (!checkedThisSession && !Uploader.token(this).isEmpty()) {
            checkedThisSession = true;
            new Thread(() -> {
                Updater.Update u = Updater.check(this);
                if (u != null) runOnUiThread(() -> {
                    pendingUpdate = u;
                    updateBtn.setText("Update available (build " + u.build + "). Tap to install");
                    updateBtn.setEnabled(true);
                    updateBtn.setVisibility(View.VISIBLE);
                });
            }).start();
        }
    }

    // ---------------------------------------------------------------- self-update

    private void startUpdate() {
        if (pendingUpdate == null) return;
        if (!getPackageManager().canRequestPackageInstalls()) {
            Toast.makeText(this, "Allow \"Install unknown apps\" for Send to reMarkable, then come back and tap Update again.",
                    Toast.LENGTH_LONG).show();
            startActivity(new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:" + getPackageName())));
            return;
        }
        final Updater.Update u = pendingUpdate;
        updateBtn.setEnabled(false);
        updateBtn.setText("Downloading update…");
        new Thread(() -> {
            try {
                File apk = Updater.download(this, u);
                runOnUiThread(() -> {
                    try {
                        Updater.install(this, apk);
                        updateBtn.setText("Installing…");
                    } catch (Exception e) {
                        updateFailed(e.getMessage());
                    }
                });
            } catch (Exception e) {
                runOnUiThread(() -> updateFailed(e.getMessage()));
            }
        }).start();
    }

    private void handleInstallStatus(Intent intent) {
        if (intent == null || !Updater.ACTION_INSTALL_STATUS.equals(intent.getAction())) return;
        int st = intent.getIntExtra(PackageInstaller.EXTRA_STATUS, Integer.MIN_VALUE);
        if (st == PackageInstaller.STATUS_PENDING_USER_ACTION) {
            Intent confirm = intent.getParcelableExtra(Intent.EXTRA_INTENT);
            if (confirm != null) startActivity(confirm);       // Android's "Update this app?" screen
        } else if (st == PackageInstaller.STATUS_SUCCESS) {
            updateBtn.setVisibility(View.GONE);
            Toast.makeText(this, "Updated ✓", Toast.LENGTH_SHORT).show();
        } else if (st != Integer.MIN_VALUE) {
            String msg = intent.getStringExtra(PackageInstaller.EXTRA_STATUS_MESSAGE);
            updateFailed(st == PackageInstaller.STATUS_FAILURE_ABORTED ? "cancelled" : msg);
        }
    }

    private void updateFailed(String why) {
        updateBtn.setEnabled(true);
        updateBtn.setVisibility(View.VISIBLE);
        updateBtn.setText("Update failed" + (why != null ? " (" + why + ")" : "") + ". Tap to retry");
    }

    @Override
    public void onWindowFocusChanged(boolean hasFocus) {
        super.onWindowFocusChanged(hasFocus);
        // Clipboard is only readable while focused. Prefill a copied paper link so it's one tap to send.
        if (hasFocus && linkBox != null && linkBox.getText().length() == 0) {
            try {
                ClipboardManager cm = (ClipboardManager) getSystemService(CLIPBOARD_SERVICE);
                ClipData clip = cm == null ? null : cm.getPrimaryClip();
                if (clip != null && clip.getItemCount() > 0) {
                    CharSequence t = clip.getItemAt(0).getText();
                    String url = t == null ? null : Uploader.findUrl(t.toString());
                    if (url != null && (url.contains("arxiv.org") || url.toLowerCase().contains(".pdf")))
                        linkBox.setText(url);
                }
            } catch (Exception ignored) { }
        }
    }

    @Override
    protected void onActivityResult(int req, int res, Intent data) {
        super.onActivityResult(req, res, data);
        if (req != PICK || res != RESULT_OK || data == null) return;
        ArrayList<Uri> uris = new ArrayList<>();
        if (data.getClipData() != null) {
            for (int i = 0; i < data.getClipData().getItemCount(); i++) uris.add(data.getClipData().getItemAt(i).getUri());
        } else if (data.getData() != null) {
            uris.add(data.getData());
        }
        if (uris.isEmpty()) return;
        Intent i = new Intent(this, ShareActivity.class);
        i.setAction(Intent.ACTION_SEND_MULTIPLE);
        i.setType("application/pdf");
        i.putParcelableArrayListExtra(Intent.EXTRA_STREAM, uris);
        i.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        startActivity(i);
    }

    private void saveAndTest() {
        String tok = tokenBox.getText().toString().trim();
        if (tok.isEmpty()) tok = Uploader.token(this);   // allow re-testing / changing only the repo
        String repo = repoBox.getText().toString().trim();
        if (repo.isEmpty()) repo = Uploader.DEFAULT_REPO;
        if (tok.isEmpty()) { tokenBox.setError("Paste your token"); return; }

        final String t = tok, r = repo;
        status.setText("Testing…");
        new Thread(() -> {
            String err = Uploader.test(t, r);
            runOnUiThread(() -> {
                if (err == null) {
                    Uploader.prefs(this).edit().putString("token", t).putString("repo", r).apply();
                    tokenBox.setText("");
                    refresh();
                    status.setText("✓ Connected to " + r + ". You're set.");
                } else {
                    status.setText("✗ " + err);
                }
            });
        }).start();
    }

    private void refresh() {
        boolean ready = !Uploader.token(this).isEmpty();
        sendSection.setVisibility(ready ? View.VISIBLE : View.GONE);
        status.setText(ready ? "Ready. Files go to the Inbox folder on your tablet.  (build " + Updater.currentBuild(this) + ")"
                             : "Not set up yet. Do the two setup steps below.");
    }

    private TextView label(String s) {
        TextView t = new TextView(this);
        t.setText(s);
        t.setPadding(0, dp(8), 0, dp(4));
        t.setGravity(Gravity.START);
        return t;
    }

    private int dp(int v) {
        return Math.round(v * getResources().getDisplayMetrics().density);
    }
}

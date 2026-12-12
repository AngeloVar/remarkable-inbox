package com.angelovar.rminbox;

import android.content.Context;
import android.content.SharedPreferences;
import android.util.Base64;
import android.util.Base64OutputStream;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Puts files into the repo's inbox/ folder via the GitHub Contents API. The repo's Action does the rest. */
final class Uploader {

    static final String DEFAULT_REPO = "AngeloVar/remarkable-inbox";
    static final long MAX_BYTES = 50L * 1024 * 1024;

    private Uploader() {}

    static SharedPreferences prefs(Context c) {
        return c.getSharedPreferences("settings", Context.MODE_PRIVATE);
    }

    static String token(Context c) { return prefs(c).getString("token", "").trim(); }

    static String repo(Context c) {
        String r = prefs(c).getString("repo", "").trim();
        return r.isEmpty() ? DEFAULT_REPO : r;
    }

    /** A file to send: display name + contents. */
    static final class Doc {
        final String name;
        final byte[] data;
        Doc(String name, byte[] data) { this.name = name; this.data = data; }
    }

    // ---------------------------------------------------------------- upload

    /** Uploads to inbox/. If a same-named file is still waiting there, adds " (2)", " (3)"… Returns the name used. */
    static String upload(String token, String repo, Doc doc) throws IOException {
        if (doc.data.length > MAX_BYTES) throw new IOException(doc.name + " is over 50 MB");
        String base = cleanName(doc.name);
        String ext = "";
        int dot = base.lastIndexOf('.');
        if (dot > 0) { ext = base.substring(dot); base = base.substring(0, dot); }

        for (int attempt = 1; attempt <= 6; attempt++) {
            String name = attempt == 1 ? base + ext : base + " (" + attempt + ")" + ext;
            int code = put(token, repo, name, doc.data);
            if (code == 200 || code == 201) return name;
            if (code != 422) throw new IOException(explain(code));
            // 422 = a file with this name is already queued in inbox/ → try the next name
        }
        throw new IOException("Too many files named " + base + ext + " waiting in the inbox");
    }

    private static int put(String token, String repo, String name, byte[] data) throws IOException {
        String path = URLEncoder.encode(name, "UTF-8").replace("+", "%20");
        URL url = new URL("https://api.github.com/repos/" + repo + "/contents/inbox/" + path);

        byte[] head = ("{\"message\":" + json("Add " + name) + ",\"content\":\"").getBytes(StandardCharsets.UTF_8);
        byte[] tail = "\"}".getBytes(StandardCharsets.UTF_8);
        long b64Len = ((data.length + 2L) / 3L) * 4L;

        HttpURLConnection con = (HttpURLConnection) url.openConnection();
        try {
            con.setRequestMethod("PUT");
            con.setConnectTimeout(20000);
            con.setReadTimeout(120000);
            con.setDoOutput(true);
            con.setFixedLengthStreamingMode(head.length + b64Len + tail.length);
            con.setRequestProperty("Authorization", "Bearer " + token);
            con.setRequestProperty("Accept", "application/vnd.github+json");
            con.setRequestProperty("X-GitHub-Api-Version", "2022-11-28");
            con.setRequestProperty("Content-Type", "application/json");

            OutputStream out = con.getOutputStream();
            out.write(head);
            Base64OutputStream b64 = new Base64OutputStream(out, Base64.NO_WRAP | Base64.NO_CLOSE);
            b64.write(data);
            b64.close();             // flushes padding, leaves `out` open
            out.write(tail);
            out.close();
            return con.getResponseCode();
        } finally {
            con.disconnect();
        }
    }

    /** Checks the token can push to the repo. Returns null if fine, else a message. */
    static String test(String token, String repo) {
        try {
            HttpURLConnection con = (HttpURLConnection) new URL("https://api.github.com/repos/" + repo).openConnection();
            con.setRequestProperty("Authorization", "Bearer " + token);
            con.setRequestProperty("Accept", "application/vnd.github+json");
            con.setConnectTimeout(15000);
            con.setReadTimeout(15000);
            int code = con.getResponseCode();
            if (code != 200) return explain(code);
            String body = new String(readAll(con.getInputStream(), 1 << 20), StandardCharsets.UTF_8);
            if (!body.replace(" ", "").contains("\"push\":true"))
                return "Token can see the repo but can't write to it. Give it Contents: Read and write.";
            return null;
        } catch (IOException e) {
            return "No connection: " + e.getMessage();
        }
    }

    private static String explain(int code) {
        switch (code) {
            case 401: return "GitHub rejected the token (expired or mistyped). Paste a new one in the app.";
            case 403: return "The token isn't allowed to write to the repo. Give it Contents: Read and write.";
            case 404: return "Repo not found. Check the repo name, and that the token covers it.";
            case 409: return "GitHub was busy (conflict). Try again.";
            default:  return "GitHub error " + code;
        }
    }

    // ---------------------------------------------------------------- links

    private static final Pattern URL_RE = Pattern.compile("https?://\\S+");
    private static final Pattern ARXIV_RE =
            Pattern.compile("arxiv\\.org/(?:abs|pdf|html)/([^?#\\s]+?)(?:\\.pdf)?/?(?:[?#].*)?$", Pattern.CASE_INSENSITIVE);

    static String findUrl(String text) {
        if (text == null) return null;
        Matcher m = URL_RE.matcher(text);
        return m.find() ? m.group().replaceAll("[)\\].,;>\"']+$", "") : null;
    }

    /** Downloads a paper from a link. arXiv abs/pdf/html links become the PDF, named after the paper title. */
    static Doc fetchLink(String link) throws IOException {
        Matcher ax = ARXIV_RE.matcher(link);
        String pdfUrl = link;
        String name = null;
        if (ax.find()) {
            String id = ax.group(1);
            pdfUrl = "https://arxiv.org/pdf/" + id;
            String title = arxivTitle(id);
            name = (title != null ? title + " (arXiv " + id + ")" : "arXiv " + id) + ".pdf";
        }

        HttpURLConnection con = (HttpURLConnection) new URL(pdfUrl).openConnection();
        con.setInstanceFollowRedirects(true);
        con.setConnectTimeout(20000);
        con.setReadTimeout(60000);
        con.setRequestProperty("User-Agent", "SendToRemarkable/1.0 (personal reader app)");
        int code = con.getResponseCode();
        if (code >= 400) throw new IOException("Couldn't download the link (HTTP " + code + ")");
        byte[] data = readAll(con.getInputStream(), MAX_BYTES + 1);
        if (data.length > MAX_BYTES) throw new IOException("That PDF is over 50 MB");
        if (data.length < 5 || !new String(data, 0, 5, StandardCharsets.ISO_8859_1).equals("%PDF-"))
            throw new IOException("That link is a web page, not a PDF. Open the paper's PDF and share that link.");

        if (name == null) {
            String cd = con.getHeaderField("Content-Disposition");
            Matcher m = cd == null ? null : Pattern.compile("filename\\*?=(?:UTF-8'')?\"?([^\";]+)").matcher(cd);
            if (m != null && m.find()) name = java.net.URLDecoder.decode(m.group(1), "UTF-8");
            else {
                String p = con.getURL().getPath();
                name = p.substring(p.lastIndexOf('/') + 1);
            }
            if (name.isEmpty()) name = "Paper";
            if (!name.toLowerCase().endsWith(".pdf")) name += ".pdf";
        }
        return new Doc(name, data);
    }

    private static String arxivTitle(String id) {
        try {
            HttpURLConnection con = (HttpURLConnection) new URL(
                    "https://export.arxiv.org/api/query?id_list=" + URLEncoder.encode(id, "UTF-8")).openConnection();
            con.setConnectTimeout(10000);
            con.setReadTimeout(15000);
            String xml = new String(readAll(con.getInputStream(), 1 << 20), StandardCharsets.UTF_8);
            int entry = xml.indexOf("<entry>");
            if (entry < 0) return null;
            Matcher m = Pattern.compile("<title>([\\s\\S]*?)</title>").matcher(xml);
            if (!m.find(entry)) return null;
            String t = m.group(1).replaceAll("\\s+", " ").trim()
                    .replace("&amp;", "&").replace("&lt;", "<").replace("&gt;", ">").replace("&quot;", "\"");
            if (t.isEmpty() || t.equalsIgnoreCase("Error")) return null;
            return t.length() > 120 ? t.substring(0, 120).trim() : t;
        } catch (IOException e) {
            return null;
        }
    }

    // ---------------------------------------------------------------- helpers

    static byte[] readAll(InputStream in, long limit) throws IOException {
        try (InputStream is = in) {
            ByteArrayOutputStream bos = new ByteArrayOutputStream();
            byte[] buf = new byte[64 * 1024];
            int n;
            while ((n = is.read(buf)) > 0) {
                bos.write(buf, 0, n);
                if (bos.size() > limit) break;
            }
            return bos.toByteArray();
        }
    }

    static String cleanName(String n) {
        if (n == null || n.trim().isEmpty()) n = "Document.pdf";
        n = n.replaceAll("[\\\\/:*?\"<>|#%\\p{Cntrl}]", " ").replaceAll("\\s+", " ").trim();
        return n.isEmpty() ? "Document.pdf" : n;
    }

    private static String json(String s) {
        StringBuilder b = new StringBuilder("\"");
        for (char ch : s.toCharArray()) {
            if (ch == '"' || ch == '\\') b.append('\\').append(ch);
            else if (ch < 0x20) b.append(String.format("\\u%04x", (int) ch));
            else b.append(ch);
        }
        return b.append('"').toString();
    }
}

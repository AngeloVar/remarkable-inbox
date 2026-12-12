// Send to reMarkable for Windows.
// Puts PDFs/EPUBs (or a paper link) into the inbox/ folder of the GitHub repo; the repo's Action
// uploads them to the reMarkable cloud and the tablet syncs them.
//
// Ways to send (after one-time setup):
//   • Right-click a file → Send to → reMarkable
//   • Drag files onto the desktop icon
//   • Open the app: drop files / click to choose / paste a paper link

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RmInbox
{
    static class Program
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Updater.CleanUpOldCopies();
            var cfg = Config.Load();
            if (string.IsNullOrEmpty(cfg.Token))
            {
                using (var setup = new SetupForm(cfg, firstRun: true))
                    if (setup.ShowDialog() != DialogResult.OK) return;
            }
            else Installer.UpdateInstalledCopy();   // running a newer download: refresh the copy the shortcuts point to

            var files = args.Where(File.Exists).ToArray();
            if (files.Length > 0) Application.Run(new QuickSendForm(cfg, files));
            else Application.Run(new MainForm(cfg));
        }
    }

    // =====================================================================================  settings

    sealed class Config
    {
        public string Token = "";
        public string Repo = Uploader.DefaultRepo;

        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SendToRemarkable"); } }
        static string FilePath { get { return Path.Combine(Dir, "settings.txt"); } }

        public static Config Load()
        {
            var c = new Config();
            try
            {
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1).Trim();
                    if (k == "repo" && v.Length > 0) c.Repo = v;
                    if (k == "token" && v.Length > 0)   // encrypted with Windows (DPAPI), readable only by this user
                        c.Token = Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(v), null, DataProtectionScope.CurrentUser));
                }
            }
            catch { }
            return c;
        }

        public void Save()
        {
            Directory.CreateDirectory(Dir);
            string enc = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(Token), null, DataProtectionScope.CurrentUser));
            File.WriteAllLines(FilePath, new[] { "repo=" + Repo, "token=" + enc });
        }
    }

    // =====================================================================================  GitHub + links

    sealed class Doc
    {
        public string Name; public byte[] Data;
        public Doc(string name, byte[] data) { Name = name; Data = data; }
    }

    static class Uploader
    {
        public const string DefaultRepo = "AngeloVar/remarkable-inbox";
        public const long MaxBytes = 50L * 1024 * 1024;
        const string UA = "SendToRemarkable/1.0 (personal reader app)";

        /// Uploads into inbox/. If a same-named file is still queued there, uses " (2)", " (3)"…
        public static string Upload(Config cfg, Doc doc)
        {
            if (doc.Data.LongLength > MaxBytes) throw new Exception(doc.Name + " is over 50 MB");
            string clean = CleanName(doc.Name);
            string ext = Path.GetExtension(clean), stem = Path.GetFileNameWithoutExtension(clean);
            if (stem.Length == 0) { stem = clean; ext = ""; }
            string b64 = Convert.ToBase64String(doc.Data);

            for (int attempt = 1; attempt <= 6; attempt++)
            {
                string name = attempt == 1 ? stem + ext : stem + " (" + attempt + ")" + ext;
                int code = Put(cfg, name, b64);
                if (code == 200 || code == 201) return name;
                if (code != 422) throw new Exception(Explain(code));
            }
            throw new Exception("Too many files named " + clean + " waiting in the inbox");
        }

        static int Put(Config cfg, string name, string b64)
        {
            string url = "https://api.github.com/repos/" + cfg.Repo + "/contents/inbox/" + Uri.EscapeDataString(name);
            var req = Api(url, cfg.Token);
            req.Method = "PUT";
            req.ContentType = "application/json";
            req.Timeout = 180000;
            req.ReadWriteTimeout = 180000;
            byte[] body = Encoding.UTF8.GetBytes("{\"message\":" + Json("Add " + name) + ",\"content\":\"" + b64 + "\"}");
            req.ContentLength = body.Length;
            using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
            return Status(req);
        }

        /// null if the token can push to the repo, else a message.
        public static string Test(string token, string repo)
        {
            try
            {
                var req = Api("https://api.github.com/repos/" + repo, token);
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var rd = new StreamReader(resp.GetResponseStream()))
                {
                    string body = rd.ReadToEnd().Replace(" ", "");
                    if (!body.Contains("\"push\":true"))
                        return "The token can see the repo but can't write to it. Give it Contents: Read and write.";
                }
                return null;
            }
            catch (WebException e)
            {
                var r = e.Response as HttpWebResponse;
                return r != null ? Explain((int)r.StatusCode) : "No connection: " + e.Message;
            }
        }

        internal static HttpWebRequest Api(string url, string token)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = UA;
            req.Accept = "application/vnd.github+json";
            req.Headers["Authorization"] = "Bearer " + token;
            req.Headers["X-GitHub-Api-Version"] = "2022-11-28";
            return req;
        }

        static int Status(HttpWebRequest req)
        {
            try { using (var r = (HttpWebResponse)req.GetResponse()) return (int)r.StatusCode; }
            catch (WebException e)
            {
                var r = e.Response as HttpWebResponse;
                if (r == null) throw new Exception("No connection: " + e.Message);
                using (r) return (int)r.StatusCode;
            }
        }

        static string Explain(int code)
        {
            switch (code)
            {
                case 401: return "GitHub rejected the token (expired or mistyped). Open Settings and paste a new one.";
                case 403: return "The token isn't allowed to write to the repo. Give it Contents: Read and write.";
                case 404: return "Repo not found. Check the repo name, and that the token covers it.";
                case 409: return "GitHub was busy (conflict). Try again.";
                default: return "GitHub error " + code;
            }
        }

        // ---------------------------------------------------------------- links

        static readonly Regex UrlRe = new Regex(@"https?://\S+");
        static readonly Regex ArxivRe = new Regex(@"arxiv\.org/(?:abs|pdf|html)/([^?#\s]+?)(?:\.pdf)?/?(?:[?#].*)?$", RegexOptions.IgnoreCase);

        public static string FindUrl(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var m = UrlRe.Match(text);
            return m.Success ? Regex.Replace(m.Value, "[)\\].,;>\"']+$", "") : null;
        }

        public static bool LooksLikePaper(string url)
        {
            return url != null && (url.IndexOf("arxiv.org", StringComparison.OrdinalIgnoreCase) >= 0
                                   || url.IndexOf(".pdf", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// Downloads a paper. arXiv abs/pdf/html links become the PDF, named after the paper's title.
        public static Doc FetchLink(string link)
        {
            string pdfUrl = link, name = null;
            var ax = ArxivRe.Match(link);
            if (ax.Success)
            {
                string id = ax.Groups[1].Value;
                pdfUrl = "https://arxiv.org/pdf/" + id;
                string title = ArxivTitle(id);
                name = (title != null ? title + " (arXiv " + id + ")" : "arXiv " + id) + ".pdf";
            }

            var req = (HttpWebRequest)WebRequest.Create(pdfUrl);
            req.UserAgent = UA;
            req.Timeout = 60000;
            byte[] data;
            Uri finalUri;
            string disposition;
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    finalUri = resp.ResponseUri;
                    disposition = resp.Headers["Content-Disposition"];
                    data = ReadAll(resp.GetResponseStream(), MaxBytes + 1);
                }
            }
            catch (WebException e)
            {
                var r = e.Response as HttpWebResponse;
                throw new Exception(r != null ? "Couldn't download the link (HTTP " + (int)r.StatusCode + ")" : "Couldn't download the link: " + e.Message);
            }
            if (data.LongLength > MaxBytes) throw new Exception("That PDF is over 50 MB");
            if (data.Length < 5 || Encoding.ASCII.GetString(data, 0, 5) != "%PDF-")
                throw new Exception("That link is a web page, not a PDF. Open the paper's PDF and copy that link.");

            if (name == null)
            {
                var m = disposition == null ? Match.Empty : Regex.Match(disposition, "filename\\*?=(?:UTF-8'')?\"?([^\";]+)", RegexOptions.IgnoreCase);
                name = m.Success ? Uri.UnescapeDataString(m.Groups[1].Value) : Path.GetFileName(Uri.UnescapeDataString(finalUri.AbsolutePath));
                if (string.IsNullOrWhiteSpace(name)) name = "Paper";
                if (!name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) name += ".pdf";
            }
            return new Doc(name, data);
        }

        static string ArxivTitle(string id)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("https://export.arxiv.org/api/query?id_list=" + Uri.EscapeDataString(id));
                req.UserAgent = UA;
                req.Timeout = 15000;
                string xml;
                using (var resp = req.GetResponse())
                using (var rd = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) xml = rd.ReadToEnd();
                int entry = xml.IndexOf("<entry>", StringComparison.Ordinal);
                if (entry < 0) return null;
                var m = new Regex(@"<title>([\s\S]*?)</title>").Match(xml, entry);
                if (!m.Success) return null;
                string t = WebUtility.HtmlDecode(Regex.Replace(m.Groups[1].Value, @"\s+", " ").Trim());
                if (t.Length == 0 || t.Equals("Error", StringComparison.OrdinalIgnoreCase)) return null;
                return t.Length > 120 ? t.Substring(0, 120).Trim() : t;
            }
            catch { return null; }
        }

        // ---------------------------------------------------------------- helpers

        public static Doc ReadFile(string path)
        {
            var info = new FileInfo(path);
            if (info.Length > MaxBytes) throw new Exception(info.Name + " is over 50 MB");
            return new Doc(info.Name, File.ReadAllBytes(path));
        }

        static byte[] ReadAll(Stream s, long limit)
        {
            var ms = new MemoryStream();
            var buf = new byte[65536];
            int n;
            while ((n = s.Read(buf, 0, buf.Length)) > 0)
            {
                ms.Write(buf, 0, n);
                if (ms.Length > limit) break;
            }
            return ms.ToArray();
        }

        static string CleanName(string n)
        {
            if (string.IsNullOrWhiteSpace(n)) n = "Document.pdf";
            n = Regex.Replace(n, "[\\\\/:*?\"<>|#%\\p{Cc}]", " ");
            n = Regex.Replace(n, @"\s+", " ").Trim();
            return n.Length == 0 ? "Document.pdf" : n;
        }

        static string Json(string s)
        {
            var b = new StringBuilder("\"");
            foreach (char ch in s)
            {
                if (ch == '"' || ch == '\\') b.Append('\\').Append(ch);
                else if (ch < 0x20) b.AppendFormat("\\u{0:x4}", (int)ch);
                else b.Append(ch);
            }
            return b.Append('"').ToString();
        }

        /// Sends files and/or a link. Reports progress, returns a one-line result. Throws nothing.
        public static async Task<Tuple<bool, string>> SendAsync(Config cfg, string[] files, string link, Action<string> progress)
        {
            var sent = new List<string>();
            try
            {
                if (link != null)
                {
                    progress("Fetching paper…");
                    var doc = await Task.Run(() => FetchLink(link));
                    progress("Sending " + Path.GetFileNameWithoutExtension(doc.Name) + "…");
                    sent.Add(await Task.Run(() => Upload(cfg, doc)));
                }
                foreach (var f in files)
                {
                    progress("Sending " + Path.GetFileName(f) + (files.Length > 1 ? "  (" + (sent.Count + 1) + "/" + files.Length + ")" : "") + "…");
                    string path = f;
                    sent.Add(await Task.Run(() => Upload(cfg, ReadFile(path))));
                }
                return Tuple.Create(true, sent.Count == 1
                    ? "✓ Sent: " + Path.GetFileNameWithoutExtension(sent[0]) + "\nIt'll be on the tablet in about a minute."
                    : "✓ Sent " + sent.Count + " files to reMarkable.");
            }
            catch (Exception e)
            {
                return Tuple.Create(false, (sent.Count > 0 ? "Sent " + sent.Count + ", then failed: " : "✗ Not sent: ") + e.Message);
            }
        }
    }


    // =====================================================================================  self-update

    sealed class UpdateInfo { public int Build; public string AssetUrl; }

    /// Checks the repo's "apps-latest" release. If its build number is higher than this exe's,
    /// downloads the new exe, swaps it in (a running exe can be renamed, not overwritten) and restarts.
    static class Updater
    {
        const string AssetName = "SendToRemarkable.exe";

        public static int CurrentBuild { get { return Assembly.GetExecutingAssembly().GetName().Version.Build; } }

        /// null when up to date, offline, or anything goes wrong. Never throws.
        public static UpdateInfo Check(Config cfg)
        {
            try
            {
                var req = Uploader.Api("https://api.github.com/repos/" + cfg.Repo + "/releases/tags/apps-latest", cfg.Token);
                req.Timeout = 15000;
                string json;
                using (var resp = req.GetResponse())
                using (var rd = new StreamReader(resp.GetResponseStream())) json = rd.ReadToEnd();

                var b = Regex.Match(json, @"build (\d+)\)");
                var a = Regex.Match(json, "\"url\"\\s*:\\s*\"(https://api\\.github\\.com/repos/[^\"]+/releases/assets/\\d+)\"[^{}]*?\"name\"\\s*:\\s*\"" + Regex.Escape(AssetName) + "\"");
                if (!b.Success || !a.Success) return null;
                int build = int.Parse(b.Groups[1].Value);
                return build > CurrentBuild ? new UpdateInfo { Build = build, AssetUrl = a.Groups[1].Value } : null;
            }
            catch { return null; }
        }

        static byte[] Download(Config cfg, UpdateInfo u)
        {
            // The asset URL redirects to a signed storage URL that must be fetched WITHOUT the token.
            var req = Uploader.Api(u.AssetUrl, cfg.Token);
            req.Accept = "application/octet-stream";
            req.AllowAutoRedirect = false;
            string next;
            using (var resp = (HttpWebResponse)req.GetResponse())
            {
                if ((int)resp.StatusCode / 100 != 3) throw new Exception("Unexpected response " + (int)resp.StatusCode);
                next = resp.Headers["Location"];
            }
            var dl = (HttpWebRequest)WebRequest.Create(next);
            dl.Timeout = 120000;
            byte[] data;
            using (var resp = dl.GetResponse())
            using (var ms = new MemoryStream())
            {
                resp.GetResponseStream().CopyTo(ms);
                data = ms.ToArray();
            }
            if (data.Length < 10000 || data[0] != (byte)'M' || data[1] != (byte)'Z') throw new Exception("Downloaded file isn't a valid app");
            return data;
        }

        /// Downloads and installs, then restarts into the new version. Returns an error message, or exits the process.
        public static async Task<string> InstallAsync(Config cfg, UpdateInfo u, Action<string> progress)
        {
            try
            {
                progress("Downloading update (build " + u.Build + ")…");
                byte[] data = await Task.Run(() => Download(cfg, u));

                string me = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
                string target = File.Exists(Installer.InstalledExe) ? Path.GetFullPath(Installer.InstalledExe) : me;
                if (string.Equals(target, me, StringComparison.OrdinalIgnoreCase))
                {
                    string old = target + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(target, old);                 // allowed even while running
                }
                File.WriteAllBytes(target, data);
                System.Diagnostics.Process.Start(target);
                Environment.Exit(0);
                return null;
            }
            catch (Exception e) { return "Update failed: " + e.Message; }
        }

        /// Asks first, then installs. Use from a window.
        public static async Task OfferAsync(IWin32Window owner, Config cfg, UpdateInfo u, Action<string> progress)
        {
            var answer = MessageBox.Show(owner,
                "A new version of Send to reMarkable is available (build " + u.Build + ", you have build " + CurrentBuild + ").\n\nUpdate now? It takes a few seconds.",
                "Update available", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (answer != DialogResult.Yes) return;
            string err = await InstallAsync(cfg, u, progress);
            if (err != null) MessageBox.Show(owner, err, "Update");
        }

        public static void CleanUpOldCopies()
        {
            foreach (var p in new[] { Assembly.GetExecutingAssembly().Location + ".old", Installer.InstalledExe + ".old" })
                try { if (File.Exists(p)) File.Delete(p); } catch { }
        }
    }

    // =====================================================================================  install shortcuts

    static class Installer
    {
        public static string InstalledExe
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SendToRemarkable", "SendToRemarkable.exe"); }
        }

        /// Copies the exe to %LOCALAPPDATA% (so deleting Downloads doesn't break anything) and adds
        /// Send to / Desktop / Start menu shortcuts.
        public static void Install()
        {
            string current = Assembly.GetExecutingAssembly().Location;
            string target = InstalledExe;
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            if (!string.Equals(Path.GetFullPath(current), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                File.Copy(current, target, true);

            Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SendTo), "reMarkable.lnk"), target);
            Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Send to reMarkable.lnk"), target);
            Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Send to reMarkable.lnk"), target);
        }

        public static void UpdateInstalledCopy()
        {
            try
            {
                string current = Path.GetFullPath(Assembly.GetExecutingAssembly().Location);
                string target = InstalledExe;
                if (File.Exists(target) && !string.Equals(current, Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)
                    && File.GetLastWriteTimeUtc(current) > File.GetLastWriteTimeUtc(target))
                    File.Copy(current, target, true);
            }
            catch { }   // e.g. the installed copy is running right now; not worth bothering the user
        }

        static void Shortcut(string lnkPath, string target)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(t);
            try
            {
                object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type lt = lnk.GetType();
                lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target });
                lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { Path.GetDirectoryName(target) });
                lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "Send PDFs and papers to your reMarkable" });
                lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
                Marshal.FinalReleaseComObject(lnk);
            }
            finally { Marshal.FinalReleaseComObject(shell); }
        }
    }

    // =====================================================================================  UI

    static class UI
    {
        public static readonly Font Body = new Font("Segoe UI", 10f);
        public static readonly Font Big = new Font("Segoe UI", 13f);
        public static readonly Font Title = new Font("Segoe UI Semibold", 15f);
        public static readonly Color Ok = Color.FromArgb(16, 124, 16);
        public static readonly Color Bad = Color.FromArgb(196, 43, 28);
        public static readonly Color Accent = Color.FromArgb(0, 95, 184);

        public static Label Text(string s, Font f = null)
        {
            return new Label { Text = s, AutoSize = true, Font = f ?? Body, Margin = new Padding(0, 6, 0, 2), MaximumSize = new Size(560, 0) };
        }
    }

    /// Launched from Send to / dropping on the icon: shows progress, closes itself on success.
    sealed class QuickSendForm : Form
    {
        readonly Config cfg; readonly string[] files;
        readonly Label status = new Label { AutoSize = false, Dock = DockStyle.Fill, Font = UI.Body, TextAlign = ContentAlignment.MiddleLeft };
        readonly ProgressBar bar = new ProgressBar { Style = ProgressBarStyle.Marquee, Dock = DockStyle.Bottom, Height = 6 };
        readonly Button close = new Button { Text = "Close", Dock = DockStyle.Right, Width = 90, Visible = false };
        EventHandler closeHandler;

        public QuickSendForm(Config cfg, string[] files)
        {
            this.cfg = cfg; this.files = files;
            Text = "Send to reMarkable";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            try { Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch { }
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(440, 110);
            TopMost = true;
            ShowInTaskbar = true;
            Padding = new Padding(14, 10, 14, 10);
            var row = new Panel { Dock = DockStyle.Fill };
            row.Controls.Add(status);
            row.Controls.Add(close);
            Controls.Add(row);
            Controls.Add(bar);
            closeHandler = (s, e) => Close();
            close.Click += closeHandler;
            var wa = Screen.PrimaryScreen.WorkingArea;
            Load += (s, e) => Location = new Point(wa.Right - Width - 16, wa.Bottom - Height - 16);
            Shown += async (s, e) =>
            {
                var r = await Uploader.SendAsync(cfg, files, null, msg => status.Text = msg);
                bar.Visible = false;
                status.Text = r.Item2;
                status.ForeColor = r.Item1 ? UI.Ok : UI.Bad;
                if (r.Item1)
                {
                    var u = await Task.Run(() => Updater.Check(cfg));
                    if (u != null)
                    {
                        status.Text = r.Item2 + "\nUpdate available (build " + u.Build + ").";
                        close.Text = "Update";
                        close.Visible = true;
                        close.Click -= closeHandler;
                        close.Click += async (a, b) =>
                        {
                            close.Enabled = false; bar.Visible = true; status.ForeColor = SystemColors.ControlText;
                            string err = await Updater.InstallAsync(cfg, u, m => status.Text = m);
                            bar.Visible = false; status.ForeColor = UI.Bad; status.Text = err;
                            close.Text = "Close"; close.Enabled = true; close.Click += closeHandler;
                        };
                        return;
                    }
                    var t = new Timer { Interval = 2500 };
                    t.Tick += (a, b) => { t.Stop(); Close(); };
                    t.Start();
                }
                else close.Visible = true;
            };
        }
    }

    /// Opened directly: drop zone, file picker, paper-link box.
    sealed class MainForm : Form
    {
        readonly Config cfg;
        readonly Panel drop = new Panel { Dock = DockStyle.Top, Height = 170, Cursor = Cursors.Hand };
        readonly TextBox link = new TextBox { Font = UI.Body, Dock = DockStyle.Fill };
        readonly Button sendLink = new Button { Text = "Send link", Dock = DockStyle.Right, Width = 100, Font = UI.Body };
        readonly Label status = new Label { Dock = DockStyle.Fill, Font = UI.Body, TextAlign = ContentAlignment.MiddleLeft };
        readonly LinkLabel settings = new LinkLabel { Text = "Settings", Dock = DockStyle.Right, AutoSize = true, Font = UI.Body, TextAlign = ContentAlignment.MiddleRight };
        bool busy, hover;

        public MainForm(Config cfg)
        {
            this.cfg = cfg;
            Text = "Send to reMarkable";
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(520, 330);
            MinimumSize = new Size(420, 320);
            StartPosition = FormStartPosition.CenterScreen;
            Padding = new Padding(16);
            AllowDrop = true;
            try { Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch { }

            drop.Paint += PaintDrop;
            drop.Click += (s, e) => Pick();
            drop.AllowDrop = true;
            foreach (Control c in new Control[] { this, drop })
            {
                c.DragEnter += OnDragEnter;
                c.DragLeave += (s, e) => { hover = false; drop.Invalidate(); };
                c.DragDrop += OnDragDrop;
            }

            var linkLabel = UI.Text("…or paste a link to a paper (arXiv or any PDF):");
            linkLabel.Dock = DockStyle.Top;
            linkLabel.Padding = new Padding(0, 14, 0, 4);
            var linkRow = new Panel { Dock = DockStyle.Top, Height = 32 };
            linkRow.Controls.Add(link);
            linkRow.Controls.Add(new Panel { Dock = DockStyle.Right, Width = 8 });
            linkRow.Controls.Add(sendLink);
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52 };
            bottom.Controls.Add(status);
            bottom.Controls.Add(settings);

            Controls.Add(bottom);
            Controls.Add(linkRow);
            Controls.Add(linkLabel);
            Controls.Add(drop);

            AcceptButton = sendLink;
            sendLink.Click += async (s, e) =>
            {
                string url = Uploader.FindUrl(link.Text);
                if (url == null) { SetStatus(false, "Paste a link starting with http"); return; }
                if (await Send(new string[0], url)) link.Text = "";
            };
            settings.LinkClicked += (s, e) =>
            {
                using (var f = new SetupForm(cfg, firstRun: false)) f.ShowDialog(this);
            };
            Activated += (s, e) => PrefillFromClipboard();
            Shown += async (s, e) =>
            {
                var u = await Task.Run(() => Updater.Check(cfg));
                if (u != null) await Updater.OfferAsync(this, cfg, u, m => SetStatus(true, m));
            };
            status.Text = "Files go to the Inbox folder on your tablet.";
        }

        void PrefillFromClipboard()
        {
            if (link.TextLength > 0) return;
            try
            {
                string url = Uploader.FindUrl(Clipboard.GetText());
                if (Uploader.LooksLikePaper(url)) link.Text = url;
            }
            catch { }
        }

        void Pick()
        {
            if (busy) return;
            using (var d = new OpenFileDialog { Multiselect = true, Title = "Send to reMarkable", Filter = "PDF and EPUB|*.pdf;*.epub|All files|*.*" })
                if (d.ShowDialog(this) == DialogResult.OK) { var _ = Send(d.FileNames, null); }
        }

        void OnDragEnter(object s, DragEventArgs e)
        {
            bool ok = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText);
            e.Effect = ok && !busy ? DragDropEffects.Copy : DragDropEffects.None;
            hover = ok; drop.Invalidate();
        }

        async void OnDragDrop(object s, DragEventArgs e)
        {
            hover = false; drop.Invalidate();
            if (busy) return;
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths != null && paths.Length > 0) { await Send(paths.Where(File.Exists).ToArray(), null); return; }
            string url = Uploader.FindUrl(e.Data.GetData(DataFormats.UnicodeText) as string);   // a link dragged from the browser
            if (url != null) await Send(new string[0], url);
        }

        async Task<bool> Send(string[] files, string url)
        {
            if (files.Length == 0 && url == null) return false;
            busy = true; sendLink.Enabled = false; UseWaitCursor = true;
            status.ForeColor = SystemColors.ControlText;
            var r = await Uploader.SendAsync(cfg, files, url, msg => status.Text = msg);
            busy = false; sendLink.Enabled = true; UseWaitCursor = false;
            SetStatus(r.Item1, r.Item2);
            return r.Item1;
        }

        void SetStatus(bool ok, string msg) { status.Text = msg; status.ForeColor = ok ? UI.Ok : UI.Bad; }

        void PaintDrop(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(1, 1, drop.Width - 3, drop.Height - 3);
            using (var fill = new SolidBrush(hover ? Color.FromArgb(232, 241, 251) : Color.FromArgb(247, 247, 247)))
                g.FillRectangle(fill, r);
            using (var pen = new Pen(hover ? UI.Accent : Color.FromArgb(160, 160, 160), 2) { DashStyle = DashStyle.Dash })
                g.DrawRectangle(pen, r);
            var top = new Rectangle(r.X, r.Y, r.Width, r.Height / 2 + 10);
            var bot = new Rectangle(r.X, r.Y + r.Height / 2 + 6, r.Width, r.Height / 2 - 6);
            TextRenderer.DrawText(g, "Drop PDFs here", UI.Big, top, hover ? UI.Accent : Color.FromArgb(50, 50, 50),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Bottom);
            TextRenderer.DrawText(g, "or click to choose files", UI.Body, bot, Color.FromArgb(110, 110, 110),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Top);
        }
    }

    /// One-time setup: token + repo, optional shortcuts.
    sealed class SetupForm : Form
    {
        const string NewTokenUrl = "https://github.com/settings/personal-access-tokens/new";

        public SetupForm(Config cfg, bool firstRun)
        {
            Text = firstRun ? "Send to reMarkable — setup" : "Send to reMarkable — settings";
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(18);
            try { Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location); } catch { }

            var col = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
            col.Controls.Add(UI.Text("Send to reMarkable", UI.Title));
            col.Controls.Add(UI.Text("1. Make a GitHub token (fine-grained):\n" +
                                     "    • Repository access → Only select repositories → remarkable-inbox\n" +
                                     "    • Permissions → Contents → Read and write"));
            var open = new LinkLabel { Text = "Open the GitHub token page", AutoSize = true, Font = UI.Body, Margin = new Padding(14, 2, 0, 8) };
            open.LinkClicked += (s, e) => System.Diagnostics.Process.Start(NewTokenUrl);
            col.Controls.Add(open);

            col.Controls.Add(UI.Text(firstRun || string.IsNullOrEmpty(cfg.Token) ? "2. Paste it here:" : "2. Paste a new token (leave empty to keep the current one):"));
            var token = new TextBox { Width = 520, Font = UI.Body, UseSystemPasswordChar = true };
            col.Controls.Add(token);

            col.Controls.Add(UI.Text("Repo:"));
            var repo = new TextBox { Width = 520, Font = UI.Body, Text = cfg.Repo };
            col.Controls.Add(repo);

            var shortcuts = new CheckBox
            {
                Text = "Add \"reMarkable\" to the right-click Send to menu, the Desktop and the Start menu",
                Checked = true, AutoSize = true, Font = UI.Body, Margin = new Padding(0, 12, 0, 4)
            };
            col.Controls.Add(shortcuts);

            var status = UI.Text("");
            col.Controls.Add(status);
            var ver = UI.Text("Build " + Updater.CurrentBuild);
            ver.ForeColor = Color.Gray;

            var save = new Button { Text = "Save and test", Font = UI.Body, AutoSize = true, Padding = new Padding(12, 4, 12, 4), Margin = new Padding(0, 8, 0, 0) };
            col.Controls.Add(save);
            col.Controls.Add(ver);
            AcceptButton = save;
            Controls.Add(col);

            save.Click += async (s, e) =>
            {
                string t = token.Text.Trim(), r = repo.Text.Trim();
                if (t.Length == 0) t = cfg.Token;
                if (r.Length == 0) r = Uploader.DefaultRepo;
                if (string.IsNullOrEmpty(t)) { status.ForeColor = UI.Bad; status.Text = "Paste your token first."; return; }

                save.Enabled = false; status.ForeColor = SystemColors.ControlText; status.Text = "Testing…";
                string err = await Task.Run(() => Uploader.Test(t, r));
                save.Enabled = true;
                if (err != null) { status.ForeColor = UI.Bad; status.Text = "✗ " + err; return; }

                cfg.Token = t; cfg.Repo = r; cfg.Save();
                if (shortcuts.Checked)
                {
                    try { Installer.Install(); }
                    catch (Exception ex) { MessageBox.Show(this, "Saved, but couldn't add the shortcuts: " + ex.Message, Text); }
                }
                if (firstRun)
                    MessageBox.Show(this, "You're set.\n\nRight-click any PDF → Send to → reMarkable,\nor drag files onto the \"Send to reMarkable\" desktop icon.", Text);
                DialogResult = DialogResult.OK;
                Close();
            };
        }
    }
}

# reMarkable inbox

Drop a PDF or EPUB into `inbox/` → GitHub Action uploads it to the **Inbox** folder
on the reMarkable cloud → the tablet picks it up next time it's on Wi‑Fi.
Sent files are removed from the repo automatically.

## One-time setup

1. **Install rmapi** (maintained fork): https://github.com/ddvk/rmapi/releases
   (or `go install github.com/ddvk/rmapi@latest`).
2. **Pair it with your account:** run `rmapi`, open
   https://my.remarkable.com/device/desktop/connect, paste the one-time code.
3. **Copy the token file** it created:
   - Windows: `%USERPROFILE%\.rmapi` (or `%APPDATA%\rmapi\rmapi.conf`)
   - Linux: `~/.rmapi` or `~/.config/rmapi/rmapi.conf`
4. In this repo: **Settings → Secrets and variables → Actions → New repository secret**
   - Name: `RMAPI_CONF`
   - Value: the entire contents of that file
5. Test: **Actions → Send to reMarkable → Run workflow**. It should go green
   (and create the Inbox folder on the tablet).

Keep this repo **private** — the token gives full access to your reMarkable cloud.

## Sending a file

- **Phone:** github.com → this repo → `inbox/` → *Add file → Upload files* → Commit.
- **Laptop:** `cp paper.pdf inbox/ && git add inbox && git commit -m paper && git push`

Change the destination folder by editing `RM_FOLDER` in `.github/workflows/send.yml`.

## Apps (one-tap sending)

Built automatically into the **apps-latest** release (Releases on the right of the repo page).
Both upload straight into `inbox/` with a fine-grained GitHub token that can only touch this repo:
github.com/settings/personal-access-tokens/new → *Only select repositories* → `remarkable-inbox` →
*Permissions → Contents → Read and write*.

**Android** (`SendToRemarkable.apk`): install, open once, paste the token.
Then from any app: **Share → Send to reMarkable**. Works with PDFs, EPUBs and links
(arXiv abs/pdf links become the PDF, named after the paper title). The app itself also has a file picker and a link box.

**Windows** (`SendToRemarkable.exe`): run once, paste the token, keep the shortcut box ticked.
Then: **right-click a PDF → Send to → reMarkable**, or drag files onto the desktop icon,
or open the app to drop files / paste a paper link. Nothing to install; uses .NET Framework 4.8 built into Windows.
SmartScreen may warn the first time (unsigned app): *More info → Run anyway*.

Source: `apps/android` (Java, no dependencies) and `apps/windows` (C# WinForms).

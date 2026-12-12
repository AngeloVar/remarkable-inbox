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

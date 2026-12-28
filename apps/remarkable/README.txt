Tablet extras for the reMarkable Paper Pro
==========================================

What this installs (tablet plugged in by USB, xovi + AppLoad already working):

  1. arXiv Feed (AppLoad app)
     Newest papers for your saved searches: "NV & sensing", "Magnetometry", "quant-ph (all)".
     Tap a paper to read the abstract, tap "Send to reMarkable" and the PDF arrives in
     your Inbox folder about 2 minutes later (via the remarkable-inbox GitHub repo).

  2. German-English dictionary for KOReader
     Long-press any word in KOReader to look it up.

How to install
  1. Unzip this folder somewhere on your laptop (e.g. Downloads).
  2. Open PowerShell in that folder and run:
         powershell -ExecutionPolicy Bypass -File .\Install-TabletExtras.ps1
  3. On the tablet: AppLoad -> Reload -> arXiv Feed.

Change the searches
  Edit /home/root/xovi/exthome/appload/arxiv-feed/config.qml on the tablet
  (feeds use arXiv search syntax: cat:, abs:, ti:, au:, AND, OR, ANDNOT),
  or edit arxiv-feed/config.example.qml here and run the installer again.

Note: config.qml holds your GitHub token in plain text on the tablet. The token can only
write to the remarkable-inbox repo.

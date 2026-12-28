# Install-TabletExtras.ps1
# Installs on the reMarkable Paper Pro (connected by USB, xovi + AppLoad already set up):
#   1. arXiv Feed  - AppLoad app: newest papers for your searches, one tap sends the PDF to your Inbox
#   2. German-English dictionary for KOReader (Wiktionary, falls back to a GPL dictionary)
# Run from this folder:  powershell -ExecutionPolicy Bypass -File .\Install-TabletExtras.ps1
# Add -SkipDictionary to update only the arXiv Feed app (e.g. after changing its searches).

param([switch]$SkipDictionary)

$ErrorActionPreference = 'Continue'   # native tools report via exit codes; checked explicitly
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$Tablet   = 'root@10.11.99.1'
$AppDir   = '/home/root/xovi/exthome/appload/arxiv-feed'
$KoDir    = '/home/root/xovi/exthome/appload/koreader'
$Here     = Split-Path -Parent $MyInvocation.MyCommand.Path
$Work     = Join-Path $env:TEMP ('tablet-extras-' + [Guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Path $Work -ErrorAction Stop | Out-Null

function Step($t) { Write-Host ''; Write-Host "==> $t" -ForegroundColor Cyan }
function Ok($t)   { Write-Host "  OK  $t" -ForegroundColor Green }
function Warn($t) { Write-Host "  !!  $t" -ForegroundColor Yellow }
function Fail($t) { Write-Host "  XX  $t" -ForegroundColor Red; exit 1 }
function Remote($cmd) { & ssh -o BatchMode=yes -o ConnectTimeout=8 $Tablet $cmd | Out-Host; return $LASTEXITCODE }

# ------------------------------------------------------------------ 0. tablet reachable?
Step 'Checking the tablet connection'
if ((Remote 'true') -ne 0) { Fail 'Cannot reach the tablet over USB. Plug it in, wake it, and try again.' }
Ok 'tablet reachable'
if ((Remote "test -d /home/root/xovi/exthome/appload") -ne 0) { Fail 'AppLoad folder not found on the tablet. Is xovi/AppLoad installed?' }

# ------------------------------------------------------------------ 1. GitHub token
Step 'Finding your GitHub token'
$token = $null; $repo = 'AngeloVar/remarkable-inbox'
$settings = Join-Path $env:APPDATA 'SendToRemarkable\settings.txt'
if (Test-Path $settings) {
    try {
        Add-Type -AssemblyName System.Security
        foreach ($line in Get-Content $settings) {
            if ($line -like 'repo=*')  { $repo = $line.Substring(5).Trim() }
            if ($line -like 'token=*') {
                $enc = [Convert]::FromBase64String($line.Substring(6).Trim())
                $raw = [Security.Cryptography.ProtectedData]::Unprotect($enc, $null, [Security.Cryptography.DataProtectionScope]::CurrentUser)
                $token = [Text.Encoding]::UTF8.GetString($raw)
            }
        }
    } catch { $token = $null }
}
if ($token) { Ok 'reused the token from the Send to reMarkable Windows app' }
else {
    Warn 'No saved token found.'
    $token = Read-Host 'Paste your GitHub token (the same one the Send to reMarkable apps use)'
    if (-not $token) { Fail 'No token given.' }
}

# ------------------------------------------------------------------ 2. arXiv Feed app
Step 'Installing the arXiv Feed app'
$src = Join-Path $Here 'arxiv-feed'
foreach ($f in 'manifest.json','icon.png','resources.rcc','config.example.qml') {
    if (-not (Test-Path (Join-Path $src $f))) { Fail "Missing $f next to this script." }
}
$cfgText = (Get-Content (Join-Path $src 'config.example.qml') -Raw -Encoding UTF8).Replace('__TOKEN__', $token).Replace('AngeloVar/remarkable-inbox', $repo)
$cfgPath = Join-Path $Work 'config.qml'
[IO.File]::WriteAllText($cfgPath, $cfgText, (New-Object Text.UTF8Encoding $false))

if ((Remote "mkdir -p $AppDir") -ne 0) { Fail 'Could not create the app folder on the tablet.' }
& scp -q (Join-Path $src 'manifest.json') (Join-Path $src 'icon.png') (Join-Path $src 'resources.rcc') $cfgPath "${Tablet}:$AppDir/"
if ($LASTEXITCODE -ne 0) { Fail 'Copying the app failed.' }
Remove-Item $cfgPath -Force
Ok "installed to $AppDir"

# ------------------------------------------------------------------ 3. KOReader dictionary
Step 'Installing a German-English dictionary for KOReader'
if ($SkipDictionary) {
    Ok 'skipped (-SkipDictionary)'
} elseif ((Remote "test -d $KoDir/data") -ne 0) {
    Warn 'KOReader not found on the tablet, skipping the dictionary. Install KOReader first, then run this again.'
} else {
    $dictRoot = Join-Path $Work 'dict'
    $installed = $null
    $sources = @(
        @{ Name='wiktionary-de-en'; Label='Wiktionary German-English (~100k entries)'; File='de-en.tar.zst';
           Url='https://huggingface.co/buckets/xxyzz/wiktionary_stardict/resolve/latest/en/de-en.tar.zst?download=true' },
        @{ Name='german-english-gpl'; Label='German-English dictionary (GPL, ~97k entries)'; File='de-en.tar.gz';
           Url='https://gitlab.com/avsej/dicts-stardict-form-xdxf/raw/d636cc5e8d4a47e22ac7466f4af6d435a8a3f650/002c/stardict-comn_sdict05_german-english-2.4.2.tar.gz' }
    )
    foreach ($s in $sources) {
        try {
            Write-Host "  downloading $($s.Label)..."
            $archive = Join-Path $Work $s.File
            Invoke-WebRequest -Uri $s.Url -OutFile $archive -UseBasicParsing -ErrorAction Stop
            $dest = Join-Path $dictRoot $s.Name
            New-Item -ItemType Directory -Path $dest -Force | Out-Null
            & tar.exe -xf $archive -C $dest 2>$null
            if ($LASTEXITCODE -ne 0) { throw 'could not unpack (this Windows tar may not support the format)' }
            if (-not (Get-ChildItem $dest -Recurse -Filter *.ifo)) { throw 'no dictionary (.ifo) inside the download' }
            $installed = $s; break
        } catch {
            Warn "$($s.Label): $($_.Exception.Message). Trying the next option."
        }
    }
    if (-not $installed) {
        Warn 'Could not get a dictionary automatically. In KOReader: tap the top menu > magnifying glass > Settings > Dictionary settings > Download dictionaries > German, and pick "Wiktionary German-English".'
    } else {
        if ((Remote "mkdir -p $KoDir/data/dict") -ne 0) { Fail 'Could not create the dictionary folder.' }
        & scp -q -r (Join-Path $dictRoot $installed.Name) "${Tablet}:$KoDir/data/dict/"
        if ($LASTEXITCODE -ne 0) { Fail 'Copying the dictionary failed.' }
        Ok "$($installed.Label) installed"
    }
}

Remove-Item $Work -Recurse -Force -ErrorAction SilentlyContinue

Step 'Done'
Write-Host '  On the tablet: open AppLoad and tap Reload. "arXiv Feed" is there now.'
Write-Host '  In KOReader: long-press any word to look it up (restart KOReader first if it was open).'

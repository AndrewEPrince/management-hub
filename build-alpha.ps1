<#
  Builds the closed-alpha drop: one self-contained exe plus the league's Google key.

  Self-contained (~160 MB) rather than framework-dependent (~6 MB) on purpose: testers
  don't have to install the .NET 8 Desktop Runtime first. WPF can't be trimmed, so the
  size is what it is. Zipped it's roughly half.

  The seed database is worth shipping: without it a tester's first sync reads ~25
  spreadsheets and takes about two minutes before the app shows anything. With it they
  open straight onto real data and only need to pick their franchise.

  Build the seed from a CLEAN profile, never from your own data directory - the database
  also holds shortlists, planned lineups and notes, which are yours and shouldn't travel.
  This script refuses a seed that carries any.

  Builds are Authenticode-signed when a certificate exists (see tools\new-signing-cert.ps1).
  Signing does not silence the first-run SmartScreen prompt, but it ties every release to one
  identity so reputation accumulates instead of resetting, and it lets a tester confirm the
  build is yours and unmodified.

  Usage:
    .\build-alpha.ps1                              # exe only
    .\build-alpha.ps1 -IncludeKey -IncludeSeed     # the full alpha drop
    .\build-alpha.ps1 -SkipSigning                 # unsigned (CI, or no cert to hand)
#>
[CmdletBinding()]
param(
  [string]$OutDir = "artifacts\alpha",
  [switch]$IncludeKey,
  [switch]$IncludeSeed,
  [string]$KeyPath = "$env:LOCALAPPDATA\GMHub\service-account.json",
  [string]$SeedPath = "artifacts\seed\gmhub-seed.db",
  [string]$PfxPath = "$env:LOCALAPPDATA\GMHub\signing\gmhub-codesign.pfx",
  [string]$CerPath = "$env:LOCALAPPDATA\GMHub\signing\gmhub-codesign.cer",
  [switch]$SkipSigning
)

$ErrorActionPreference = 'Stop'
$stage = Join-Path $OutDir 'GM Hub'

if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }
New-Item -ItemType Directory -Path $stage -Force | Out-Null

Write-Host 'publishing...' -ForegroundColor Cyan
dotnet publish 'src\GMHub.App\GMHub.App.csproj' `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:DebugType=none -p:GenerateDocumentationFile=false `
  -o $stage --nologo /clp:ErrorsOnly
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }

# .pdb/.xml are debug aids that only pad the download.
Get-ChildItem $stage -Include *.pdb, *.xml -Recurse | Remove-Item -Force

$exe = Join-Path $stage 'GMHub.App.exe'

if (-not $SkipSigning) {
  if (-not (Test-Path $PfxPath)) {
    Write-Host ''
    Write-Host "NOT SIGNED - no certificate at $PfxPath" -ForegroundColor Yellow
    Write-Host 'Run .\tools\new-signing-cert.ps1 once to create one. An unsigned build shows' -ForegroundColor Yellow
    Write-Host '"Unknown publisher" and earns no SmartScreen reputation.' -ForegroundColor Yellow
  }
  else {
    Write-Host 'signing...' -ForegroundColor Cyan
    # Env var first so an unattended build never hangs on a prompt nobody is there to answer.
    $pw = if ($env:GMHUB_SIGN_PW) { ConvertTo-SecureString $env:GMHUB_SIGN_PW -AsPlainText -Force }
          else { Read-Host -AsSecureString "Password for $([IO.Path]::GetFileName($PfxPath))" }
    # Not Get-PfxCertificate: its -Password parameter only exists on PowerShell 6+, and this
    # runs under Windows PowerShell 5.1, where it would prompt on the console instead.
    $signCert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2(
      $PfxPath, $pw, 'Exportable,PersistKeySet')

    # The timestamp is what keeps old builds valid: without one, every signature stops
    # verifying the day the certificate expires, including releases already in testers' hands.
    $sig = Set-AuthenticodeSignature -FilePath $exe -Certificate $signCert `
      -HashAlgorithm SHA256 `
      -TimestampServer 'http://timestamp.digicert.com'

    if ($sig.Status -ne 'Valid' -and $sig.Status -ne 'UnknownError') {
      throw "signing failed: $($sig.Status) - $($sig.StatusMessage)"
    }

    # UnknownError is what a self-signed certificate reports on a machine that has not been
    # told to trust it, which is the normal case here. The signature is present and correct;
    # what is missing is trust, and that is the tester's side of the job.
    $verified = (Get-AuthenticodeSignature $exe)
    Write-Host "signed as $($signCert.Subject)" -ForegroundColor Green
    Write-Host "  status     : $($verified.Status)  (UnknownError = signed, cert not trusted on this machine)"
    Write-Host "  thumbprint : $($signCert.Thumbprint)"
    Write-Host "  expires    : $($signCert.NotAfter.ToString('d MMM yyyy'))"

    # Testers need the public half to trust the signature. Never the .pfx.
    if (Test-Path $CerPath) { Copy-Item $CerPath (Join-Path $stage 'GM-Hub-publisher.cer') }
  }
}

if ($IncludeKey) {
  if (-not (Test-Path $KeyPath)) { throw "no key at $KeyPath" }
  Copy-Item $KeyPath (Join-Path $stage 'service-account.json')
  Write-Host 'bundled service-account.json' -ForegroundColor Yellow
}

if ($IncludeSeed) {
  if (-not (Test-Path $SeedPath)) { throw "no seed at $SeedPath" }

  # A seed carrying someone's planning data would ship their keeper strategy to rivals.
  # Cheap to check, expensive to get wrong, so it's a hard failure rather than a warning.
  $probe = Join-Path $env:TEMP "gmhub-seed-probe-$([guid]::NewGuid().ToString('N')).db"
  Copy-Item $SeedPath $probe
  try {
    $checks = dotnet run --project tools\GMHub.SmokeTest --no-build -- --sql `
      "Data Source=$probe;Mode=ReadOnly" `
      "SELECT (SELECT COUNT(*) FROM shortlist_entries) + (SELECT COUNT(*) FROM team_plan_notes) + (SELECT COUNT(*) FROM plan_scenarios) + (SELECT COUNT(*) FROM plan_roster_moves) + (SELECT COUNT(*) FROM app_settings WHERE key IN ('own_franchise_name','trade_partner')) AS personal, (SELECT COUNT(DISTINCT season) FROM sbv_snapshots) AS seasons, (SELECT COUNT(*) FROM franchises) AS franchises"
    $row = ($checks | Select-Object -Last 1).Trim() -split '\s*\|\s*'
    $personal, $seasons, $franchises = [int]$row[0], [int]$row[1], [int]$row[2]

    if ($personal -gt 0) {
      throw "seed carries $personal row(s) of personal planning data (shortlists / notes / lineups / saved franchise). Rebuild it from a clean profile."
    }
    if ($franchises -eq 0) { throw 'seed has no league data - it was never synced.' }
    Write-Host "bundled seed.db - $seasons SBV seasons, $franchises franchises, no personal data" -ForegroundColor Yellow
  }
  finally { Remove-Item $probe -Force -ErrorAction SilentlyContinue }

  Copy-Item $SeedPath (Join-Path $stage 'seed.db')
}

Copy-Item 'docs\ALPHA-README.txt' (Join-Path $stage 'READ ME FIRST.txt')

# The private key must never leave this machine. It lives outside the repo, so this should be
# impossible — which is exactly why it is worth asserting: the failure mode is silent and the
# damage is permanent, since anyone holding the .pfx can sign builds as you.
$leaked = Get-ChildItem $stage -Recurse -Include *.pfx, *.p12, *.key -ErrorAction SilentlyContinue
if ($leaked) {
  throw "REFUSING TO PACKAGE: a private key is staged for the zip - $($leaked.FullName -join ', ')"
}

# A zip carrying the Google key is for named testers only, handed over directly. Attaching it
# to a public GitHub release would publish a credential with read access to every league sheet,
# permanently and irrevocably - so the name says plainly which zip this is.
$carriesKey = Test-Path (Join-Path $stage 'service-account.json')
if ($carriesKey) {
  Write-Host ''
  Write-Host 'This build BUNDLES THE GOOGLE KEY.' -ForegroundColor Red
  Write-Host 'Hand it to named testers directly. Never attach it to a public release.' -ForegroundColor Red
}

# if/else, not a ternary: this runs under Windows PowerShell 5.1, where `? :` is a parse error.
if ($carriesKey) { $zipName = 'GM-Hub-alpha-WITH-KEY.zip' } else { $zipName = 'GM-Hub-alpha.zip' }
$zip = Join-Path $OutDir $zipName
Compress-Archive -Path $stage -DestinationPath $zip -CompressionLevel Optimal

$mb = { param($p) [math]::Round((Get-Item $p).Length / 1MB, 1) }
Write-Host ''
Write-Host "folder : $stage" -ForegroundColor Green
Write-Host "zip    : $zip  ($(& $mb $zip) MB)" -ForegroundColor Green
Get-ChildItem $stage | ForEach-Object {
  Write-Host ('  {0,-28} {1,7} MB' -f $_.Name, [math]::Round($_.Length / 1MB, 1))
}

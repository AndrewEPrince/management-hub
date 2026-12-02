<#
  Creates the league's code-signing certificate, once.

  WHY SELF-SIGNED, AND WHAT IT DOES AND DOESN'T BUY YOU
  A commercial code-signing certificate costs a few hundred a year and is hard to justify for
  a private league tool. Self-signing is the alternative, and it is worth being precise about
  what it achieves:

    * It does NOT make the SmartScreen warning go away for a tester who has never run the app.
      Windows will still say "unrecognised app" the first time.
    * It DOES tie every release to one identity. SmartScreen reputation accrues to the signing
      certificate, so as long as EVERY build is signed with THIS cert, the warnings fade as the
      app is downloaded and run more. Re-generating the cert throws that progress away, which
      is why this script refuses to overwrite an existing one without -Force.
    * It DOES let a tester verify a build came from you and has not been altered in transit,
      once they have trusted the certificate.
    * It DOES stop the "unknown publisher" blank in the UAC / properties dialog.

  The .pfx holds the PRIVATE KEY. It must never go in the repository, never go in the release
  zip, and never be shared. Only the .cer (public half) is safe to hand out.

  Usage:
    .\tools\new-signing-cert.ps1                 # create, prompting for a password
    .\tools\new-signing-cert.ps1 -Force          # replace an existing cert (resets reputation)
#>
[CmdletBinding()]
param(
  [string]$Subject = 'CN=GM Hub (Tyrants of the Sea), O=RSC Franchise League',
  # Outside the repo by default so it cannot be committed by accident.
  [string]$OutDir = "$env:LOCALAPPDATA\GMHub\signing",
  [int]$YearsValid = 5,
  [switch]$Force
)

$ErrorActionPreference = 'Stop'

$pfx = Join-Path $OutDir 'gmhub-codesign.pfx'
$cer = Join-Path $OutDir 'gmhub-codesign.cer'

if ((Test-Path $pfx) -and -not $Force) {
  Write-Host "A signing certificate already exists:" -ForegroundColor Yellow
  Write-Host "  $pfx"
  Write-Host ''
  Write-Host 'Keep using it. Every build signed with the SAME certificate adds to its' -ForegroundColor Yellow
  Write-Host 'SmartScreen reputation; a new one starts that over. Pass -Force only if the' -ForegroundColor Yellow
  Write-Host 'old key is lost or compromised.' -ForegroundColor Yellow
  exit 0
}

New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

Write-Host 'Set a password for the private key (you will need it to sign builds).' -ForegroundColor Cyan
$password = Read-Host -AsSecureString 'Password'
if (-not $password -or $password.Length -eq 0) { throw 'A password is required — the .pfx holds the private key.' }

# CodeSigningCert is the EKU that makes Authenticode accept it. HashAlgorithm sha256 because
# SHA-1 signatures are rejected outright by current Windows.
$cert = New-SelfSignedCertificate `
  -Type CodeSigningCert `
  -Subject $Subject `
  -KeyUsage DigitalSignature `
  -KeyAlgorithm RSA -KeyLength 3072 `
  -HashAlgorithm sha256 `
  -CertStoreLocation 'Cert:\CurrentUser\My' `
  -NotAfter (Get-Date).AddYears($YearsValid)

Export-PfxCertificate -Cert $cert -FilePath $pfx -Password $password | Out-Null
Export-Certificate  -Cert $cert -FilePath $cer | Out-Null

Write-Host ''
Write-Host 'created' -ForegroundColor Green
Write-Host "  private key (NEVER share, NEVER commit) : $pfx"
Write-Host "  public cert (safe to hand to testers)   : $cer"
Write-Host "  thumbprint                              : $($cert.Thumbprint)"
Write-Host "  valid until                             : $($cert.NotAfter.ToString('d MMM yyyy'))"
Write-Host ''
Write-Host 'Back the .pfx up somewhere safe. Losing it means every future build signs under a' -ForegroundColor Yellow
Write-Host 'new identity and SmartScreen reputation restarts from zero.' -ForegroundColor Yellow

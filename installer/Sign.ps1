param([Parameter(Mandatory)][string]$Path)
$ErrorActionPreference = 'Stop'
# No private keys in the repository. Use a Windows certificate store on a trusted build machine.
if (!$env:DOCK_SIGN_THUMBPRINT) { return }
if ($env:DOCK_SIGN_THUMBPRINT -notmatch '^[A-Fa-f0-9]{40}$') { throw 'Invalid signing certificate thumbprint.' }
$tool = (Get-Command signtool.exe -CommandType Application -ErrorAction Stop).Source
& $tool sign /sha1 $env:DOCK_SIGN_THUMBPRINT /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 $Path
if ($LASTEXITCODE) { throw 'Signing failed.' }
& $tool verify /pa /all $Path
if ($LASTEXITCODE) { throw 'Signature verification failed.' }
$signature = Get-AuthenticodeSignature -LiteralPath $Path
if ($signature.Status -ne 'Valid' -or !$signature.TimeStamperCertificate -or $signature.SignerCertificate.Thumbprint -ne $env:DOCK_SIGN_THUMBPRINT) {
    throw 'Missing timestamp or unexpected signer.'
}

# Run ONCE. Makes your update-signing key and builds the public half into the app.
#  - update-private.xml : SECRET. Keep a backup somewhere safe. Never upload or share it. release.ps1 uses it to sign every update.
#  - the public key is pasted into Browser\Shell\MainWindow.Update.cs (UpdatePublicKeyXml) for you.
# Lose the private key or change it later and installed copies stop accepting updates (they would need a manual reinstall).
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
if (Test-Path update-private.xml) { throw 'update-private.xml already exists. Delete it only if you really want a NEW key.' }
$rsa = New-Object System.Security.Cryptography.RSACryptoServiceProvider 2048
$enc = New-Object Text.UTF8Encoding $false
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'update-private.xml'), $rsa.ToXmlString($true), $enc)
$pub = $rsa.ToXmlString($false)
$file = Join-Path $PSScriptRoot 'Browser\Shell\MainWindow.Update.cs'
$src = [IO.File]::ReadAllText($file)
$new = [regex]::Replace($src, 'private const string UpdatePublicKeyXml = "[^"]*";', { param($m) 'private const string UpdatePublicKeyXml = "' + $pub + '";' })
if ($new -eq $src -and $src -notlike "*$pub*") { throw 'Could not find UpdatePublicKeyXml in MainWindow.Update.cs' }
[IO.File]::WriteAllText($file, $new, $enc)
Write-Host 'Done. Signing key created and public key added to the app.'
Write-Host 'BACK UP update-private.xml now (USB stick / password manager).'

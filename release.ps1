# One command to make an update: builds Lemnis, zips it, signs it and writes latest.json.
#   release.bat                      build + publish to everyone
#   release.bat -Rollout 10          only ~10% of users get it first (then run  release.bat -Rollout 100 -KeepBuild  to open it to everyone)
#   release.bat -Rollout 0 -KeepBuild   pause the rollout (nobody new gets it)
param([int]$Rollout = 100, [switch]$KeepBuild)
$ErrorActionPreference = 'Stop'
# --- choose ONE way to host (see README-UPDATES.txt) ---
# A) Website: the address where you host the output folder (https, no slash at the end). Leave $ZipUrl empty.
$BaseUrl = ''
# B) Dropbox / cloud file link, no website needed: the share link of Lemnis-win-x64.zip, with ?dl=1 at the end.
$ZipUrl  = ''
# Where the two files are written. For option B point this at a folder inside your Dropbox, e.g. 'C:\Users\you\Dropbox\LemnisUpdates'
$OutDir  = 'site'

Set-Location $PSScriptRoot
$ver = ([xml](Get-Content Lemnis.csproj)).Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1
if (-not $ver) { throw 'Could not read <Version> from Lemnis.csproj' }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$zipName = if ($ZipUrl) { 'Lemnis-win-x64.zip' } else { "Lemnis-$ver.zip" }   # a fixed name keeps a cloud share link the same
$zip = Join-Path $OutDir $zipName

if ($KeepBuild) {
    if (-not (Test-Path $zip)) { throw "-KeepBuild needs the zip from the earlier run: $zip" }
    Write-Host "Reusing the existing build $zipName"
} else {
    Write-Host "Building Lemnis $ver ..."
    dotnet publish Lemnis.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -nologo -o dist
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    Get-ChildItem $OutDir -Filter 'Lemnis-*.zip' | Remove-Item -Force
    Compress-Archive -Path 'dist\Lemnis.exe' -DestinationPath $zip
}
$zipLink = if ($ZipUrl) { $ZipUrl } else { "$BaseUrl/$zipName" }
if (-not $zipLink.StartsWith('https://')) { Write-Warning 'No link set yet ($BaseUrl or $ZipUrl at the top of release.ps1): latest.json will not work until you set one and run this again.' }
$sha = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()

$entry = [ordered]@{ version = $ver; url = $zipLink; sha256 = $sha; rollout = [Math]::Max(0, [Math]::Min(100, $Rollout)) }
if (Test-Path 'update-private.xml') {
    $rsa = New-Object System.Security.Cryptography.RSACryptoServiceProvider
    $rsa.FromXmlString((Get-Content 'update-private.xml' -Raw))
    $entry.signature = [Convert]::ToBase64String($rsa.SignData([Text.Encoding]::UTF8.GetBytes($sha), [System.Security.Cryptography.SHA256]::Create()))
} else {
    Write-Warning 'update-private.xml not found: this update is NOT signed. Run make-keys.bat once first (needed if the app has a public key).'
}
$json = $entry | ConvertTo-Json
[IO.File]::WriteAllText((Join-Path (Resolve-Path $OutDir) 'latest.json'), $json, (New-Object Text.UTF8Encoding $false))

Write-Host ''
Write-Host "DONE ($ver, rollout $($entry.rollout)%). Files written to $OutDir (upload them if they are not already in your synced folder):"
Write-Host "  $zipName"
Write-Host "  latest.json"

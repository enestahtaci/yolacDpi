[CmdletBinding()]
param([string]$Version = '0.1.0')
$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw 'Version must be x.y.z' }
$repo = Split-Path $PSScriptRoot -Parent
Set-Location $repo
$artifacts = Join-Path $repo 'artifacts'
$buildRoot = Join-Path $artifacts ('build-' + [guid]::NewGuid().ToString('N'))
$payload = Join-Path $buildRoot 'payload'
$cli = Join-Path $payload 'bin'
New-Item -ItemType Directory -Path $cli -Force | Out-Null
dotnet run --project tests/DpiTool.Tests -c Release
if ($LASTEXITCODE -ne 0) { throw 'Regression tests failed' }
dotnet publish src/DpiTool.Cli -c Release -r win-x64 --self-contained true -o $cli "-p:Version=$Version" -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'CLI publish failed' }
$assets = Get-Content -LiteralPath (Join-Path $repo 'src/DpiTool.Cli/obj/project.assets.json') -Raw | ConvertFrom-Json
$deps = Get-Content -LiteralPath (Join-Path $cli 'yolacdpi.deps.json') -Raw | ConvertFrom-Json
$runtime = $deps.libraries.PSObject.Properties | Where-Object Name -Like 'runtimepack.Microsoft.NETCore.App.Runtime.win-x64/*' | Select-Object -First 1
if (-not $runtime) { throw 'Runtime package metadata not found' }
$runtimeDir = $null
foreach ($folder in $assets.packageFolders.PSObject.Properties.Name) {
    $candidate = Join-Path $folder ($runtime.Name.Replace('runtimepack.', '').ToLowerInvariant())
    if (Test-Path -LiteralPath (Join-Path $candidate 'LICENSE.TXT')) { $runtimeDir = $candidate; break }
}
if (-not $runtimeDir) { throw 'Runtime notices not found' }
$notices = Join-Path $payload 'licenses/dotnet'
New-Item -ItemType Directory -Path $notices -Force | Out-Null
foreach ($name in @('LICENSE.TXT', 'THIRD-PARTY-NOTICES.TXT')) {
    Copy-Item -LiteralPath (Join-Path $runtimeDir $name) -Destination (Join-Path $notices $name)
}

# Explicit allowlist: never distribute auto profiles, DNS backups, probes or user history.
$configFiles = @('engines.json', 'domains.txt', 'strategies/winws.json', 'profiles/turktelekom.json', 'lists/discord.txt', 'lists/roblox.txt', 'windivert/discord_media.txt', 'windivert/stun.txt')
foreach ($relative in $configFiles) {
    $to = Join-Path $payload ('config/' + $relative)
    New-Item -ItemType Directory -Path (Split-Path $to -Parent) -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $repo ('config/' + $relative)) -Destination $to
}
Set-Content -LiteralPath (Join-Path $payload 'config/lists/user.txt') -Value '# Kendi alan adlarinizi satir satir ekleyebilirsiniz.' -Encoding utf8
foreach ($name in @('LICENSE', 'THIRD-PARTY.md', 'README.md')) {
    Copy-Item -LiteralPath (Join-Path $repo $name) -Destination (Join-Path $payload $name)
}
$payloadZip = Join-Path $buildRoot 'payload.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($payload, $payloadZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
$installer = Join-Path $buildRoot 'installer'
dotnet publish src/DpiTool.Installer -c Release -r win-x64 --self-contained true -o $installer "-p:Version=$Version" "-p:PayloadPath=$payloadZip" -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'Installer publish failed' }
$output = Join-Path $artifacts "yolacDpi-Setup-$Version-win-x64.exe"
Copy-Item -LiteralPath (Join-Path $installer 'yolacDpi-Setup.exe') -Destination $output -Force
$checksum = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath (Join-Path $artifacts 'SHA256SUMS.txt') -Encoding ascii -Value "$checksum  $([IO.Path]::GetFileName($output))"
$smoke = Join-Path $buildRoot 'smoke Program Files'
& $output --verify-package $smoke
if ($LASTEXITCODE -ne 0) { throw 'Installer extraction smoke test failed' }
Write-Host "Release ready: $output"
Write-Host "SHA256: $checksum"

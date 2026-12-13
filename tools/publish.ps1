[CmdletBinding()]
param(
    [ValidateSet("win-arm64","win-x64","both")] [string]$Target = "both",
    [Parameter(Mandatory=$true)] [string]$RcloneFolder,
    [switch]$Setup,
    [string]$MakeNsis = "makensis.exe"
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$folder = (Resolve-Path -LiteralPath $RcloneFolder).Path
$targets = if ($Target -eq "both") { @("win-arm64","win-x64") } else { @($Target) }
$hash = @{
    "win-arm64" = "66b5f01604aa913284689a6b0c1111523c4d8317d47650232cf995a9fe50f805"
    "win-x64" = "dd427474e0cdb8bf1461c742340c893f153ec7bede92e5c1c80659248ec1dfa8"
}
Push-Location $root
try {
    foreach ($rid in $targets) {
        $arch = if ($rid -eq "win-arm64") { "arm64" } else { "amd64" }
        $base = "rclone-v1.76.1-windows-$arch"
        $zip = Join-Path $folder "$base.zip"
        if ((Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash -ne $hash[$rid]) {
            throw "Official rclone archive checksum mismatch: $rid"
        }
        $tmp = Join-Path $root ("artifacts/work-" + [guid]::NewGuid().ToString("N"))
        $out = Join-Path $tmp "DamgowaDrive-$rid"
        $checks = Join-Path $tmp "checks"
        $null = New-Item -Path $tmp -ItemType Directory -Force
        Expand-Archive -LiteralPath $zip -DestinationPath $tmp
        dotnet publish src/Drive.App -c Release -r $rid --self-contained true -m:1 -p:DebugType=None -p:DebugSymbols=false -o $out
        if ($LASTEXITCODE -ne 0) { throw "App build failed" }
        dotnet publish tests/Drive.Checks -c Release -r $rid --self-contained true -m:1 -p:DebugType=None -p:DebugSymbols=false -o $checks
        if ($LASTEXITCODE -ne 0) { throw "Checks build failed" }
        Copy-Item "$checks/Drive.Checks.*" -Destination $out
        $null = New-Item -Path "$out/tools" -ItemType Directory
        Copy-Item "$tmp/$base/rclone.exe" -Destination "$out/tools"
        Copy-Item "tools/Run-Surface-Check.cmd","README.md","LICENSE","PRIVACY.txt","THIRD-PARTY-NOTICES.txt","docs","licenses" -Destination $out -Recurse
        $dest = Join-Path $root "artifacts/DamgowaDrive-Mount-1.0.0-$rid.zip"
        Compress-Archive -LiteralPath $out -DestinationPath $dest -Force
        Get-FileHash -LiteralPath $dest -Algorithm SHA256
        if ($Setup) {
            python "$root/tools/installer.py" $out $rid "$root/artifacts" --makensis $MakeNsis
            if ($LASTEXITCODE -ne 0) { throw "Installer build failed" }
        }
    }
} finally { Pop-Location }

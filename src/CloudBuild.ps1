[CmdletBinding()]
param([switch]$UseBuild)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $app = "$pwd/artifacts/app"
    if (!$UseBuild) {
        if ((dotnet --version) -ne '10.0.405') { throw 'Select .NET SDK 10.0.405' }
        dotnet publish src/CloudBeta.csproj -c Release -r win-arm64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $app
        if ($LASTEXITCODE) { throw 'Build failed' }
    }
    $archive = "$pwd/artifacts/rclone-windows-arm64.zip"
    Invoke-WebRequest -Uri 'https://downloads.rclone.org/v1.76.1/rclone-v1.76.1-windows-arm64.zip' -OutFile $archive -MaximumRetryCount 2
    if ((Get-FileHash $archive -Algorithm SHA256).Hash -ne '66b5f01604aa913284689a6b0c1111523c4d8317d47650232cf995a9fe50f805') { throw 'Unexpected rclone archive' }
    $stage = "$pwd/artifacts/work-$([guid]::NewGuid().ToString('N'))"
    $root = "$stage/DamgowaDrive-Cloud-ARM64"
    Expand-Archive -LiteralPath $archive -DestinationPath "$stage/dependency"
    New-Item -Type Directory "$root/tools" -Force | Out-Null
    Copy-Item "$app/*" $root -Recurse
    Copy-Item "$stage/dependency/rclone-v1.76.1-windows-arm64/rclone.exe" "$root/tools/"
    if ((Get-FileHash "$root/tools/rclone.exe").Hash -ne '1de2dd43c0345bcb279917af88ff54bc3a00fe178433d0f490f0348f8cb89028') { throw 'Unexpected rclone executable' }
    New-Item -Type Directory "$root/licenses" -Force | Out-Null
    Get-ChildItem -Path 'licenses/*' -Exclude 'Pretendard-OFL.txt' | Copy-Item -Destination "$root/licenses" -Recurse
    Copy-Item 'src/NanumSquareNeo-OFL.txt' "$root/licenses/"
    Copy-Item 'LICENSE','src/CloudCheck.cmd','src/CloudPrivacy.txt','src/CloudReadme.md','src/CloudNotices.txt' $root -Recurse
    foreach($path in @("$root/DamgowaDrive.Cloud.exe","$root/tools/rclone.exe")) {
        $data=[IO.File]::ReadAllBytes($path)
        if ([BitConverter]::ToUInt16($data,[BitConverter]::ToInt32($data,60)+4) -ne 0xaa64) {throw "Wrong CPU: $path"}
    }
    $exe = "$root/DamgowaDrive.Cloud.exe"
    if ($env:GITHUB_ACTIONS -eq "true") { $env:DG_PICKER_RENDER = "$pwd/artifacts/picker" }
    $testTrace = Join-Path $stage 'progress.txt'
    $env:DG_TEST_TRACE = $testTrace
    $p = Start-Process -FilePath $exe -ArgumentList '--app-test' -PassThru
    try {
        $printed = 0
        $watch = [Diagnostics.Stopwatch]::StartNew()
        do {
            $finished = $p.WaitForExit(5000)
            if (Test-Path $testTrace) {
                $messages = @(Get-Content -LiteralPath $testTrace)
                while ($printed -lt $messages.Count) { Write-Host $messages[$printed]; $printed++ }
            }
            if (!$finished -and $watch.Elapsed.TotalSeconds -gt 165) { $p.Kill($true); throw 'App test timed out' }
        } until ($finished)
    } finally { Remove-Item Env:DG_TEST_TRACE -ErrorAction SilentlyContinue }
    Write-Host ("App test exit 0x{0:X8}" -f $p.ExitCode)
    if (!(Test-Path "$env:TEMP/Damgowa-Cloud-UI-check.txt")) {
        Get-WinEvent -FilterHashtable @{LogName='Application';StartTime=(Get-Date).AddMinutes(-4);Id=1000,1026} -MaxEvents 8 -ErrorAction SilentlyContinue |
          Where-Object Message -Match 'DamgowaDrive.Cloud' | ForEach-Object { Write-Host $_.Message }
        throw 'App exited without a report'
    }
    $report = Get-Content "$env:TEMP/Damgowa-Cloud-UI-check.txt"
    $report
    if ($p.ExitCode -or -not ($report -match 'PASS WPF')) { throw 'UI or loopback test failed' }
    $zip = "$pwd/artifacts/DamgowaDrive-Cloud-1.0.0-beta.5-win-arm64.zip"
    Compress-Archive -LiteralPath $root -DestinationPath $zip -Force
    Get-FileHash $zip -Algorithm SHA256
} finally { Pop-Location }

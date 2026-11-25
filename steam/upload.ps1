# Builds Red Line for Windows and uploads it to Steam's "internal" branch. Close the Unity editor first.
#   .\steam\upload.ps1                    build + upload (description: the last commit's subject)
#   .\steam\upload.ps1 -Desc "Playtest 3"
#   .\steam\upload.ps1 -SkipBuild         upload the build already in Builds\Steam\Windows
#   .\steam\upload.ps1 -Demo              the demo instead (app 5702900, Builds\Demo\Windows, app_build_demo.vdf; not set live)
# SteamCMD uses the login cached on this PC (steamcmd +login awkwardwolfstudio once, by hand, to refresh it).
param([string]$Desc, [switch]$SkipBuild, [switch]$Demo)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$steamcmd = 'C:\Users\owner\Documents\steamworks_sdk_165\sdk\tools\ContentBuilder\builder\steamcmd.exe'
$account = 'awkwardwolfstudio'
if (-not $Desc) { $Desc = git -C $root log -1 --format=%s }
$folder = if ($Demo) { 'Demo' } else { 'Steam' }
$method = if ($Demo) { 'RailTracer.SteamBuild.BuildDemo' } else { 'RailTracer.SteamBuild.Build' }
$vdf = if ($Demo) { 'app_build_demo.vdf' } else { 'app_build.vdf' }

if (-not $SkipBuild) {
    $editorOpen = Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" |
        Where-Object { $_.CommandLine -and $_.CommandLine.Replace('/', '\') -match [regex]::Escape($root) -and $_.CommandLine -notmatch 'batchMode' }
    if ($editorOpen) { throw 'Close the Unity editor first: a batch build cannot open a project that is already open.' }
    $version = (Select-String "$root\ProjectSettings\ProjectVersion.txt" -Pattern 'm_EditorVersion: (.+)').Matches[0].Groups[1].Value.Trim()
    $unity = "C:\Program Files\Unity\Hub\Editor\$version\Editor\Unity.exe"
    $log = "$root\Builds\$folder\build.log"
    New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
    Write-Host "Building with Unity $version (log: $log)..."
    $p = Start-Process $unity -PassThru -ArgumentList '-batchmode', '-projectPath', "`"$root`"",
        '-executeMethod', $method, '-logFile', "`"$log`""
    $null = $p.Handle # keeps the exit code readable
    $p.WaitForExit() # not -Wait: that also waits on Unity's leftover child processes and never returned
    if ($p.ExitCode -ne 0) { throw "Unity build failed (exit $($p.ExitCode)); see $log" }
}

if (-not (Test-Path "$root\Builds\$folder\Windows\*.exe")) { throw "No build in Builds\$folder\Windows to upload." }
Write-Host "Uploading ($vdf): $Desc"
& $steamcmd +login $account +run_app_build -desc $Desc "$PSScriptRoot\$vdf" +quit
if ($LASTEXITCODE -ne 0) { throw "SteamCMD upload failed (exit $LASTEXITCODE)." }
Write-Host 'Uploaded. Set it live on the default branch by hand in Steamworks when it is ready.'

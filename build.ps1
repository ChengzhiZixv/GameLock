# Builds the release into dist\. Needs no administrator rights. Stops at the first error.
$ErrorActionPreference = 'Stop'
$dotnet = "$env:USERPROFILE\.dotnet\dotnet.exe"; if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = 1; $env:DOTNET_NOLOGO = 1
$root = $PSScriptRoot; $dist = "$root\dist"
if (Get-Process GameLock.Setup -ErrorAction SilentlyContinue) { throw 'The installer is open. Close it first.' }
# Only the contents: the folder itself may be open in a window.
if (Test-Path $dist) { Get-ChildItem $dist -Force | Remove-Item -Recurse -Force }
foreach ($p in 'Service', 'App', 'Setup') {
  & $dotnet publish "$root\src\$p" -c Release -r win-x64 --self-contained true -p:DebugType=none -o "$dist\app" -v q
  if ($LASTEXITCODE) { throw "publish $p failed" }
}
& $dotnet publish "$root\src\KeyHelper" -c Release -r win-x64 --self-contained true -p:DebugType=none -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "$dist\app\skill" -v q
if ($LASTEXITCODE) { throw 'publish KeyHelper failed' }
Copy-Item "$root\packaging\skill\SKILL.md" "$dist\app\skill\"
& $dotnet build "$root\src\Launcher" -c Release -p:DebugType=none -o "$root\src\Launcher\bin\out" -v q
if ($LASTEXITCODE) { throw 'build Launcher failed' }
Copy-Item "$root\src\Launcher\bin\out\Install.exe" $dist
foreach ($f in 'Install.exe','app\GameLock.exe','app\GameLock.dll','app\GameLock.Core.dll','app\GameLock.Service.exe','app\GameLock.Service.dll','app\GameLock.Setup.exe','app\GameLock.Setup.dll','app\skill\GameLock.KeyHelper.exe','app\skill\SKILL.md') {
  if (-not (Test-Path "$dist\$f")) { throw "missing from dist: $f" }
}
Copy-Item "$root\LICENSE" $dist
$zip = "$root\GameLock.zip"; if (Test-Path $zip) { Remove-Item $zip }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($dist, $zip)
'zip {0:N0} MB' -f ((Get-Item $zip).Length / 1MB)
'{0:N0} MB' -f ((Get-ChildItem $dist -Recurse -File | Measure-Object Length -Sum).Sum / 1MB)

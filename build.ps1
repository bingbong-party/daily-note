# Builds bin\DailyNote.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
# No Visual Studio or SDK needed.  Usage:  .\build.ps1        (build)
#                                           .\build.ps1 -Test  (build + run parser tests)
param([switch]$Test)
$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw "csc.exe not found (.NET Framework 4.x required)" }

$out = Join-Path $root 'bin'
New-Item -ItemType Directory -Force $out | Out-Null
$refs = '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll'
$src = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }

# If the app is running, its exe can't be overwritten but can be renamed:
# move it aside so the build succeeds; the new exe is used from the next launch.
$exe = Join-Path $out 'DailyNote.exe'
$old = Join-Path $out 'DailyNote.old.exe'
if (Test-Path $old) { Remove-Item $old -Force -ErrorAction SilentlyContinue }
if (Test-Path $exe) {
    try { [IO.File]::Open($exe, 'Open', 'ReadWrite', 'None').Close() }
    catch { if (-not (Test-Path $old)) { Move-Item $exe $old; Write-Host 'running exe moved aside (restart the app to use the new build)' } }
}

$ico = Join-Path $root 'src\app.ico'   # regenerate with .\tools\make-icon.ps1
& $csc /nologo /target:winexe /optimize+ /codepage:65001 /out:"$out\DailyNote.exe" `
    /win32icon:"$ico" $refs $src
if ($LASTEXITCODE -ne 0) { throw 'build failed' }
Write-Host "built $out\DailyNote.exe ($([math]::Round((Get-Item "$out\DailyNote.exe").Length / 1KB)) KB)"

if ($Test) {
    & $csc /nologo /target:exe /codepage:65001 /out:"$out\NoteFileTests.exe" $refs (Join-Path $root 'tests\NoteFileTests.cs') (Join-Path $root 'src\NoteFile.cs')
    if ($LASTEXITCODE -ne 0) { throw 'test build failed' }
    & "$out\NoteFileTests.exe"
    if ($LASTEXITCODE -ne 0) { throw 'tests failed' }
}

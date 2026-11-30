# 编译并运行暴力混沌 / UI 折腾 / 7 天等效压测。
# 用法：.\tests\run-stress.ps1 --all
#       .\tests\run-stress.ps1 --chaos
#       .\tests\run-stress.ps1 --ui
#       .\tests\run-stress.ps1 --soak-7d
param([string]$Mode = '--all')

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path $csc)) {
    throw 'csc.exe not found. Install .NET Framework 4.x.'
}

[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$sources = @(
    "$root\src\KeyFilter.cs"
    "$root\src\LockPolicy.cs"
    "$root\src\ProbeWatchdog.cs"
    "$root\src\RawDeviceManager.cs"
    "$root\src\AluPanelRenderer.cs"
    "$root\tests\StressSoakTests.cs"
)
$sources += @(Get-ChildItem -Path (Join-Path $root 'src\alu') -Filter '*.cs' -File |
    Sort-Object Name | ForEach-Object { $_.FullName })

$stressOut = Join-Path $env:TEMP 'KeyboardLock.StressSoakTests.exe'
& $csc /nologo /target:exe /codepage:65001 /warn:4 /warnaserror+ "/out:$stressOut" `
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    $sources
if ($LASTEXITCODE -ne 0) {
    throw "csc (StressSoakTests) failed with exit code $LASTEXITCODE"
}

try {
    & $stressOut $Mode
    exit $LASTEXITCODE
}
finally {
    Remove-Item $stressOut -ErrorAction SilentlyContinue
}

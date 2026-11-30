# Compiles and runs the KeyFilter state-machine tests and AluPanelRenderer off-screen regression tests
# (no hooks are installed, no windows are opened, nothing touches the real keyboard).
param([string]$ExportPng = '')

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}

[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

$filterOut = Join-Path $env:TEMP 'KeyboardLock.KeyFilterTests.exe'
& $csc /nologo /target:exe /codepage:65001 /warn:4 /warnaserror+ "/out:$filterOut" `
    "$root\src\KeyFilter.cs" "$root\src\LockPolicy.cs" "$root\tests\KeyFilterTests.cs"
if ($LASTEXITCODE -ne 0) { throw "csc (KeyFilterTests) failed with exit code $LASTEXITCODE" }

$settingsOut = Join-Path $env:TEMP 'KeyboardLock.AppSettingsTests.exe'
& $csc /nologo /target:exe /codepage:65001 /warn:4 /warnaserror+ "/out:$settingsOut" `
    "$root\src\AppSettings.cs" "$root\src\LockPolicy.cs" "$root\tests\AppSettingsTests.cs"
if ($LASTEXITCODE -ne 0) { throw "csc (AppSettingsTests) failed with exit code $LASTEXITCODE" }

$heartbeatOut = Join-Path $env:TEMP 'KeyboardLock.ProbeWatchdogTests.exe'
& $csc /nologo /target:exe /codepage:65001 /warn:4 /warnaserror+ "/out:$heartbeatOut" `
    "$root\src\ProbeWatchdog.cs" "$root\src\KeyboardHook.cs" "$root\src\KeyFilter.cs" "$root\src\LockPolicy.cs" `
    "$root\src\RawDeviceManager.cs" "$root\tests\ProbeWatchdogTests.cs"
if ($LASTEXITCODE -ne 0) { throw "csc (ProbeWatchdogTests) failed with exit code $LASTEXITCODE" }

$deviceOut = Join-Path $env:TEMP 'KeyboardLock.RawDeviceManagerTests.exe'
& $csc /nologo /target:exe /codepage:65001 /warn:4 /warnaserror+ "/out:$deviceOut" `
    "$root\src\RawDeviceManager.cs" "$root\src\LockPolicy.cs" "$root\tests\RawDeviceManagerTests.cs"
if ($LASTEXITCODE -ne 0) { throw "csc (RawDeviceManagerTests) failed with exit code $LASTEXITCODE" }

$aluSources = @(
    "$root\src\LockPolicy.cs"
    "$root\src\AluPanelRenderer.cs"
    "$root\tests\AluRenderTests.cs"
)
$aluSources += @(Get-ChildItem -Path (Join-Path $root 'src\alu') -Filter '*.cs' -File |
    Sort-Object Name | ForEach-Object { $_.FullName })

$hookOut = Join-Path $env:TEMP 'KeyboardLock.HookIntegrationTests.exe'
& $csc /nologo /target:exe /codepage:65001 /warn:4 /warnaserror+ "/out:$hookOut" `
    "$root\src\KeyboardHook.cs" "$root\src\KeyFilter.cs" "$root\src\ProbeWatchdog.cs" `
    "$root\src\LockPolicy.cs" "$root\src\RawDeviceManager.cs" "$root\tests\HookIntegrationTests.cs"
if ($LASTEXITCODE -ne 0) { throw "csc (HookIntegrationTests) failed with exit code $LASTEXITCODE" }

$renderOut = Join-Path $env:TEMP 'KeyboardLock.AluRenderTests.exe'
& $csc /nologo /target:exe /codepage:65001 /warn:4 /warnaserror+ "/out:$renderOut" `
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    $aluSources
if ($LASTEXITCODE -ne 0) { throw "csc (AluRenderTests) failed with exit code $LASTEXITCODE" }

if ($ExportPng -ne '') {
    & $renderOut --export-png $ExportPng
    $code = $LASTEXITCODE
    Remove-Item $renderOut -ErrorAction SilentlyContinue
    exit $code
}

try {
    Write-Host "[1/6] KeyFilter state-machine tests"
    & $filterOut
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host ""
    Write-Host "[2/6] AppSettings portable-config tests"
    & $settingsOut
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host ""
    Write-Host "[3/6] ProbeWatchdog heartbeat tests"
    & $heartbeatOut
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host ""
    Write-Host "[4/6] RawDeviceManager classification tests"
    & $deviceOut
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host ""
    Write-Host "[5/6] Hook lifecycle + VK_F24 loopback integration"
    & $hookOut
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host ""
    Write-Host "[6/6] AluPanelRenderer off-screen rendering tests"
    & $renderOut
    exit $LASTEXITCODE
}
finally {
    Remove-Item $filterOut, $settingsOut, $heartbeatOut, $deviceOut, $hookOut, $renderOut -ErrorAction SilentlyContinue
}

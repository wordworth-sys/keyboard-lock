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
& $csc /nologo /target:exe /platform:x64 /codepage:65001 /warn:4 /warnaserror+ "/out:$filterOut" `
    "$root\src\KeyFilter.cs" "$root\src\LockPolicy.cs" "$root\tests\KeyFilterTests.cs"
if ($LASTEXITCODE -ne 0) { throw "csc (KeyFilterTests) failed with exit code $LASTEXITCODE" }

$settingsOut = Join-Path $env:TEMP 'KeyboardLock.AppSettingsTests.exe'
& $csc /nologo /target:exe /platform:x64 /codepage:65001 /warn:4 /warnaserror+ "/out:$settingsOut" `
    "$root\src\AppSettings.cs" "$root\src\LockPolicy.cs" "$root\tests\AppSettingsTests.cs"
if ($LASTEXITCODE -ne 0) { throw "csc (AppSettingsTests) failed with exit code $LASTEXITCODE" }

$heartbeatOut = Join-Path $env:TEMP 'KeyboardLock.ProbeWatchdogTests.exe'
& $csc /nologo /target:exe /platform:x64 /codepage:65001 /warn:4 /warnaserror+ "/out:$heartbeatOut" `
    "$root\src\ProbeWatchdog.cs" "$root\src\KeyboardHook.cs" "$root\src\InterceptionBackend.cs" `
    "$root\src\KeyFilter.cs" "$root\src\LockPolicy.cs" "$root\src\RawDeviceManager.cs" `
    "$root\tests\ProbeWatchdogTests.cs"
if ($LASTEXITCODE -ne 0) { throw "csc (ProbeWatchdogTests) failed with exit code $LASTEXITCODE" }

$deviceOut = Join-Path $env:TEMP 'KeyboardLock.RawDeviceManagerTests.exe'
& $csc /nologo /target:exe /platform:x64 /codepage:65001 /warn:4 /warnaserror+ "/out:$deviceOut" `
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
& $csc /nologo /target:exe /platform:x64 /codepage:65001 /warn:4 /warnaserror+ "/out:$hookOut" `
    "$root\src\KeyboardHook.cs" "$root\src\InterceptionBackend.cs" "$root\src\KeyFilter.cs" `
    "$root\src\ProbeWatchdog.cs" "$root\src\LockPolicy.cs" "$root\src\RawDeviceManager.cs" `
    "$root\tests\HookIntegrationTests.cs"
if ($LASTEXITCODE -ne 0) { throw "csc (HookIntegrationTests) failed with exit code $LASTEXITCODE" }

$perfSources = @(
    "$root\src\LockPolicy.cs"
    "$root\src\AluPanelRenderer.cs"
    "$root\tests\PerfBenchTests.cs"
)
$perfSources += @(Get-ChildItem -Path (Join-Path $root 'src\alu') -Filter '*.cs' -File |
    Sort-Object Name | ForEach-Object { $_.FullName })

$leakSources = @(
    "$root\src\LockPolicy.cs"
    "$root\src\AluPanelRenderer.cs"
    "$root\tests\ResourceLeakTests.cs"
)
$leakSources += @(Get-ChildItem -Path (Join-Path $root 'src\alu') -Filter '*.cs' -File |
    Sort-Object Name | ForEach-Object { $_.FullName })

$leakOut = Join-Path $env:TEMP 'KeyboardLock.ResourceLeakTests.exe'
& $csc /nologo /target:exe /platform:x64 /codepage:65001 /warn:4 /warnaserror+ "/out:$leakOut" `
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    $leakSources
if ($LASTEXITCODE -ne 0) { throw "csc (ResourceLeakTests) failed with exit code $LASTEXITCODE" }

$perfOut = Join-Path $env:TEMP 'KeyboardLock.PerfBenchTests.exe'
& $csc /nologo /target:exe /platform:x64 /optimize+ /codepage:65001 /warn:4 /warnaserror+ "/out:$perfOut" `
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    $perfSources
if ($LASTEXITCODE -ne 0) { throw "csc (PerfBenchTests) failed with exit code $LASTEXITCODE" }

$renderOut = Join-Path $env:TEMP 'KeyboardLock.AluRenderTests.exe'
& $csc /nologo /target:exe /platform:x64 /codepage:65001 /warn:4 /warnaserror+ "/out:$renderOut" `
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    $aluSources
if ($LASTEXITCODE -ne 0) { throw "csc (AluRenderTests) failed with exit code $LASTEXITCODE" }

# 双后端纯逻辑测试：不需要 GDI+，只引用状态机、设备分类与 Interception 动态加载层。
$interceptionOut = Join-Path $env:TEMP 'KeyboardLock.InterceptionTests.exe'
& $csc /nologo /target:exe /platform:x64 /codepage:65001 /warn:4 /warnaserror+ "/out:$interceptionOut" `
    "$root\src\InterceptionBackend.cs" "$root\src\KeyboardHook.cs" "$root\src\KeyFilter.cs" `
    "$root\src\ProbeWatchdog.cs" "$root\src\LockPolicy.cs" "$root\src\RawDeviceManager.cs" `
    "$root\src\alu\AluPanelState.cs" "$root\tests\InterceptionTests.cs"
if ($LASTEXITCODE -ne 0) { throw "csc (InterceptionTests) failed with exit code $LASTEXITCODE" }

if ($ExportPng -ne '') {
    & $renderOut --export-png $ExportPng
    $code = $LASTEXITCODE
    Remove-Item $renderOut -ErrorAction SilentlyContinue
    exit $code
}

try {
    Write-Host "[1/9] KeyFilter state-machine tests"
    & $filterOut
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host ""
    Write-Host "[2/9] AppSettings portable-config tests"
    & $settingsOut
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host ""
    Write-Host "[3/9] ProbeWatchdog heartbeat tests"
    & $heartbeatOut
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host ""
    Write-Host "[4/9] RawDeviceManager classification tests"
    & $deviceOut
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host ""
    Write-Host "[5/9] Hook lifecycle + VK_F24 loopback integration"
    & $hookOut
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host ""
    Write-Host "[6/9] AluPanelRenderer off-screen rendering tests"
    & $renderOut
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host ""
    Write-Host "[7/9] 120fps performance benchmarks"
    & $perfOut
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host ""
    Write-Host "[8/9] GDI/USER resource leak regression"
    & $leakOut
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Write-Host ""
    Write-Host "[9/9] Interception dual-backend logic"
    & $interceptionOut
    exit $LASTEXITCODE
}
finally {
    Remove-Item $filterOut, $settingsOut, $heartbeatOut, $deviceOut, $hookOut, $perfOut, $leakOut, $renderOut, $interceptionOut -ErrorAction SilentlyContinue
}

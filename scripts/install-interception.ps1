# 可选组件：安装 Interception 键盘过滤驱动，并复制 64 位 interception.dll。
#
# 用法（管理员 PowerShell / 终端）：
#   .\scripts\install-interception.ps1 -DriverZipDir "D:\Downloads\Interception"
#   .\scripts\install-interception.ps1 -DriverZipDir "D:\Downloads\Interception" -TargetExeDir ".\dist"
#   .\scripts\install-interception.ps1 -Uninstall
#
# 说明：
#   · 驱动为第三方开源组件（https://github.com/oblitum/Interception），安装前请自行确认来源；
#   · 官方 v1.0.1 发行包（2017 年）的安装器与内核驱动未带 Authenticode 数字签名，
#     启用 Secure Boot / 驱动签名强制的 64 位 Windows 11 会拒绝加载；本脚本不会关闭签名强制，
#     检测到安装器签名无效时会直接拒绝安装；
#   · 安装/卸载驱动需要管理员权限，脚本不会自动提权，只提示以管理员身份重新运行；
#   · 安装后必须重启电脑一次，驱动才会加载；本脚本不写注册表、不改系统服务配置。
param(
    [string]$DriverZipDir = '',
    [string]$TargetExeDir = '',
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8

function Test-Admin {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Find-InterceptionRoot {
    param([string]$Hint)

    $candidates = New-Object System.Collections.Generic.List[string]
    if ($Hint -ne '') {
        $resolved = Resolve-Path -LiteralPath $Hint -ErrorAction SilentlyContinue
        if ($null -ne $resolved) {
            $candidates.Add($resolved.Path)
        }
    }

    $downloads = Join-Path $env:USERPROFILE 'Downloads'
    if (Test-Path -LiteralPath $downloads) {
        Get-ChildItem -LiteralPath $downloads -Directory -Filter 'Interception*' -ErrorAction SilentlyContinue |
            ForEach-Object { $candidates.Add($_.FullName) }
    }

    $scriptRoot = Split-Path -Parent $PSScriptRoot
    $candidates.Add((Join-Path $scriptRoot 'Interception'))

    foreach ($candidate in $candidates) {
        if ($null -eq $candidate -or $candidate -eq '') { continue }
        if (-not (Test-Path -LiteralPath $candidate)) { continue }

        $installer = Get-ChildItem -LiteralPath $candidate -Recurse -Filter 'install-interception.exe' -ErrorAction SilentlyContinue |
            Where-Object { $_.DirectoryName -like '*command line installer*' } |
            Select-Object -First 1
        if ($null -ne $installer) {
            return @{ Root = $candidate; Installer = $installer.FullName }
        }
    }

    return $null
}

function Resolve-TargetDirectory {
    param([string]$Hint)

    if ($Hint -ne '') {
        return (Resolve-Path -LiteralPath $Hint -ErrorAction SilentlyContinue).Path
    }

    $scriptRoot = Split-Path -Parent $PSScriptRoot
    $dist = Join-Path $scriptRoot 'dist'
    if (Test-Path -LiteralPath (Join-Path $dist 'KeyboardLock.exe')) {
        return $dist
    }

    if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'KeyboardLock.exe')) {
        return $PSScriptRoot
    }

    return (Join-Path $env:LOCALAPPDATA 'KeyboardLock')
}

if (-not (Test-Admin)) {
    Write-Host '需要管理员权限才能安装或卸载内核驱动。' -ForegroundColor Yellow
    Write-Host '请右键以「管理员身份运行」PowerShell，然后重新执行：'
    Write-Host ('  powershell -ExecutionPolicy Bypass -File "{0}"' -f $PSCommandPath)
    exit 1
}

$found = Find-InterceptionRoot -Hint $DriverZipDir
if ($null -eq $found) {
    Write-Host '未找到 Interception 解压目录。' -ForegroundColor Yellow
    Write-Host '请先从官方 Release 页面下载并解压：https://github.com/oblitum/Interception/releases'
    Write-Host '然后使用 -DriverZipDir 指定解压后的 Interception 目录，例如：'
    Write-Host '  .\scripts\install-interception.ps1 -DriverZipDir "D:\Downloads\Interception"'
    exit 1
}

Write-Host ('Interception 目录：{0}' -f $found.Root)

if ($Uninstall) {
    Write-Host '正在卸载 Interception 驱动...'
    & $found.Installer /uninstall
    if ($LASTEXITCODE -ne 0) {
        Write-Host ('卸载程序返回 {0}，请查看上方输出。' -f $LASTEXITCODE) -ForegroundColor Yellow
        exit $LASTEXITCODE
    }
    Write-Host '驱动卸载命令已完成。建议重启电脑一次，确保键盘回到系统默认驱动。'
    exit 0
}

$signature = Get-AuthenticodeSignature -LiteralPath $found.Installer
if ($signature.Status -ne 'Valid') {
    Write-Host '拒绝安装：安装器没有有效的 Authenticode 数字签名。' -ForegroundColor Red
    Write-Host ('  文件：{0}' -f $found.Installer)
    Write-Host ('  状态：{0}' -f $signature.Status)
    Write-Host ''
    Write-Host '官方 v1.0.1 发行包（2017 年）内的安装器与键盘/鼠标过滤驱动均未签名；'
    Write-Host '启用 Secure Boot 或驱动签名强制的 64 位 Windows 11 会拒绝加载此类内核驱动。'
    Write-Host '本脚本不会关闭驱动签名强制，也不会绕过系统安全策略。'
    Write-Host ''
    Write-Host '请改用带有效签名的可信构建，或继续使用默认的免驱动全键盘锁定模式。'
    exit 2
}

Write-Host '正在安装 Interception 驱动...'
& $found.Installer /install
if ($LASTEXITCODE -ne 0) {
    Write-Host ('安装程序返回 {0}，请查看上方输出。' -f $LASTEXITCODE) -ForegroundColor Yellow
    exit $LASTEXITCODE
}

$library = Get-ChildItem -LiteralPath $found.Root -Recurse -Filter 'interception.dll' -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -like '*x64*' } |
    Select-Object -First 1
if ($null -eq $library) {
    Write-Host '未在解压目录中找到 library\x64\interception.dll。' -ForegroundColor Yellow
    Write-Host '驱动可能已安装，但程序仍无法启用单键盘分流；请手动把 64 位 interception.dll 放到 KeyboardLock.exe 同目录。'
    exit 1
}

$targetDir = Resolve-TargetDirectory -Hint $TargetExeDir
if ($null -eq $targetDir -or $targetDir -eq '') {
    Write-Host ('目标目录无效：{0}' -f $TargetExeDir) -ForegroundColor Yellow
    exit 1
}

if (-not (Test-Path -LiteralPath $targetDir)) {
    New-Item -ItemType Directory -Force -Path $targetDir | Out-Null
}

Copy-Item -LiteralPath $library.FullName -Destination (Join-Path $targetDir 'interception.dll') -Force
Write-Host ('已复制 interception.dll 到：{0}' -f $targetDir)
Write-Host ''
Write-Host '安装完成。请重启电脑一次，让驱动加载生效。' -ForegroundColor Green
Write-Host '重启后启动 KeyboardLock.exe，托盘状态会显示「驱动分流就绪」，即可选择「仅锁内置 / 仅锁外接」。'
exit 0

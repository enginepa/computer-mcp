#Requires -Version 5.1
<#
.SYNOPSIS
    One-line Windows installer for ComputerMcp.
.DESCRIPTION
    Downloads the latest (or specified) ComputerMcp Windows release package
    (self-contained or framework-dependent), extracts it cleanly without overwriting
    existing configuration/data, generates gateway.json & launcher scripts, and
    optionally registers a Scheduled Task running as Standard User or Administrator.
.EXAMPLE
    irm https://raw.githubusercontent.com/enginepa/computer-mcp/main/scripts/install.ps1 | iex
.EXAMPLE
    .\install.ps1 -PackageType self-contained -Privilege admin -InstallDir "$env:LOCALAPPDATA\ComputerMcp" -Port 8090
#>
[CmdletBinding()]
param(
    [string]$Version = 'latest',
    [ValidateSet('', 'self-contained', 'framework-dependent')]
    [string]$PackageType = '',
    [string]$InstallDir = '',
    [ValidateSet('', 'user', 'admin', 'portable')]
    [string]$Privilege = '',
    [int]$Port = 0,
    [string]$ExternalUrl = '',
    [string]$Password = '',
    [switch]$NoLaunch,
    [switch]$Unattended
)

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$Repo = 'enginepa/computer-mcp'
$TaskName = 'ComputerMcpGateway'

function Write-Info([string]$Msg) { Write-Host "[ComputerMcp] $Msg" -ForegroundColor Cyan }
function Write-Ok([string]$Msg) { Write-Host "[ComputerMcp] $Msg" -ForegroundColor Green }
function Write-Warn([string]$Msg) { Write-Host "[ComputerMcp] $Msg" -ForegroundColor Yellow }

function Test-IsAdmin {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function New-RandomPassword([int]$Length = 20) {
    $chars = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789!@#$%^&*'
    $bytes = New-Object byte[] $Length
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $rng.GetBytes($bytes)
    } finally {
        $rng.Dispose()
    }
    $sb = New-Object System.Text.StringBuilder
    for ($i = 0; $i -lt $Length; $i++) {
        [void]$sb.Append($chars[$bytes[$i] % $chars.Length])
    }
    return $sb.ToString()
}

Write-Host ""
Write-Host "========================================" -ForegroundColor Cyan
Write-Host "  ComputerMcp Windows Installer" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan
Write-Host ""

# 1. Select package variant (self-contained vs framework-dependent)
if ([string]::IsNullOrWhiteSpace($PackageType)) {
    if ($Unattended) {
        $PackageType = 'self-contained'
    } else {
        Write-Host "1) 选择发行包类型 / Select package variant:"
        Write-Host "   [1] 内置运行时 (self-contained) — 免装 .NET 11，解压即用 [默认]"
        Write-Host "   [2] 不内置运行时 (framework-dependent) — 体积更小，需同时已装 .NET 11 Desktop Runtime + ASP.NET Core 11 Runtime（或 .NET 11 SDK）"
        $choice = (Read-Host "请输入 1 或 2 (默认 1)").Trim()
        $PackageType = if ($choice -eq '2') { 'framework-dependent' } else { 'self-contained' }
    }
}

# 2. Select install directory
$defaultDir = Join-Path $env:LOCALAPPDATA 'ComputerMcp'
if ([string]::IsNullOrWhiteSpace($InstallDir)) {
    if ($Unattended) {
        $InstallDir = $defaultDir
    } else {
        $inputDir = (Read-Host "2) 安装目录 (默认 $defaultDir)").Trim()
        $InstallDir = if ([string]::IsNullOrWhiteSpace($inputDir)) { $defaultDir } else { $inputDir }
    }
}
$InstallDir = [IO.Path]::GetFullPath($InstallDir)

# 3. Select privilege / startup mode
if ([string]::IsNullOrWhiteSpace($Privilege)) {
    if ($Unattended) {
        $Privilege = 'user'
    } else {
        Write-Host ""
        Write-Host "3) 选择运行权限与自启方式 / Select privilege level:"
        Write-Host "   [1] 普通用户权限 (开机自启计划任务，安全默认) [默认]"
        Write-Host "   [2] 管理员权限 (提权计划任务，可控制管理员窗口与 UAC 下程序)"
        Write-Host "   [3] 纯便携解压 (不创建自启任务，手动运行 start-gateway.ps1)"
        $pChoice = (Read-Host "请输入 1 / 2 / 3 (默认 1)").Trim()
        $Privilege = switch ($pChoice) {
            '2' { 'admin' }
            '3' { 'portable' }
            default { 'user' }
        }
    }
}

# 4. Port & password
if ($Port -le 0) {
    if ($Unattended) {
        $Port = 8090
    } else {
        $portInput = (Read-Host "4) 监听端口 (默认 8090)").Trim()
        if ([string]::IsNullOrWhiteSpace($portInput)) {
            $Port = 8090
        } else {
            $parsedPort = 0
            if (-not [int]::TryParse($portInput, [ref]$parsedPort) -or $parsedPort -lt 1024 -or $parsedPort -gt 65535) {
                throw "无效端口: $portInput (请输入 1024-65535)"
            }
            $Port = $parsedPort
        }
    }
}

$envFile = Join-Path $InstallDir '.env.local'
$hasExistingEnv = Test-Path $envFile
if ([string]::IsNullOrWhiteSpace($Password) -and -not $hasExistingEnv) {
    if ($Unattended) {
        $Password = New-RandomPassword
    } else {
        Write-Host "   说明：此密码用于远程 MCP 客户端（Gemini / Claude / Cursor 等）在 /authorize 页面的 OAuth 授权，写入 .env.local 的 COMPUTER_MCP_GATEWAY_PASSWORD；" -ForegroundColor DarkGray
        Write-Host "         不是 /ui 控制台管理员密码（本机访问 /ui 默认免密，远程访问 /ui 时单独在界面初始化）。" -ForegroundColor DarkGray
        $pwInput = (Read-Host "5) MCP 网关 OAuth 授权密码 (留空则自动生成 20 位强随机密码)").Trim()
        $Password = if ([string]::IsNullOrWhiteSpace($pwInput)) { New-RandomPassword } else { $pwInput }
    }
}

# 5. Query GitHub Release metadata
$apiUrl = if ($Version -eq 'latest') {
    "https://api.github.com/repos/$Repo/releases/latest"
} else {
    "https://api.github.com/repos/$Repo/releases/tags/$Version"
}

Write-Info "正在查询 GitHub Release ($Version)..."
$headers = @{ 'User-Agent' = 'ComputerMcp-Installer' }
$release = Invoke-RestMethod -Uri $apiUrl -Headers $headers -Method Get
$tag = $release.tag_name
$expectedAssetName = "ComputerMcp-$tag-win-x64-$PackageType.zip"
$asset = $release.assets | Where-Object { $_.name -eq $expectedAssetName } | Select-Object -First 1

if (-not $asset) {
    $available = ($release.assets | ForEach-Object { $_.name }) -join ', '
    throw "未在 Release $tag 中找到资产 $expectedAssetName。当前可用资产: $available"
}

$sumsAsset = $release.assets | Where-Object { $_.name -eq 'SHA256SUMS.txt' } | Select-Object -First 1

# 6. Download & verify SHA256
$tmpRoot = Join-Path ([IO.Path]::GetTempPath()) ("cmcp-install-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $tmpRoot | Out-Null
$zipPath = Join-Path $tmpRoot $expectedAssetName

try {
    Write-Info "正在下载 $expectedAssetName ..."
    Invoke-WebRequest -Uri $asset.browser_download_url -Headers $headers -OutFile $zipPath -UseBasicParsing

    if ($sumsAsset) {
        $sumsPath = Join-Path $tmpRoot 'SHA256SUMS.txt'
        Invoke-WebRequest -Uri $sumsAsset.browser_download_url -Headers $headers -OutFile $sumsPath -UseBasicParsing
        $matchLine = Get-Content $sumsPath | Where-Object { $_ -match ([regex]::Escape($expectedAssetName) + '$') } | Select-Object -First 1
        if ($matchLine) {
            $expectedHash = ($matchLine -split '\s+')[0].Trim().ToLowerInvariant()
            $actualHash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($expectedHash -ne $actualHash) {
                throw "SHA256 校验失败! 期望 $expectedHash，实际 $actualHash"
            }
            Write-Ok "SHA256 校验通过 ($actualHash)"
        }
    }

    # Stop existing running instance inside InstallDir before overwriting binaries
    $targetExe = Join-Path $InstallDir 'ComputerMcp.exe'
    Get-Process -Name 'ComputerMcp' -ErrorAction SilentlyContinue | ForEach-Object {
        try {
            if ($_.Path -and ([IO.Path]::GetFullPath($_.Path) -ieq $targetExe)) {
                Write-Info "正在停止旧版 ComputerMcp 进程 (PID $($_.Id))..."
                Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
                Start-Sleep -Milliseconds 600
            }
        } catch {}
    }

    New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
    $extractDir = Join-Path $tmpRoot 'extract'
    Write-Info "正在解压到 $InstallDir ..."
    Expand-Archive -Path $zipPath -DestinationPath $extractDir -Force

    # Copy extracted files without clobbering user data/ or gateway.json
    Get-ChildItem -Path $extractDir -Force | ForEach-Object {
        $dest = Join-Path $InstallDir $_.Name
        if ($_.PSIsContainer) {
            Copy-Item -Path $_.FullName -Destination $InstallDir -Recurse -Force
        } else {
            Copy-Item -Path $_.FullName -Destination $dest -Force
        }
    }
} finally {
    Remove-Item -Path $tmpRoot -Recurse -Force -ErrorAction SilentlyContinue
}

# 7. Write gateway.json (only if absent) and .env.local (only if new password provided)
$gwConfigPath = Join-Path $InstallDir 'gateway.json'
if (-not (Test-Path $gwConfigPath)) {
    $ext = if ([string]::IsNullOrWhiteSpace($ExternalUrl)) { "http://127.0.0.1:$Port" } else { $ExternalUrl.TrimEnd('/') }
    $gwObj = [ordered]@{
        listen            = "127.0.0.1:$Port"
        externalUrl       = $ext
        dataDir           = 'data'
        auditLogPath      = 'logs/audit.jsonl'
        computerRoutePath = '/computer'
        routes            = @()
    }
    $gwJson = $gwObj | ConvertTo-Json -Depth 5
    [IO.File]::WriteAllText($gwConfigPath, $gwJson, (New-Object Text.UTF8Encoding($false)))
    Write-Ok "已生成 $gwConfigPath"
} else {
    Write-Info "保留现有配置: $gwConfigPath"
}

$generatedNewPassword = $false
if (-not [string]::IsNullOrWhiteSpace($Password)) {
    [IO.File]::WriteAllText($envFile, "COMPUTER_MCP_GATEWAY_PASSWORD=$Password`n", (New-Object Text.UTF8Encoding($false)))
    $generatedNewPassword = $true
    Write-Ok "已写入凭据文件: $envFile"
}

# 8. Write start-gateway.ps1 launcher
$launcherPath = Join-Path $InstallDir 'start-gateway.ps1'
$launcherContent = @'
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

$envFile = Join-Path $root '.env.local'
if (Test-Path $envFile) {
    Get-Content $envFile | ForEach-Object {
        $line = $_.Trim()
        if ($line -and -not $line.StartsWith('#') -and $line.Contains('=')) {
            $idx = $line.IndexOf('=')
            $k = $line.Substring(0, $idx).Trim()
            $v = $line.Substring($idx + 1).Trim()
            [Environment]::SetEnvironmentVariable($k, $v, 'Process')
        }
    }
}

$exe = Join-Path $root 'ComputerMcp.exe'
$cfg = Join-Path $root 'gateway.json'
& $exe --gateway --config $cfg
'@
[IO.File]::WriteAllText($launcherPath, $launcherContent, (New-Object Text.UTF8Encoding($false)))

# 8b. Write zero-flash VBScript wrapper so logon tasks never flash a console window
$vbsPath = Join-Path $InstallDir 'start-gateway.vbs'
$vbsContent = @'
Set fso = CreateObject("Scripting.FileSystemObject")
Set sh = CreateObject("WScript.Shell")
root = fso.GetParentFolderName(WScript.ScriptFullName)
sh.CurrentDirectory = root
sh.Run "powershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File """ & root & "\start-gateway.ps1""", 0, False
'@
[IO.File]::WriteAllText($vbsPath, $vbsContent, (New-Object Text.UTF8Encoding($false)))

# 9. Register Scheduled Task according to privilege choice
function Register-GatewayTask([string]$RunLevel) {
    $action = New-ScheduledTaskAction -Execute 'wscript.exe' -Argument "`"$vbsPath`"" -WorkingDirectory $InstallDir
    $trigger = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
    $trigger.Delay = 'PT5S'
    $principal = New-ScheduledTaskPrincipal -UserId $env:USERNAME -LogonType Interactive -RunLevel $RunLevel
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Days 0) -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
    Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
}

if ($Privilege -eq 'admin') {
    if (Test-IsAdmin) {
        Register-GatewayTask -RunLevel 'Highest'
        Write-Ok "已注册管理员权限计划任务: $TaskName (RunLevel=Highest)"
        if (-not $NoLaunch) {
            Start-ScheduledTask -TaskName $TaskName
        }
    } else {
        Write-Warn "注册管理员权限计划任务需要提权，正在弹出 UAC 请求..."
        $elevatedScript = @"
`$ErrorActionPreference = 'Stop'
`$action = New-ScheduledTaskAction -Execute 'wscript.exe' -Argument '"$vbsPath"' -WorkingDirectory '$InstallDir'
`$trigger = New-ScheduledTaskTrigger -AtLogOn -User '$env:USERNAME'
`$trigger.Delay = 'PT5S'
`$principal = New-ScheduledTaskPrincipal -UserId '$env:USERNAME' -LogonType Interactive -RunLevel Highest
`$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Days 0) -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
Register-ScheduledTask -TaskName '$TaskName' -Action `$action -Trigger `$trigger -Principal `$principal -Settings `$settings -Force | Out-Null
$(if (-not $NoLaunch) { "Start-ScheduledTask -TaskName '$TaskName'" })
"@
        $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($elevatedScript))
        $proc = Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList "-NoProfile -EncodedCommand $encoded" -Wait -PassThru
        if ($proc.ExitCode -ne 0) {
            throw "管理员计划任务注册失败 (ExitCode=$($proc.ExitCode))"
        }
        Write-Ok "已通过 UAC 注册管理员权限计划任务: $TaskName (RunLevel=Highest)"
    }
} elseif ($Privilege -eq 'user') {
    Register-GatewayTask -RunLevel 'Limited'
    Write-Ok "已注册普通用户权限计划任务: $TaskName (RunLevel=Limited)"
    if (-not $NoLaunch) {
        Start-ScheduledTask -TaskName $TaskName
    }
} else {
    Write-Info "纯便携模式：未创建计划任务。"
    if (-not $NoLaunch) {
        Start-Process -FilePath 'wscript.exe' -ArgumentList "`"$vbsPath`"" -WorkingDirectory $InstallDir
    }
}

$uiUrl = "http://127.0.0.1:$Port/ui"
if (-not $NoLaunch) {
    Write-Info "正在等待网关就绪 ($uiUrl)..."
    $ready = $false
    for ($i = 0; $i -lt 20; $i++) {
        Start-Sleep -Milliseconds 500
        try {
            $resp = Invoke-RestMethod -Uri "http://127.0.0.1:$Port/health" -TimeoutSec 2
            if ($resp) { $ready = $true; break }
        } catch {}
    }
    if ($ready) {
        Write-Ok "ComputerMcp $tag 已启动！控制台地址: $uiUrl"
        if (-not $Unattended) {
            Start-Process $uiUrl
        }
    } else {
        Write-Warn "网关尚未在 10 秒内响应，请手动运行 $launcherPath 查看输出。"
    }
}

Write-Host ""
Write-Host "----------------------------------------" -ForegroundColor Green
Write-Host "安装目录 : $InstallDir"
Write-Host "运行权限 : $Privilege"
Write-Host "控制台   : $uiUrl"
if ($generatedNewPassword) {
    Write-Host "MCP 授权密码 : $Password  (写入 .env.local，用于 MCP 客户端 /authorize 授权；非 /ui 管理员密码)" -ForegroundColor Yellow
}
Write-Host "----------------------------------------" -ForegroundColor Green

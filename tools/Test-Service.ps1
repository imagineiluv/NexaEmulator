<#
.SYNOPSIS
  dist의 콘솔 모드를 Windows 서비스로 설치해 보고, 확인한 뒤 모두 지운다.

.DESCRIPTION
  관리자 PowerShell에서 돌린다(CI는 관리자다). 시험용 폴더와 서비스를 만들고 아래를 차례로 본다.
    1. LocalService가 읽지 못하는 폴더의 설정은 설치를 거절한다(종료 코드 7)
    2. 읽을 수 있는 폴더에서는 설치된다(LocalService 계정, 지연 자동 시작)
    3. 시작하면 LocalService로 돌고, 상태 끝점과 PLC 포트가 답하고, 기록 폴더에 쓴다
    4. 프로세스를 강제로 끝내면 서비스 관리자가 다시 띄운다
    5. 멈추고 다시 시작한 뒤, 도는 중에 제거해도 서비스와 프로세스가 남지 않는다
  하나라도 다르면 오류로 끝난다. 성공하든 실패하든 만든 서비스와 폴더는 지운다.
  같은 이름의 폴더나 서비스가 이미 있으면 아무것도 하지 않고 멈춘다.

.EXAMPLE
  .\build.ps1; .\tools\Test-Service.ps1
#>
param(
    [string]$Dist = (Join-Path (Split-Path $PSScriptRoot -Parent) 'dist'),
    [string]$ServiceName = 'NexaEmulatorCheck',
    # 이 폴더를 만들어 쓰고 지운다. 사용자 폴더가 아니어야 한다.
    [string]$Root = (Join-Path $env:SystemDrive 'NexaServiceCheck'),
    [int]$RemotePort = 18790
)

$ErrorActionPreference = 'Stop'
$script:failures = 0

function Test-Step([string]$Text, [bool]$Ok, [string]$Detail) {
    $mark = if ($Ok) { '통과' } else { '실패' }
    $color = if ($Ok) { 'Green' } else { 'Red' }
    if (-not $Ok) { $script:failures++ }
    if ($Detail) { $Text += ": $Detail" }
    Write-Host "[$mark] $Text" -ForegroundColor $color
}

# 프로그램을 돌려 출력을 보이고 종료 코드를 돌려준다.
function Invoke-Exe([string]$Exe, [string[]]$ExeArgs) {
    Write-Host "> $(Split-Path $Exe -Leaf) $($ExeArgs -join ' ')" -ForegroundColor Cyan
    & $Exe @ExeArgs | ForEach-Object { Write-Host "    $_" }
    return $LASTEXITCODE
}

function Wait-Until([scriptblock]$Condition, [int]$Seconds) {
    $limit = (Get-Date).AddSeconds($Seconds)
    do {
        if (& $Condition) { return $true }
        Start-Sleep -Milliseconds 500
    } while ((Get-Date) -lt $limit)
    return $false
}

function Get-Check { Get-CimInstance Win32_Service -Filter "Name='$ServiceName'" }

function Get-Health {
    try { return (Invoke-RestMethod "http://127.0.0.1:$RemotePort/api/health" -TimeoutSec 5).status }
    catch { return "답 없음($($_.Exception.Message))" }
}

function Read-ServiceLog {
    $file = Get-ChildItem (Join-Path $settingsFolder 'logs') -Filter 'service-*.log' -ErrorAction SilentlyContinue | Select-Object -Last 1
    if (-not $file) { return '' }
    # 서비스가 쓰는 중에도 읽는다.
    $stream = New-Object IO.FileStream($file.FullName, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]'ReadWrite, Delete')
    $reader = New-Object IO.StreamReader($stream, [Text.Encoding]::UTF8)
    try { return $reader.ReadToEnd() } finally { $reader.Dispose() }
}

$identity = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $identity.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw '관리자 PowerShell에서 돌린다.' }
if (-not (Test-Path (Join-Path $Dist 'NexaEmulator.Console.exe'))) { throw "${Dist}에 NexaEmulator.Console.exe가 없다. 먼저 build.ps1을 돌린다." }
if (Test-Path $Root) { throw "${Root}가 이미 있다. 지우거나 -Root로 다른 폴더를 준다." }
if (Get-Check) { throw "서비스 ${ServiceName}이 이미 있다. -ServiceName으로 다른 이름을 준다." }

$settingsFolder = Join-Path $Root 'scenario'
$settings = Join-Path $settingsFolder 'emulator.yaml'
$private = Join-Path $Root 'private'
$exe = Join-Path $Root 'NexaEmulator.Console.exe'

# 콘솔 모드는 UTF-8로 쓴다. 한글 Windows의 PowerShell 5.1은 949로 받아 안내가 깨지므로 맞춰 두고 끝나면 되돌린다.
$encoding = [Console]::OutputEncoding
[Console]::OutputEncoding = New-Object Text.UTF8Encoding $false
try {
    # Users는 읽기만 되는 폴더로 둔다. LocalService의 쓰기 권한은 설치가 준 것뿐이다.
    New-Item -ItemType Directory $Root | Out-Null
    $code = Invoke-Exe 'icacls.exe' @($Root, '/inheritance:r', '/grant:r', '*S-1-5-18:(OI)(CI)F', '*S-1-5-32-544:(OI)(CI)F', '*S-1-5-32-545:(OI)(CI)RX')
    if ($code -ne 0) { throw "폴더 권한을 정하지 못했다(icacls $code)." }
    Copy-Item (Join-Path $Dist '*') $Root -Recurse
    Copy-Item (Join-Path $Dist 'samples\scenario') $settingsFolder -Recurse

    # 이 PC에서 예제가 돌고 있어도 겹치지 않게 포트를 옮기고(5001 -> 15001), 기록을 설정 옆에 남긴다.
    $yaml = [IO.File]::ReadAllText($settings) -replace '(?m)^(\s*port:\s*)(500\d)\b', '${1}1$2'
    [IO.File]::WriteAllText($settings, $yaml.TrimEnd() + "`nlogs:`n  folder: logs`n", (New-Object Text.UTF8Encoding $false))
    $ports = @([regex]::Matches($yaml, '(?m)^\s*port:\s*(\d+)') | ForEach-Object { [int]$_.Groups[1].Value })
    if ($ports.Count -eq 0) { throw '예제 설정에서 포트를 찾지 못했다.' }

    Write-Host "`n== 1. 읽지 못하는 폴더" -ForegroundColor Yellow
    Copy-Item $settingsFolder $private -Recurse
    $code = Invoke-Exe 'icacls.exe' @($private, '/inheritance:r', '/grant:r', '*S-1-5-18:(OI)(CI)F', '*S-1-5-32-544:(OI)(CI)F')
    if ($code -ne 0) { throw "폴더 권한을 정하지 못했다(icacls $code)." }
    $code = Invoke-Exe $exe @((Join-Path $private 'emulator.yaml'), '--install-service', '--service-name', $ServiceName)
    Test-Step '설치를 거절한다' ($code -eq 7) "종료 코드 $code"
    Test-Step '서비스를 만들지 않는다' (-not (Get-Check))

    Write-Host "`n== 2. 설치" -ForegroundColor Yellow
    $code = Invoke-Exe $exe @($settings, '--install-service', '--service-name', $ServiceName, '--remote', "$RemotePort")
    Test-Step '설치한다' ($code -eq 0) "종료 코드 $code"
    $service = Get-Check
    if (-not $service) { throw '서비스가 만들어지지 않아 더 볼 수 없다.' }
    Test-Step 'LocalService 계정이다' ($service.StartName -eq 'NT AUTHORITY\LocalService') $service.StartName
    Test-Step '지연 자동 시작이다' ($service.StartMode -eq 'Auto' -and $service.DelayedAutoStart) "$($service.StartMode), 지연 $($service.DelayedAutoStart)"

    Write-Host "`n== 3. 시작" -ForegroundColor Yellow
    $code = Invoke-Exe 'sc.exe' @('start', $ServiceName)
    Test-Step '시작한다' ($code -eq 0 -and (Wait-Until { (Get-Check).State -eq 'Running' } 30)) "sc.exe $code, $((Get-Check).State)"
    Test-Step '상태 끝점이 ok다' (Wait-Until { (Get-Health) -eq 'ok' } 30) (Get-Health)
    $first = (Get-Check).ProcessId
    if (-not $first) { throw '서비스가 돌고 있지 않아 더 볼 수 없다.' }
    $owner = Invoke-CimMethod -InputObject (Get-CimInstance Win32_Process -Filter "ProcessId=$first") -MethodName GetOwnerSid
    Test-Step '프로세스가 LocalService로 돈다' ($owner.Sid -eq 'S-1-5-19') $owner.Sid
    foreach ($port in $ports) {
        $code = Invoke-Exe $exe @('--bench', "127.0.0.1:$port", '--requests', '20')
        Test-Step "PLC 포트 ${port}이 읽기에 답한다" ($code -eq 0) "종료 코드 $code"
    }
    $log = Read-ServiceLog
    Test-Step '기록 폴더에 쓴다' ($log -match '받는 중') "service-날짜.log $($log.Length)자"

    Write-Host "`n== 4. 강제 종료" -ForegroundColor Yellow
    Stop-Process -Id $first -Force
    $back = Wait-Until { $now = Get-Check; $now.State -eq 'Running' -and $now.ProcessId -and $now.ProcessId -ne $first } 40
    Test-Step '다시 뜬다' $back "pid $first -> $((Get-Check).ProcessId)"
    Test-Step '다시 뜬 뒤에도 상태 끝점이 ok다' (Wait-Until { (Get-Health) -eq 'ok' } 30) (Get-Health)

    Write-Host "`n== 5. 중지와 제거" -ForegroundColor Yellow
    $code = Invoke-Exe 'sc.exe' @('stop', $ServiceName)
    Test-Step '멈춘다' ($code -eq 0 -and (Wait-Until { (Get-Check).State -eq 'Stopped' } 70)) "sc.exe $code, $((Get-Check).State)"
    Test-Step '멈춘 것을 기록에 남긴다' ((Read-ServiceLog).TrimEnd() -match '멈춤\.$')
    $code = Invoke-Exe 'sc.exe' @('start', $ServiceName)
    Test-Step '다시 시작한다' ($code -eq 0 -and (Wait-Until { (Get-Health) -eq 'ok' } 30)) (Get-Health)
    $last = (Get-Check).ProcessId
    $code = Invoke-Exe $exe @('--uninstall-service', '--service-name', $ServiceName)
    Test-Step '도는 중에 제거한다' ($code -eq 0) "종료 코드 $code"
    Test-Step '서비스가 남지 않는다' (Wait-Until { -not (Get-Check) } 70)
    Test-Step '프로세스가 남지 않는다' ($last -and (Wait-Until { -not (Get-Process -Id $last -ErrorAction SilentlyContinue) } 70)) "pid $last"
}
finally {
    $ErrorActionPreference = 'Continue'
    Write-Host "`n== 정리" -ForegroundColor Yellow
    if (Get-Check) {
        & sc.exe stop $ServiceName | Out-Null
        Wait-Until { (Get-Check).State -eq 'Stopped' } 70 | Out-Null
        & sc.exe delete $ServiceName | Out-Null
        Write-Host '남은 서비스를 지웠다.'
    }
    Get-CimInstance Win32_Process -Filter "Name='NexaEmulator.Console.exe'" | Where-Object { $_.ExecutablePath -eq $exe } | ForEach-Object {
        Stop-Process -Id $_.ProcessId -Force
        Write-Host "남은 프로세스 $($_.ProcessId)를 끝냈다."
    }
    $log = Read-ServiceLog
    if ($log) { Write-Host '-- service-날짜.log'; Write-Host $log }
    # .NET 서비스가 시작을 적으며 만든 이벤트 원본. 서비스를 지워도 남는다.
    $source = "HKLM:\SYSTEM\CurrentControlSet\Services\EventLog\Application\$ServiceName"
    if (Test-Path $source) { Remove-Item $source -Recurse }
    # 방금 끝난 프로세스가 파일을 놓을 때까지 몇 번 해 본다.
    Wait-Until { Remove-Item $Root -Recurse -Force -ErrorAction SilentlyContinue; -not (Test-Path $Root) } 15 | Out-Null
    if (Test-Path $Root) { Write-Warning "${Root}를 다 지우지 못했다. 직접 지운다." }
    [Console]::OutputEncoding = $encoding
}

if ($script:failures -gt 0) { throw "서비스 시험에서 $($script:failures)개가 실패했다." }
Write-Host "`n서비스 시험을 모두 통과했다." -ForegroundColor Green

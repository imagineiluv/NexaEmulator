<#
.SYNOPSIS
  SECS 시뮬레이터 창 둘(장비, 호스트)을 띄워 서로 붙인다. 화면을 손으로 시험할 때 쓴다.

.DESCRIPTION
  NexaSimulator.exe를 두 번 띄운다.
    장비   --profile equipment : Passive, 127.0.0.1:<포트>를 열고 기다린다
    호스트 --profile host      : Active, 같은 포트에 붙는다
  두 창은 같은 SMD를 열고 뜨자마자 연결을 시작한다. 한 창에서 메시지를 골라 보내면 다른 창이 SMD의 응답으로 답한다.
  창 배치와 연결 설정은 프로필마다 따로 기억한다(%LOCALAPPDATA%\NexaSimulator\layout-equipment.txt, layout-host.txt).
  평소에 혼자 띄운 창의 설정(layout.txt)은 건드리지 않는다.

.EXAMPLE
  .\tools\Start-SecsPair.ps1                              # 예제 SMD, 포트 5000
  .\tools\Start-SecsPair.ps1 -Smd C:\work\equipment.smd -Port 5010
  .\tools\Start-SecsPair.ps1 -NoConnect                   # 창만 띄우고 연결은 손으로 한다
#>
param(
    # NexaSimulator.exe. 없으면 .\dist, 그다음 src\NexaSimulator.Desktop\bin\Release에서 찾는다.
    [string]$Exe,
    # 두 창이 열 SMD. 없으면 프로그램 옆 예제(samples\secs\example.smd).
    [string]$Smd,
    [ValidateRange(1, 65535)][int]$Port = 5000,
    [ValidateRange(0, 32767)][int]$DeviceId = 0,
    # 연결을 시작하지 않고 창만 띄운다.
    [switch]$NoConnect
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

if (-not $Exe) {
    $Exe = @(
        (Join-Path $root 'dist\NexaSimulator.exe'),
        (Join-Path $root 'src\NexaSimulator.Desktop\bin\Release\NexaSimulator.exe')
    ) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $Exe) { throw 'NexaSimulator.exe를 찾지 못했다. 먼저 .\build.ps1로 빌드하거나 -Exe <경로>를 준다.' }
}
$Exe = (Resolve-Path -LiteralPath $Exe).Path

if (-not $Smd) { $Smd = Join-Path (Split-Path $Exe -Parent) 'samples\secs\example.smd' }
if (-not (Test-Path -LiteralPath $Smd)) { throw "SMD 파일이 없다: $Smd" }
$Smd = (Resolve-Path -LiteralPath $Smd).Path

# 다른 프로그램이 포트를 쓰고 있으면 장비 창이 열지 못한다. 띄우기 전에 알린다.
$busy = [System.Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | Where-Object { $_.Port -eq $Port }
if ($busy) { throw "포트 $Port 를 이미 다른 프로그램이 열고 있다. -Port로 다른 포트를 준다." }

function Start-Window([string]$Profile, [string]$Role, [string]$Mode) {
    $arguments = @("`"$Smd`"", '--profile', $Profile, '--role', $Role, '--mode', $Mode, '--address', '127.0.0.1', '--port', $Port, '--device', $DeviceId)
    if (-not $NoConnect) { $arguments += '--connect' }
    $process = Start-Process -FilePath $Exe -ArgumentList $arguments -WorkingDirectory (Split-Path $Exe -Parent) -PassThru
    Write-Host ("{0,-9} pid {1}  {2} 127.0.0.1:{3}" -f $Profile, $process.Id, $Mode, $Port)
}

Write-Host "NexaSimulator: $Exe"
Write-Host "SMD:           $Smd"
# 장비(Passive)가 포트를 먼저 열게 한다. 호스트가 먼저 떠도 T5 뒤에 다시 붙지만 그만큼 기다린다.
Start-Window 'equipment' 'equipment' 'passive'
Start-Sleep -Milliseconds 800
Start-Window 'host' 'host' 'active'
Write-Host ''
Write-Host '두 창이 "연결됨"이 되면 한 창에서 메시지를 골라 "보내기"를 누른다. 끝내려면 두 창을 닫는다.'

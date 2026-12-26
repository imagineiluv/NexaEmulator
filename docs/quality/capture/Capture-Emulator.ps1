<#
.SYNOPSIS
  PLC 에뮬레이터(NexaEmulator) 화면을 정해 둔 상태마다 PNG로 찍는다. 화면 품질 채점용이다.

.DESCRIPTION
  빌드한 NexaEmulator.exe를 이 PowerShell 안에 올려 메인 창을 화면 밖에 띄우고, 창 안쪽을 그림으로 쓴다.
  자료는 레포의 시나리오 예제(samples\scenario, 지어낸 것)만 쓴다. 임시 폴더에 복사해 띄우므로 레포와 사용자 기록 폴더에 남기지 않는다.
  띄우는 동안 사용자 폴더의 last-settings.txt를 잠깐 바꿔 쓰고 끝나면 되돌린다(메인 창이 마지막 설정을 스스로 띄우지 않게).
  창을 닫지 않고 끝내므로 창 배치(layout.txt)와 테마(theme.txt)는 고치지 않는다.

  찍는 상태: 자료 없음, 정상(워크플로우, 진행, 태그, 통신), 통신 이상 흉내, 연결 끊김, 설정 편집 창, 조회 실패, 알람(포트를 열지 못함).

.EXAMPLE
  .\Capture-Emulator.ps1 -Out ..\round-0                              # 1280x800, 밝은 화면
  .\Capture-Emulator.ps1 -Out ..\round-0 -Theme Dark -Width 1920 -Height 1080
  .\Capture-Emulator.ps1 -Out ..\round-0 -Scale 1.5 -Width 1920 -Height 1080 -Only workflow,comm
#>
param(
    [Parameter(Mandatory = $true)][string]$Out,
    [ValidateSet('Light', 'Dark')][string]$Theme = 'Light',
    [int]$Width = 1280,
    [int]$Height = 800,
    # 화면 배율(1, 1.5, 2). 창 크기는 화면 크기 ÷ 배율이 된다.
    [double]$Scale = 1,
    # 이 이름의 상태만 찍는다. 없으면 모두.
    [string[]]$Only,
    # NexaEmulator.exe가 있는 폴더. 없으면 src\NexaEmulator.Desktop\bin\Release.
    [string]$Bin
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
if (-not $Bin) { $Bin = Join-Path $repo 'src\NexaEmulator.Desktop\bin\Release' }
$Out = (New-Item -ItemType Directory -Force $Out).FullName
. (Join-Path $PSScriptRoot 'Capture-Common.ps1')

$suffix = "{0}x{1}-{2}" -f $Width, $Height, $Theme.ToLowerInvariant()
if ($Scale -ne 1) { $suffix += "-{0}pct" -f [int]($Scale * 100) }
function Shot([string]$Name, $Window = $script:w) {
    if ($Only -and $Only -notcontains $Name) { return }
    Save-Shot $Window (Join-Path $Out "emulator-$Name-$suffix.png") $Width $Height $Scale
}
function Want([string]$Name) { return -not $Only -or $Only -contains $Name }

# 메인 창은 뜨면서 마지막에 띄운 설정을 다시 띄운다. 그 파일을 잠깐 비워 빈 화면으로 시작하게 한다.
$lastSettings = Join-Path $env:LOCALAPPDATA 'NexaEmulator\last-settings.txt'
$lastBefore = if (Test-Path $lastSettings) { [System.IO.File]::ReadAllText($lastSettings) } else { $null }
$work = Join-Path $env:TEMP ('nexa-quality-' + [guid]::NewGuid().ToString('N'))
$busy = $null
$writer = $null
try {
    New-Item -ItemType Directory -Force (Split-Path $lastSettings -Parent) | Out-Null
    [System.IO.File]::WriteAllText($lastSettings, 'none')

    # 시나리오 예제를 임시 폴더에 복사하고, 기록 파일도 그 안에 쓰게 한다.
    New-Item -ItemType Directory $work | Out-Null
    Copy-Item (Join-Path $repo 'samples\scenario') (Join-Path $work 'scenario') -Recurse
    $settings = Join-Path $work 'scenario\emulator.yaml'
    Add-Content -Path $settings -Value "`nlogs:`n  folder: logs`n" -Encoding UTF8
    $broken = Join-Path $work 'broken\emulator.yaml'
    New-Item -ItemType Directory (Split-Path $broken -Parent) | Out-Null
    [System.IO.File]::WriteAllText($broken, "devices:`n  - name: MAIN`n    port: not-a-number`n")

    [void](Start-CaptureApp $Bin 'NexaEmulator.exe' $Theme)
    $w = New-Object NexaEmulator.Desktop.MainWindow
    Set-CaptureWindow $w $Width $Height $Scale
    $w.Show()
    Pump 1200
    # 테마 단추가 찍는 테마를 가리키게 한다. 단추를 그냥 누르면 사용자 폴더에 테마를 기억하므로 누른 것으로만 보이게 한다.
    $loading = $w.GetType().GetField('_loading', [System.Reflection.BindingFlags]'Instance, NonPublic')
    $loading.SetValue($w, $true)
    $w.FindName($Theme + 'ThemeButton').IsChecked = $true
    $loading.SetValue($w, $false)
    # 기억해 둔 칸 너비 대신 처음 너비로 찍는다.
    $w.FindName('SideColumn').Width = New-Object System.Windows.GridLength(264)
    $w.FindName('InspectorColumn').Width = New-Object System.Windows.GridLength(320)
    $tabs = $w.FindName('Tabs')
    $notice = $w.FindName('NoticeBar')

    function Restart([string]$Path) { Wait-Task (Invoke-Private $w 'RestartAsync' @($Path)) 30000; Pump 800 }

    # ── 자료 없음: 설정 파일 없이 뜬 화면 ──
    Shot 'empty'

    # ── 정상: 시나리오 예제를 띄움 ──
    Restart $settings
    $notice.Close()
    $devices = $w.FindName('DeviceList')
    $devices.SelectedIndex = 1
    Pump 400
    $w.FindName('WorkflowList').SelectedIndex = 0
    $tabs.SelectedIndex = 0
    Pump 600
    Shot 'workflow'

    # 클라이언트처럼 써서 워크플로우를 돌리고 통신 기록을 만든다(기대 시험 샘플과 같은 순서의 앞부분).
    $hostField = Get-Private $w '_host'
    $main = ($hostField.Devices | Where-Object { $_.Name -eq 'MAIN' }).Device
    $writer = New-Object NexaEmulator.Runtime.ClientWriter($main, $null)
    foreach ($line in @(
            'RECIPE_ID_BLOCK.RECIPE_ID = RCP-A; LOT_NO_BLOCK.LOT_NO = LOT-0001',
            'RESULT_LOT_VALIDATION_BLOCK.RESULT_LOT_VALIDATION = 3')) {
        try { Wait-Task ($writer.WriteAsync($line, [System.Threading.CancellationToken]::None)) 8000 } catch { Write-Output "쓰기 실패: $line — $_" }
        Pump 700
    }
    Pump 1500

    $tabs.SelectedIndex = 1; Pump 500; Shot 'runs'
    $tabs.SelectedIndex = 2; Pump 500; Shot 'tags'
    $tabs.SelectedIndex = 3; Pump 500
    $comm = $w.FindName('CommGrid')
    if ($comm.Items.Count -gt 0) { $comm.SelectedIndex = [Math]::Min(1, $comm.Items.Count - 1) }
    Shot 'comm'

    # ── 통신 이상 흉내 칸을 편 화면 ──
    if (Want 'comm-fault') {
        $toggle = $w.FindName('FaultToggleButton')
        Send-Click $toggle; Pump 400
        Shot 'comm-fault'
        Send-Click $toggle; Pump 200
    }

    # ── 연결 끊김: 클라이언트가 끊은 뒤 ──
    $writer.Dispose(); $writer = $null
    Pump 1500
    Shot 'comm-disconnected'

    # ── 설정 편집 창(따로 뜨는 창). 메인 창의 "설정 편집"이 여는 것과 같은 창을 바로 만든다 ──
    if (Want 'settings-window') {
        $editor = New-Object NexaEmulator.Desktop.SettingsWindow($settings, $null)
        $editor.WindowStartupLocation = 'Manual'; $editor.Left = -8000; $editor.Top = -8000
        $editor.ShowActivated = $false; $editor.ShowInTaskbar = $false
        $editor.Show()
        Pump 800
        Shot 'settings-window' $editor
        $editor.Close()
    }

    # ── 조회 실패: 읽지 못하는 설정 파일 ──
    if (Want 'load-failed') { Restart $broken; Shot 'load-failed'; $notice.Close() }

    # ── 알람: 장치 하나가 포트를 열지 못함 ──
    if (Want 'alarm-port-busy') {
        $busy = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, 5002)
        $busy.Start()
        Restart $settings
        $devices.SelectedIndex = 1
        $tabs.SelectedIndex = 0
        Pump 400
        Shot 'alarm-port-busy'
        $busy.Stop(); $busy = $null
    }

    Wait-Task (Invoke-Private $w 'StopAsync') 20000
}
finally {
    if ($writer) { $writer.Dispose() }
    if ($busy) { $busy.Stop() }
    if ($null -ne $lastBefore) { [System.IO.File]::WriteAllText($lastSettings, $lastBefore) } else { Remove-Item $lastSettings -ErrorAction SilentlyContinue }
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
# 창을 닫지 않고 끝낸다(닫으면 창 배치를 사용자 폴더에 쓴다).
[Environment]::Exit(0)

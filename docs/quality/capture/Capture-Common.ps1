# 화면 캡처 스크립트가 같이 쓰는 함수. Capture-Emulator.ps1과 Capture-Simulator.ps1이 점(.)으로 불러 쓴다.
# 창을 화면 밖에 띄우고 창 안쪽(제목 줄 제외)을 그림으로 그린다. 모니터 크기와 배율에 매이지 않는다.

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Xaml
Add-Type -TypeDefinition @"
using System; using System.IO; using System.Reflection;
public static class NexaResolver {
  public static string Bin;
  public static void Install() { AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
      var path = Path.Combine(Bin, new AssemblyName(e.Name).Name + ".dll");
      return File.Exists(path) ? Assembly.LoadFrom(path) : null; }; }
}
"@

function Start-CaptureApp([string]$Bin, [string]$ExeName, [string]$Theme) {
    [NexaResolver]::Bin = $Bin
    [NexaResolver]::Install()
    $exe = [System.Reflection.Assembly]::LoadFrom((Join-Path $Bin $ExeName))
    Get-ChildItem $Bin -Filter 'Nexa*.dll' | ForEach-Object { [void][System.Reflection.Assembly]::LoadFrom($_.FullName) }
    [System.Windows.Application]::ResourceAssembly = $exe
    $app = New-Object System.Windows.Application
    $app.ShutdownMode = 'OnExplicitShutdown'
    # await 뒤의 일이 이 스레드(화면 스레드)로 돌아오게 한다. 없으면 다른 스레드에서 화면을 건드려 실패한다.
    [System.Threading.SynchronizationContext]::SetSynchronizationContext((New-Object System.Windows.Threading.DispatcherSynchronizationContext))
    # 색 사전을 뒤에 넣으므로 창이 스스로 읽어 오는 사용자 테마보다 이것이 앞선다.
    foreach ($name in @($Theme, 'Controls')) {
        $uri = New-Object System.Uri("/NexaOps.Common.Wpf;component/Themes/$name.xaml", [System.UriKind]::Relative)
        $app.Resources.MergedDictionaries.Add([System.Windows.Application]::LoadComponent($uri))
    }
    return $exe
}

function Pump([int]$Milliseconds) {
    $frame = New-Object System.Windows.Threading.DispatcherFrame
    $timer = New-Object System.Windows.Threading.DispatcherTimer
    $timer.Interval = [TimeSpan]::FromMilliseconds($Milliseconds)
    $timer.add_Tick({ $frame.Continue = $false; $timer.Stop() }.GetNewClosure())
    $timer.Start()
    [System.Windows.Threading.Dispatcher]::PushFrame($frame)
}

function Wait-Task($Task, [int]$LimitMs = 20000) {
    $left = $LimitMs
    while (-not $Task.IsCompleted -and $left -gt 0) { Pump 100; $left -= 100 }
    if (-not $Task.IsCompleted) { throw '기다리던 일이 끝나지 않았다.' }
    if ($Task.IsFaulted) { throw $Task.Exception.GetBaseException() }
}

function Wait-Until([scriptblock]$Condition, [int]$LimitMs = 15000) {
    $left = $LimitMs
    while (-not (& $Condition) -and $left -gt 0) { Pump 100; $left -= 100 }
    return [bool](& $Condition)
}

function Invoke-Private($Target, [string]$Name, [object[]]$Arguments = @()) {
    $flags = [System.Reflection.BindingFlags]'Instance, NonPublic, Public'
    $method = $Target.GetType().GetMethod($Name, $flags)
    if (-not $method) { throw "$Name 을 찾지 못했다." }
    return $method.Invoke($Target, $Arguments)
}

function Get-Private($Target, [string]$Name) {
    $flags = [System.Reflection.BindingFlags]'Instance, NonPublic, Public'
    return $Target.GetType().GetField($Name, $flags).GetValue($Target)
}

function Send-Click($Element) {
    $Element.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Primitives.ButtonBase]::ClickEvent)))
}

# 창을 화면 밖에 둔다. 크기는 "화면 크기 ÷ 배율"이다(1920x1080 화면의 150%면 1280x720).
function Set-CaptureWindow($Window, [int]$Width, [int]$Height, [double]$Scale) {
    $Window.WindowStartupLocation = 'Manual'
    $Window.Left = -8000; $Window.Top = -8000
    $Window.ShowActivated = $false; $Window.ShowInTaskbar = $false
    $Window.Width = $Width / $Scale
    $Window.Height = $Height / $Scale
}

# 창 안쪽을 PNG로 쓴다. 창이 화면보다 커야만 열리는 크기(MinWidth)면 화면에 보이는 만큼만 그린다.
function Save-Shot($Window, [string]$Path, [int]$Width, [int]$Height, [double]$Scale) {
    Pump 350
    $root = $Window.Content
    $pixelWidth = [int][Math]::Min([Math]::Ceiling($root.ActualWidth * $Scale), $Width)
    $pixelHeight = [int][Math]::Min([Math]::Ceiling($root.ActualHeight * $Scale), $Height)
    $dpi = 96 * $Scale
    $bitmap = New-Object System.Windows.Media.Imaging.RenderTargetBitmap($pixelWidth, $pixelHeight, $dpi, $dpi, [System.Windows.Media.PixelFormats]::Pbgra32)
    $visual = New-Object System.Windows.Media.DrawingVisual
    $context = $visual.RenderOpen()
    $area = New-Object System.Windows.Rect(0, 0, $root.ActualWidth, $root.ActualHeight)
    $context.DrawRectangle($Window.Background, $null, $area)
    $context.DrawRectangle((New-Object System.Windows.Media.VisualBrush($root)), $null, $area)
    $context.Close()
    $bitmap.Render($visual)
    $encoder = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [System.IO.File]::Create($Path)
    try { $encoder.Save($stream) } finally { $stream.Dispose() }
    $cut = if ($root.ActualWidth * $Scale -gt $Width + 1 -or $root.ActualHeight * $Scale -gt $Height + 1) { ' (화면 밖으로 넘친 부분은 잘렸다)' } else { '' }
    Write-Output ("{0}  {1}x{2}px{3}" -f (Split-Path $Path -Leaf), $pixelWidth, $pixelHeight, $cut)
}

function Get-FreePort {
    $listener = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, 0)
    $listener.Start(); $port = $listener.LocalEndpoint.Port; $listener.Stop()
    return $port
}

<#
.SYNOPSIS
  NexaEmulator(PLC 에뮬레이터)와 NexaSimulator(SECS 시뮬레이터)를 복원·빌드·테스트하고 .\dist에 실행 파일을 모은다.

.DESCRIPTION
  .NET Framework 4.8 프로그램이다. Windows 10(1903 이상)·11에는 이미 있으므로 .\dist를 복사해 NexaEmulator.exe나 NexaSimulator.exe를 실행하면 된다.
  두 제품은 프로젝트와 실행 파일이 따로이고, 같이 쓰는 DLL(NexaOps.Common, NuGet 패키지)은 .\dist에 한 벌만 둔다.

  빌드에는 Visual Studio 2019 16.8 이상(또는 2022, Build Tools)의 MSBuild와 .NET Framework 4.8 Targeting Pack이 필요하다.
  프로젝트는 classic csproj라 .NET SDK는 필요 없다. NuGet 패키지는 사내 미러에서 받는다(README의 목록).
  NexaLogic·NexaFramework·NexaGEM DLL은 lib\에 들어 있어 따로 받지 않는다.

.EXAMPLE
  .\build.ps1                  # 복원, 빌드, 테스트, .\dist로 복사
  .\build.ps1 -SkipTests
  .\build.ps1 -TestFilter TagTests
  .\build.ps1 -Vs2019Check     # Visual Studio 2019 컴파일러(Roslyn 3.11)로 빌드해 C# 10 이상 문법을 잡는다
  .\build.ps1 -NoAudit         # 취약점 데이터가 없는 미러에서 NU1900 경고를 끈다
  .\build.ps1 -Locked          # packages.lock.json과 다른 패키지 버전을 받지 않는다(CI)
#>
param(
    [string]$Configuration = 'Release',
    [string]$Output = 'dist',
    [switch]$SkipTests,
    # 전체 이름(네임스페이스.클래스.메서드)에 이 글자가 든 테스트만 돌린다.
    [string]$TestFilter,
    [switch]$Vs2019Check,
    [switch]$NoAudit,
    [switch]$Locked,
    # 쓸 MSBuild.exe. 없으면 vswhere로 MSBuild가 있는 가장 새 Visual Studio를 찾는다.
    [string]$MSBuild
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'

function Find-VsFile([string]$Pattern, [string]$Requires) {
    if (-not (Test-Path $vswhere)) { return $null }
    foreach ($scope in @('-latest', '-all')) {
        $vsArgs = @($scope, '-prerelease', '-products', '*')
        if ($Requires) { $vsArgs += @('-requires', $Requires) }
        $found = & $vswhere @vsArgs -find $Pattern 2>$null | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
        if ($found) { return $found }
    }
    return $null
}

function Invoke-Tool([string]$Exe, [string[]]$ToolArgs) {
    Write-Host "> $(Split-Path $Exe -Leaf) $($ToolArgs -join ' ')" -ForegroundColor Cyan
    & $Exe @ToolArgs
    if ($LASTEXITCODE -ne 0) { throw "$(Split-Path $Exe -Leaf) failed with exit code $LASTEXITCODE" }
}

if (-not $MSBuild) { $MSBuild = Find-VsFile 'MSBuild\**\Bin\MSBuild.exe' 'Microsoft.Component.MSBuild' }
if (-not $MSBuild) {
    $onPath = Get-Command MSBuild.exe -ErrorAction SilentlyContinue
    if ($onPath) { $MSBuild = $onPath.Source }
}
if (-not $MSBuild) {
    throw ("MSBuild.exe를 찾지 못했다. Visual Studio 2019 16.8 이상(또는 2022)의 '.NET 데스크톱 개발' 워크로드나 " +
        "Build Tools for Visual Studio를 설치하거나 -MSBuild <MSBuild.exe 경로>를 준다.")
}
Write-Host "MSBuild: $MSBuild"

$common = @('-nologo', '-verbosity:minimal', "-p:Configuration=$Configuration")
if ($NoAudit) { $common += '-p:NuGetAudit=false' }
if ($Locked) { $common += '-p:RestoreLockedMode=true' }
# VS 2019 컴파일러는 Microsoft.Net.Compilers.Toolset 3.11.0 패키지에서 온다(NuGet 원본에 있어야 한다).
if ($Vs2019Check) { $common += '-p:Vs2019Compiler=true' }

Invoke-Tool $MSBuild (@('NexaOps.Simulator.sln', '-t:Restore') + $common)
# Rebuild: 모든 파일을 다시 컴파일해야 -Vs2019Check가 전부를 검사한다.
Invoke-Tool $MSBuild (@('NexaOps.Simulator.sln', '-t:Rebuild', '-maxCpuCount') + $common)

if (-not $SkipTests) {
    # 제품마다 시험 DLL이 따로다. 하나씩 돌린다(둘 다 화면 시험이 있어 한 프로세스에 같이 올리지 않는다).
    $testDlls = @(
        "tests\NexaEmulator.Tests\bin\$Configuration\NexaEmulator.Tests.dll",
        "tests\NexaSimulator.Tests\bin\$Configuration\NexaSimulator.Tests.dll"
    )
    $vstest = Find-VsFile 'Common7\IDE\Extensions\TestPlatform\vstest.console.exe'
    foreach ($testDll in $testDlls) {
        if ($vstest) {
            $vstestArgs = @($testDll, '/logger:console;verbosity=minimal')
            if ($TestFilter) { $vstestArgs += "/TestCaseFilter:FullyQualifiedName~$TestFilter" }
            Invoke-Tool $vstest $vstestArgs
        } elseif (Get-Command dotnet -ErrorAction SilentlyContinue) {
            $dotnetArgs = @('test', $testDll, '--nologo')
            if ($TestFilter) { $dotnetArgs += @('--filter', "FullyQualifiedName~$TestFilter") }
            Invoke-Tool 'dotnet' $dotnetArgs
        } else {
            throw "vstest.console.exe가 없다(Visual Studio '테스트 도구 핵심 기능'). 설치하거나 -SkipTests를 쓴다."
        }
    }
}

# 프로그램(화면 exe, 창 없는 Console.exe), 그 설정 파일, 함께 쓰는 DLL, 예제.
if (Test-Path $Output) { Remove-Item $Output -Recurse -Force }
New-Item -ItemType Directory -Force $Output | Out-Null
foreach ($product in @('NexaEmulator', 'NexaSimulator')) {
    $files = @(Get-ChildItem "src\$product.Desktop\bin\$Configuration" -File | Where-Object {
        $_.Extension -in @('.exe', '.dll', '.config') -or ($_.Extension -eq '.pdb' -and $_.BaseName -match '^NexaLogic\.')
    })
    # 콘솔 모드는 같은 DLL을 쓰므로 실행 파일과 그 설정 파일(바인딩 리디렉션)만 더한다.
    $files += @(Get-ChildItem "src\$product.Console\bin\$Configuration" -File -Filter "$product.Console.exe*")
    foreach ($file in $files) {
        $target = Join-Path $Output $file.Name
        # 두 제품이 같은 이름의 DLL을 다른 내용으로 쓰면 한 폴더에 둘 수 없다(한쪽의 바인딩 리디렉션이 틀어진다).
        if ((Test-Path $target) -and (Get-FileHash $target).Hash -ne (Get-FileHash $file.FullName).Hash) {
            throw "$($file.Name)이 NexaEmulator와 $product에서 서로 다르다. 두 제품의 패키지 버전을 맞춘다."
        }
        Copy-Item $file.FullName $target -Force
    }
    Copy-Item "src\$product.Desktop\bin\$Configuration\samples" $Output -Recurse -Force
}

Write-Host ''
Write-Host "완료: $((Resolve-Path $Output).Path)" -ForegroundColor Green
Write-Host '  그 폴더를 대상 PC(Windows 10/11)에 복사해 실행한다. 설치할 것은 없다.'
Write-Host '  PLC 에뮬레이터: NexaEmulator.exe (설정 파일은 실행할 때 고르거나 인자로 준다. 예: NexaEmulator.exe samples\emulator.yaml)'
Write-Host '                  창 없이: NexaEmulator.Console.exe samples\emulator.yaml (Ctrl+C로 끝낸다)'
Write-Host '  SECS 시뮬레이터: NexaSimulator.exe (SMD를 인자로 줄 수 있다. 예: NexaSimulator.exe samples\secs\example.smd)'
Write-Host '                  창 없이: NexaSimulator.Console.exe samples\secs\simulator.yaml (Ctrl+C로 끝낸다)'

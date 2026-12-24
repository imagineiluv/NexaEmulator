# Make-AppIcon.ps1 — 앱 아이콘 원본(SVG)으로 .ico를 다시 만든다.
# 사용: powershell -NoProfile -ExecutionPolicy Bypass -File tools\Make-AppIcon.ps1 [-Name NexaSimulator]
#
# -Name은 제품 이름이다(NexaEmulator 또는 NexaSimulator). src\<이름>.Desktop\Assets의 그림으로 그 폴더의 <이름>.ico를 만든다.
# 16·20·24px은 Assets\<이름>-16.svg, 32·40·48·64·256px은 Assets\<이름>.svg로 그린다.
# 20·24·40·64px이 없으면 Windows가 다른 크기를 늘리거나 줄여 써서 흐려진다(24px은 Windows 11 작업 표시줄, 나머지는 화면 배율 125%·150%·200%).
# 그리기는 Microsoft Edge(헤드리스)에 맡기고, 크기마다 따로 그려서 줄이지 않는다.
# 64px까지는 32비트 BMP, 256px은 PNG로 담는다(Windows 아이콘의 보통 방식).
param(
  [ValidateSet("NexaEmulator", "NexaSimulator")][string]$Name = "NexaEmulator",
  [string]$EdgePath = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe")
$ErrorActionPreference = "Stop"

$assets = Join-Path $PSScriptRoot "..\src\$Name.Desktop\Assets" | Resolve-Path | Select-Object -ExpandProperty Path
if (-not (Test-Path -LiteralPath $EdgePath)) { throw "Edge를 찾지 못했다: $EdgePath (-EdgePath로 지정)" }

Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

public static class IconPacker
{
    // 왼쪽 위 size x size만 잘라 PNG 바이트로 돌려준다.
    public static byte[] Crop(string path, int size)
    {
        using (var source = new Bitmap(path))
        using (var target = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        {
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                    target.SetPixel(x, y, source.GetPixel(x, y));
            using (var stream = new MemoryStream())
            {
                target.Save(stream, ImageFormat.Png);
                return stream.ToArray();
            }
        }
    }

    // PNG를 아이콘용 32비트 DIB(아래에서 위로, 높이 두 배, AND 마스크 0)로 바꾼다.
    static byte[] ToDib(byte[] png, int size)
    {
        using (var bitmap = new Bitmap(new MemoryStream(png)))
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream))
        {
            var maskStride = ((size + 31) / 32) * 4;
            writer.Write(40); writer.Write(size); writer.Write(size * 2);
            writer.Write((short)1); writer.Write((short)32); writer.Write(0);
            writer.Write(size * size * 4 + maskStride * size);
            writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0);
            for (var y = size - 1; y >= 0; y--)
                for (var x = 0; x < size; x++)
                {
                    var c = bitmap.GetPixel(x, y);
                    writer.Write(c.B); writer.Write(c.G); writer.Write(c.R); writer.Write(c.A);
                }
            writer.Write(new byte[maskStride * size]);
            return stream.ToArray();
        }
    }

    public static void Write(string path, int[] sizes, byte[][] pngs)
    {
        var images = new List<byte[]>();
        for (var i = 0; i < sizes.Length; i++)
            images.Add(sizes[i] >= 256 ? pngs[i] : ToDib(pngs[i], sizes[i]));

        using (var stream = File.Create(path))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write((short)0); writer.Write((short)1); writer.Write((short)sizes.Length);
            var offset = 6 + 16 * sizes.Length;
            for (var i = 0; i < sizes.Length; i++)
            {
                var edge = sizes[i] >= 256 ? (byte)0 : (byte)sizes[i];
                writer.Write(edge); writer.Write(edge); writer.Write((byte)0); writer.Write((byte)0);
                writer.Write((short)1); writer.Write((short)32);
                writer.Write(images[i].Length); writer.Write(offset);
                offset += images[i].Length;
            }
            foreach (var image in images) writer.Write(image);
        }
    }
}
"@

$work = Join-Path ([System.IO.Path]::GetTempPath()) ("nexa-icon-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $work | Out-Null
try {
  $sizes = @(16, 20, 24, 32, 40, 48, 64, 256)
  $pngs = @()
  foreach ($size in $sizes) {
    $svg = if ($size -le 24) { "$Name-16.svg" } else { "$Name.svg" }
    $svgUri = ([Uri](Join-Path $assets $svg)).AbsoluteUri
    $html = Join-Path $work "icon-$size.html"
    $shot = Join-Path $work "icon-$size.png"
    [System.IO.File]::WriteAllText($html, "<!DOCTYPE html><html><body style=`"margin:0;background:transparent`"><img src=`"$svgUri`" width=`"$size`" height=`"$size`" style=`"display:block`"></body></html>")
    $arguments = @("--headless=new", "--disable-gpu", "--hide-scrollbars", "--force-device-scale-factor=1",
      "--default-background-color=00000000", "--window-size=320,320", "--user-data-dir=`"$work\edge`"",
      "--screenshot=`"$shot`"", ([Uri]$html).AbsoluteUri)
    $process = Start-Process -FilePath $EdgePath -ArgumentList $arguments -PassThru -WindowStyle Hidden
    if (-not $process.WaitForExit(60000)) { $process.Kill(); throw "Edge가 $size px 그림을 60초 안에 끝내지 못했다" }
    if (-not (Test-Path -LiteralPath $shot)) { throw "Edge가 $size px 그림을 만들지 못했다" }
    $pngs += ,([IconPacker]::Crop($shot, $size))
  }

  $ico = Join-Path $assets "$Name.ico"
  [IconPacker]::Write($ico, [int[]]$sizes, [byte[][]]$pngs)
  Write-Output ("OK " + $ico + " (" + ($sizes -join ", ") + " px)")
} finally {
  Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}

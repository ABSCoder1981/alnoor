<#
  Makes the ALNoor app icons and in-app logo (Android + web) from docs/brand/alnoor-icon-source.png (owner image, 2026-12-10).
  Usage (Windows PowerShell): powershell -ExecutionPolicy Bypass -File scripts\make-icons.ps1
#>
param([string]$Repo = (Split-Path $PSScriptRoot -Parent), [string]$Source = (Join-Path (Split-Path $PSScriptRoot -Parent) "docs\brand\alnoor-icon-source.png"))
$ErrorActionPreference = 'Stop'
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
public static class IconTool {
    // Near-white pixels connected to the border become transparent (the white outside the rounded frame).
    public static Bitmap ClearOuterWhite(Bitmap src) {
        int w = src.Width, h = src.Height;
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.DrawImage(src, 0, 0, w, h);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        var px = new byte[w * h * 4];
        Marshal.Copy(data.Scan0, px, 0, px.Length);
        var seen = new bool[w * h];
        var q = new Queue<int>();
        for (int x = 0; x < w; x++) { q.Enqueue(x); q.Enqueue((h - 1) * w + x); }
        for (int y = 0; y < h; y++) { q.Enqueue(y * w); q.Enqueue(y * w + w - 1); }
        while (q.Count > 0) {
            int i = q.Dequeue();
            if (seen[i]) continue;
            seen[i] = true;
            int b = px[i * 4], gg = px[i * 4 + 1], r = px[i * 4 + 2];
            int min = Math.Min(r, Math.Min(gg, b));
            if (min < 215) continue;                        // reached the frame
            px[i * 4 + 3] = (byte)(min >= 240 ? 0 : (int)((240 - min) * 255 / 25)); // soft edge
            int x = i % w, y = i / w;
            if (x > 0) q.Enqueue(i - 1); if (x < w - 1) q.Enqueue(i + 1);
            if (y > 0) q.Enqueue(i - w); if (y < h - 1) q.Enqueue(i + w);
        }
        Marshal.Copy(px, 0, data.Scan0, px.Length);
        bmp.UnlockBits(data);
        return bmp;
    }
    // Draws src scaled to (size*scale) centred on a size x size canvas, optional background colour.
    public static void Save(Bitmap src, int size, double scale, Color? bg, string path) {
        using (var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(bmp)) {
            g.Clear(bg ?? Color.Transparent);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            int d = (int)Math.Round(size * scale), o = (size - d) / 2;
            using (var ia = new ImageAttributes()) {
                ia.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(src, new Rectangle(o, o, d, d), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
            }
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            bmp.Save(path, ImageFormat.Png);
        }
    }
}
"@
$src = [System.Drawing.Bitmap]::FromFile($Source)
$clean = [IconTool]::ClearOuterWhite($src)
$res = Join-Path $Repo 'android\app\src\main\res'
# Android adaptive icon: 108 dp layers; the launcher mask shows the centre 72 dp. The picture fills 92 dp so the
# title, book and lantern stay inside the visible area; the dark green background fills the rest.
$densities = @{ 'mdpi' = 1.0; 'hdpi' = 1.5; 'xhdpi' = 2.0; 'xxhdpi' = 3.0; 'xxxhdpi' = 4.0 }
foreach ($k in $densities.Keys) {
    $f = $densities[$k]
    [IconTool]::Save($clean, [int](108 * $f), 92.0 / 108, $null, "$res\mipmap-$k\ic_launcher_foreground.png")
    # Legacy square icon (48 dp) for launchers that ignore adaptive icons.
    [IconTool]::Save($clean, [int](48 * $f), 1.0, $null, "$res\mipmap-$k\ic_launcher.png")
}
# Web: favicon, home-screen icon and Apple touch icon.
$pub = Join-Path $Repo 'web\public'
[IconTool]::Save($clean, 32, 1.0, $null, "$pub\favicon-32.png")
[IconTool]::Save($clean, 180, 1.0, $null, "$pub\apple-touch-icon.png")
[IconTool]::Save($clean, 192, 1.0, $null, "$pub\icon-192.png")
# In-app logo (sign-in screen and headers) for the web app and the Android app.
[IconTool]::Save($clean, 320, 1.0, $null, "$pub\logo.png")
[IconTool]::Save($clean, 480, 1.0, $null, (Join-Path $res "drawable-nodpi\alnoor_logo.png"))

"done"

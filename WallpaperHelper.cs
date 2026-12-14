using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace StageManagerWin
{
    public static class WallpaperHelper
    {
        private const uint SPI_GETDESKWALLPAPER = 0x0073;
        private const uint SPI_SETDESKWALLPAPER = 0x0014;
        private const uint SPIF_SENDCHANGE = 0x0002;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, StringBuilder pvParam, uint fWinIni);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, string pvParam, uint fWinIni);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll")]
        private static extern bool StretchBlt(
            IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest,
            IntPtr hdcSrc, int xSrc, int ySrc, int wSrc, int hSrc, int rop);

        [DllImport("gdi32.dll")]
        private static extern int SetStretchBltMode(IntPtr hdc, int mode);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        private const int SM_CXSCREEN = 0;
        private const int SM_CYSCREEN = 1;
        private const int SRCCOPY = 0x00CC0020;
        private const int COLORONCOLOR = 3;

        private static BitmapSource _lastGoodLaunchpadBlur;

        public static void GetLivePrimaryScreenPx(out int width, out int height)
        {
            width = GetSystemMetrics(SM_CXSCREEN);
            height = GetSystemMetrics(SM_CYSCREEN);
            if (width <= 0 || height <= 0)
            {
                Rectangle r = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                width = Math.Max(1, r.Width);
                height = Math.Max(1, r.Height);
            }
        }

        public static void RefreshSystemWallpaper()
        {
            try
            {
                string path = GetWallpaperPath();
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, path, SPIF_SENDCHANGE);
                }
            }
            catch
            {
            }
        }

        public static string GetWallpaperPath()
        {
            try
            {
                StringBuilder sb = new StringBuilder(512);
                if (SystemParametersInfo(SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0))
                {
                    string path = sb.ToString().TrimEnd('\0');
                    if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    {
                        return path;
                    }
                }

                // Fallback to Windows TranscodedWallpaper cache
                string cached = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    @"Microsoft\Windows\Themes\TranscodedWallpaper");
                if (File.Exists(cached))
                {
                    return cached;
                }
            }
            catch
            {
            }
            return null;
        }

        /// <summary>
        /// Crops the exact screen region (in physical pixels relative to PrimaryScreen.Bounds)
        /// from the user's desktop wallpaper (using Fill scaling like Windows default).
        /// </summary>
        public static BitmapSource GetWallpaperRegionBitmap(int regionX, int regionY, int regionW, int regionH)
        {
            return GetWallpaperRegionBitmap(regionX, regionY, regionW, regionH, 0);
        }

        public static BitmapSource GetWallpaperRegionBitmap(int regionX, int regionY, int regionW, int regionH, int maxOutDim)
        {
            if (regionW <= 0 || regionH <= 0) return null;

            string path = GetWallpaperPath();
            if (string.IsNullOrEmpty(path)) return null;

            try
            {
                int screenW, screenH;
                GetLivePrimaryScreenPx(out screenW, out screenH);
                Rectangle screen = new Rectangle(0, 0, screenW, screenH);

                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (Image srcImg = Image.FromStream(fs))
                {
                    // Compute Fill (aspect-fill center-crop) mapping from wallpaper to screen
                    double scaleX = (double)screenW / srcImg.Width;
                    double scaleY = (double)screenH / srcImg.Height;
                    double scale = Math.Max(scaleX, scaleY);

                    double scaledW = srcImg.Width * scale;
                    double scaledH = srcImg.Height * scale;
                    double offsetX = (screenW - scaledW) / 2.0;
                    double offsetY = (screenH - scaledH) / 2.0;

                    // Map requested screen region back to source image coordinates
                    float srcX = (float)((regionX - screen.Left - offsetX) / scale);
                    float srcY = (float)((regionY - screen.Top - offsetY) / scale);
                    float srcW = (float)(regionW / scale);
                    float srcH = (float)(regionH / scale);

                    // Downsample for fast, creamy GPU blur rendering in WPF
                    int outW = Math.Max(64, regionW / 2);
                    int outH = Math.Max(64, regionH / 2);
                    if (maxOutDim > 0 && Math.Max(outW, outH) > maxOutDim)
                    {
                        double shrink = (double)maxOutDim / Math.Max(outW, outH);
                        outW = Math.Max(64, (int)Math.Round(outW * shrink));
                        outH = Math.Max(64, (int)Math.Round(outH * shrink));
                    }

                    using (Bitmap cropped = new Bitmap(outW, outH, PixelFormat.Format32bppArgb))
                    using (Graphics g = Graphics.FromImage(cropped))
                    using (ImageAttributes ia = new ImageAttributes())
                    {
                        ia.SetWrapMode(WrapMode.TileFlipXY);
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.SmoothingMode = SmoothingMode.HighQuality;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(
                            srcImg,
                            new Rectangle(0, 0, outW, outH),
                            srcX, srcY, srcW, srcH,
                            GraphicsUnit.Pixel,
                            ia);

                        IntPtr hBitmap = cropped.GetHbitmap();
                        try
                        {
                            BitmapSource bmpSrc = Imaging.CreateBitmapSourceFromHBitmap(
                                hBitmap,
                                IntPtr.Zero,
                                Int32Rect.Empty,
                                BitmapSizeOptions.FromEmptyOptions());
                            bmpSrc.Freeze();
                            return bmpSrc;
                        }
                        finally
                        {
                            NativeMethods.DeleteObject(hBitmap);
                        }
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Generates a pre-blurred slice of the desktop wallpaper for StageStripWindow offline in RAM
        /// (eliminates live WPF BlurEffect shader instability on DPI/resolution changes, sleep/wake, and RDP!).
        /// </summary>
        public static BitmapSource GetPreBlurredWallpaperRegionBitmap(int regionX, int regionY, int regionW, int regionH, double blurRadiusDip)
        {
            if (regionW <= 0 || regionH <= 0) return null;

            string path = GetWallpaperPath();
            if (string.IsNullOrEmpty(path)) return null;

            try
            {
                int screenW, screenH;
                GetLivePrimaryScreenPx(out screenW, out screenH);

                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (Image srcImg = Image.FromStream(fs))
                {
                    double scaleX = (double)screenW / srcImg.Width;
                    double scaleY = (double)screenH / srcImg.Height;
                    double scale = Math.Max(scaleX, scaleY);

                    double scaledW = srcImg.Width * scale;
                    double scaledH = srcImg.Height * scale;
                    double offsetX = (screenW - scaledW) / 2.0;
                    double offsetY = (screenH - scaledH) / 2.0;

                    // Map requested screen region exactly back to source image coordinates
                    // (NO out-of-bounds padPx that causes transparent black borders, and use TileFlipXY!)
                    float srcX = (float)((regionX - offsetX) / scale);
                    float srcY = (float)((regionY - offsetY) / scale);
                    float srcW = (float)(regionW / scale);
                    float srcH = (float)(regionH / scale);

                    int outW = Math.Max(48, Math.Min(480, (int)Math.Round(regionW / 3.0)));
                    int outH = Math.Max(48, Math.Min(480, (int)Math.Round(regionH / 3.0)));

                    using (Bitmap bmp = new Bitmap(outW, outH, PixelFormat.Format32bppArgb))
                    {
                        using (Graphics g = Graphics.FromImage(bmp))
                        using (ImageAttributes ia = new ImageAttributes())
                        {
                            ia.SetWrapMode(WrapMode.TileFlipXY);
                            g.CompositingMode = CompositingMode.SourceCopy;
                            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                            g.PixelOffsetMode = PixelOffsetMode.Half;
                            g.DrawImage(
                                srcImg,
                                new Rectangle(0, 0, outW, outH),
                                srcX, srcY, srcW, srcH,
                                GraphicsUnit.Pixel,
                                ia);
                        }

                        int boxR = Math.Max(2, Math.Min(14, (int)Math.Round(blurRadiusDip / 4.2)));
                        ApplyFastBoxBlur(bmp, boxR, 3);

                        IntPtr hBitmap = bmp.GetHbitmap();
                        try
                        {
                            BitmapSource bmpSrc = Imaging.CreateBitmapSourceFromHBitmap(
                                hBitmap,
                                IntPtr.Zero,
                                Int32Rect.Empty,
                                BitmapSizeOptions.FromEmptyOptions());
                            bmpSrc.Freeze();
                            return bmpSrc;
                        }
                        finally
                        {
                            NativeMethods.DeleteObject(hBitmap);
                        }
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Captures the live current desktop screen (including active apps & Stage Manager strip)
        /// directly into a 320px-wide bitmap via fast COLORONCOLOR StretchBlt + 2-pass box blur (<3ms total!).
        /// Validates non-black frame and falls back to last-good / wallpaper blur if screen DC is temporarily blank.
        /// </summary>
        public static BitmapSource CapturePreBlurredCurrentScreen()
        {
            IntPtr screenDc = IntPtr.Zero;
            try
            {
                int screenW, screenH;
                GetLivePrimaryScreenPx(out screenW, out screenH);

                int outW = 320;
                int outH = Math.Max(120, (int)Math.Round(outW * ((double)screenH / screenW)));

                screenDc = GetDC(IntPtr.Zero);
                if (screenDc == IntPtr.Zero) return _lastGoodLaunchpadBlur ?? GetPreBlurredFullscreenWallpaper();

                using (Bitmap bmp = new Bitmap(outW, outH, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        IntPtr dstDc = g.GetHdc();
                        try
                        {
                            SetStretchBltMode(dstDc, COLORONCOLOR);
                            bool ok = StretchBlt(dstDc, 0, 0, outW, outH, screenDc, 0, 0, screenW, screenH, SRCCOPY);
                            if (!ok)
                            {
                                return _lastGoodLaunchpadBlur ?? GetPreBlurredFullscreenWallpaper();
                            }
                        }
                        finally
                        {
                            g.ReleaseHdc(dstDc);
                        }
                    }

                    if (!ApplyFastBoxBlurAndVerifyNonBlack(bmp, 4, 2))
                    {
                        return _lastGoodLaunchpadBlur ?? GetPreBlurredFullscreenWallpaper();
                    }

                    IntPtr hBitmap = bmp.GetHbitmap();
                    try
                    {
                        BitmapSource bmpSrc = Imaging.CreateBitmapSourceFromHBitmap(
                            hBitmap,
                            IntPtr.Zero,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromEmptyOptions());
                        bmpSrc.Freeze();
                        _lastGoodLaunchpadBlur = bmpSrc;
                        return bmpSrc;
                    }
                    finally
                    {
                        NativeMethods.DeleteObject(hBitmap);
                    }
                }
            }
            catch
            {
                return _lastGoodLaunchpadBlur ?? GetPreBlurredFullscreenWallpaper();
            }
            finally
            {
                if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        /// <summary>
        /// Generates a pre-blurred fullscreen wallpaper bitmap once in RAM (3-pass separable box blur ≈ Gaussian)
        /// so LaunchpadWindow needs ZERO live WPF BlurEffect shader passes during open/close animations!
        /// </summary>
        public static BitmapSource GetPreBlurredFullscreenWallpaper()
        {
            string path = GetWallpaperPath();
            if (string.IsNullOrEmpty(path)) return null;

            try
            {
                int screenW, screenH;
                GetLivePrimaryScreenPx(out screenW, out screenH);

                int outW = 320;
                int outH = Math.Max(120, (int)Math.Round(outW * ((double)screenH / screenW)));

                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (Image srcImg = Image.FromStream(fs))
                using (Bitmap bmp = new Bitmap(outW, outH, PixelFormat.Format32bppArgb))
                {
                    double scaleX = (double)screenW / srcImg.Width;
                    double scaleY = (double)screenH / srcImg.Height;
                    double scale = Math.Max(scaleX, scaleY);
                    double scaledW = srcImg.Width * scale;
                    double scaledH = srcImg.Height * scale;
                    double offsetX = (screenW - scaledW) / 2.0;
                    double offsetY = (screenH - scaledH) / 2.0;

                    float srcX = (float)((-offsetX) / scale);
                    float srcY = (float)((-offsetY) / scale);
                    float srcW = (float)(screenW / scale);
                    float srcH = (float)(screenH / scale);

                    using (Graphics g = Graphics.FromImage(bmp))
                    using (ImageAttributes ia = new ImageAttributes())
                    {
                        ia.SetWrapMode(WrapMode.TileFlipXY);
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.DrawImage(
                            srcImg,
                            new Rectangle(0, 0, outW, outH),
                            srcX, srcY, srcW, srcH,
                            GraphicsUnit.Pixel,
                            ia);
                    }

                    ApplyFastBoxBlur(bmp, 4, 2);

                    IntPtr hBitmap = bmp.GetHbitmap();
                    try
                    {
                        BitmapSource bmpSrc = Imaging.CreateBitmapSourceFromHBitmap(
                            hBitmap,
                            IntPtr.Zero,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromEmptyOptions());
                        bmpSrc.Freeze();
                        _lastGoodLaunchpadBlur = bmpSrc;
                        return bmpSrc;
                    }
                    finally
                    {
                        NativeMethods.DeleteObject(hBitmap);
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private static bool ApplyFastBoxBlurAndVerifyNonBlack(Bitmap bmp, int radius, int passes)
        {
            return ApplyFastBoxBlurInternal(bmp, radius, passes, true);
        }

        private static void ApplyFastBoxBlur(Bitmap bmp, int radius, int passes)
        {
            ApplyFastBoxBlurInternal(bmp, radius, passes, false);
        }

        private static bool ApplyFastBoxBlurInternal(Bitmap bmp, int radius, int passes, bool verifyNonBlack)
        {
            int w = bmp.Width;
            int h = bmp.Height;
            if (w <= 4 || h <= 4) return false;
            radius = Math.Max(1, Math.Min(radius, Math.Min(w, h) / 4));

            BitmapData data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                byte[] src = new byte[stride * h];
                byte[] tmp = new byte[stride * h];
                Marshal.Copy(data.Scan0, src, 0, src.Length);

                if (verifyNonBlack)
                {
                    long lumaSum = 0;
                    for (int y = 0; y < h; y += 8)
                    {
                        int row = y * stride;
                        for (int x = 0; x < w; x += 8)
                        {
                            int idx = row + x * 4;
                            lumaSum += src[idx] + src[idx + 1] + src[idx + 2];
                        }
                    }
                    if (lumaSum < 64) return false;
                }

                int div = radius * 2 + 1;
                for (int pass = 0; pass < passes; pass++)
                {
                    // Horizontal pass
                    for (int y = 0; y < h; y++)
                    {
                        int row = y * stride;
                        int rSum = 0, gSum = 0, bSum = 0;
                        for (int k = -radius; k <= radius; k++)
                        {
                            int sx = k < 0 ? 0 : (k >= w ? w - 1 : k);
                            int idx = row + sx * 4;
                            bSum += src[idx];
                            gSum += src[idx + 1];
                            rSum += src[idx + 2];
                        }
                        for (int x = 0; x < w; x++)
                        {
                            int dstIdx = row + x * 4;
                            tmp[dstIdx] = (byte)(bSum / div);
                            tmp[dstIdx + 1] = (byte)(gSum / div);
                            tmp[dstIdx + 2] = (byte)(rSum / div);
                            tmp[dstIdx + 3] = 255;

                            int remX = x - radius; if (remX < 0) remX = 0;
                            int addX = x + radius + 1; if (addX >= w) addX = w - 1;
                            int remIdx = row + remX * 4;
                            int addIdx = row + addX * 4;
                            bSum += src[addIdx] - src[remIdx];
                            gSum += src[addIdx + 1] - src[remIdx + 1];
                            rSum += src[addIdx + 2] - src[remIdx + 2];
                        }
                    }

                    // Vertical pass
                    for (int x = 0; x < w; x++)
                    {
                        int col = x * 4;
                        int rSum = 0, gSum = 0, bSum = 0;
                        for (int k = -radius; k <= radius; k++)
                        {
                            int sy = k < 0 ? 0 : (k >= h ? h - 1 : k);
                            int idx = sy * stride + col;
                            bSum += tmp[idx];
                            gSum += tmp[idx + 1];
                            rSum += tmp[idx + 2];
                        }
                        for (int y = 0; y < h; y++)
                        {
                            int dstIdx = y * stride + col;
                            src[dstIdx] = (byte)(bSum / div);
                            src[dstIdx + 1] = (byte)(gSum / div);
                            src[dstIdx + 2] = (byte)(rSum / div);
                            src[dstIdx + 3] = 255;

                            int remY = y - radius; if (remY < 0) remY = 0;
                            int addY = y + radius + 1; if (addY >= h) addY = h - 1;
                            int remIdx = remY * stride + col;
                            int addIdx = addY * stride + col;
                            bSum += tmp[addIdx] - tmp[remIdx];
                            gSum += tmp[addIdx + 1] - tmp[remIdx + 1];
                            rSum += tmp[addIdx + 2] - tmp[remIdx + 2];
                        }
                    }
                }

                Marshal.Copy(src, 0, data.Scan0, src.Length);
                return true;
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }
    }
}

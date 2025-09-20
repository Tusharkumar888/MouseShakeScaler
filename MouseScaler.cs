// MouseScaler.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;

namespace LocateMousePointer
{
    public class MouseScaler : IDisposable
    {
        #region Win32 interop
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X; public int Y; }
        [StructLayout(LayoutKind.Sequential)]
        private struct CURSORINFO { public uint cbSize; public uint flags; public IntPtr hCursor; public POINT ptScreenPos; }

        [StructLayout(LayoutKind.Sequential)]
        private struct ICONINFO { public bool fIcon; public int xHotspot; public int yHotspot; public IntPtr hbmMask; public IntPtr hbmColor; }

        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT lpPoint);
        [DllImport("user32.dll")] private static extern bool GetCursorInfo(out CURSORINFO pci);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr LoadCursorFromFile(string fileName);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SetSystemCursor(IntPtr hcur, uint id);
        [DllImport("user32.dll")] private static extern IntPtr CopyIcon(IntPtr hIcon);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr CreateIconIndirect(ref ICONINFO icon);
        [DllImport("gdi32.dll", SetLastError = true)] private static extern bool DeleteObject(IntPtr hObject);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool DestroyIcon(IntPtr hIcon);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

        private const uint OCR_NORMAL = 32512;
        private const uint SPI_SETCURSORS = 0x0057;
        #endregion

        #region Public config
        public int SampleMs { get; set; } = 20;
        public int MinMovePixels { get; set; } = 6;
        public int ShakeWindowMs { get; set; } = 700;
        public int FlipsToDetect { get; set; } = 4;
        public int MaxFlipsForScaling { get; set; } = 12;
        public float MinScale { get; set; } = 1.0f;
        public float MaxScale { get; set; } = 3.0f;
        public double SmoothingSpeedPerSecond { get; set; } = 8.0;
        public float ApplyThreshold { get; set; } = 0.05f;
        public int IdleRestoreMs { get; set; } = 900;
        public float RestoreWhenCloseToOne { get; set; } = 1.03f;
        #endregion

        private readonly string _baseCursorFilePath;
        private Thread _worker;
        private volatile bool _running;
        private IntPtr _sourceCursorHandle = IntPtr.Zero;
        private IntPtr _savedOriginalArrow = IntPtr.Zero;

        public MouseScaler(string baseCursorFilePath = null) { _baseCursorFilePath = baseCursorFilePath; }

        public void Start()
        {
            if (_running) return;

            if (!string.IsNullOrEmpty(_baseCursorFilePath))
            {
                _sourceCursorHandle = LoadCursorFromFileSafe(_baseCursorFilePath);
                if (_sourceCursorHandle == IntPtr.Zero)
                    Console.WriteLine("⚠️ Could not load base .cur — using current arrow.");
            }

            _savedOriginalArrow = DuplicateCurrentArrowCursor();
            if (_sourceCursorHandle == IntPtr.Zero)
                _sourceCursorHandle = DuplicateCurrentArrowCursor();

            _running = true;
            _worker = new Thread(DetectionLoop) { IsBackground = true, Name = "MouseScalerLoop" };
            _worker.Start();
        }

        public void Stop()
        {
            if (!_running) return;
            _running = false;
            if (_worker != null && _worker.IsAlive)
            {
                if (!_worker.Join(1500))
                {
                    try { _worker.Abort(); } catch { }
                }
            }
            RestoreSystemCursors();
            CleanupHandles();
        }

        private void DetectionLoop()
        {
            var flips = new List<long>();
            var sw = Stopwatch.StartNew();
            long lastMotion = sw.ElapsedMilliseconds;
            bool bigActive = false;
            float appliedScale = 1.0f;

            var lastPoint = GetPoint();
            int lastDxSign = 0, lastDySign = 0;

            while (_running)
            {
                long loopStart = sw.ElapsedMilliseconds;
                Thread.Sleep(SampleMs);
                long now = sw.ElapsedMilliseconds;
                double dtSeconds = Math.Max(0.0, (now - loopStart) / 1000.0);

                var cur = GetPoint();
                int dx = cur.X - lastPoint.X;
                int dy = cur.Y - lastPoint.Y;

                int dxSign = Math.Abs(dx) >= MinMovePixels ? (dx > 0 ? 1 : -1) : 0;
                int dySign = Math.Abs(dy) >= MinMovePixels ? (dy > 0 ? 1 : -1) : 0;

                if (dxSign != 0 || dySign != 0) lastMotion = now;

                if (dxSign != 0 && lastDxSign != 0 && dxSign != lastDxSign) flips.Add(now);
                if (dySign != 0 && lastDySign != 0 && dySign != lastDySign) flips.Add(now);

                lastDxSign = dxSign != 0 ? dxSign : lastDxSign;
                lastDySign = dySign != 0 ? dySign : lastDySign;
                lastPoint = cur;

                flips.RemoveAll(t => (now - t) > ShakeWindowMs);
                int flipCount = flips.Count;

                float targetScale = MinScale;
                if (flipCount >= FlipsToDetect)
                {
                    int eff = Math.Min(flipCount, MaxFlipsForScaling);
                    float factor = (eff - FlipsToDetect) / (float)Math.Max(1, MaxFlipsForScaling - FlipsToDetect);
                    targetScale = MinScale + factor * (MaxScale - MinScale);
                }

                double alpha = 1.0 - Math.Exp(-SmoothingSpeedPerSecond * dtSeconds);
                float newScale = (float)(appliedScale + (targetScale - appliedScale) * alpha);

                bool shouldRestore = newScale <= RestoreWhenCloseToOne;

                if (shouldRestore)
                {
                    if (bigActive)
                    {
                        RestoreSystemCursors();
                        bigActive = false;
                        appliedScale = 1.0f;
                        flips.Clear();
                        Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} restored (scale ~ 1.0)");
                    }
                    else appliedScale = 1.0f;
                }
                else
                {
                    if (Math.Abs(newScale - appliedScale) >= ApplyThreshold)
                    {
                        if (_sourceCursorHandle == IntPtr.Zero) _sourceCursorHandle = DuplicateCurrentArrowCursor();

                        if (_sourceCursorHandle != IntPtr.Zero)
                        {
                            IntPtr createdCursor = CreateHighQualityCursorWithHotspot(_sourceCursorHandle, newScale);
                            if (createdCursor != IntPtr.Zero)
                            {
                                IntPtr toSet = CopyIcon(createdCursor);
                                try { DestroyIcon(createdCursor); } catch { }

                                if (toSet != IntPtr.Zero)
                                {
                                    bool ok = SetSystemCursorSafe(toSet, OCR_NORMAL);
                                    if (ok)
                                    {
                                        bigActive = true;
                                        appliedScale = newScale;
                                        Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} SHAKE flips={flipCount}, appliedScale={appliedScale:F2}");
                                    }
                                    else { try { DestroyIcon(toSet); } catch { } }
                                }
                            }
                        }
                        else appliedScale = newScale;
                    }
                    else appliedScale = newScale;
                }

                if (bigActive && (now - lastMotion) >= IdleRestoreMs)
                {
                    RestoreSystemCursors();
                    bigActive = false;
                    flips.Clear();
                    appliedScale = 1.0f;
                    Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} idle -> restored");
                }
            }
        }

        #region helpers
        private POINT GetPoint() { GetCursorPos(out POINT p); return p; }

        private IntPtr LoadCursorFromFileSafe(string path)
        {
            try { var h = LoadCursorFromFile(path); if (h != IntPtr.Zero) return CopyIcon(h); }
            catch { }
            return IntPtr.Zero;
        }

        private IntPtr DuplicateCurrentArrowCursor()
        {
            try
            {
                CURSORINFO ci = new CURSORINFO();
                ci.cbSize = (uint)Marshal.SizeOf(typeof(CURSORINFO));
                if (GetCursorInfo(out ci) && ci.hCursor != IntPtr.Zero) return CopyIcon(ci.hCursor);
            }
            catch { }
            return IntPtr.Zero;
        }

        private bool SetSystemCursorSafe(IntPtr hCursor, uint id)
        {
            try
            {
                if (hCursor == IntPtr.Zero) return false;
                bool r = SetSystemCursor(hCursor, id);
                if (!r) { int err = Marshal.GetLastWin32Error(); Console.WriteLine($"SetSystemCursor failed: {err}"); }
                return r;
            }
            catch (Exception ex) { Console.WriteLine("SetSystemCursor exception: " + ex.Message); return false; }
        }

        private void RestoreSystemCursors()
        {
            try
            {
                if (_savedOriginalArrow != IntPtr.Zero)
                {
                    IntPtr toSet = CopyIcon(_savedOriginalArrow);
                    if (toSet != IntPtr.Zero) SetSystemCursorSafe(toSet, OCR_NORMAL);
                    SystemParametersInfo(SPI_SETCURSORS, 0, IntPtr.Zero, 0);
                }
                else SystemParametersInfo(SPI_SETCURSORS, 0, IntPtr.Zero, 0);
            }
            catch { }
        }

        private void CleanupHandles()
        {
            try { if (_sourceCursorHandle != IntPtr.Zero) { DestroyIcon(_sourceCursorHandle); _sourceCursorHandle = IntPtr.Zero; } } catch { }
            try { if (_savedOriginalArrow != IntPtr.Zero) { DestroyIcon(_savedOriginalArrow); _savedOriginalArrow = IntPtr.Zero; } } catch { }
        }

        public void Dispose() { Stop(); CleanupHandles(); }
        #endregion

        #region Create proper cursor (HCURSOR) preserving hotspot
        private IntPtr CreateHighQualityCursorWithHotspot(IntPtr sourceHicon, float scale)
        {
            if (sourceHicon == IntPtr.Zero) return IntPtr.Zero;
            try
            {
                int origHotX = 0, origHotY = 0;
                ICONINFO origInfo;
                if (GetIconInfo(sourceHicon, out origInfo))
                {
                    origHotX = origInfo.xHotspot;
                    origHotY = origInfo.yHotspot;
                    if (origInfo.hbmColor != IntPtr.Zero) DeleteObject(origInfo.hbmColor);
                    if (origInfo.hbmMask != IntPtr.Zero) DeleteObject(origInfo.hbmMask);
                }

                using (Icon srcIcon = Icon.FromHandle(sourceHicon))
                using (Bitmap srcBmp = srcIcon.ToBitmap())
                {
                    int w = Math.Max(16, (int)(srcBmp.Width * scale));
                    int h = Math.Max(16, (int)(srcBmp.Height * scale));

                    using (Bitmap scaled = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    using (Graphics g = Graphics.FromImage(scaled))
                    {
                        g.CompositingMode = CompositingMode.SourceOver;
                        g.CompositingQuality = CompositingQuality.HighQuality;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.SmoothingMode = SmoothingMode.HighQuality;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.Clear(Color.Transparent);

                        g.DrawImage(srcBmp, new Rectangle(0, 0, w, h),
                                    new Rectangle(0, 0, srcBmp.Width, srcBmp.Height), GraphicsUnit.Pixel);

                        IntPtr hBmp = scaled.GetHbitmap(Color.FromArgb(0, 0, 0, 0));

                        ICONINFO info = new ICONINFO();
                        info.fIcon = false;
                        info.xHotspot = (int)(origHotX * scale);
                        info.yHotspot = (int)(origHotY * scale);
                        info.hbmMask = hBmp;
                        info.hbmColor = hBmp;

                        IntPtr hCursor = CreateIconIndirect(ref info);

                        DeleteObject(hBmp);
                        return hCursor;
                    }
                }
            }
            catch (Exception ex) { Console.WriteLine("CreateHighQualityCursorWithHotspot error: " + ex.Message); return IntPtr.Zero; }
        }
        #endregion
    }
}

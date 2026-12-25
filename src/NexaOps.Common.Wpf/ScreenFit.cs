using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace NexaOps.Common.Wpf
{
    /// <summary>
    /// 창을 모니터의 작업 영역(작업 표시줄을 뺀 곳) 안에 넣는다.
    /// 배율이 크거나 모니터가 작으면 XAML에 적은 크기가 화면보다 커서 아래쪽 단추가 보이지 않는다.
    /// </summary>
    public static class ScreenFit
    {
        /// <summary>창이 있는 모니터에 맞춰 줄이고 옮긴다. 이미 들어와 있으면 그대로 둔다. 창 핸들이 생긴 뒤(SourceInitialized)에 부른다.</summary>
        /// <remarks>자리를 직접 정해(Manual) 모든 모니터 밖에 둔 창은 일부러 숨긴 것으로 보고 건드리지 않는다.</remarks>
        public static void Apply(Window window)
        {
            var handle = new WindowInteropHelper(window).Handle;
            var outside = window.WindowStartupLocation == WindowStartupLocation.Manual ? MonitorDefaultToNull : MonitorDefaultToNearest;
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (handle == IntPtr.Zero || !GetWindowRect(handle, out var now) ||
                !GetMonitorInfo(MonitorFromWindow(handle, outside), ref info)) return;

            var before = new Int32Rect(now.Left, now.Top, now.Right - now.Left, now.Bottom - now.Top);
            var area = new Int32Rect(info.Work.Left, info.Work.Top, info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top);
            var fitted = Fit(before, area);
            // 배율을 따로 셈하지 않게 Windows가 준 픽셀 그대로 옮긴다. Width와 Height는 WPF가 따라 맞춘다.
            if (fitted != before) SetWindowPos(handle, IntPtr.Zero, fitted.X, fitted.Y, fitted.Width, fitted.Height, NoZOrder | NoActivate);
        }

        /// <summary>작업 영역보다 큰 변은 줄이고, 밖으로 나간 만큼 안으로 옮긴 자리.</summary>
        public static Int32Rect Fit(Int32Rect window, Int32Rect area)
        {
            var width = Math.Min(window.Width, area.Width);
            var height = Math.Min(window.Height, area.Height);
            return new Int32Rect(
                Math.Max(area.X, Math.Min(window.X, area.X + area.Width - width)),
                Math.Max(area.Y, Math.Min(window.Y, area.Y + area.Height - height)),
                width, height);
        }

        private const int MonitorDefaultToNull = 0;
        private const int MonitorDefaultToNearest = 2;
        private const int NoZOrder = 0x0004;
        private const int NoActivate = 0x0010;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public NativeRect Monitor;
            public NativeRect Work;
            public int Flags;
        }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

        [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, int flags);
    }
}

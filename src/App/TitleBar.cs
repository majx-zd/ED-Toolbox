using System;
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Media;

namespace EDToolbox
{
    /// <summary>Colours the Windows title bar like the app (dark mode flag on Windows 10, caption colour on Windows 11).</summary>
    public static class TitleBar
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        public static void Attach(Window w)
        {
            if (!OperatingSystem.IsWindows()) return;
            void Paint()
            {
                try
                {
                    var handle = w.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
                    if (handle == IntPtr.Zero) return;
                    var dark = Look.Dark ? 1 : 0;
                    DwmSetWindowAttribute(handle, 20, ref dark, 4);
                    var c = Look.Bg.Color;
                    var bgr = c.R | (c.G << 8) | (c.B << 16);
                    DwmSetWindowAttribute(handle, 35, ref bgr, 4);
                    var text = Look.Text.Color;
                    var tc = text.R | (text.G << 8) | (text.B << 16);
                    DwmSetWindowAttribute(handle, 36, ref tc, 4);
                }
                catch
                {
                    // older Windows
                }
            }

            w.Opened += (s, e) => Paint();
            Look.Changed += Paint;
        }
    }
}

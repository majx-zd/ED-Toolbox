using System;
using System.Runtime.InteropServices;
using System.Threading;
using EDEngineer.Outfitting.Engine;

namespace EDToolbox
{
    /// <summary>
    /// Ctrl+Alt+M anywhere (Elite in front included) marks the surface deposit under the Rhino, so the deposit radar can
    /// guide you back to it. Polls the keyboard ten times a second; does nothing outside Windows.
    /// </summary>
    public static class DepositHotkey
    {
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

        private const int VK_CONTROL = 0x11, VK_MENU = 0x12, VK_M = 0x4D;
        public const string Label = "Ctrl+Alt+M";

        private static Timer timer;
        private static bool wasDown;

        public static void Start()
        {
            if (timer != null || !OperatingSystem.IsWindows()) return;
            timer = new Timer(_ => Poll(), null, 500, 100);
        }

        private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

        private static void Poll()
        {
            try
            {
                var down = Down(VK_M) && Down(VK_CONTROL) && Down(VK_MENU);
                if (down && !wasDown) MarkHere();
                wasDown = down;
            }
            catch
            {
                // never let the poller die
            }
        }

        /// <summary>Saves the spot under you (SRV, on foot or landed ship) as a deposit. False when there's no position.</summary>
        public static bool MarkHere()
        {
            var lj = LiveJournal.Instance;
            StatusInfo st;
            string sys, body;
            lock (lj.Sync)
            {
                st = lj.Status;
                sys = lj.System?.Name;
                body = st?.BodyName ?? lj.CurrentBody;
            }

            if (st == null || !st.HasPosition || body == null) return false;
            SurfaceDeposits.Instance.Mark(sys, body, st.Latitude.Value, st.Longitude.Value, st.PlanetRadius ?? 0);
            OverlayContent.LastDepositMark = DateTime.UtcNow;
            OverlayContent.RaiseUpdated();
            return true;
        }
    }
}

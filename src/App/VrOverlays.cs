using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using EDEngineer.Outfitting.Engine;
using Newtonsoft.Json;
using Valve.VR;

namespace EDToolbox
{
    /// <summary>VR mode switches (toolbox-vr.json in the ED Toolbox data folder).</summary>
    public class VrSettings
    {
        public bool Enabled { get; set; }

        /// <summary>Keep drawing the overlays on the monitor too while they are in the headset.</summary>
        public bool ShowOnMonitor { get; set; } = true;
    }

    /// <summary>Where one overlay floats in the cockpit (metres from your seated head position; null = the overlay's default).</summary>
    public struct VrPlace
    {
        public double X, Y, Distance, Size;
        public bool FollowHead;
    }

    /// <summary>
    /// Shows the in-game overlays inside the headset as SteamVR overlay panels. Elite has to run through SteamVR (any
    /// headset); in Oculus / Meta mode the game doesn't go through SteamVR and nothing else can draw into it.
    /// We connect as a background app: we never start SteamVR ourselves and quit with it.
    /// </summary>
    public static class VrOverlays
    {
        private class Panel
        {
            public ulong Handle;
            public int Hash;
            public double WidthDip, HeightDip;
            public bool Shown;
            public float Alpha = -1;
        }

        private const double Density = 2.0; // texture pixels per overlay pixel: keeps text sharp in the headset
        private static readonly Dictionary<string, Panel> panels = new Dictionary<string, Panel>();
        private static CVROverlay overlay;
        private static DispatcherTimer timer;
        private static DateTime nextTry;
        private static bool dllReady, dllFailed;
        private static VrSettings settings;

        public static string Status { get; private set; } = "Off";
        public static bool Connected => overlay != null;
        public static event Action StatusChanged;

        private static string FilePath => Path.Combine(BuildStore.Folder, "toolbox-vr.json");

        public static VrSettings Settings
        {
            get
            {
                if (settings != null) return settings;
                try
                {
                    settings = File.Exists(FilePath) ? JsonConvert.DeserializeObject<VrSettings>(File.ReadAllText(FilePath)) : null;
                }
                catch
                {
                    settings = null;
                }

                return settings ??= new VrSettings();
            }
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(BuildStore.Folder);
                File.WriteAllText(FilePath, JsonConvert.SerializeObject(Settings, Formatting.Indented));
            }
            catch
            {
                // best effort
            }
        }

        /// <summary>Overlays hide their monitor copy while they're in the headset (if the user wants that).</summary>
        public static bool HideOnMonitor => Connected && !Settings.ShowOnMonitor;

        public static void Start()
        {
            if (timer != null) return;
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            timer.Tick += (s, e) => Tick();
            timer.Start();
            Tick();
        }

        public static void SetEnabled(bool on)
        {
            Settings.Enabled = on;
            Save();
            if (!on) Disconnect("Off");
            else
            {
                nextTry = DateTime.MinValue;
                SetStatus("Waiting for SteamVR");
            }

            Start();
            OverlayManager.RefreshAll();
        }

        private static void SetStatus(string s)
        {
            if (s == Status) return;
            Status = s;
            StatusChanged?.Invoke();
        }

        private static void Tick()
        {
            if (!Settings.Enabled)
            {
                SetStatus("Off");
                return;
            }

            if (Connected)
            {
                PollEvents();
                return;
            }

            if (DateTime.UtcNow < nextTry) return;
            nextTry = DateTime.UtcNow.AddSeconds(3);
            if (!OperatingSystem.IsWindows())
            {
                SetStatus("VR needs Windows");
                return;
            }

            // don't even load the VR runtime until SteamVR is up: we never want to start it ourselves
            if (!SteamVrRunning())
            {
                SetStatus("Waiting for SteamVR (start SteamVR, then Elite in SteamVR mode)");
                return;
            }

            if (!LoadDll())
            {
                SetStatus("Couldn't load the OpenVR library");
                return;
            }

            try
            {
                var err = EVRInitError.None;
                OpenVR.Init(ref err, EVRApplicationType.VRApplication_Background);
                if (err != EVRInitError.None)
                {
                    SetStatus("SteamVR said: " + err.ToString().Replace("Init_", "").Replace("_", " "));
                    return;
                }

                overlay = OpenVR.Overlay;
                if (overlay == null)
                {
                    OpenVR.Shutdown();
                    SetStatus("SteamVR is too old for overlays: update SteamVR");
                    return;
                }

                SetStatus("Connected: overlays are in your headset");
                OverlayManager.RefreshAll();
            }
            catch (Exception ex)
            {
                overlay = null;
                SetStatus("VR error: " + ex.Message);
            }
        }

        private static bool SteamVrRunning()
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("vrserver"))
                    using (p)
                        return true;
            }
            catch
            {
                // can't tell: try anyway (a background app never starts SteamVR)
                return true;
            }

            return false;
        }

        private static void PollEvents()
        {
            try
            {
                var system = OpenVR.System;
                if (system == null) return;
                var ev = new VREvent_t();
                var size = (uint)Marshal.SizeOf<VREvent_t>();
                while (system.PollNextEvent(ref ev, size))
                {
                    if (ev.eventType == (uint)EVREventType.VREvent_Quit)
                    {
                        system.AcknowledgeQuit_Exiting();
                        Disconnect("SteamVR closed: waiting for it to start again");
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                Disconnect("VR error: " + ex.Message);
            }
        }

        private static void Disconnect(string status)
        {
            if (overlay != null)
            {
                try
                {
                    foreach (var p in panels.Values) overlay.DestroyOverlay(p.Handle);
                    OpenVR.Shutdown();
                }
                catch
                {
                    // SteamVR is going away anyway
                }
            }

            panels.Clear();
            overlay = null;
            nextTry = DateTime.UtcNow.AddSeconds(5);
            SetStatus(status);
            OverlayManager.RefreshAll();
        }

        /// <summary>The runtime loader (openvr_api.dll) travels inside our exe; unpack it next to our settings and load it from there.</summary>
        private static bool LoadDll()
        {
            if (dllReady) return true;
            if (dllFailed) return false;
            try
            {
                var folder = Path.Combine(BuildStore.Folder, "openvr");
                var path = Path.Combine(folder, "openvr_api.dll");
                using (var res = Assembly.GetExecutingAssembly().GetManifestResourceStream("EDToolbox.openvr_api.dll"))
                {
                    if (res == null) throw new FileNotFoundException("openvr_api.dll is missing from this build");
                    if (!File.Exists(path) || new FileInfo(path).Length != res.Length)
                    {
                        Directory.CreateDirectory(folder);
                        using (var f = File.Create(path)) res.CopyTo(f);
                    }
                }

                var lib = NativeLibrary.Load(path);
                NativeLibrary.SetDllImportResolver(typeof(OpenVR).Assembly, (name, asm, search) => name == "openvr_api" ? lib : IntPtr.Zero);
                dllReady = true;
            }
            catch
            {
                dllFailed = true;
            }

            return dllReady;
        }

        // ------------------------------------------------------------------ placement

        /// <summary>Default spots, roughly where the desktop overlays sit: info on the right, contacts on the left, toasts low, compass high.</summary>
        public static VrPlace DefaultPlace(string id) => id switch
        {
            OverlayContent.ContactsId => new VrPlace { X = -0.45, Y = 0.18, Distance = 0.9, Size = 1 },
            OverlayContent.CollectedId => new VrPlace { X = -0.45, Y = -0.12, Distance = 0.9, Size = 1 },
            OverlayContent.PickupsId => new VrPlace { X = 0, Y = -0.2, Distance = 0.8, Size = 1 },
            OverlayContent.CompassId => new VrPlace { X = 0, Y = 0.34, Distance = 0.9, Size = 1 },
            OverlayContent.TargetId => new VrPlace { X = 0.45, Y = 0.18, Distance = 0.9, Size = 1 },
            _ => new VrPlace { X = 0.45, Y = -0.08, Distance = 0.9, Size = 1 }
        };

        public static VrPlace Place(string id, OverlayConfig c)
        {
            var d = DefaultPlace(id);
            return new VrPlace { X = c.VrX ?? d.X, Y = c.VrY ?? d.Y, Distance = c.VrDistance ?? d.Distance, Size = c.VrSize ?? d.Size, FollowHead = c.VrFollowHead };
        }

        /// <summary>A panel whose top edge is centred at (x, y, -distance), turned to face your head.</summary>
        public static HmdMatrix34_t Transform(VrPlace p, double heightMetres)
        {
            var dist = Math.Max(0.2, p.Distance);
            var yaw = Math.Atan2(-p.X, dist);
            var pitch = Math.Atan2(p.Y, Math.Sqrt(p.X * p.X + dist * dist));
            double cy = Math.Cos(yaw), sy = Math.Sin(yaw), cp = Math.Cos(pitch), sp = Math.Sin(pitch);
            // R = Ry(yaw) * Rx(pitch)
            double r00 = cy, r01 = sy * sp, r02 = sy * cp;
            double r10 = 0, r11 = cp, r12 = -sp;
            double r20 = -sy, r21 = cy * sp, r22 = cy * cp;
            // move down by half the height along the panel's own up axis, so the top edge stays put as the content grows
            var h = heightMetres / 2;
            return new HmdMatrix34_t
            {
                m0 = (float)r00, m1 = (float)r01, m2 = (float)r02, m3 = (float)(p.X - r01 * h),
                m4 = (float)r10, m5 = (float)r11, m6 = (float)r12, m7 = (float)(p.Y - r11 * h),
                m8 = (float)r20, m9 = (float)r21, m10 = (float)r22, m11 = (float)(-dist - r21 * h)
            };
        }

        // ------------------------------------------------------------------ panels

        private static Panel PanelFor(string id)
        {
            if (panels.TryGetValue(id, out var p)) return p;
            ulong handle = 0;
            var err = overlay.CreateOverlay("edtoolbox." + id, "ED Toolbox " + id, ref handle);
            if (err != EVROverlayError.None) return null;
            overlay.SetOverlaySortOrder(handle, 10);
            return panels[id] = new Panel { Handle = handle };
        }

        /// <summary>Sends the overlay's current look to the headset (call after its content changed and was laid out).</summary>
        public static void Render(string id, OverlayConfig c, Control visual)
        {
            if (!Connected || visual == null) return;
            try
            {
                var w = visual.Bounds.Width;
                var h = visual.Bounds.Height;
                if (w < 4 || h < 4) return;
                var p = PanelFor(id);
                if (p == null) return;
                var size = new PixelSize((int)Math.Ceiling(w * Density), (int)Math.Ceiling(h * Density));
                var pixels = Pixels(visual, size);
                var hash = Hash(pixels, size);
                if (hash != p.Hash)
                {
                    p.Hash = hash;
                    var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
                    try
                    {
                        overlay.SetOverlayRaw(p.Handle, handle.AddrOfPinnedObject(), (uint)size.Width, (uint)size.Height, 4);
                    }
                    finally
                    {
                        handle.Free();
                    }
                }

                if (Math.Abs(w - p.WidthDip) > 0.5 || Math.Abs(h - p.HeightDip) > 0.5)
                {
                    p.WidthDip = w;
                    p.HeightDip = h;
                    Place(id, c, p);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("VR render: " + ex.Message);
            }
        }

        /// <summary>Re-applies position and size (after a settings change).</summary>
        public static void Move(string id, OverlayConfig c)
        {
            if (Connected && panels.TryGetValue(id, out var p)) Place(id, c, p);
        }

        private static void Place(string id, OverlayConfig c, Panel p)
        {
            var place = Place(id, c);
            // 1000 overlay pixels = 1 m at size 1: about the size of the game's own HUD panels at arm's length
            var widthM = p.WidthDip / 1000.0 * place.Size;
            var heightM = p.HeightDip / 1000.0 * place.Size;
            overlay.SetOverlayWidthInMeters(p.Handle, (float)widthM);
            var m = Transform(place, heightM);
            if (place.FollowHead) overlay.SetOverlayTransformTrackedDeviceRelative(p.Handle, OpenVR.k_unTrackedDeviceIndex_Hmd, ref m);
            else overlay.SetOverlayTransformAbsolute(p.Handle, ETrackingUniverseOrigin.TrackingUniverseSeated, ref m);
        }

        /// <summary>Shows, hides or fades the overlay's panel (cheap: no redraw).</summary>
        public static void Visibility(string id, bool show, double alpha)
        {
            if (!Connected) return;
            if (!panels.TryGetValue(id, out var p))
            {
                if (!show) return;
                p = PanelFor(id);
                if (p == null) return;
            }

            try
            {
                show = show && alpha > 0.01 && p.WidthDip > 0;
                if (show && Math.Abs(p.Alpha - alpha) > 0.001)
                {
                    p.Alpha = (float)alpha;
                    overlay.SetOverlayAlpha(p.Handle, p.Alpha);
                }

                if (show == p.Shown) return;
                p.Shown = show;
                if (show) overlay.ShowOverlay(p.Handle);
                else overlay.HideOverlay(p.Handle);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("VR visibility: " + ex.Message);
            }
        }

        public static void Remove(string id)
        {
            if (!panels.TryGetValue(id, out var p)) return;
            panels.Remove(id);
            try
            {
                overlay?.DestroyOverlay(p.Handle);
            }
            catch
            {
                // gone already
            }
        }

        /// <summary>The control drawn into straight-alpha RGBA bytes, as SteamVR wants them.</summary>
        public static byte[] Pixels(Control visual, PixelSize size)
        {
            using var rtb = new RenderTargetBitmap(size, new Vector(96 * Density, 96 * Density));
            rtb.Render(visual);
            var stride = size.Width * 4;
            var bytes = new byte[stride * size.Height];
            var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try
            {
                rtb.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), bytes.Length, stride);
            }
            finally
            {
                handle.Free();
            }

            // BGRA premultiplied -> RGBA straight
            for (var i = 0; i < bytes.Length; i += 4)
            {
                byte b = bytes[i], g = bytes[i + 1], r = bytes[i + 2], a = bytes[i + 3];
                if (a != 0 && a != 255)
                {
                    r = (byte)Math.Min(255, r * 255 / a);
                    g = (byte)Math.Min(255, g * 255 / a);
                    b = (byte)Math.Min(255, b * 255 / a);
                }

                bytes[i] = r;
                bytes[i + 1] = g;
                bytes[i + 2] = b;
            }

            return bytes;
        }

        private static int Hash(byte[] bytes, PixelSize size)
        {
            var h = new HashCode();
            h.Add(size.Width);
            h.Add(size.Height);
            h.AddBytes(bytes);
            return h.ToHashCode();
        }
    }
}

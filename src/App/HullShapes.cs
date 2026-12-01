using System;
using Avalonia.Media;

namespace EDToolbox
{
    /// <summary>
    /// Generic, schematic top-down hull outlines (original shapes, not Frontier artwork), picked by ship role/size.
    /// Drawn nose-up in a 100 x 140 box and stretched behind the slot layout.
    /// </summary>
    public static class HullShapes
    {
        private const string Dart =
            "M50,2 L58,30 L66,62 L92,96 L94,112 L66,106 L62,124 L56,136 L44,136 L38,124 L34,106 L6,112 L8,96 L34,62 L42,30 Z";
        private const string Delta =
            "M50,2 L60,26 L70,56 L98,108 L98,120 L70,116 L64,132 L36,132 L30,116 L2,120 L2,108 L30,56 L40,26 Z";
        private const string Freighter =
            "M42,4 L58,4 L70,14 L74,40 L76,110 L72,130 L60,138 L40,138 L28,130 L24,110 L26,40 L30,14 Z";
        private const string Heavy =
            "M50,2 L58,14 L64,36 L82,58 L90,84 L86,118 L70,128 L64,138 L36,138 L30,128 L14,118 L10,84 L18,58 L36,36 L42,14 Z";
        private const string Wide =
            "M50,4 L62,20 L66,44 L96,70 L98,92 L70,98 L66,126 L56,136 L44,136 L34,126 L30,98 L2,92 L4,70 L34,44 L38,20 Z";

        public static Geometry For(EDEngineer.Outfitting.Engine.ShipDef ship)
        {
            var name = (ship.Name ?? "").ToLowerInvariant();
            string data;
            if (name.Contains("type") || name.Contains("hauler") || name.Contains("beluga") || name.Contains("keelback") ||
                name.Contains("t-") || name.Contains("panther") || name.Contains("dolphin") || name.Contains("orca"))
            {
                data = Freighter;
            }
            else if (ship.Size >= 3)
            {
                data = Heavy;
            }
            else if (name.Contains("diamondback") || name.Contains("asp") || name.Contains("krait") || name.Contains("python") ||
                     name.Contains("mandalay") || name.Contains("chieftain") || name.Contains("crusader") || name.Contains("challenger"))
            {
                data = Wide;
            }
            else if (ship.Size == 1)
            {
                data = Dart;
            }
            else
            {
                data = Delta;
            }

            var geometry = Geometry.Parse(data);
            return geometry;
        }
    }
}

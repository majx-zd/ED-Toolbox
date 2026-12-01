using System;
using Newtonsoft.Json.Linq;

namespace EDEngineer.Outfitting.Engine
{
    public class ShipTarget
    {
        public string Ship { get; set; }
        public string ShipKey { get; set; }
        public int ScanStage { get; set; }
        public string Pilot { get; set; }
        public string PilotRank { get; set; }
        public double? Shield { get; set; }
        public double? Hull { get; set; }
        public string Faction { get; set; }
        public string LegalStatus { get; set; }
        public long Bounty { get; set; }
        public string Subsystem { get; set; }
        public double? SubsystemHealth { get; set; }
        public string Power { get; set; }
        public string Squadron { get; set; }
        public DateTime Time { get; set; }
    }

    /// <summary>
    /// What you have targeted: a ship (ShipTargeted journal events) or a station / body / signal in this system
    /// (Status.json Destination). The newest of the two wins.
    /// </summary>
    public class TargetTracker
    {
        private static TargetTracker instance;
        public static TargetTracker Instance => instance ?? (instance = new TargetTracker());
        public readonly object Sync = new object();
        public event Action Changed;

        public ShipTarget Ship { get; private set; }
        public string Destination { get; private set; }
        public long? DestinationSystem { get; private set; }
        public int? DestinationBody { get; private set; }
        public DateTime DestinationTime { get; private set; }

        /// <summary>"ship", "destination" or null.</summary>
        public string Latest
        {
            get
            {
                lock (Sync)
                {
                    if (Ship != null && (Destination == null || Ship.Time >= DestinationTime)) return "ship";
                    return Destination != null ? "destination" : null;
                }
            }
        }

        public void Start()
        {
            LiveJournal.Instance.JournalEvent += Apply;
            LiveJournal.Instance.StatusChanged += () =>
            {
                var st = LiveJournal.Instance.Status;
                if (st == null) return;
                var changed = false;
                lock (Sync)
                {
                    if (st.Destination != Destination || st.DestinationBody != DestinationBody)
                    {
                        Destination = string.IsNullOrEmpty(st.Destination) ? null : st.Destination;
                        DestinationSystem = st.DestinationSystem;
                        DestinationBody = st.DestinationBody;
                        DestinationTime = DateTime.UtcNow;
                        changed = true;
                    }
                }

                if (changed && LiveJournal.Instance.Loaded) Changed?.Invoke();
            };
        }

        private static string S(JToken t) => t == null || t.Type == JTokenType.Null ? null : (string)t;

        private void Apply(JObject e)
        {
            var name = S(e["event"]);
            if (name != "ShipTargeted" && name != "FSDJump" && name != "Docked" && name != "Died") return;
            var time = (DateTime?)e["timestamp"] ?? DateTime.UtcNow;
            lock (Sync)
            {
                if (name != "ShipTargeted")
                {
                    Ship = null;
                }
                else if ((bool?)e["TargetLocked"] != true)
                {
                    Ship = null;
                }
                else
                {
                    var key = S(e["Ship"]);
                    if (Ship == null || Ship.ShipKey != key || (S(e["PilotName_Localised"]) ?? S(e["PilotName"])) is string pn && Ship.Pilot != null && Ship.Pilot != pn)
                        Ship = new ShipTarget { ShipKey = key };
                    Ship.Ship = S(e["Ship_Localised"]) ?? Ship.Ship ?? key;
                    Ship.ScanStage = (int?)e["ScanStage"] ?? Ship.ScanStage;
                    Ship.Pilot = S(e["PilotName_Localised"]) ?? Ship.Pilot;
                    Ship.PilotRank = S(e["PilotRank"]) ?? Ship.PilotRank;
                    Ship.Shield = (double?)e["ShieldHealth"] ?? Ship.Shield;
                    Ship.Hull = (double?)e["HullHealth"] ?? Ship.Hull;
                    Ship.Faction = S(e["Faction"]) ?? Ship.Faction;
                    Ship.LegalStatus = S(e["LegalStatus"]) ?? Ship.LegalStatus;
                    Ship.Bounty = (long?)e["Bounty"] ?? Ship.Bounty;
                    Ship.Subsystem = S(e["Subsystem_Localised"]) ?? S(e["Subsystem"]) ?? Ship.Subsystem;
                    Ship.SubsystemHealth = (double?)e["SubsystemHealth"] ?? Ship.SubsystemHealth;
                    Ship.Power = S(e["Power"]) ?? Ship.Power;
                    Ship.Squadron = S(e["SquadronID"]) ?? Ship.Squadron;
                    Ship.Time = time;
                }
            }

            if (LiveJournal.Instance.Loaded) Changed?.Invoke();
        }
    }
}

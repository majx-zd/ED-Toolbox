using System;
using System.Collections.Generic;
using System.Linq;

namespace EDEngineer.Outfitting.Engine
{
    /// <summary>
    /// Ship-level figures computed from a build, using the same formulas as Coriolis/EDSY:
    /// FSD jump range, mass, fuel, cargo, power, heat, speed/boost, shield and hull strength.
    /// </summary>
    public class ShipStats
    {
        public double HullMass, ModulesMass, UnladenMass, LadenMass;
        public double FuelCapacity, ReserveFuel, CargoCapacity, Passengers;
        public double PowerGenerated, PowerRetracted, PowerDeployed;
        public double HeatEfficiency, IdleHeat, WeaponThermalLoad;
        public double JumpUnladen, JumpLaden, JumpMax, JumpFuelUsedMax, TotalRangeUnladen, JumpBoost;
        public double OptimalMass, MaxFuelPerJump;
        public double Speed, Boost, SpeedLaden, BoostLaden;
        public double ShieldStrength, ShieldGeneratorStrength, ShieldBoost, ShieldAddition;
        public double Armour, ModuleProtection;
        public double WeaponsDps;
        public double Cost;
        public double DistributorWep, DistributorSys, DistributorEng;
        public bool HasFsd, HasThrusters, HasShield, HasPowerPlant;
        public List<string> Warnings = new List<string>();

        public static ShipStats Compute(Build build)
        {
            var s = new ShipStats();
            var ship = build.Ship;
            var data = build.Data;
            double V(Mount m, string a) => Engineering.Value(data, m, a);

            s.HullMass = ship.HullMass;
            s.ReserveFuel = ship.ReserveFuel;
            s.Cost = ship.Cost;

            var fitted = build.Fitted.ToList();
            foreach (var kv in fitted)
            {
                var slot = kv.Key;
                var m = kv.Value;
                var grp = m.Module.Group;

                s.ModulesMass += V(m, "mass");
                s.Cost += m.Module["cost"];

                if (grp == "ft") s.FuelCapacity += V(m, "fuel");
                if (grp == "cr" || grp == "crl") s.CargoCapacity += V(m, "cargo");
                if (m.Module.Has("passengers")) s.Passengers += m.Module["passengers"];

                if (grp == "pp")
                {
                    s.HasPowerPlant = true;
                    s.PowerGenerated = V(m, "pgen");
                    s.HeatEfficiency = V(m, "eff");
                    continue;
                }

                var power = m.Enabled ? V(m, "power") : 0;
                var weaponLike = slot.Category == SlotCategory.Hardpoint ||
                                 (slot.Category == SlotCategory.Utility && !m.Module.Has("passive"));
                s.PowerDeployed += power;
                if (!weaponLike) s.PowerRetracted += power;

                if (slot.Category == SlotCategory.Hardpoint && m.Enabled)
                {
                    s.WeaponThermalLoad += V(m, "thermload");
                    s.WeaponsDps += WeaponDps(data, m);
                }

                if (grp == "gfsb" && m.Enabled) s.JumpBoost += V(m, "jumpboost");
                if ((grp == "hr" || grp == "ghrp" || grp == "mahr")) s.Armour += V(m, "hullreinforcement");
                if (grp == "mrp" || grp == "gmrp") s.ModuleProtection += V(m, "protection");
                if (grp == "sb" && m.Enabled) s.ShieldBoost += V(m, "shieldboost");
                if (grp == "gsrp" && m.Enabled) s.ShieldAddition += V(m, "shieldaddition");
                if (grp == "pd")
                {
                    s.DistributorWep = V(m, "wepcap");
                    s.DistributorSys = V(m, "syscap");
                    s.DistributorEng = V(m, "engcap");
                }
            }

            s.UnladenMass = s.HullMass + s.ModulesMass;
            s.LadenMass = s.UnladenMass + s.FuelCapacity + s.CargoCapacity;

            // ---- FSD ----
            var fsd = build.Standard("fsd");
            if (fsd != null && fsd.Enabled)
            {
                s.HasFsd = true;
                s.OptimalMass = V(fsd, "optmass");
                s.MaxFuelPerJump = V(fsd, "maxfuel");
                var fuelMul = V(fsd, "fuelmul");
                var fuelPower = V(fsd, "fuelpower");

                double Jump(double mass, double fuel)
                {
                    if (mass <= 0 || fuelMul <= 0 || fuelPower <= 0) return 0;
                    var f = Math.Min(fuel, s.MaxFuelPerJump);
                    return Math.Pow(f / fuelMul, 1 / fuelPower) * s.OptimalMass / mass + s.JumpBoost;
                }

                var fullFuel = Math.Max(s.FuelCapacity, 0);
                s.JumpUnladen = Jump(s.UnladenMass + fullFuel, fullFuel);
                s.JumpLaden = Jump(s.LadenMass, fullFuel);
                s.JumpMax = Jump(s.UnladenMass + s.MaxFuelPerJump, s.MaxFuelPerJump);
                s.JumpFuelUsedMax = s.MaxFuelPerJump;

                // total distance on a full tank, unladen (fuel burns off jump after jump)
                var fuelLeft = fullFuel;
                var total = 0.0;
                for (var i = 0; i < 1000 && fuelLeft > 0.0001; i++)
                {
                    var use = Math.Min(fuelLeft, s.MaxFuelPerJump);
                    total += Jump(s.UnladenMass + fuelLeft, use);
                    fuelLeft -= use;
                }

                s.TotalRangeUnladen = total;
            }

            // ---- thrusters ----
            var t = build.Standard("t");
            if (t != null)
            {
                s.HasThrusters = true;
                double Mul(double mass)
                {
                    var minMass = V(t, "minmass");
                    var optMass = V(t, "optmass");
                    var maxMass = V(t, "maxmass");
                    var speedSpecific = t.Module.Has("optmulspeed");
                    var minMul = V(t, speedSpecific ? "minmulspeed" : "minmul");
                    var optMul = V(t, speedSpecific ? "optmulspeed" : "optmul");
                    var maxMul = V(t, speedSpecific ? "maxmulspeed" : "maxmul");
                    if (mass > maxMass) return 0;
                    return CurveMultiplier(minMass, optMass, maxMass, minMul, optMul, maxMul, mass);
                }

                var mUnladen = Mul(s.UnladenMass + s.FuelCapacity);
                var mLaden = Mul(s.LadenMass);
                s.Speed = ship.Speed * mUnladen;
                s.Boost = ship.Boost * mUnladen;
                s.SpeedLaden = ship.Speed * mLaden;
                s.BoostLaden = ship.Boost * mLaden;
                if (mLaden == 0) s.Warnings.Add("Laden mass is above the thrusters' maximum mass: the ship can't move when full.");
            }

            // ---- shields ----
            var sg = fitted.FirstOrDefault(kv => (kv.Value.Module.Group == "sg" || kv.Value.Module.Group == "bsg" || kv.Value.Module.Group == "psg") && kv.Value.Enabled).Value;
            if (sg != null)
            {
                s.HasShield = true;
                var minMass = V(sg, "minmass");
                var optMass = V(sg, "optmass");
                var maxMass = V(sg, "maxmass");
                var mul = ship.HullMass > maxMass ? 0 :
                    CurveMultiplier(minMass, optMass, maxMass, V(sg, "minmul"), V(sg, "optmul"), V(sg, "maxmul"), ship.HullMass);
                s.ShieldGeneratorStrength = ship.BaseShield * mul;
                s.ShieldStrength = s.ShieldGeneratorStrength * (1 + s.ShieldBoost) + s.ShieldAddition;
                if (mul == 0) s.Warnings.Add("Hull mass is above this shield generator's maximum mass: it won't give any shields.");
            }

            // ---- armour ----
            var armour = fitted.FirstOrDefault(kv => kv.Key.Category == SlotCategory.Armour).Value;
            var hullBoost = armour != null ? V(armour, "hullboost") : 0;
            s.Armour += ship.BaseArmour * (1 + hullBoost);

            // ---- heat ----
            s.IdleHeat = s.HeatEfficiency * s.PowerRetracted;

            // ---- warnings ----
            if (!s.HasPowerPlant) s.Warnings.Add("No power plant fitted.");
            if (!s.HasFsd) s.Warnings.Add("No frame shift drive fitted.");
            if (s.PowerRetracted > s.PowerGenerated) s.Warnings.Add($"Power draw with hardpoints retracted ({s.PowerRetracted:0.00} MW) exceeds the power plant ({s.PowerGenerated:0.00} MW).");
            else if (s.PowerDeployed > s.PowerGenerated) s.Warnings.Add($"Power draw with hardpoints deployed ({s.PowerDeployed:0.00} MW) exceeds the power plant ({s.PowerGenerated:0.00} MW): set module priorities in game.");

            foreach (var g in new[] { new[] { "sg", "bsg", "psg" }, new[] { "fs" }, new[] { "rf" }, new[] { "fi" }, new[] { "dc", "sua" }, new[] { "gfsb" }, new[] { "fh" }, new[] { "pv" } })
            {
                var count = fitted.Count(kv => g.Contains(kv.Value.Module.Group));
                if (g.SequenceEqual(new[] { "dc", "sua" }))
                {
                    if (fitted.Count(kv => kv.Value.Module.Group == "dc") > 1 || fitted.Count(kv => kv.Value.Module.Group == "sua") > 1)
                        s.Warnings.Add("Only one docking computer / supercruise assist of each kind can be fitted.");
                    continue;
                }

                if (count > 1) s.Warnings.Add($"Only one {data.Groups[g[0]].Name} can be fitted ({count} in this build).");
            }

            return s;
        }

        /// <summary>Burst DPS of a weapon (damage / fire interval; beams list their damage per second).</summary>
        public static double WeaponDps(OutfittingData data, Mount m)
        {
            var damage = Engineering.Value(data, m, "damage");
            if (damage <= 0) return 0;
            if (m.Module.Has("fireint"))
            {
                var fireint = Engineering.Value(data, m, "fireint");
                var rounds = m.Module.Has("roundspershot") ? m.Module["roundspershot"] : 1;
                return fireint > 0 ? damage * rounds / fireint : 0;
            }

            return damage; // continuous (beam) weapons
        }

        /// <summary>The mass/multiplier curve used by thrusters and shield generators.</summary>
        public static double CurveMultiplier(double minMass, double optMass, double maxMass, double minMul, double optMul, double maxMul, double mass)
        {
            if (maxMass <= minMass || maxMul == minMul) return optMul;
            var xnorm = Math.Min(1, (maxMass - mass) / (maxMass - minMass));
            var exponent = Math.Log((optMul - minMul) / (maxMul - minMul)) / Math.Log(Math.Min(1, (maxMass - optMass) / (maxMass - minMass)));
            var ynorm = Math.Pow(Math.Max(0, xnorm), exponent);
            return minMul + ynorm * (maxMul - minMul);
        }

        /// <summary>Materials for one roll of each grade up to the planned grade, plus the experimental.</summary>
        public static Dictionary<string, int> Materials(Build build, int rollsPerGrade = 1)
        {
            var totals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in build.Fitted)
            {
                var m = kv.Value;
                if (m.Blueprint != null && build.Data.Blueprints.TryGetValue(m.Blueprint, out var bp))
                {
                    foreach (var g in bp.Grades.Where(g => g.Key <= m.Grade))
                        foreach (var c in g.Value.Components)
                            totals[c.Key] = (totals.TryGetValue(c.Key, out var n) ? n : 0) + c.Value * rollsPerGrade;
                }

                if (m.Special != null && build.Data.Specials.TryGetValue(m.Special, out var sp))
                    foreach (var c in sp.Components)
                        totals[c.Key] = (totals.TryGetValue(c.Key, out var n) ? n : 0) + c.Value;
            }

            return totals;
        }
    }
}

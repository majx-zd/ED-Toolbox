using System;
using System.Collections.Generic;
using System.Linq;
using EDEngineer.Models.Loadout;
using EDEngineer.Models.Operations;
using NodaTime;

namespace EDEngineer.Models.State
{
    public class State
    {
        public State(StateCargo stateCargo)
        {
            Cargo = stateCargo;
            History = new StateHistory();
            Loadout = new StateLoadout();
        }

        public void IncrementCargo(string name, int change, bool reward = false)
        {
            if (name == null)
            {
                return;
            }

            Cargo.IncrementCargo(name, change);
            History.IncrementCargo(name, change, reward);
        }

        public void UpdateLoadout(ShipLoadout loadout)
        {
            Loadout.Update(loadout);
        }

        public void SetSystem(string system)
        {
            History.System = system;
        }

        public void SetMercCoins(int balance)
        {
            History.MercCoins = balance;
        }

        public void SetSettlement(string settlementName)
        {
            History.Settlement = settlementName;
        }

        public void ApplyCraft(EngineerOperation engineerOperation)
        {
            Loadout.ApplyCraft(engineerOperation);
        }

        public StateAggregation Aggregate(Instant lastTimestamp)
        {
            return new StateAggregation
            {
                Cargo = Cargo.Ingredients.ToDictionary(i => i.Key, i => i.Value.Count),
                History = History.Loots,
                System = History.System,
                Loadout = Loadout.Loadout,
                MercCoins = History.MercCoins,
                StarPos = History.StarPos,
                LastTimestamp = lastTimestamp
            };
        }

        public void ApplyAggregation(StateAggregation dump)
        {
            Cargo.InitLoad();
            foreach (var key in dump.Cargo.Keys)
            {
                Cargo.IncrementCargo(key, dump.Cargo[key]);
            }

            Cargo.Ingredients.RefreshSort();
            Cargo.CompleteLoad();

            foreach (var key in dump.History.Keys)
            {
                History.Loots[key] = dump.History[key];
            }

            History.System = dump.System;
            History.MercCoins = dump.MercCoins;
            History.StarPos = dump.StarPos;

            Loadout.Loadout = dump.Loadout;
        }

        // NOTE: the original code kept every parsed journal entry (with a re-serialized copy of its JSON) in a
        // LinkedList<JournalEntry> Operations that nothing ever read. For a commander with years of journals that
        // was the single biggest memory consumer of the application. It has been removed.
        public List<Blueprint> Blueprints { get; set; }
        public StateCargo Cargo { get; }
        public StateHistory History { get; }
        public StateLoadout Loadout { get; }

        public void OnBlueprintCrafted(EngineerOperation operation)
        {
            BlueprintCrafted?.Invoke(this, operation);
        }

        public event EventHandler<EngineerOperation> BlueprintCrafted;
    }
}
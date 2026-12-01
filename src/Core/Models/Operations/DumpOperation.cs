using System.Collections.Generic;
using System.Linq;
using EDEngineer.Models.Utils.Json;

namespace EDEngineer.Models.Operations
{
    public class DumpOperation : JournalOperation
    {
        public List<MaterialOperation> DumpOperations { get; set; } 

        public HashSet<Kind> ResetFilter { get; set; }


        public override Dictionary<string, int> Changes =>
            DumpOperations.SelectMany(o => o.Changes).GroupBy(o => o.Key).ToDictionary(o => o.Key, o => o.Select(x => x.Value).Sum());

        public override void Mutate(State.State state)
        {
            state.Cargo.InitLoad(); // defer sorting until the whole dump is applied
            try
            {
                MutateCore(state);
            }
            finally
            {
                state.Cargo.CompleteLoad();
            }
        }

        private void MutateCore(State.State state)
        {
            var dump = DumpOperations
                       .GroupBy(m => m.MaterialName)
                       .ToDictionary(m => m.Key, m => m.First().Size);
            foreach (var item in state.Cargo.Ingredients.Where(item => ResetFilter.Contains(item.Value.Data.Kind) &&
                                                                        item.Value.Data.FormattedName != MercCoinsOperation.MERC_COIN_FORMATTED).ToList())
            {
                var currentValue = item.Value.Count;

                if (dump.TryGetValue(item.Key, out var toSetValue))
                {
                    if (currentValue != toSetValue)
                    {
                        state.Cargo.IncrementCargo(item.Key, toSetValue - currentValue);
                    }
                }
                else if (currentValue != 0)
                {
                    state.Cargo.IncrementCargo(item.Key, -1 * currentValue);
                }
            }

            foreach (var item in DumpOperations.Where(op => !state.Cargo.Ingredients.ContainsKey(op.MaterialName)))
            {
                state.Cargo.IncrementCargo(item.MaterialName, item.Size);
            }
        }
    }
}
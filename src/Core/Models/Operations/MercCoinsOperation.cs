using System.Collections.Generic;

namespace EDEngineer.Models.Operations
{
    /// <summary>
    /// Sets the commander's Merc Coin balance, read from the Statistics journal event
    /// (Bank_Account.MercCoins_Current, added with the Operations update 4.4.0.0, June 2026).
    /// </summary>
    public class MercCoinsOperation : JournalOperation
    {
        /// <summary>Display name of the Merc Coin entry (Commodities tab), see entryData.json ("merccoin").</summary>
        public const string MERC_COIN = "Merc Coin";
        public const string MERC_COIN_FORMATTED = "merccoin";

        public int Balance { get; set; }

        public override void Mutate(State.State state)
        {
            state.SetMercCoins(Balance);

            // also shown as a "Merc Coin" entry in the Commodities tab (balance, not cargo: never reset by dumps)
            if (state.Cargo.Ingredients.TryGetValue(MERC_COIN, out var entry))
            {
                var diff = Balance - entry.Count;
                if (diff != 0)
                {
                    state.Cargo.IncrementCargo(MERC_COIN, diff);
                }
            }
        }

        public override Dictionary<string, int> Changes => new Dictionary<string, int>();
    }
}

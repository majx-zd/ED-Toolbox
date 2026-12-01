using System.Collections.Generic;

namespace EDEngineer.Models.Operations
{
    public class SystemUpdatedOperation : JournalOperation
    {
        public string System { get; }

        /// <summary>Galactic coordinates (x, y, z in ly) from the journal's StarPos, null if absent.</summary>
        public double[] StarPos { get; }

        public SystemUpdatedOperation(string system)
        {
            System = system;
        }

        public SystemUpdatedOperation(string system, double[] starPos)
        {
            System = system;
            StarPos = starPos;
        }

        public override void Mutate(State.State state)
        {
            state.SetSystem(System);
            if (StarPos != null && StarPos.Length == 3)
            {
                state.History.StarPos = StarPos;
            }
        }

        public override Dictionary<string, int> Changes { get; } = new Dictionary<string, int>();
    }
}
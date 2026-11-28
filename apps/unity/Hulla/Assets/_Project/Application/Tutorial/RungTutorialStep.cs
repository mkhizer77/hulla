using System.Collections.Generic;

namespace Hulla.Application.Tutorial
{
    /// <summary>
    /// A scripted moment of a Rung deal: the table as it stands, the beats, and what the coach says at
    /// the end. Seat 0 is the player and seat 2 the partner (RG1); every seat holds as many cards as the player.
    /// </summary>
    public sealed class RungTutorialStep
    {
        /// <param name="trump">The rung as a suit letter, or null when the step starts at the call.</param>
        /// <param name="leader">The seat that calls or leads first.</param>
        /// <param name="counts">Tricks taken so far: the player's pair, then the other pair.</param>
        /// <param name="runSeat">The seat that won the trick lying in the pile; null when the pile is empty.</param>
        public RungTutorialStep(string id, IReadOnlyList<string> names, IReadOnlyList<string> myHand, char? trump, long leader, IReadOnlyList<long> counts, IReadOnlyList<RungBeat> beats, string done, long pile = 0, long? runSeat = null)
        {
            Id = id;
            Names = names;
            MyHand = myHand;
            Trump = trump;
            Leader = leader;
            Counts = counts;
            Beats = beats;
            Done = done;
            Pile = pile;
            RunSeat = runSeat;
        }

        public string Id { get; }

        public IReadOnlyList<string> Names { get; }

        public IReadOnlyList<string> MyHand { get; }

        public char? Trump { get; }

        public long Leader { get; }

        public IReadOnlyList<long> Counts { get; }

        public IReadOnlyList<RungBeat> Beats { get; }

        public string Done { get; }

        /// <summary>Tricks lying in the centre that nobody owns yet (RG16).</summary>
        public long Pile { get; }

        public long? RunSeat { get; }
    }
}

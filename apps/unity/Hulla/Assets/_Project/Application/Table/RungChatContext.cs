namespace Hulla.Application.Table
{
    /// <summary>
    /// Which quick-chat context the strip shows after each beat of a Rung deal (Rung design 7, 9.3): the
    /// call, a kaat, a pile, a run that is alive, a court and the deal's end, seen from my side of the
    /// table. Watchers cannot send quick chat, so they keep the general phrases. Pure, so it is tested
    /// without a view.
    /// </summary>
    public static class RungChatContext
    {
        public const string Any = "any";
        public const string Called = "called";
        public const string KaatMade = "kaat_made";
        public const string KaatTaken = "kaat_taken";
        public const string PileTaken = "pile_taken";
        public const string PileLost = "pile_lost";
        public const string OneMore = "one_more";
        public const string Court = "court";
        public const string DealWon = "deal_won";
        public const string DealLost = "deal_lost";
        public const string BaziEnd = "round_end";

        /// <summary>The rung was named (RG6).</summary>
        public static string OnCall(long? mySeat) => mySeat == null ? Any : Called;

        /// <summary>A rung fell on a suit its seat could not follow: my pair made the kaat, or took it.</summary>
        public static string OnCut(long? mySeat, long cutter) =>
            mySeat == null ? Any : Mine(mySeat.Value, RungModel.TeamOf(cutter)) ? KaatMade : KaatTaken;

        /// <summary>A new trick was led: the last beat is over, unless a run is still alive (RG17).</summary>
        public static string OnLead(long? mySeat, bool runAlive) => mySeat != null && runAlive ? OneMore : Any;

        /// <summary>
        /// A trick was won. A kaat in it stays the talking point; otherwise a run that is alive is.
        /// Null keeps what the strip shows.
        /// </summary>
        public static string? OnTrickWon(long? mySeat, bool runAlive, bool cutInTrick) =>
            mySeat == null || cutInTrick || !runAlive ? null : OneMore;

        /// <summary>The pile went to a team (RG17).</summary>
        public static string OnPile(long? mySeat, long team) =>
            mySeat == null ? Any : Mine(mySeat.Value, team) ? PileTaken : PileLost;

        /// <summary>
        /// The deal ended: a court for the pair that made it, the bazi's closing lines when it is over,
        /// otherwise the deal won or lost.
        /// </summary>
        public static string OnDealEnd(long? mySeat, bool court, long winnerTeam, bool baziFinished)
        {
            if (mySeat == null)
            {
                return Any;
            }

            var won = Mine(mySeat.Value, winnerTeam);
            if (court && won)
            {
                return Court;
            }

            return baziFinished ? BaziEnd : won ? DealWon : DealLost;
        }

        private static bool Mine(long mySeat, long team) => RungModel.TeamOf(mySeat) == team;
    }
}

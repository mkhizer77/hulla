namespace Hulla.Application.Table
{
    /// <summary>Someone watching the table; <see cref="SeatNext"/> when they take a free seat at the round's end.</summary>
    public readonly struct SpectatorInfo
    {
        public SpectatorInfo(string userId, string name, bool seatNext, long? friendOfSeat = null, bool mic = false)
        {
            Mic = mic;
            FriendOfSeat = friendOfSeat;
            UserId = userId;
            Name = name;
            SeatNext = seatNext;
        }

        public string UserId { get; }

        public string Name { get; }

        public bool SeatNext { get; }

        /// <summary>The seat of the seated friend they watch through (GDD 7.7); null once that friend has left.</summary>
        public long? FriendOfSeat { get; }

        /// <summary>A watcher in a private room who has their mic on (they may talk there).</summary>
        public bool Mic { get; }
    }
}

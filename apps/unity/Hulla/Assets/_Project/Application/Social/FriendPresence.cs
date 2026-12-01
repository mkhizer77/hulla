namespace Hulla.Application.Social
{
    /// <summary>A friend on Home: their presence and, when seated, the table and whether it can be joined.</summary>
    public sealed class FriendPresence
    {
        public FriendPresence(string userId, string name, PresenceState state, bool favourite, string? tableCode, long openSeats, bool joinable, bool watchable = false, long? lastSeenTs = null)
        {
            LastSeenTs = lastSeenTs;
            Watchable = watchable;
            UserId = userId;
            Name = name;
            State = state;
            Favourite = favourite;
            TableCode = tableCode;
            OpenSeats = openSeats;
            Joinable = joinable;
        }

        /// <summary>The game at the friend's table by wire id ("thulla", "rung"); null away from a table.</summary>
        public string? Game { get; set; }

        /// <summary>The friend's photo version (OQ-074); null shows their preset face.</summary>
        public string? Photo { get; set; }

        public string UserId { get; }

        public string Name { get; }

        public PresenceState State { get; }

        public bool Favourite { get; }

        public string? TableCode { get; }

        public long OpenSeats { get; }

        public bool Joinable { get; }

        /// <summary>Their table takes watchers (GDD 7.7).</summary>
        public bool Watchable { get; }

        /// <summary>When an offline friend was last seen, in Unix ms; null while online or when they hide it.</summary>
        public long? LastSeenTs { get; }
    }
}

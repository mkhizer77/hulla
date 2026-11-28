using System.Collections.Generic;

namespace Hulla.Application.Tutorial
{
    /// <summary>One moment in a Rung tutorial step: a coach line, the call, a scripted play, the player's turn, or a trick won.</summary>
    public sealed class RungBeat
    {
        public enum BeatKind
        {
            Coach,
            Call,
            Play,
            MyTurn,
            Won,
        }

        private RungBeat(BeatKind kind)
        {
            Kind = kind;
        }

        public BeatKind Kind { get; }

        public long Seat { get; private set; }

        public string Card { get; private set; } = "";

        /// <summary>A coach line, or the hint after one wrong try on the player's beats.</summary>
        public string Text { get; private set; } = "";

        /// <summary>For the call: the suit the script waits for. For the player's turn: the suit to follow, or null.</summary>
        public char? Suit { get; private set; }

        /// <summary>For the player's turn: the cards the script allows, or null to follow <see cref="Suit"/>.</summary>
        public IReadOnlyList<string>? Legal { get; private set; }

        /// <summary>For the call: the thirteen cards the player holds once the rest is dealt (RG8).</summary>
        public IReadOnlyList<string> Cards { get; private set; } = new string[0];

        public long Winner { get; private set; }

        /// <summary>For a won trick: the winner takes the pile with it (RG17).</summary>
        public bool Takes { get; private set; }

        public static RungBeat Coach(string text) => new RungBeat(BeatKind.Coach) { Text = text };

        /// <summary>The player names the rung from five cards (RG6); the rest of the hand follows (RG8).</summary>
        public static RungBeat Call(string hint, char suit, IReadOnlyList<string> thirteen) =>
            new RungBeat(BeatKind.Call) { Text = hint, Suit = suit, Cards = thirteen };

        public static RungBeat Play(long seat, string card) => new RungBeat(BeatKind.Play) { Seat = seat, Card = card };

        /// <param name="hint">The corrective hint after one wrong tap.</param>
        public static RungBeat Mine(string hint, char? suit = null, IReadOnlyList<string>? legal = null) =>
            new RungBeat(BeatKind.MyTurn) { Text = hint, Suit = suit, Legal = legal };

        public static RungBeat Won(long winner, bool takes = false) =>
            new RungBeat(BeatKind.Won) { Winner = winner, Takes = takes };
    }
}

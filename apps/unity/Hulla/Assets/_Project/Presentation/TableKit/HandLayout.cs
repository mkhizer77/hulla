using System;
using System.Collections.Generic;

namespace Hulla.Presentation.TableKit
{
    /// <summary>
    /// Where every card of the hand sits (GDD 14.4). Each card keeps a strip wide enough for its index
    /// (rank over suit), the last card of a suit shows most of its face before the next suit starts,
    /// and a hand too long for one row goes into up to
    /// three rows, broken between suits when that fits; a back row shows its indices above the row in
    /// front. One row is held as a gentle arc, rows lie flat. Pure, so the sums are tested without a
    /// screen; <see cref="At"/> and <see cref="Slide"/> turn a finger position into a card.
    /// </summary>
    public sealed class HandLayout
    {
        /// <summary>The most rows a hand wraps into.</summary>
        public const int MaxRows = 3;

        /// <summary>48 dp at the 1080-wide reference: how wide a card is to the finger sliding along a row.</summary>
        public const float TouchTarget = 132f;

        /// <summary>How much more of a suit's last card shows than a strip, as a share of the card.</summary>
        public const float SuitGap = 0.4f;

        /// <summary>Space kept at each side of a single row for its tilted end cards.</summary>
        public const float ArcMargin = 36f;

        /// <summary>Space kept at each side of flat rows.</summary>
        public const float RowMargin = 20f;

        /// <summary>The widest strip, as a share of the card: a short hand still overlaps like a held one.</summary>
        public const float WidestStrip = 0.78f;

        private const float MaxTilt = 7f;
        private const float MaxDrop = 26f;
        private const float SplitInSuit = 6f;

        public readonly struct Slot
        {
            public Slot(int row, float x, float y, float tilt, float visible)
            {
                Row = row;
                X = x;
                Y = y;
                Tilt = tilt;
                Visible = visible;
            }

            public int Row { get; }

            /// <summary>Left edge, from the left of the room.</summary>
            public float X { get; }

            /// <summary>Top edge, from the top of the hand.</summary>
            public float Y { get; }

            /// <summary>Degrees, clockwise.</summary>
            public float Tilt { get; }

            /// <summary>The width the next card in the row leaves showing; the whole card for a row's last.</summary>
            public float Visible { get; }
        }

        private readonly Slot[] _slots;
        private readonly float _cardWidth;
        private readonly float _cardHeight;

        private HandLayout(Slot[] slots, int rows, float strip, float height, float cardWidth, float cardHeight, bool grouped)
        {
            _slots = slots;
            Rows = rows;
            Strip = strip;
            Height = height;
            _cardWidth = cardWidth;
            _cardHeight = cardHeight;
            Grouped = grouped;
        }

        public IReadOnlyList<Slot> Slots => _slots;

        public int Rows { get; }

        /// <summary>The visible width of a card with a neighbour of its own suit to its right.</summary>
        public float Strip { get; }

        public float Height { get; }

        /// <summary>Every suit sits in one run, so suits stand apart; false for a hand sorted by rank.</summary>
        public bool Grouped { get; }

        /// <summary>The narrowest strip that still shows a card's index, for a card this wide.</summary>
        public static float MinStripFor(float cardWidth) => (float)Math.Round(cardWidth * 0.36f);

        /// <summary>How much of a back row shows above the row in front, for a card this tall.</summary>
        public static float PeekFor(float cardHeight) => (float)Math.Round(cardHeight * 0.45f);

        /// <param name="cards">Cards as the hand shows them, in order ("QH").</param>
        /// <param name="room">The width the table gives the hand.</param>
        /// <param name="minStrip">The narrowest strip that still shows an index.</param>
        /// <param name="peek">How much of a back row shows above the row in front.</param>
        public static HandLayout For(IReadOnlyList<string> cards, float room, float cardWidth, float cardHeight, float minStrip, float peek, int maxRows = MaxRows)
        {
            var layout = For(cards, room, cardWidth, cardHeight, minStrip, peek, maxRows, true);
            // Too many cards for whole indices: the suits close up and every strip gets that width.
            return layout.Strip < minStrip && layout.Grouped ? For(cards, room, cardWidth, cardHeight, minStrip, peek, maxRows, false) : layout;
        }

        private static HandLayout For(IReadOnlyList<string> cards, float room, float cardWidth, float cardHeight, float minStrip, float peek, int maxRows, bool apart)
        {
            var count = cards.Count;
            if (count == 0)
            {
                return new HandLayout(Array.Empty<Slot>(), 1, cardWidth * WidestStrip, cardHeight, cardWidth, cardHeight, false);
            }

            var grouped = apart && IsGrouped(cards);
            // gap[i]: the card at i starts a new suit.
            var gap = new bool[count];
            for (var i = 1; i < count; i++)
            {
                gap[i] = grouped && cards[i][1] != cards[i - 1][1];
            }

            maxRows = Math.Max(1, Math.Min(maxRows, MaxRows));
            int[]? starts = null;
            var strip = 0f;
            for (var rows = 1; rows <= maxRows && starts == null; rows++)
            {
                var width = room - 2f * (rows == 1 ? ArcMargin : RowMargin);
                // Whole suits to a row first; a suit is split only when that does not fit.
                for (var pass = grouped && rows > 1 ? 0 : 1; pass < 2 && starts == null; pass++)
                {
                    var candidate = Split(gap, rows, pass == 0, width, cardWidth);
                    if (candidate == null)
                    {
                        continue;
                    }

                    var fits = Tightest(gap, candidate, width, cardWidth);
                    if (fits >= minStrip || (rows == maxRows && pass == 1))
                    {
                        starts = candidate;
                        strip = fits;
                    }
                }
            }

            starts ??= new[] { 0 };
            strip = Math.Max(0f, Math.Min(strip, cardWidth * WidestStrip));
            return Place(gap, starts, strip, room, cardWidth, cardHeight, peek, grouped);
        }

        /// <summary>
        /// The card under a touch at (x, y) in the hand's own space, or -1: rows from the front back, the
        /// topmost card in each; a card answers a little above its top (a playable card sits raised) and
        /// past the row's ends.
        /// </summary>
        public int At(float x, float y, float reach = 44f)
        {
            for (var row = Rows - 1; row >= 0; row--)
            {
                var found = -1;
                for (var i = 0; i < _slots.Length; i++)
                {
                    var slot = _slots[i];
                    if (slot.Row != row || y < slot.Y - reach || y > slot.Y + _cardHeight + reach)
                    {
                        continue;
                    }

                    var first = i == 0 || _slots[i - 1].Row != row;
                    var last = i == _slots.Length - 1 || _slots[i + 1].Row != row;
                    if (x >= slot.X - (first ? reach : 0f) && x <= slot.X + _cardWidth + (last ? reach : 0f))
                    {
                        found = i;
                    }
                }

                if (found >= 0)
                {
                    return found;
                }
            }

            return -1;
        }

        /// <summary>
        /// The card a finger sliding along a row is on: it stays in the row it went down in, and the card
        /// it holds keeps it until the finger is <see cref="TouchTarget"/> / 2 from the middle of its
        /// strip, so a card under the thumb is 48 dp wide however narrow its strip.
        /// </summary>
        public int Slide(int current, float x)
        {
            if (current < 0 || current >= _slots.Length)
            {
                return -1;
            }

            var held = _slots[current];
            var middle = held.X + held.Visible / 2f;
            var half = Math.Max(held.Visible, TouchTarget) / 2f;
            if (x >= middle - half && x <= middle + half)
            {
                return current;
            }

            var row = held.Row;
            var found = current;
            for (var i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].Row != row)
                {
                    continue;
                }

                var first = i == 0 || _slots[i - 1].Row != row;
                if (first || x >= _slots[i].X)
                {
                    found = i;
                }
            }

            return found;
        }

        private static bool IsGrouped(IReadOnlyList<string> cards)
        {
            var seen = new HashSet<char>();
            var suits = 0;
            for (var i = 0; i < cards.Count; i++)
            {
                if (i == 0 || cards[i][1] != cards[i - 1][1])
                {
                    suits++;
                    if (!seen.Add(cards[i][1]))
                    {
                        return false;
                    }
                }
            }

            return suits > 1;
        }

        /// <summary>The strip a row can have in this width: its suits' gaps come off first.</summary>
        private static float Fit(bool[] gap, int from, int to, float width, float cardWidth)
        {
            var gaps = 0;
            for (var i = from + 1; i < to; i++)
            {
                gaps += gap[i] ? 1 : 0;
            }

            return to - from <= 1 ? cardWidth : (width - cardWidth - gaps * SuitGap * cardWidth) / (to - from - 1);
        }

        /// <summary>The strip the fullest row can have: the one the whole hand uses.</summary>
        private static float Tightest(bool[] gap, int[] starts, float width, float cardWidth)
        {
            var tightest = cardWidth;
            for (var row = 0; row < starts.Length; row++)
            {
                tightest = Math.Min(tightest, Fit(gap, starts[row], row + 1 < starts.Length ? starts[row + 1] : gap.Length, width, cardWidth));
            }

            return tightest;
        }

        /// <summary>
        /// The first card of each row for the split that leaves the widest strip; between suits only
        /// when asked, else a split inside a suit must win a few pixels to be chosen. Null when the
        /// hand has too few places to break.
        /// </summary>
        private static int[]? Split(bool[] gap, int rows, bool betweenSuits, float width, float cardWidth)
        {
            var count = gap.Length;
            if (rows == 1)
            {
                return new[] { 0 };
            }

            var places = new List<int>();
            for (var i = 1; i < count; i++)
            {
                if (!betweenSuits || gap[i])
                {
                    places.Add(i);
                }
            }

            if (places.Count < rows - 1)
            {
                return null;
            }

            int[]? best = null;
            var bestCost = float.MaxValue;
            var starts = new int[rows];
            void Try(int row, int from)
            {
                if (row == rows)
                {
                    var cost = -Tightest(gap, starts, width, cardWidth);
                    for (var r = 1; r < rows; r++)
                    {
                        cost += gap[starts[r]] ? 0f : SplitInSuit;
                        // Of two equal splits, the one with the longer row in front.
                        var back = starts[r] - starts[r - 1];
                        var front = (r + 1 < rows ? starts[r + 1] : count) - starts[r];
                        cost += Math.Max(0, back - front) * 0.01f;
                    }

                    if (cost < bestCost - 0.0001f)
                    {
                        bestCost = cost;
                        best = (int[])starts.Clone();
                    }

                    return;
                }

                for (var p = from; p <= places.Count - (rows - row); p++)
                {
                    starts[row] = places[p];
                    Try(row + 1, p + 1);
                }
            }

            Try(1, 0);
            return best;
        }

        private static HandLayout Place(bool[] gap, int[] starts, float strip, float room, float cardWidth, float cardHeight, float peek, bool grouped)
        {
            var count = gap.Length;
            var rows = starts.Length;
            var slots = new Slot[count];
            var arc = rows == 1 && count > 1;
            var tilt = arc ? Math.Min(MaxTilt, 1.1f * count) : 0f;
            var drop = arc ? Math.Min(MaxDrop, 4f * count) : 0f;
            for (var row = 0; row < rows; row++)
            {
                var from = starts[row];
                var to = row + 1 < rows ? starts[row + 1] : count;
                var width = cardWidth;
                for (var i = from + 1; i < to; i++)
                {
                    width += strip + (gap[i] ? SuitGap * cardWidth : 0f);
                }

                var x = (room - width) / 2f;
                for (var i = from; i < to; i++)
                {
                    if (i > from)
                    {
                        x += strip + (gap[i] ? SuitGap * cardWidth : 0f);
                    }

                    var next = i + 1 < to ? strip + (gap[i + 1] ? SuitGap * cardWidth : 0f) : cardWidth;
                    // -1 at the row's left end, 1 at its right.
                    var along = width > cardWidth ? (x + cardWidth / 2f - room / 2f) / ((width - cardWidth) / 2f) : 0f;
                    slots[i] = new Slot(row, x, row * peek + along * along * drop, along * tilt, Math.Min(next, cardWidth));
                }
            }

            return new HandLayout(slots, rows, strip, (rows - 1) * peek + cardHeight + drop, cardWidth, cardHeight, grouped);
        }
    }
}

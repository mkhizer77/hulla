using System.Collections.Generic;
using System.Linq;
using Hulla.Presentation.TableKit;
using NUnit.Framework;

namespace Hulla.Presentation.Tests
{
    /// <summary>The hand's layout sums (GDD 14.4): every index showing, suits apart, rows for a long hand.</summary>
    public sealed class HandLayoutTests
    {
        private const float Phone = 1080f;
        private const float Card = HandView.NormalCardWidth;
        private const float Tall = Card * HandView.CardAspect;

        /// <summary>The first cards of each suit, suit by suit: a hand sorted by suit.</summary>
        private static List<string> BySuit(params int[] counts)
        {
            var hand = new List<string>();
            for (var suit = 0; suit < counts.Length; suit++)
            {
                for (var i = 0; i < counts[suit]; i++)
                {
                    hand.Add("AKQJT98765432"[i].ToString() + "SHCD"[suit]);
                }
            }

            return hand;
        }

        private static List<string> Spread(int count)
        {
            var each = count / 4;
            return BySuit(each + (count % 4 > 0 ? 1 : 0), each + (count % 4 > 1 ? 1 : 0), each + (count % 4 > 2 ? 1 : 0), each);
        }

        private static HandLayout Lay(IReadOnlyList<string> cards, float room = Phone, float card = Card, int maxRows = HandLayout.MaxRows) =>
            HandLayout.For(cards, room, card, card * HandView.CardAspect, HandLayout.MinStripFor(card), HandLayout.PeekFor(card * HandView.CardAspect), maxRows);

        [Test]
        public void EveryCardKeepsItsIndexStripAndStaysOnThePhoneAtEveryHandSize()
        {
            foreach (var card in new[] { HandView.NormalCardWidth, HandView.LargeCardWidth })
            {
                // Three rows of whole indices hold 36 normal cards on a phone, 30 large ones.
                var most = card > Card ? 30 : 36;
                for (var count = 1; count <= 52; count++)
                {
                    var layout = Lay(Spread(count), Phone, card);
                    Assert.AreEqual(count, layout.Slots.Count);
                    Assert.LessOrEqual(layout.Rows, HandLayout.MaxRows);
                    foreach (var slot in layout.Slots)
                    {
                        Assert.GreaterOrEqual(slot.X, HandLayout.RowMargin - 0.01f, count + " cards: starts on the screen");
                        Assert.LessOrEqual(slot.X + card, Phone - HandLayout.RowMargin + 0.01f, count + " cards: ends on the screen");
                        if (count <= most)
                        {
                            Assert.GreaterOrEqual(slot.Visible, HandLayout.MinStripFor(card) - 0.01f, count + " cards: the index shows");
                        }
                    }
                }
            }
        }

        [Test]
        public void AShortHandIsOneArcedRowAndStillOverlaps()
        {
            var layout = Lay(BySuit(2, 2, 2, 1));
            Assert.AreEqual(1, layout.Rows);
            Assert.LessOrEqual(layout.Strip, Card * HandLayout.WidestStrip + 0.01f);
            Assert.Less(layout.Slots[0].Tilt, 0f, "the left end leans left");
            Assert.Greater(layout.Slots[6].Tilt, 0f, "the right end leans right");
            Assert.Less(System.Math.Abs(layout.Slots[3].Tilt), 1.5f, "the middle card stands nearly straight");
            Assert.Greater(layout.Slots[0].Y, layout.Slots[3].Y, "the ends sit lower");
        }

        [Test]
        public void SuitsStandApartInAHandSortedBySuit()
        {
            var layout = Lay(BySuit(3, 3, 2, 2));
            Assert.IsTrue(layout.Grouped);
            var within = layout.Slots[1].X - layout.Slots[0].X;
            var between = layout.Slots[3].X - layout.Slots[2].X;
            Assert.AreEqual(layout.Strip, within, 0.01f);
            Assert.AreEqual(layout.Strip + HandLayout.SuitGap * Card, between, 0.01f);
            Assert.Greater(between, Card * 0.75f, "most of the suit's last card shows");
        }

        [Test]
        public void AHandSortedByRankHasNoGaps()
        {
            var hand = new List<string> { "AS", "AH", "KS", "KD", "QC", "QH", "JS", "9D" };
            var layout = Lay(hand);
            Assert.IsFalse(layout.Grouped);
            for (var i = 1; i < hand.Count; i++)
            {
                Assert.AreEqual(layout.Strip, layout.Slots[i].X - layout.Slots[i - 1].X, 0.01f);
            }
        }

        [Test]
        public void AThirteenCardHandGoesIntoTwoFlatRowsBrokenBetweenSuits()
        {
            var hand = BySuit(4, 3, 3, 3);
            var layout = Lay(hand);
            Assert.AreEqual(2, layout.Rows);
            var firstOfFront = Enumerable.Range(0, 13).First(i => layout.Slots[i].Row == 1);
            Assert.AreNotEqual(hand[firstOfFront][1], hand[firstOfFront - 1][1], "the rows break between two suits");
            Assert.IsTrue(layout.Slots.All(slot => slot.Tilt == 0f), "rows lie flat");
            Assert.AreEqual(HandLayout.PeekFor(Tall), layout.Slots[firstOfFront].Y - layout.Slots[0].Y, 0.01f, "the back row shows its indices above the front row");
            Assert.AreEqual(HandLayout.PeekFor(Tall) + Tall, layout.Height, 0.01f);
        }

        [Test]
        public void ATwentyEightCardPickUpKeepsWholeSuitsToARow()
        {
            var hand = BySuit(7, 8, 6, 7);
            var layout = Lay(hand);
            Assert.AreEqual(3, layout.Rows);
            for (var i = 1; i < hand.Count; i++)
            {
                if (layout.Slots[i].Row != layout.Slots[i - 1].Row)
                {
                    Assert.AreNotEqual(hand[i][1], hand[i - 1][1], "a row starts with a new suit");
                }
            }
        }

        [Test]
        public void ASuitTooLongForARowIsSplit()
        {
            // Thirteen large cards of one suit do not fit a phone's row with whole indices.
            var hand = BySuit(13, 5);
            var large = HandView.LargeCardWidth;
            var layout = Lay(hand, Phone, large);
            Assert.AreEqual(2, layout.Rows);
            Assert.GreaterOrEqual(layout.Strip, HandLayout.MinStripFor(large) - 0.01f);
            var front = Enumerable.Range(0, hand.Count).First(i => layout.Slots[i].Row == 1);
            Assert.AreEqual('S', hand[front][1], "the long suit runs on into the front row");
        }

        [Test]
        public void AShortScreenKeepsTheHandToTheRowsItHasRoomFor()
        {
            var layout = Lay(Spread(28), 2340f, Card, 1);
            Assert.AreEqual(1, layout.Rows);
            var peek = HandLayout.PeekFor(Tall);
            Assert.AreEqual(1, HandView.RowsFor(1040f, Tall, peek), "a phone on its side");
            Assert.AreEqual(1, HandView.RowsFor(1400f, Tall, peek), "a tablet on its side");
            Assert.AreEqual(3, HandView.RowsFor(1770f, Tall, peek), "a 16:9 phone upright");
            var large = HandView.LargeCardWidth * HandView.CardAspect;
            Assert.AreEqual(2, HandView.RowsFor(1770f, large, HandLayout.PeekFor(large)), "a 16:9 phone with large cards");
            Assert.AreEqual(3, HandView.RowsFor(2250f, large, HandLayout.PeekFor(large)), "a tall phone with large cards");
            Assert.AreEqual(3, HandView.RowsFor(0f, Tall, peek), "before the table is measured");
        }

        [Test]
        public void ABigHandInANarrowBoxStillFansInAtMostThreeRows()
        {
            // 22 cards in barely more than a card's width once stacked them one per row.
            var layout = Lay(Spread(22), 200f);
            Assert.LessOrEqual(layout.Rows, HandLayout.MaxRows);
            Assert.GreaterOrEqual(layout.Strip, 0f);
            Assert.AreEqual(22, layout.Slots.Count);
        }

        [Test]
        public void ATouchFindsTheCardWhoseStripItIsOn()
        {
            var layout = Lay(BySuit(4, 3, 3, 3));
            for (var i = 0; i < 13; i++)
            {
                var slot = layout.Slots[i];
                Assert.AreEqual(i, layout.At(slot.X + slot.Visible / 2f, slot.Y + 30f), "the index of card " + i);
            }

            Assert.AreEqual(-1, layout.At(Phone / 2f, -200f), "far above the hand");
            Assert.AreEqual(-1, layout.At(Phone / 2f, layout.Height + 200f), "far below the hand");
        }

        [Test]
        public void WhereTheFrontRowCoversTheBackRowTheFrontRowAnswers()
        {
            var layout = Lay(BySuit(4, 3, 3, 3));
            var front = Enumerable.Range(0, 13).First(i => layout.Slots[i].Row == 1);
            var slot = layout.Slots[front];
            Assert.AreEqual(front, layout.At(slot.X + 10f, slot.Y + 100f));
            Assert.AreEqual(0, layout.At(layout.Slots[0].X + 10f, layout.Slots[0].Y + 10f), "the back row's index strip");
        }

        [Test]
        public void ASlidingFingerHoldsACardFor48Dp()
        {
            // 20 cards: strips far narrower than a thumb.
            var layout = Lay(BySuit(5, 5, 5, 5));
            var held = Enumerable.Range(0, 20).First(i => layout.Slots[i].Row == layout.Rows - 1) + 2;
            var slot = layout.Slots[held];
            Assert.Less(slot.Visible, HandLayout.TouchTarget, "the strip itself is narrower than 48 dp");
            var middle = slot.X + slot.Visible / 2f;
            Assert.AreEqual(held, layout.Slide(held, middle - HandLayout.TouchTarget / 2f + 1f), "still held 24 dp to the left");
            Assert.AreEqual(held, layout.Slide(held, middle + HandLayout.TouchTarget / 2f - 1f), "still held 24 dp to the right");
            Assert.AreEqual(held + 1, layout.Slide(held, layout.Slots[held + 1].X + layout.Slots[held + 1].Visible - 1f) , "past it, the card under the finger");
            Assert.AreEqual(held - 1, layout.Slide(held, middle - HandLayout.TouchTarget / 2f - 2f));
        }

        [Test]
        public void ASlideStaysInTheRowItStartedIn()
        {
            var layout = Lay(BySuit(4, 3, 3, 3));
            var front = Enumerable.Range(0, 13).First(i => layout.Slots[i].Row == 1);
            Assert.AreEqual(front, layout.Slide(front + 1, -500f), "off the left end: the row's first card");
            Assert.AreEqual(12, layout.Slide(front, 5000f), "off the right end: the row's last card");
            Assert.AreEqual(front - 1, layout.Slide(0, 5000f), "the back row ends at its own last card");
        }
    }
}

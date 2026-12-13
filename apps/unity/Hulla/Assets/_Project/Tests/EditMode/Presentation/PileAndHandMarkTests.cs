using System.Collections.Generic;
using System.Linq;
using Hulla.Presentation.TableKit;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hulla.Presentation.Tests
{
    /// <summary>Playtest, 10 Dec: a lead that came during the trick's pause was swept off with it, and picked-up cards vanished into the hand.</summary>
    public sealed class PileAndHandMarkTests
    {
        private static (string, string, long)[] Plays(params (string Card, long Seat)[] plays) =>
            plays.Select(p => (p.Card, "P" + p.Seat, p.Seat)).ToArray();

        [Test]
        public void ALeadThatCameBeforeTheTrickLeftStaysOnTheTable()
        {
            var root = new VisualElement();
            var pile = new PileView(root);
            pile.Show(Plays(("4D", 0), ("7D", 2), ("3D", 3), ("2D", 4)), true, _ => null);
            pile.Show(Plays(("3S", 2)), false, _ => null);
            var landed = new List<string>();
            pile.CardArrived += landed.Add;

            pile.FlyTo(PileView.Flight.Discard, _ => null, new Rect(0, 0, 10, 10), new[] { "4D", "7D", "3D", "2D" });

            Assert.AreEqual(1, root.childCount, "the 3 of spades is still on the pile");
            Assert.AreEqual("3S", root.Q<CardElement>().Card);
            Assert.IsFalse(root[0].ClassListContains("pile__slot--pickup"), "it does not fly");
            CollectionAssert.AreEqual(new[] { "4D", "7D", "3D", "2D" }, landed, "the ended trick counts as landed at once");
        }

        [Test]
        public void PickedUpCardsGlowAndTheThullaCardWearsATagUntilCleared()
        {
            var root = new VisualElement();
            var hand = new HandView(root) { ThullaTag = "Thulla" };
            hand.Show(new[] { "AS", "7H", "KD", "2C" }, _ => false, false);
            hand.MarkPicked(new[] { "7H", "KD" }, "KD");
            var cards = root.Query<CardElement>().ToList();
            CollectionAssert.AreEquivalent(new[] { "7H", "KD" }, cards.Where(c => c.ClassListContains("card--picked")).Select(c => c.Card));
            var thulla = cards.Single(c => c.ClassListContains("card--got-thulla"));
            Assert.AreEqual("KD", thulla.Card);
            Assert.AreEqual("Thulla", thulla.Q<Label>(className: "card__tag")?.text);

            hand.Show(new[] { "AS", "7H", "KD", "2C" }, card => card == "AS", true);
            Assert.AreEqual(2, root.Query<CardElement>().ToList().Count(c => c.ClassListContains("card--picked")), "the marks outlive a redraw");

            hand.ClearPicked();
            Assert.AreEqual(0, root.Query<CardElement>().ToList().Count(c => c.ClassListContains("card--picked")));
            Assert.IsNull(root.Q<Label>(className: "card__tag"));
        }
    }
}

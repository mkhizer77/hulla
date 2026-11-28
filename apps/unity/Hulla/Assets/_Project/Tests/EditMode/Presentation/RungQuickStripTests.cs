using System.Collections.Generic;
using Hulla.Application.Services;
using Hulla.Application.Table;
using Hulla.Presentation.TableKit;
using NUnit.Framework;

namespace Hulla.Presentation.Tests
{
    /// <summary>The quick-chat strip at a Rung table: Rung's phrases, picked by what just happened (Rung design 5, 7, 9.3).</summary>
    public sealed class RungQuickStripTests
    {
        private static readonly ChatPhrase[] Pack =
        {
            new ChatPhrase("T01", "THULLA!", "", "thulla", "gave_thulla", ChatPhrase.Thulla),
            new ChatPhrase("T37", "Hukum chalao", "", "call", "any", ChatPhrase.Thulla),
            new ChatPhrase("T19", "Shukriya", "", "courtesy", "any"),
            new ChatPhrase("T15", "Chal chal", "", "reaction", "any"),
            new ChatPhrase("T23", "GG", "", "courtesy", "round_end"),
            new ChatPhrase("R01", "Rung bol diya!", "", "rung", "called", ChatPhrase.Rung),
            new ChatPhrase("R03", "KAAT!", "", "rung", "kaat_made", ChatPhrase.Rung),
            new ChatPhrase("R06", "Haye, kaat gaya!", "", "rung", "kaat_taken", ChatPhrase.Rung),
            new ChatPhrase("R08", "Dheri hamari!", "", "rung", "pile_taken", ChatPhrase.Rung),
            new ChatPhrase("R10", "Dheri gayi", "", "rung", "pile_lost", ChatPhrase.Rung),
            new ChatPhrase("R12", "Ek aur!", "", "rung", "one_more", ChatPhrase.Rung),
            new ChatPhrase("R14", "COURT!", "", "rung", "court", ChatPhrase.Rung),
            new ChatPhrase("R17", "Ye haath hamara", "", "rung", "deal_won", ChatPhrase.Rung),
            new ChatPhrase("R19", "Agla haath hamara", "", "rung", "deal_lost", ChatPhrase.Rung),
        };

        private static string First(string context) =>
            QuickStrip.Pick(ChatPhrase.For(Pack, ChatPhrase.Rung), context, 0)[0].Id;

        [Test]
        public void ARungTableShowsRungAndSharedPhrasesAndNeverThullasOwn()
        {
            var rung = ChatPhrase.For(Pack, ChatPhrase.Rung);
            Assert.AreEqual(12, rung.Count);
            foreach (var phrase in rung)
            {
                Assert.AreNotEqual(ChatPhrase.Thulla, phrase.Game, phrase.Id);
            }

            // The filler is shared courtesy only: Thulla's suit call is `any` too, and stays out.
            var picks = QuickStrip.Pick(rung, RungChatContext.Any, 0);
            CollectionAssert.AreEquivalent(new[] { "T19", "T15" }, new List<string> { picks[0].Id, picks[1].Id });
        }

        [Test]
        public void AThullaTableShowsNoRungPhrase()
        {
            var thulla = ChatPhrase.For(Pack, ChatPhrase.Thulla);
            Assert.AreEqual(5, thulla.Count);
            foreach (var phrase in thulla)
            {
                Assert.AreNotEqual(ChatPhrase.Rung, phrase.Game, phrase.Id);
            }
        }

        [Test]
        public void TheCallPutsTheCallPhraseFirst()
        {
            Assert.AreEqual("R01", First(RungChatContext.OnCall(0)));
        }

        [Test]
        public void AKaatByMyPairIsMadeAndByTheOtherPairIsTaken()
        {
            Assert.AreEqual("R03", First(RungChatContext.OnCut(0, 0)));
            Assert.AreEqual("R03", First(RungChatContext.OnCut(0, 2)));
            Assert.AreEqual("R06", First(RungChatContext.OnCut(0, 1)));
            Assert.AreEqual("R06", First(RungChatContext.OnCut(3, 2)));
        }

        [Test]
        public void APileIsTakenByMyPairOrLostToTheOther()
        {
            Assert.AreEqual("R08", First(RungChatContext.OnPile(2, 0)));
            Assert.AreEqual("R10", First(RungChatContext.OnPile(2, 1)));
        }

        [Test]
        public void ARunThatIsAliveShowsOneMoreUntilTheNextBeat()
        {
            Assert.AreEqual("R12", First(RungChatContext.OnTrickWon(1, true, false)!));
            Assert.AreEqual("R12", First(RungChatContext.OnLead(1, true)));
            Assert.AreEqual(RungChatContext.Any, RungChatContext.OnLead(1, false));
            // A kaat in the trick stays the talking point, and without a run nothing changes.
            Assert.IsNull(RungChatContext.OnTrickWon(1, true, true));
            Assert.IsNull(RungChatContext.OnTrickWon(1, false, false));
        }

        [Test]
        public void TheDealEndsOnACourtAWinOrALossAndTheBaziOnItsClosingLines()
        {
            Assert.AreEqual("R14", First(RungChatContext.OnDealEnd(0, true, 0, false)));
            Assert.AreEqual("R14", First(RungChatContext.OnDealEnd(0, true, 0, true)));
            Assert.AreEqual("R17", First(RungChatContext.OnDealEnd(0, false, 0, false)));
            Assert.AreEqual("R19", First(RungChatContext.OnDealEnd(1, false, 0, false)));
            Assert.AreEqual("R19", First(RungChatContext.OnDealEnd(1, true, 0, false)));
            Assert.AreEqual("T23", First(RungChatContext.OnDealEnd(1, false, 0, true)));
        }

        [Test]
        public void AWatcherKeepsTheGeneralPhrases()
        {
            Assert.AreEqual(RungChatContext.Any, RungChatContext.OnCall(null));
            Assert.AreEqual(RungChatContext.Any, RungChatContext.OnCut(null, 1));
            Assert.AreEqual(RungChatContext.Any, RungChatContext.OnPile(null, 0));
            Assert.AreEqual(RungChatContext.Any, RungChatContext.OnLead(null, true));
            Assert.IsNull(RungChatContext.OnTrickWon(null, true, false));
            Assert.AreEqual(RungChatContext.Any, RungChatContext.OnDealEnd(null, true, 0, true));
        }
    }
}

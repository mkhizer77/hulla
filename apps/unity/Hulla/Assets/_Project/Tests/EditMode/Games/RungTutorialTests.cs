using System.Collections.Generic;
using System.Linq;
using Hulla.Application.Services;
using Hulla.Application.Table;
using Hulla.Application.Tutorial;
using Hulla.Presentation.Text;
using Hulla.Protocol;
using NUnit.Framework;

namespace Hulla.Games.Rung.Tests
{
    /// <summary>The Rung tutorial: the script is a legal piece of a deal, and it plays through the normal table client.</summary>
    public sealed class RungTutorialTests
    {
        private const string Ranks = "23456789TJQKA";

        private ScriptedRungGateway _gateway = null!;
        private TableClient _client = null!;
        private readonly List<(string Id, string Outcome)> _finished = new List<(string Id, string Outcome)>();
        private readonly List<string> _coach = new List<string>();
        private readonly List<string> _cuts = new List<string>();

        private RungModel Rung => _client.Model.Rung;

        [SetUp]
        public void SetUp() => Use(RungTutorial.Steps());

        [TearDown]
        public void TearDown() => _client.Dispose();

        private void Use(IReadOnlyList<RungTutorialStep> steps)
        {
            _client?.Dispose();
            _finished.Clear();
            _coach.Clear();
            _cuts.Clear();
            _gateway = new ScriptedRungGateway(steps, () => 1_000_000);
            _client = new TableClient(_gateway, new TableTicket("tutorial", "", ""), "me", 1);
            _gateway.StepFinished += (id, outcome, _) => _finished.Add((id, outcome));
            _gateway.CoachSaid += _coach.Add;
            _gateway.MessageReceived += message =>
            {
                if (message.Payload is RungCardPlayed played && played.Cut)
                {
                    _cuts.Add(played.Card);
                }
            };
        }

        private void TickToMyTurn()
        {
            for (var i = 0; i < 20 && !_gateway.WaitingForMe; i++)
            {
                _gateway.Tick(ScriptedRungGateway.BeatSeconds);
            }

            Assert.IsTrue(_gateway.WaitingForMe, "the script reached the player's turn");
        }

        /// <summary>Runs the current step to its end with the scripted moves: the scripted suit at the call, the first lit card after it.</summary>
        private void PlayStep(RungTutorialStep step)
        {
            for (var guard = 0; guard < 200 && !_gateway.StepDone; guard++)
            {
                _gateway.Tick(ScriptedRungGateway.BeatSeconds);
                if (!_gateway.WaitingForMe)
                {
                    continue;
                }

                Assert.IsTrue(_client.Model.MyTurn, "the table shows the turn as mine");
                if (Rung.Phase == RungPhase.Call)
                {
                    var call = step.Beats.First(beat => beat.Kind == RungBeat.BeatKind.Call);
                    Assert.IsTrue(_client.CallTrump(call.Suit!.Value));
                    continue;
                }

                Assert.IsTrue(_client.PlayCard(Rung.Hand.First(Rung.IsLegal)));
            }

            Assert.IsTrue(_gateway.StepDone, "the step reached its end");
        }

        [Test]
        public void RG6_RG12_RG17_RG24_AllSixStepsRunCleanThroughTheTableClient()
        {
            var steps = RungTutorial.Steps();
            Assert.AreEqual(6, steps.Count);

            _gateway.BeginNextStep();
            Assert.IsTrue(_client.Model.IsRung);
            Assert.AreEqual(0, _client.Model.MySeat);
            Assert.AreEqual(RungPhase.Call, Rung.Phase);
            Assert.AreEqual(5, Rung.Hand.Count, "RG5: five cards before the call");
            Assert.IsNull(Rung.Trump);
            PlayStep(steps[0]);
            Assert.AreEqual('S', Rung.Trump, "RG6: the caller named the rung");
            Assert.AreEqual(13, Rung.Hand.Count, "RG8: the rest is dealt after the call");
            Assert.AreEqual(13, Rung.HandCount(2));
            Assert.AreEqual(RungPhase.Play, Rung.Phase);
            Assert.AreEqual(0, _client.Model.TurnSeat, "RG10: the caller leads");

            _gateway.BeginNextStep();
            PlayStep(steps[1]);
            Assert.AreEqual(1, Rung.LastWinner, "RG12: no rung played, the highest heart wins");
            Assert.AreEqual(1, Rung.Pile, "RG16: the trick lies in the pile");
            CollectionAssert.AreEqual(new long[] { 4, 4 }, Rung.Counts, "and nobody owns it yet");

            _gateway.BeginNextStep();
            PlayStep(steps[2]);
            Assert.AreEqual(0, Rung.LastWinner, "RG12: the only rung in the trick wins it");
            CollectionAssert.AreEqual(new[] { "6S" }, _cuts, "RG11: the kaat is the one card marked as a cut");

            _gateway.BeginNextStep();
            PlayStep(steps[3]);
            Assert.AreEqual(2, Rung.LastWinner, "RG1: the partner's Ace won it for the pair");
            Assert.AreEqual(2, _client.Model.TurnSeat, "RG13: the winner leads next");
            CollectionAssert.Contains(Rung.Hand, "KC", "the King was kept");

            _gateway.BeginNextStep();
            PlayStep(steps[4]);
            Assert.AreEqual(0, Rung.Pile, "RG17: two in a row took the pile");
            Assert.AreEqual(2, Rung.LastPile?.Tricks);
            CollectionAssert.AreEqual(new long[] { 5, 4 }, Rung.Counts);

            _gateway.BeginNextStep();
            Assert.AreEqual(1, Rung.Pile);
            Assert.AreEqual(0, Rung.RunSeat, "the player's run is alive when the last step opens");
            PlayStep(steps[5]);
            Assert.AreEqual(7, Rung.Counts[0], "RG24: seven tricks");
            Assert.IsNull(Rung.LastResult, "no result panel: the tutorial pays nothing");

            Assert.IsFalse(_gateway.HasNextStep);
            CollectionAssert.AreEqual(
                new[] { ("rung-call", "clean"), ("rung-follow", "clean"), ("rung-kaat", "clean"), ("rung-partner", "clean"), ("rung-pile", "clean"), ("rung-seven", "clean") },
                _finished);
        }

        [Test]
        public void RG6_TheCallStepAcceptsOnlyTheScriptedSuit()
        {
            _gateway.BeginNextStep();
            TickToMyTurn();
            CollectionAssert.AreEquivalent(new[] { 'S', 'H', 'C', 'D' }, Rung.CallableSuits, "RG6: all four suits are offered");

            Assert.IsTrue(_client.CallTrump('H'), "the table lets the call go out");
            Assert.IsNull(Rung.Trump, "but the script refuses it");
            Assert.AreEqual(RungTutorialText.Step1Hint, _coach[_coach.Count - 1], "the first wrong call is a hint");
            Assert.IsTrue(_gateway.WaitingForMe);
            Assert.IsTrue(_client.Model.MyTurn, "and the call is still the player's");

            Assert.IsTrue(_client.CallTrump('S'));
            Assert.AreEqual('S', Rung.Trump);
            PlayStep(RungTutorial.Steps()[0]);
            Assert.AreEqual(("rung-call", "hinted"), _finished[0]);
        }

        [Test]
        public void RG6_TwoWrongCallsAndTheCoachNamesTheRung()
        {
            _gateway.BeginNextStep();
            TickToMyTurn();
            _client.CallTrump('D');
            _client.CallTrump('C');
            Assert.IsFalse(_gateway.WaitingForMe);
            Assert.AreEqual('S', Rung.Trump);
            Assert.AreEqual(13, Rung.Hand.Count);
            PlayStep(RungTutorial.Steps()[0]);
            Assert.AreEqual(("rung-call", "coached"), _finished[0]);
        }

        [Test]
        public void RG11_AWrongCardEarnsAHintThenTheCoachPlaysTheRung()
        {
            var kaat = RungTutorial.Steps()[2];
            Use(new[] { kaat });
            _gateway.BeginNextStep();
            TickToMyTurn();
            Assert.IsFalse(_client.PlayCard("QC"), "only the scripted card is lit");

            // A refused card reaches the script as a wrong tap, whether the table or the script refused it.
            _gateway.Send(MessageTypes.PlayCard, new PlayCard { RoundId = "tutorial", ClientSeq = 9, Card = "QC" });
            Assert.AreEqual(RungTutorialText.Step3Hint, _coach[_coach.Count - 1], "the first wrong tap is a hint");
            Assert.IsTrue(_gateway.WaitingForMe, "and the player still has the turn");
            Assert.AreEqual(3, Rung.Trick.Count);

            _gateway.WrongTap();
            Assert.IsFalse(_gateway.WaitingForMe, "the second one and the coach plays the card");
            Assert.AreEqual("6S", Rung.Trick[3].Card);
            CollectionAssert.DoesNotContain(Rung.Hand, "6S");
            PlayStep(kaat);
            Assert.AreEqual(("rung-kaat", "coached"), _finished[0]);
        }

        [Test]
        public void AHintedStepIsRecordedAsHinted()
        {
            var follow = RungTutorial.Steps()[1];
            Use(new[] { follow });
            _gateway.BeginNextStep();
            TickToMyTurn();
            _gateway.WrongTap();
            Assert.AreEqual(RungTutorialText.Step2Hint, _coach[_coach.Count - 1]);
            PlayStep(follow);
            Assert.AreEqual(("rung-follow", "hinted"), _finished[0]);
        }

        [Test]
        public void RG2_NoCardAppearsTwiceInAStep()
        {
            foreach (var step in RungTutorial.Steps())
            {
                var seen = new HashSet<string>();
                var call = step.Beats.FirstOrDefault(beat => beat.Kind == RungBeat.BeatKind.Call);
                var mine = call != null ? call.Cards : step.MyHand;
                foreach (var card in mine.Concat(step.Beats.Where(beat => beat.Kind == RungBeat.BeatKind.Play).Select(beat => beat.Card)))
                {
                    Assert.AreEqual(2, card.Length, step.Id + " " + card);
                    Assert.IsTrue(Ranks.IndexOf(card[0]) >= 0 && "SHCD".IndexOf(card[1]) >= 0, step.Id + " " + card);
                    Assert.IsTrue(seen.Add(card), step.Id + " shows " + card + " twice");
                }

                if (call != null)
                {
                    Assert.AreEqual(5, step.MyHand.Count, "RG5: the call is made from five cards");
                    Assert.AreEqual(13, call.Cards.Count, "RG8: thirteen after the call");
                    CollectionAssert.IsSubsetOf(step.MyHand, call.Cards, "the five stay in the hand");
                }
                else
                {
                    Assert.AreEqual(13 - step.Counts[0] - step.Counts[1] - step.Pile, step.MyHand.Count, step.Id + ": thirteen less the tricks played");
                }
            }
        }

        [Test]
        public void RG11_RG12_RG13_EveryScriptedTrickFollowsSuitAndNamesTheRightWinner()
        {
            foreach (var step in RungTutorial.Steps())
            {
                Walk(step, (trick, beat, _, __) =>
                {
                    foreach (var cards in trick)
                    {
                        Assert.AreEqual(beat.Winner, Winner(cards, step.Trump ?? 'S'), step.Id + ": RG12 names another winner");
                    }
                });
            }
        }

        [Test]
        public void RG17_RG18_ThePileIsTakenOnlyByTheSameSeatTwiceInARow()
        {
            var takes = 0;
            foreach (var step in RungTutorial.Steps())
            {
                Walk(step, (_, beat, runSeat, pile) =>
                {
                    var twice = pile > 0 && runSeat == beat.Winner;
                    Assert.AreEqual(twice, beat.Takes, step.Id + ": the pile goes to the same seat winning twice in a row, and only then");
                    takes += beat.Takes ? 1 : 0;
                });
            }

            Assert.AreEqual(2, takes, "the pile step and the last step each end on a take");
        }

        [Test]
        public void RG24_TheLastStepEndsOnSevenAndNoEarlierStepReachesIt()
        {
            var steps = RungTutorial.Steps();
            for (var i = 0; i < steps.Count; i++)
            {
                var counts = new[] { steps[i].Counts[0], steps[i].Counts[1] };
                var pile = steps[i].Pile;
                foreach (var beat in steps[i].Beats.Where(beat => beat.Kind == RungBeat.BeatKind.Won))
                {
                    pile++;
                    if (beat.Takes)
                    {
                        counts[beat.Winner % 2] += pile;
                        pile = 0;
                    }
                }

                Assert.AreEqual(i == steps.Count - 1 ? 7 : counts[0], counts[0], steps[i].Id);
                Assert.Less(counts[1], 7, steps[i].Id);
                if (i < steps.Count - 1)
                {
                    Assert.Less(counts[0], 7, steps[i].Id + ": RG25 would have ended the deal");
                }
            }
        }

        [Test]
        public void EveryRungTutorialStringExists()
        {
            var keys = new[]
            {
                "rung.tutorial.gate", "rung.tutorial.gate_yes", "rung.tutorial.gate_no",
                "rung.tutorial.step1", "rung.tutorial.step1_hint", "rung.tutorial.step1_done",
                "rung.tutorial.step2", "rung.tutorial.step2_hint", "rung.tutorial.step2_done",
                "rung.tutorial.step3", "rung.tutorial.step3_hint", "rung.tutorial.step3_done",
                "rung.tutorial.step4", "rung.tutorial.step4_hint", "rung.tutorial.step4_done",
                "rung.tutorial.step5", "rung.tutorial.step5_hint", "rung.tutorial.step5_again", "rung.tutorial.step5_again_hint", "rung.tutorial.step5_done",
                "rung.tutorial.step6", "rung.tutorial.step6_hint", "rung.tutorial.step6_done",
                "tutorial.how_to_play", "tutorial.next", "tutorial.finish",
                "tutorial.player_you", "tutorial.player_sara", "tutorial.player_bilal", "tutorial.player_noor",
            };
            foreach (var key in keys)
            {
                Assert.IsTrue(Strings.Has(key), key);
            }

            foreach (var step in RungTutorial.Steps())
            {
                var lines = step.Beats.Where(beat => beat.Kind == RungBeat.BeatKind.Coach || beat.Kind == RungBeat.BeatKind.MyTurn || beat.Kind == RungBeat.BeatKind.Call).Select(beat => beat.Text).Append(step.Done);
                foreach (var line in lines)
                {
                    Assert.IsNotEmpty(line, step.Id);
                    StringAssert.DoesNotStartWith("rung.tutorial.", line, step.Id);
                }
            }
        }

        /// <summary>
        /// Walks a step trick by trick. Checks the order of play (RG3, RG13), that each seat plays once and
        /// that the player's allowed cards are in hand and follow suit (RG11); then hands each won trick to
        /// <paramref name="onWon"/> as one list of four cards per card the player may play, with the seat
        /// that won the trick before and the pile as it stood.
        /// </summary>
        private static void Walk(RungTutorialStep step, System.Action<List<List<(long Seat, string Card)>>, RungBeat, long?, long> onWon)
        {
            var hand = new List<string>(step.MyHand);
            var leader = step.Leader;
            var runSeat = step.Pile > 0 ? step.RunSeat : null;
            var pile = step.Pile;
            var trick = new List<(long Seat, IReadOnlyList<string> Cards)>();
            foreach (var beat in step.Beats)
            {
                switch (beat.Kind)
                {
                    case RungBeat.BeatKind.Call:
                        Assert.AreEqual(0, step.Leader, step.Id + ": RG6: the caller is the player");
                        Assert.IsNull(step.Trump, step.Id);
                        hand = new List<string>(beat.Cards);
                        break;
                    case RungBeat.BeatKind.Play:
                        Assert.AreNotEqual(0, beat.Seat, step.Id + ": the player's cards are the player's to play");
                        Assert.AreEqual((leader + trick.Count) % 4, beat.Seat, step.Id + ": RG3: out of turn " + beat.Card);
                        if (trick.Count > 0)
                        {
                            // A scripted seat always follows; a seat that could not would need a hand we do not show.
                            Assert.AreEqual(trick[0].Cards[0][1], beat.Card[1], step.Id + ": RG11: " + beat.Card + " does not follow");
                        }

                        trick.Add((beat.Seat, new[] { beat.Card }));
                        break;
                    case RungBeat.BeatKind.MyTurn:
                        Assert.AreEqual((leader + trick.Count) % 4, 0, step.Id + ": RG3: the player's turn comes out of order");
                        var allowed = beat.Legal ?? (hand.Any(card => card[1] == beat.Suit) ? hand.Where(card => card[1] == beat.Suit).ToList() : hand);
                        Assert.IsNotEmpty(allowed, step.Id);
                        CollectionAssert.IsSubsetOf(allowed, hand, step.Id + ": a lit card is not in the hand");
                        if (trick.Count > 0 && hand.Any(card => card[1] == trick[0].Cards[0][1]))
                        {
                            Assert.IsTrue(allowed.All(card => card[1] == trick[0].Cards[0][1]), step.Id + ": RG11: the player must follow suit");
                        }

                        trick.Add((0, allowed.ToList()));
                        hand.Remove(allowed[0]);
                        break;
                    case RungBeat.BeatKind.Won:
                        Assert.AreEqual(4, trick.Count, step.Id + ": a trick is four cards");
                        Assert.IsNotNull(step.Trump, step.Id + ": a trick needs a rung");
                        var mine = trick.First(play => play.Seat == 0).Cards;
                        var versions = mine.Select(card => trick.Select(play => (play.Seat, play.Seat == 0 ? card : play.Cards[0])).ToList()).ToList();
                        onWon(versions, beat, runSeat, pile);
                        pile = beat.Takes ? 0 : pile + 1;
                        runSeat = beat.Takes ? null : beat.Winner;
                        leader = beat.Winner;
                        trick.Clear();
                        break;
                }
            }

            Assert.IsEmpty(trick, step.Id + ": the step ends between tricks");
        }

        /// <summary>RG12: the highest rung wins; with no rung played, the highest card of the led suit.</summary>
        private static long Winner(List<(long Seat, string Card)> trick, char trump)
        {
            var led = trick[0].Card[1];
            var best = trick[0];
            foreach (var play in trick.Skip(1))
            {
                var suit = play.Card[1];
                var bestSuit = best.Card[1];
                var beats = suit == bestSuit
                    ? Ranks.IndexOf(play.Card[0]) > Ranks.IndexOf(best.Card[0])
                    : suit == trump && bestSuit != trump;
                if (beats && (suit == led || suit == trump))
                {
                    best = play;
                }
            }

            return best.Seat;
        }
    }
}

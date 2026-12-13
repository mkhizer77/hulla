using System.Collections.Generic;
using Hulla.Application.Services;
using Hulla.Application.Table;
using Hulla.Protocol;
using NUnit.Framework;

namespace Hulla.Application.Tests
{
    /// <summary>
    /// A player who wins a trick with their last card draws (R26, R28, R38). Only the drawer and the seat
    /// drawn from receive the private draw; every other seat works it out from the trick's end, so the
    /// table can be told and the counts stay right (playtest, 10 Dec).
    /// </summary>
    public sealed class TableDrawTests
    {
        private static TrickResolved Resolved(long? picker, long nextLeader, IList<long> counts, IList<string>? cards = null, IList<long>? escapes = null)
        {
            var escaped = new List<Escape>();
            foreach (var seat in escapes ?? new List<long>())
            {
                escaped.Add(new Escape { RoundId = "r1", Seat = seat, Rank = 1 });
            }

            return new TrickResolved
            {
                RoundId = "r1",
                Cards = new List<string>(cards ?? new List<string>()),
                Escapes = escaped,
                HandCounts = new List<long>(counts),
                Picker = picker,
                NextLeader = nextLeader,
                LedSuit = Suit.D,
            };
        }

        private static TableModel Model(long mySeat, IList<string> hand) =>
            Apply(new TableModel(Messages.Me), Messages.TableState(1, hand, mySeat: mySeat, seats: 5));

        private static TableModel Apply(TableModel model, ServerMessage message)
        {
            model.Apply(message);
            return model;
        }

        private static ServerMessage Trick(TrickResolved resolved) => new ServerMessage(MessageTypes.TrickResolved, 5, resolved);

        private static ServerMessage Draw(long seat, string card, Source source, long? from) =>
            new ServerMessage(MessageTypes.PrivateDraw, 5, new PrivateDraw { RoundId = "r1", Seat = seat, Card = card, Source = source, From = from, AutoLead = true });

        [Test]
        public void R26_EverySeatLearnsThatTheWinnerDrawsFromTheDiscard()
        {
            var model = Model(3, new[] { "5H", "TH", "KH", "5C", "7C", "6C" });
            model.Apply(Trick(Resolved(null, 2, new long[] { 11, 0, 0, 6, 6 }, new[] { "4D", "7D", "3D", "2D" })));
            Assert.IsNotNull(model.Draw);
            Assert.AreEqual(2, model.Draw!.Seat);
            Assert.AreEqual(Source.Discard, model.Draw.Source);
            Assert.IsNull(model.Draw.From);
            Assert.IsNull(model.Draw.Card, "the card stays the drawer's until it is led");
            Assert.AreEqual(1, model.HandCount(2), "the drawer holds the drawn card");
            Assert.AreEqual(3, model.DiscardCount, "the drawn card left the discard");
        }

        [Test]
        public void R26_TheDrawerCountsTheDrawOnceAndSeesTheCard()
        {
            var model = Model(2, new[] { "7D" });
            model.Apply(Messages.MoveApplied(4, 2, "7D"));
            model.Apply(Trick(Resolved(null, 2, new long[] { 11, 0, 0, 6, 6 }, new[] { "4D", "7D", "3D", "2D" })));
            model.Apply(Draw(2, "3S", Source.Discard, null));
            Assert.AreEqual(1, model.HandCount(2));
            Assert.AreEqual(3, model.DiscardCount);
            CollectionAssert.AreEqual(new[] { "3S" }, model.Hand);
            Assert.AreEqual("3S", model.Draw!.Card);
        }

        [Test]
        public void R38_InTheEndgameTheCardComesFromTheOpponentsHand()
        {
            var model = Model(0, new[] { "4H", "JC", "9S", "2D", "KH" });
            model.Apply(Trick(Resolved(null, 3, new long[] { 5, 0, 0, 0, 0 })));
            Assert.AreEqual(Source.Opponent, model.Draw!.Source);
            Assert.AreEqual(0, model.Draw.From);
            model.Apply(Draw(3, "JC", Source.Opponent, 0));
            Assert.AreEqual(1, model.HandCount(3));
            Assert.AreEqual(4, model.HandCount(0), "the card left my hand once");
            CollectionAssert.DoesNotContain(model.Hand, "JC");
        }

        [Test]
        public void R28_DrawNextPlayerTakesFromTheNextSeatWithCards()
        {
            var resolved = Resolved(null, 1, new long[] { 4, 0, 0, 3, 2 });
            var draw = TableModel.InferDraw(resolved, new ThullaRules { EmptyHandLeader = EmptyHandLeader.DrawNextPlayer });
            Assert.AreEqual(Source.NextPlayer, draw!.Source);
            Assert.AreEqual(3, draw.From, "seat 2 has no cards, so seat 3 is next");
        }

        [Test]
        public void NoDrawWhenThePilesWasPickedUpTheLeaderEscapedOrNobodyElseHoldsCards()
        {
            Assert.IsNull(TableModel.InferDraw(Resolved(2, 2, new long[] { 4, 3, 0, 2, 2 }), null), "a pick-up");
            Assert.IsNull(TableModel.InferDraw(Resolved(null, 2, new long[] { 4, 3, 0, 2, 2 }, escapes: new long[] { 2 }), null), "the leader escaped (R28 instantExit)");
            Assert.IsNull(TableModel.InferDraw(Resolved(null, 2, new long[] { 0, 0, 0, 0, 0 }), null), "E30: the leader is left alone");
            Assert.IsNull(TableModel.InferDraw(Resolved(null, 2, new long[] { 4, 3, 2, 2, 2 }), null), "the leader still holds cards");
        }

        [Test]
        public void ANewRoundForgetsTheLastDraw()
        {
            var model = Model(3, new[] { "5H" });
            model.Apply(Trick(Resolved(null, 2, new long[] { 11, 0, 0, 1, 6 })));
            model.Apply(new ServerMessage(MessageTypes.RoundStart, 6, new RoundStart { RoundId = "r2", SeatCount = 5, DealerSeat = 0, LeaderSeat = 1, HandCounts = new List<long> { 11, 11, 10, 10, 10 }, Commitment = "c", RulesVersion = "1.0.0" }));
            Assert.IsNull(model.Draw);
        }
    }
}

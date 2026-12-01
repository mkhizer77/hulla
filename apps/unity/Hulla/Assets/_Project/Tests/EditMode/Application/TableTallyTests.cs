using System.Collections.Generic;
using Hulla.Application.Services;
using Hulla.Application.Table;
using Hulla.Protocol;
using NUnit.Framework;

namespace Hulla.Application.Tests
{
    /// <summary>The Thulla Score sheet's Bhabhi tally (design: Scoreboard) lives on the table's model, not its view.</summary>
    public sealed class TableTallyTests
    {
        private static ServerMessage End(long seq, string roundId, long bhabhiSeat) =>
            new ServerMessage(MessageTypes.RoundEnd, seq, new RoundEnd
            {
                RoundId = roundId,
                BhabhiSeat = bhabhiSeat,
                BhabhiCards = 2,
                EscapeOrder = new List<long>(),
                Points = new List<long>(),
                Stats = new List<SeatStats>(),
            });

        [Test]
        public void TheTallyLastsThroughTheLobbyBetweenRounds()
        {
            var model = new TableModel(Messages.Me);
            model.Apply(Messages.TableState(5, new[] { "AS" }));
            model.Apply(End(6, "r1", 2));
            // Back to the lobby: a fresh table_state with no round, as the server sends between rounds.
            model.Apply(Messages.TableState(7));
            model.Apply(Messages.TableState(8, new[] { "KS" }));
            model.Apply(End(9, "r2", 2));
            model.Apply(End(9, "r2", 2));
            Assert.AreEqual(2, model.ThullaRoundsPlayed);
            Assert.AreEqual(2, model.BhabhiCount("user-2"));
            Assert.AreEqual(0, model.BhabhiCount(Messages.Me));
        }

        [Test]
        public void ARejoinTakesTheCountsFromTheServersSeries()
        {
            var state = Messages.TableState(5);
            ((TableState)state.Payload).Series = new SeriesState
            {
                RoundsPlayed = 3,
                LoserTally = new List<long> { 0, 1, 2, 0 },
                Points = new List<long> { 0, 0, 0, 0 },
            };
            var model = new TableModel(Messages.Me);
            model.Apply(state);
            Assert.AreEqual(3, model.ThullaRoundsPlayed);
            Assert.AreEqual(1, model.BhabhiCount("user-1"));
            Assert.AreEqual(2, model.BhabhiCount("user-2"));
            model.Apply(End(6, "r4", 1));
            Assert.AreEqual(4, model.ThullaRoundsPlayed);
            Assert.AreEqual(2, model.BhabhiCount("user-1"));
        }
    }
}

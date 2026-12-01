using System.Collections.Generic;
using Hulla.Application.Analytics;
using Hulla.Application.Table;
using Hulla.Composition;
using Hulla.Protocol;
using NUnit.Framework;

namespace Hulla.Application.Tests
{
    public sealed class AnalyticsTrackerTests
    {
        private sealed class Sink : IAnalyticsSink
        {
            public readonly List<AnalyticsEvent> Events = new List<AnalyticsEvent>();

            public void Send(IReadOnlyList<AnalyticsEvent> batch) => Events.AddRange(batch);

            public void Identify(string? userId, IReadOnlyDictionary<string, object> properties)
            {
            }

            public void Forget()
            {
            }
        }

        private Sink _sink = null!;
        private AnalyticsClient _analytics = null!;
        private FakeGateway _gateway = null!;
        private AnalyticsTracker _tracker = null!;

        [SetUp]
        public void SetUp()
        {
            _sink = new Sink();
            _analytics = new AnalyticsClient(_sink);
            _analytics.SetConsent(true);
            _gateway = new FakeGateway();
            var client = new TableClient(_gateway, new Services.TableTicket("m1", "ABC123", "t_ABC123"), Messages.Me, 100);
            _tracker = new AnalyticsTracker(_analytics, client, _ => false);
        }

        [TearDown]
        public void TearDown() => _tracker.Dispose();

        [Test]
        public void ARoundJoinedMidwayEndsWithItsSeatsAndIsMarkedRejoined()
        {
            _gateway.Deliver(Messages.TableState(5, new[] { "AS", "2H" }, mySeat: 2, seats: 5));
            _gateway.Deliver(Messages.MoveApplied(6, 2, "AS"));
            _gateway.Deliver(RoundEnd(7, bhabhiSeat: 0, 2, 1));

            var end = Last("round_end");
            Assert.AreEqual(5L, end["seats"]);
            Assert.AreEqual(5L, end["humans"]);
            Assert.AreEqual(1L, end["moves"]);
            Assert.AreEqual(1L, end["rank"]);
            Assert.AreEqual(true, end["rejoined"]);
            Assert.Less((double)end["duration"], 60.0, "the round is timed from the rejoin, not from the app's start");
            Assert.IsNull(Find("round_start"), "a rejoin sends no round_start");
        }

        [Test]
        public void ARoundSeenFromItsStartIsNotMarkedRejoined()
        {
            _gateway.Deliver(Messages.TableState(5, mySeat: 2));
            _gateway.Deliver(new Services.ServerMessage(MessageTypes.RoundStart, 6, new RoundStart
            {
                RoundId = "r1",
                SeatCount = 4,
                HandCounts = new List<long> { 13, 13, 13, 13 },
            }));
            _gateway.Deliver(RoundEnd(7, bhabhiSeat: 2, 0, 1, 3));

            var end = Last("round_end");
            Assert.AreEqual(4L, end["seats"]);
            Assert.AreEqual(true, end["lost"]);
            Assert.IsFalse(end.ContainsKey("rejoined"));
            Assert.IsNotNull(Find("round_start"));
        }

        [Test]
        public void LeavingARejoinedRoundSaysItWasInTheRound()
        {
            _gateway.Deliver(Messages.TableState(5, new[] { "AS" }, mySeat: 1));
            _tracker.Left("left");
            Assert.AreEqual("round", Last("table_leave")["phase"]);
        }

        private static Services.ServerMessage RoundEnd(long seq, long bhabhiSeat, params long[] escapeOrder) =>
            new Services.ServerMessage(MessageTypes.RoundEnd, seq, new RoundEnd
            {
                RoundId = "r1",
                BhabhiSeat = bhabhiSeat,
                BhabhiCards = 3,
                EscapeOrder = new List<long>(escapeOrder),
                Points = new List<long>(),
                Stats = new List<SeatStats>(),
            });

        private IReadOnlyDictionary<string, object>? Find(string name)
        {
            _analytics.Flush();
            return _sink.Events.FindLast(e => e.Name == name)?.Parameters;
        }

        private IReadOnlyDictionary<string, object> Last(string name)
        {
            var found = Find(name);
            Assert.IsNotNull(found, name + " was sent");
            return found!;
        }
    }
}

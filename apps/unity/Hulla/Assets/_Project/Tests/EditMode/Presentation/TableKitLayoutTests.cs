using Hulla.Presentation.TableKit;
using NUnit.Framework;

namespace Hulla.Presentation.Tests
{
    public sealed class TableKitLayoutTests
    {
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        [TestCase(6)]
        [TestCase(7, Description = "a watcher at a six-seat table sees all six")]
        public void OpponentsReadLeftToRightInPlayOrderAndStayOnScreen(int seats)
        {
            var previous = -1f;
            for (var i = 0; i < seats - 1; i++)
            {
                var at = SeatArc.Position(seats, i);
                Assert.Greater(at.x, previous, "seat after the player sits furthest left");
                Assert.That(at.x, Is.InRange(0.05f, 0.95f));
                Assert.That(at.y, Is.InRange(0.05f, 0.95f));
                previous = at.x;
            }
        }

        [Test]
        public void SeatIndexCountsFromTheSeatAfterThePlayer()
        {
            Assert.AreEqual(0, SeatArc.IndexOf(3, 2, 4));
            Assert.AreEqual(1, SeatArc.IndexOf(0, 2, 4));
            Assert.AreEqual(2, SeatArc.IndexOf(1, 2, 4));
        }
    }
}

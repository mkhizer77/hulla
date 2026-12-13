using Hulla.Application.Table;
using NUnit.Framework;

namespace Hulla.Games.Thulla.Tests
{
    public sealed class ThullaCardOfTests
    {
        [Test]
        public void TheThullaIsTheCardOfAnotherSuit()
        {
            var trick = new[] { new TrickPlay(2, "3S"), new TrickPlay(3, "5H") };
            Assert.AreEqual("5H", ThullaTableView.ThullaCardOf(trick));
            Assert.IsNull(ThullaTableView.ThullaCardOf(new[] { new TrickPlay(0, "4D"), new TrickPlay(1, "7D") }));
            Assert.IsNull(ThullaTableView.ThullaCardOf(new TrickPlay[0]));
        }
    }
}

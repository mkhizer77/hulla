using Hulla.Application.Tutorial;
using NUnit.Framework;

namespace Hulla.Application.Tests
{
    /// <summary>The first session's questions after the age and the name (GDD 17.2, 23.6).</summary>
    public sealed class FirstLaunchTests
    {
        [Test]
        public void ConsentComesFirstThenTheTutorialQuestionEachUntilAnswered()
        {
            Assert.AreEqual(FirstLaunch.Step.Consent, FirstLaunch.Next(null, false));
            Assert.AreEqual(FirstLaunch.Step.Consent, FirstLaunch.Next(null, true), "a returning player who never answered");
            Assert.AreEqual(FirstLaunch.Step.KnowThulla, FirstLaunch.Next(false, false), "a tutorial cut short is offered again");
            Assert.AreEqual(FirstLaunch.Step.None, FirstLaunch.Next(true, true));
        }

        [Test]
        public void RungIsAskedOutsideADealOnlyForASeatedPlayerWhoNeverAnswered()
        {
            Assert.IsTrue(FirstLaunch.AskRung(rungSeen: false, seated: true, inDeal: false));
            Assert.IsFalse(FirstLaunch.AskRung(rungSeen: true, seated: true, inDeal: false));
            Assert.IsFalse(FirstLaunch.AskRung(rungSeen: false, seated: false, inDeal: false), "not a watcher");
            Assert.IsFalse(FirstLaunch.AskRung(rungSeen: false, seated: true, inDeal: true), "not over a live deal");
        }
    }
}

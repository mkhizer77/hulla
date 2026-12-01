using System;
using Hulla.Application.Age;
using NUnit.Framework;

namespace Hulla.Application.Tests
{
    /// <summary>The first-launch age question (GDD 24.6, #87), counted as the server counts it.</summary>
    public sealed class AgeRulesTests
    {
        private static readonly DateTime Now = new DateTime(2026, 11, 9, 0, 0, 0, DateTimeKind.Utc);

        [Test]
        public void AYearCountsAsTheYoungestAgeItAllows()
        {
            Assert.AreEqual(15, AgeRules.YoungestAge(2010, Now));
            Assert.IsTrue(AgeRules.TooYoung(2013, Now), "could still be 12");
            Assert.IsFalse(AgeRules.TooYoung(2012, Now));
        }

        [Test]
        public void OnlyRealYearsAreAccepted()
        {
            Assert.IsTrue(AgeRules.Valid(1990, Now));
            Assert.IsFalse(AgeRules.Valid(1899, Now));
            Assert.IsFalse(AgeRules.Valid(2027, Now));
        }

        [Test]
        public void NoYearCountsAsUnderEighteen()
        {
            Assert.IsTrue(AgeRules.UnderEighteen(null, Now));
            Assert.IsTrue(AgeRules.UnderEighteen(2008, Now));
            Assert.IsFalse(AgeRules.UnderEighteen(2007, Now));
        }

        [Test]
        public void AnAgeCountsAsGivenAndOneMoreOnEachAnniversaryNeverOlder()
        {
            // As the server's ageNow (OQ-076): a 17 stays 17 until a full year has passed, not 1 January.
            Assert.AreEqual(17, AgeRules.AgeNow(17, Now, Now));
            Assert.AreEqual(17, AgeRules.AgeNow(17, Now, new DateTime(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc)));
            Assert.AreEqual(17, AgeRules.AgeNow(17, Now, new DateTime(2027, 11, 8, 0, 0, 0, DateTimeKind.Utc)));
            Assert.AreEqual(18, AgeRules.AgeNow(17, Now, new DateTime(2027, 11, 9, 0, 0, 0, DateTimeKind.Utc)));
            Assert.AreEqual(Now, AgeRules.FromDay(AgeRules.Day(Now)), "the date survives the device's whole-day store");
        }

        [Test]
        public void OnlyTwoDigitAgesAreAcceptedAndUnderThirteenIsTooYoung()
        {
            Assert.IsFalse(AgeRules.ValidAge(0));
            Assert.IsTrue(AgeRules.ValidAge(1));
            Assert.IsTrue(AgeRules.ValidAge(99));
            Assert.IsFalse(AgeRules.ValidAge(100));
            Assert.IsTrue(AgeRules.AgeTooYoung(12));
            Assert.IsFalse(AgeRules.AgeTooYoung(13));
        }
    }
}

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
        public void AnAgeBecomesTheYearTheServerCountsAsThatAge()
        {
            // The server counts the youngest age a year allows (services/age.ts): the year sent must give the age typed.
            foreach (var age in new[] { 13, 16, 18, 40 })
            {
                var year = AgeRules.BirthYearForAge(age, Now);
                Assert.AreEqual(age, AgeRules.YoungestAge(year, Now), "age " + age);
                Assert.IsTrue(AgeRules.Valid(year, Now));
            }

            Assert.IsFalse(AgeRules.TooYoung(AgeRules.BirthYearForAge(13, Now), Now), "13 may play");
            Assert.IsTrue(AgeRules.UnderEighteen(AgeRules.BirthYearForAge(17, Now), Now));
            Assert.IsFalse(AgeRules.UnderEighteen(AgeRules.BirthYearForAge(18, Now), Now));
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

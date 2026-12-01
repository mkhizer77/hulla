using System;

namespace Hulla.Application.Age
{
    /// <summary>
    /// The age question at first launch (GDD 24.6, 25.4, #87). The player gives their age, which counts
    /// as given and one more each year from the day it was given (OQ-076). Older installs kept a birth
    /// year, which counts as the youngest age it allows, as the server does (`services/age.ts`).
    /// </summary>
    public static class AgeRules
    {
        public const int MinimumAge = 13;
        public const int AdultAge = 18;
        public const int EarliestYear = 1900;

        /// <summary>The field takes two digits.</summary>
        public const int OldestAge = 99;

        public static int YoungestAge(int birthYear, DateTime utcNow) => utcNow.Year - birthYear - 1;

        public static bool Valid(int birthYear, DateTime utcNow) => birthYear >= EarliestYear && birthYear <= utcNow.Year;

        public static bool ValidAge(int age) => age >= 1 && age <= OldestAge;

        /// <summary>
        /// The age now for an age given on <paramref name="givenUtc"/>: one more on each anniversary of the
        /// answer, so it is never older than the player can be (OQ-076, as the server's `ageNow`).
        /// </summary>
        public static int AgeNow(int ageGiven, DateTime givenUtc, DateTime utcNow)
        {
            var years = utcNow.Year - givenUtc.Year;
            if (utcNow.Month < givenUtc.Month || (utcNow.Month == givenUtc.Month && utcNow.Day < givenUtc.Day))
            {
                years--;
            }

            return ageGiven + Math.Max(0, years);
        }

        /// <summary>Whole UTC days since 1970, how the answer's date is kept on the device.</summary>
        public static int Day(DateTime utc) => (int)(utc - DateTime.UnixEpoch).TotalDays;

        public static DateTime FromDay(int day) => DateTime.UnixEpoch.AddDays(day);

        public static bool TooYoung(int birthYear, DateTime utcNow) => YoungestAge(birthYear, utcNow) < MinimumAge;

        public static bool AgeTooYoung(int age) => age < MinimumAge;

        /// <summary>No year yet counts as under 18.</summary>
        public static bool UnderEighteen(int? birthYear, DateTime utcNow) =>
            birthYear == null || YoungestAge(birthYear.Value, utcNow) < AdultAge;
    }
}

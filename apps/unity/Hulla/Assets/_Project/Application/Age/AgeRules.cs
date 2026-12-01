using System;

namespace Hulla.Application.Age
{
    /// <summary>
    /// The age question at first launch (GDD 24.6, 25.4, #87). The player gives their age; the server
    /// keeps a birth year. A year gives two possible ages, so the rules use the youngest, as the server
    /// does (`services/age.ts`), and the year sent for an age is the one whose youngest age is that age.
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
        /// The birth year the server is told for an age typed today: the server then counts exactly that
        /// age until the year ends, and one more from 1 January (OQ-075: up to a year early at the lines).
        /// </summary>
        public static int BirthYearForAge(int age, DateTime utcNow) => utcNow.Year - age - 1;

        public static bool TooYoung(int birthYear, DateTime utcNow) => YoungestAge(birthYear, utcNow) < MinimumAge;

        public static bool AgeTooYoung(int age) => age < MinimumAge;

        /// <summary>No year yet counts as under 18.</summary>
        public static bool UnderEighteen(int? birthYear, DateTime utcNow) =>
            birthYear == null || YoungestAge(birthYear.Value, utcNow) < AdultAge;
    }
}

namespace Hulla.Application.Tutorial
{
    /// <summary>
    /// The first session's questions (GDD 17.2, 23.6) in order, after the age and the name: the analytics
    /// consent, so the first session's events are counted, then "Do you know Bhabhi?". Each is asked
    /// until answered, so a tutorial cut short by closing the app is offered again. A player who came in
    /// on a link goes to the table first and gets them on the first return to Home.
    /// </summary>
    public static class FirstLaunch
    {
        public enum Step
        {
            None,
            Consent,
            KnowThulla,
        }

        /// <param name="consent">The analytics answer; null until asked.</param>
        /// <param name="tutorialSeen">"Do you know Bhabhi?" answered, or the tutorial finished.</param>
        public static Step Next(bool? consent, bool tutorialSeen) =>
            consent == null ? Step.Consent : !tutorialSeen ? Step.KnowThulla : Step.None;

        /// <summary>
        /// "Do you know Rung?" for a seated player who never answered it on Rung's page (invited to a Rung
        /// room, or the host switched the room): in the lobby or between deals, never during one, where the
        /// sheet would cover the call and the cards while the turn timer runs (playtest, 9 Dec). Not for a
        /// watcher.
        /// </summary>
        public static bool AskRung(bool rungSeen, bool seated, bool inDeal) => !rungSeen && seated && !inDeal;
    }
}

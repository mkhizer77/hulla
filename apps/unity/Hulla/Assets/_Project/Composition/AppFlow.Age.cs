using System;
using Hulla.Application.Age;
using Hulla.Presentation.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hulla.Composition
{
    /// <summary>
    /// The age question (GDD 24.6, 25.4, #87): "How old are you?" before anything else on the first
    /// launch, with the line that Hulla is for players 13 and over and two answers, 13 to 17 and 18 or
    /// older (owner, 10 Dec). 13 to 17 counts as 13, so every limit for younger players applies (no
    /// voice or free text with strangers, contextual ads only); 18 or older counts as 18. "I'm under
    /// 13" asks once more, then the app stays closed on this phone.
    /// </summary>
    public sealed partial class AppFlow
    {
        /// <summary>The age sent for "13 to 17": the youngest who may play, so all the younger limits apply.</summary>
        private const int TeenAnswer = 13;

        /// <summary>Asks once; false when the player is under 13.</summary>
        private Awaitable<bool> AskAgeAsync()
        {
            var answered = new AwaitableCompletionSource<bool>();
            ShowAgeQuestion(answered);
            return answered.Awaitable;
        }

        private void ShowAgeQuestion(AwaitableCompletionSource<bool> answered)
        {
            var plate = _shell.ShowGate(UiText.AgeTitle);
            plate.Add(Line(UiText.AgeLine, "gate__line"));
            void Answer(int age)
            {
                _shell.CloseGate();
                _app.Settings.AgeGiven = age;
                _app.Settings.AgeGivenDay = AgeRules.Day(DateTime.UtcNow);
                _app.Ads.UnderEighteen = age < AgeRules.AdultAge;
                answered.SetResult(true);
            }

            var teen = new Button(() => Answer(TeenAnswer)) { text = UiText.AgeTeen };
            teen.AddToClassList("gate__go");
            teen.AddToClassList("gate__go--answer");
            plate.Add(teen);
            var adult = new Button(() => Answer(AgeRules.AdultAge)) { text = UiText.AgeAdult };
            adult.AddToClassList("gate__go");
            adult.AddToClassList("gate__go--answer");
            plate.Add(adult);
            var under = new Button(() => ConfirmYoung(answered)) { text = UiText.AgeUnder };
            under.AddToClassList("gate__link");
            plate.Add(under);
        }

        /// <summary>"You're under 13. Is that right?": Yes closes the app on this phone, Change it asks again.</summary>
        private void ConfirmYoung(AwaitableCompletionSource<bool> answered)
        {
            var plate = _shell.ShowGate(UiText.AgeConfirmUnder);
            var row = new VisualElement();
            row.AddToClassList("gate__row");
            var change = new Button(() => ShowAgeQuestion(answered)) { text = UiText.AgeChange };
            change.AddToClassList("gate__small");
            row.Add(change);
            plate.Add(row);
            var yes = new Button(() =>
            {
                _shell.CloseGate();
                _app.Settings.AgeBlocked = true;
                answered.SetResult(false);
            }) { text = UiText.AgeConfirmYes };
            yes.AddToClassList("gate__go");
            plate.Add(yes);
        }

        /// <summary>The closed door for under-13s: no way on, and no account is made.</summary>
        private void ShowAgeBlocked()
        {
            var plate = _shell.ShowGate(UiText.AgeBlocked);
            plate.Add(Line(UiText.AgeBlockedLine, "gate__line"));
        }

        /// <summary>The player's age now, from the answer (or an older install's birth year); null before either.</summary>
        private int? AgeNow()
        {
            var now = DateTime.UtcNow;
            if (_app.Settings.AgeGiven is int given)
            {
                return AgeRules.AgeNow(given, AgeRules.FromDay(_app.Settings.AgeGivenDay), now);
            }

            return _app.Settings.BirthYear is int year ? AgeRules.YoungestAge(year, now) : (int?)null;
        }

        /// <summary>After a sign-in: the age (or an older install's year) goes to the server once, and its answer sets the ads (GDD 25.7).</summary>
        private async void SyncAge()
        {
            var age = AgeNow();
            _app.Ads.UnderEighteen = age == null || age < AgeRules.AdultAge;
            if (age == null || _app.Settings.BirthYearSent)
            {
                return;
            }

            var sent = _app.Settings.AgeGiven != null
                ? await _app.Age.SetAgeAsync(age.Value, _app.Lifetime)
                : await _app.Age.SetAsync(_app.Settings.BirthYear!.Value, _app.Lifetime);
            if (sent.IsOk)
            {
                _app.Settings.BirthYearSent = true;
                _app.Ads.UnderEighteen = !sent.Value.PersonalisedAds;
            }
            else if (sent.Error.Code == "profile.age_locked")
            {
                // The account already has an age from another phone; the server's limits apply.
                _app.Settings.BirthYearSent = true;
            }
        }
    }
}

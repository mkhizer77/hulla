using System;
using Hulla.Application.Age;
using Hulla.Presentation.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace Hulla.Composition
{
    /// <summary>
    /// The age question (GDD 24.6, 25.4, #87): "How old are you?" before anything else on the first
    /// launch, two digits on the number pad, with no hint of the age that matters. Under 13 asks once
    /// more, since one typo would close the app on this phone for good; then the app stays closed.
    /// Otherwise the age goes to the server after sign-in, which applies the limits for younger players
    /// to exactly that age (OQ-076).
    /// </summary>
    public sealed partial class AppFlow
    {
        /// <summary>Asks once; false when the player is under 13.</summary>
        private Awaitable<bool> AskAgeAsync()
        {
            var answered = new AwaitableCompletionSource<bool>();
            ShowAgeQuestion(answered, "");
            return answered.Awaitable;
        }

        private void ShowAgeQuestion(AwaitableCompletionSource<bool> answered, string typed)
        {
            var plate = _shell.ShowGate(UiText.AgeTitle);
            plate.Add(Line(UiText.AgeLine, "gate__line"));
            var field = new TextField { maxLength = 2, keyboardType = TouchScreenKeyboardType.NumberPad, value = typed };
            field.AddToClassList("gate__name");
            field.textEdition.placeholder = UiText.AgePlaceholder;
            field.textEdition.hidePlaceholderOnFocus = true;
            // Digits only: a pasted or typed letter never reaches the check.
            field.RegisterValueChangedCallback(evt =>
            {
                var digits = Digits(evt.newValue);
                if (digits != evt.newValue)
                {
                    field.SetValueWithoutNotify(digits);
                }
            });
            plate.Add(field);
            var guard = Line("", "gate__guard");
            plate.Add(guard);
            var go = new Button(() =>
            {
                if (!int.TryParse(field.value.Trim(), out var age) || !AgeRules.ValidAge(age))
                {
                    guard.text = UiText.AgeInvalid;
                    return;
                }

                if (AgeRules.AgeTooYoung(age))
                {
                    ConfirmYoung(answered, age);
                    return;
                }

                _shell.CloseGate();
                _app.Settings.AgeGiven = age;
                _app.Settings.AgeGivenDay = AgeRules.Day(DateTime.UtcNow);
                _app.Ads.UnderEighteen = age < AgeRules.AdultAge;
                answered.SetResult(true);
            }) { text = UiText.Continue };
            go.AddToClassList("gate__go");
            plate.Add(go);
            field.schedule.Execute(() => field.Focus()).StartingIn(50);
        }

        /// <summary>"You said 12. Is that right?": Yes closes the app on this phone, Change it asks again.</summary>
        private void ConfirmYoung(AwaitableCompletionSource<bool> answered, int age)
        {
            var plate = _shell.ShowGate(Strings.Format(UiText.AgeConfirm, age));
            var row = new VisualElement();
            row.AddToClassList("gate__row");
            var change = new Button(() => ShowAgeQuestion(answered, "")) { text = UiText.AgeChange };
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

        private static string Digits(string text)
        {
            var builder = new System.Text.StringBuilder();
            foreach (var c in text)
            {
                if (c >= '0' && c <= '9')
                {
                    builder.Append(c);
                }
            }

            return builder.ToString();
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

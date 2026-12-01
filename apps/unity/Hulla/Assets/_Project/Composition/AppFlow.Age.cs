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
    /// Otherwise a birth year goes to the server after sign-in (OQ-075), which applies the limits for
    /// younger players.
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
                var now = DateTime.UtcNow;
                var year = AgeRules.BirthYearForAge(age, now);
                _app.Settings.BirthYear = year;
                _app.Ads.UnderEighteen = AgeRules.UnderEighteen(year, now);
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

        /// <summary>After a sign-in: the year goes to the server once, and its answer sets the ads (GDD 25.7).</summary>
        private async void SyncAge()
        {
            var year = _app.Settings.BirthYear;
            _app.Ads.UnderEighteen = AgeRules.UnderEighteen(year, DateTime.UtcNow);
            if (year == null || _app.Settings.BirthYearSent)
            {
                return;
            }

            var sent = await _app.Age.SetAsync(year.Value, _app.Lifetime);
            if (sent.IsOk)
            {
                _app.Settings.BirthYearSent = true;
                _app.Ads.UnderEighteen = !sent.Value.PersonalisedAds;
            }
            else if (sent.Error.Code == "profile.age_locked")
            {
                // The account already has a year from another phone; the server's limits apply.
                _app.Settings.BirthYearSent = true;
            }
        }
    }
}

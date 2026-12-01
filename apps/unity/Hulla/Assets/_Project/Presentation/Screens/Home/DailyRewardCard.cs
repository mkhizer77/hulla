using System;
using Hulla.Application.Progress;
using Hulla.Application.ViewModels;
using Hulla.Presentation.Text;
using Hulla.Presentation.Theme;
using UnityEngine.UIElements;

namespace Hulla.Presentation.Screens.Home
{
    /// <summary>
    /// The daily reward card on Home: the gift, "Daily Reward" and the day of the 7-day calendar. While
    /// today's reward waits the card glows, shows what it pays under the day, and a tap claims it.
    /// </summary>
    public sealed class DailyRewardCard : IDisposable
    {
        private readonly DailyRewardViewModel _model;
        private readonly VisualElement _root;
        private readonly Label _text;
        private readonly Label? _amount;
        private readonly Button _claim;

        public DailyRewardCard(VisualElement root, DailyRewardViewModel model, Action claim)
        {
            _root = root;
            _model = model;
            _text = root.Q<Label>("daily-text");
            _amount = root.Q<Label>("daily-amount");
            TextArt.Mark(root.Q<Label>("daily-title"), "daily-reward").text = UiText.DailyReward;
            _claim = root.Q<Button>("daily-claim");
            _claim.text = "";
            _claim.tooltip = UiText.Claim;
            _claim.clicked += claim;
            _model.Changed += Refresh;
            Refresh();
        }

        public void Dispose() => _model.Changed -= Refresh;

        private void Refresh()
        {
            var status = _model.Status;
            _root.style.display = status == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (status == null)
            {
                return;
            }

            _text.text = Strings.Format(UiText.DailyDay, status.Today.Day);
            _root.EnableInClassList("home__daily--done", false);
            _root.EnableInClassList("home__daily--ready", status.Claimable);
            // Phones show no tooltips: what today pays is on the card while it waits.
            _root.EnableInClassList("home__daily--amount", status.Claimable && _amount != null);
            if (_amount != null)
            {
                _amount.text = !status.Claimable ? ""
                    : status.Today.Gems > 0 ? Strings.Format(UiText.PlusRewardGems, status.Today.Coins, status.Today.Gems)
                    : Strings.Format(UiText.PlusCoins, status.Today.Coins);
            }

            if (status.Claimable)
            {
                _root.tooltip = Strings.Format(UiText.DailyReady, status.Today.Day, Amount(status.Today));
                _claim.style.display = DisplayStyle.Flex;
                _claim.SetEnabled(!_model.Claiming);
                return;
            }

            _claim.style.display = DisplayStyle.None;
            // Claimed today: "Back tomorrow" and the next day of the calendar with what it pays, so the
            // card invites a return instead of standing there as a lone gift (UI audit, 1 Dec).
            _text.text = UiText.DailyBackTomorrow;
            _root.EnableInClassList("home__daily--done", true);
            if (_amount != null)
            {
                _root.EnableInClassList("home__daily--amount", true);
                _amount.text = Strings.Format(UiText.DailyNextDay, status.Next.Day, Amount(status.Next));
            }

            if (_model.Claimed != null && _model.Claimed != _popped)
            {
                _popped = _model.Claimed;
                Pop(Strings.Format(UiText.PlusCoins, _model.Claimed.Coins));
            }

            var tomorrow = Strings.Format(UiText.DailyTomorrow, Amount(status.Next));
            _root.tooltip = _model.Claimed != null ? Strings.Format(UiText.DailyClaimed, Amount(_model.Claimed)) + " " + tomorrow : tomorrow;
        }

        private DailyRewardDay? _popped;

        /// <summary>The amount rises off the card and fades (design: Moments).</summary>
        private void Pop(string text)
        {
            var pop = new Label(text) { pickingMode = PickingMode.Ignore };
            pop.AddToClassList("daily-pop");
            _root.Add(pop);
            pop.schedule.Execute(() => pop.AddToClassList("daily-pop--up")).StartingIn(30);
            pop.schedule.Execute(() => pop.RemoveFromHierarchy()).StartingIn(1600);
        }

        /// <summary>"70 coins" or "80 coins + 2 gems".</summary>
        public static string Amount(DailyRewardDay day) =>
            day.Gems > 0 ? Strings.Format(UiText.CoinsAndGems, day.Coins, day.Gems) : Strings.Format(UiText.CoinsOnly, day.Coins);
    }
}

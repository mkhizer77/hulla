using System;
using Hulla.Application.Progress;
using Hulla.Application.ViewModels;
using Hulla.Presentation.Text;
using Hulla.Presentation.Theme;
using UnityEngine.UIElements;

namespace Hulla.Presentation.Screens.Home
{
    /// <summary>
    /// The daily reward button on Home: a small round gift under the coins and gems (owner, 10 Dec). While
    /// today's reward waits it is saffron with a red dot and the gift wiggles now and then; a tap claims it.
    /// While the claim is out the gift shakes; when it is paid the gift pops and the coins fly to the
    /// balance. Claimed, it is cream and a tap says what tomorrow pays.
    /// </summary>
    public sealed class DailyRewardCard : IDisposable
    {
        private readonly DailyRewardViewModel _model;
        private readonly VisualElement _root;
        private readonly Label _text;
        private readonly Label? _amount;
        private readonly Label? _gems;
        private readonly VisualElement? _gem;
        private readonly Label? _day;
        private readonly Button _claim;
        private readonly VisualElement? _gift;
        private readonly Action<VisualElement, long>? _celebrate;
        private IVisualElementScheduledItem? _wiggle;

        /// <param name="celebrate">Runs once a claim is paid, with the gift and the coins it paid: Home flies
        /// the coins from the gift to the balance.</param>
        public DailyRewardCard(VisualElement root, DailyRewardViewModel model, Action claim, Action<VisualElement, long>? celebrate = null)
        {
            _root = root;
            _model = model;
            _celebrate = celebrate;
            _gift = root.Q(className: "home__gift");
            _text = root.Q<Label>("daily-text");
            _amount = root.Q<Label>("daily-amount");
            _gems = root.Q<Label>("daily-gems");
            _gem = root.Q<VisualElement>("daily-gem");
            _day = root.Q<Label>("daily-day");
            if (root.Q(className: "home__daily-dot") == null)
            {
                var dot = new VisualElement { pickingMode = PickingMode.Ignore };
                dot.AddToClassList("home__daily-dot");
                root.Add(dot);
            }

            _claim = root.Q<Button>("daily-claim");
            _claim.text = "";
            _claim.tooltip = UiText.Claim;
            // Claimed, the button stays: a tap says what tomorrow pays (owner, 10 Dec).
            _claim.clicked += () =>
            {
                if (_model.Status?.Claimable == true)
                {
                    claim();
                }
                else
                {
                    Navigation.Toasts.Show(_root.tooltip);
                }
            };
            _model.Changed += Refresh;
            Refresh();
        }

        public void Dispose()
        {
            _model.Changed -= Refresh;
            _wiggle?.Pause();
        }

        /// <summary>
        /// Waiting: the day on the gift's tag, "Claim" as the one big word and today's coins (and gems) under
        /// it. Claimed: tomorrow's day on the tag, "Tomorrow" and what it pays (owner, 9 Dec).
        /// </summary>
        private void Refresh()
        {
            var status = _model.Status;
            _root.style.display = status == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (status == null)
            {
                return;
            }

            var ready = status.Claimable;
            var shown = ready ? status.Today : status.Next;
            _root.EnableInClassList("home__daily--ready", ready);
            _root.EnableInClassList("home__daily--done", !ready);
            _root.EnableInClassList("home__daily--claiming", ready && _model.Claiming);
            _text.text = ready ? UiText.Claim : UiText.DailyComeBack;
            if (_day != null)
            {
                _day.text = Strings.Format(UiText.DailyDay, shown.Day);
            }

            if (_amount != null)
            {
                _amount.text = shown.Coins.ToString("N0", Strings.Culture);
            }

            if (_gems != null && _gem != null)
            {
                var gems = shown.Gems > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                _gems.text = shown.Gems.ToString("N0", Strings.Culture);
                _gems.style.display = gems;
                _gem.style.display = gems;
            }

            if (ready)
            {
                _root.tooltip = Strings.Format(UiText.DailyReady, status.Today.Day, Amount(status.Today));
                _claim.style.display = DisplayStyle.Flex;
                _claim.SetEnabled(!_model.Claiming);
                Accessibility.Accessible.Set(_claim, _root.tooltip);
                Wiggle(_model.Claiming);
                return;
            }

            Wiggle(null);
            _claim.style.display = DisplayStyle.Flex;
            _claim.SetEnabled(true);
            if (_model.Claimed != null && _model.Claimed != _popped)
            {
                _popped = _model.Claimed;
                Pop(Strings.Format(UiText.PlusCoins, _model.Claimed.Coins));
                Burst();
                if (_gift != null)
                {
                    _celebrate?.Invoke(_gift, _model.Claimed.Coins);
                }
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

        /// <summary>
        /// The gift's motion: null stops it; false wiggles it every few seconds while the reward waits; true
        /// shakes it steadily while the claim is out. Nothing moves under reduce motion.
        /// </summary>
        private void Wiggle(bool? claiming)
        {
            _wiggle?.Pause();
            _wiggle = null;
            if (_gift == null)
            {
                return;
            }

            _gift.style.rotate = StyleKeyword.Null;
            if (claiming == null || Reduced(_root))
            {
                return;
            }

            var steps = new[] { -9f, 8f, -6f, 4f, 0f };
            _wiggle = _gift.schedule.Execute(() =>
            {
                // One wiggle is five quick steps; while waiting they come once every 2.6 s.
                for (var i = 0; i < steps.Length; i++)
                {
                    var angle = steps[i];
                    _gift.schedule.Execute(() => _gift.style.rotate = new Rotate(new Angle(angle, AngleUnit.Degree))).StartingIn(i * 80L);
                }
            }).StartingIn(claiming.Value ? 0L : 900L).Every(claiming.Value ? steps.Length * 80L : 2600L);
        }

        /// <summary>The gift swells and settles as the reward is paid.</summary>
        private void Burst()
        {
            if (_gift == null || Reduced(_root))
            {
                return;
            }

            _gift.AddToClassList("home__gift--burst");
            _gift.schedule.Execute(() => _gift.RemoveFromClassList("home__gift--burst")).StartingIn(220);
        }

        public static bool Reduced(VisualElement element)
        {
            for (var at = element; at != null; at = at.parent)
            {
                if (at.ClassListContains(Theme.ThemeClasses.ReducedMotion))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>"70 coins" or "80 coins + 2 gems".</summary>
        public static string Amount(DailyRewardDay day) =>
            day.Gems > 0 ? Strings.Format(UiText.CoinsAndGems, day.Coins, day.Gems) : Strings.Format(UiText.CoinsOnly, day.Coins);
    }
}

using System;
using System.Collections.Generic;
using Hulla.Application.Progress;
using Hulla.Application.ViewModels;
using Hulla.Presentation.Text;
using UnityEngine.UIElements;

namespace Hulla.Presentation.Screens.Missions
{
    /// <summary>Today's three and this week's five (GDD 12.5): progress, the reward, Claim, and the free daily re-roll.</summary>
    public sealed class MissionsView : IDisposable
    {
        private readonly MissionsViewModel _model;
        private readonly VisualElement _list;
        private readonly Label _status;
        private readonly Action<string> _claim;
        private readonly Action<string> _reroll;

        public MissionsView(VisualElement root, MissionsViewModel model, Action back, Action<string> claim, Action<string> reroll)
        {
            _model = model;
            _claim = claim;
            _reroll = reroll;
            root.Q<Label>("title").text = UiText.Trophies;
            var backButton = root.Q<Button>("back");
            backButton.text = UiText.Back;
            backButton.clicked += back;
            _list = root.Q<VisualElement>("list");
            _status = root.Q<Label>("status");
            Navigation.GamePick.Mount(root, Refresh);
            _model.Changed += Refresh;
            Refresh();
        }

        public void Dispose() => _model.Changed -= Refresh;

        private void Refresh()
        {
            _status.text = "";
            _list.Clear();
            if (_model.ErrorCode != null)
            {
                ListState.Error(_list, _model.ErrorCode, Retry);
                return;
            }

            if (_model.Daily.Count + _model.Weekly.Count == 0)
            {
                ListState.Empty(_list, UiText.NoMissionsYet, PlayNow == null ? null : UiText.PlayNow, PlayNow);
                return;
            }

            var now = DateTime.Now;
            var hours = Math.Max(1, (int)Math.Ceiling((now.Date.AddDays(1) - now).TotalHours));
            var days = ((int)DayOfWeek.Monday - (int)now.DayOfWeek + 7) % 7;
            Section(UiText.MissionsToday, Strings.Format(UiText.MissionsHoursLeft, hours), Strings.Format(UiText.MissionsTodayResets, hours), _model.Daily, true);
            Section(UiText.MissionsWeek, Strings.Format(UiText.MissionsDaysLeft, days == 0 ? 7 : days), Strings.Format(UiText.MissionsWeekLeft, days == 0 ? 7 : days), _model.Weekly, false);
        }

        /// <summary>Loads the missions again after an error; null hides Retry.</summary>
        public Action? Retry { get; set; }

        /// <summary>The empty list's one action (GDD 14.13): a round of Quick Play; null hides it.</summary>
        public Action? PlayNow { get; set; }

        /// <summary>Re-rolls earned from ads today (GDD 13.6); null counts none.</summary>
        public Func<int>? ExtraSwaps { get; set; }

        /// <summary>Whether a rewarded ad for one more swap can be offered; null never offers it.</summary>
        public Func<bool>? SwapAdOffered { get; set; }

        /// <summary>Watches the ad for a swap, then calls back to start swapping.</summary>
        public Action<Action>? WatchForSwap { get; set; }

        /// <summary>Draws the screen again, when the ad state changes.</summary>
        public void Redraw() => Refresh();

        private bool CanSwap => _model.RerollAvailable || (ExtraSwaps?.Invoke() ?? 0) > 0;

        private bool _swapping;

        /// <summary>
        /// A heading and its mission plates (design: Trophies · Missions): title and reward on top, the bar
        /// and the count under them; a finished one wears the yellow Claim. Today's heading carries the one
        /// free swap: tap it, then the mission to swap.
        /// </summary>
        private void Section(string title, string left, string spoken, IReadOnlyList<MissionInfo> missions, bool today)
        {
            var head = new VisualElement();
            head.AddToClassList("missions__head");
            // The heading and the time left are two pieces (owner, 9 Dec): the period as a bold title, the
            // time in a small chip with a clock; a screen reader still reads them as one line.
            var heading = new Label(title);
            heading.AddToClassList("missions__title");
            head.Add(heading);
            var timer = new VisualElement { pickingMode = PickingMode.Ignore };
            timer.AddToClassList("missions__left");
            var clock = new Theme.ChunkyIcon(Theme.ChunkyIconKind.Clock);
            clock.AddToClassList("missions__left-icon");
            timer.Add(clock);
            var leftText = new Label(left) { pickingMode = PickingMode.Ignore };
            leftText.AddToClassList("missions__left-text");
            timer.Add(leftText);
            head.Add(timer);
            Accessibility.Accessible.Set(heading, spoken, UnityEngine.Accessibility.AccessibilityRole.Header);
            var spacer = new VisualElement { pickingMode = PickingMode.Ignore };
            spacer.style.flexGrow = 1;
            head.Add(spacer);
            if (today)
            {
                var ad = !CanSwap && SwapAdOffered?.Invoke() == true && WatchForSwap != null;
                var swap = new Button(() =>
                {
                    if (ad)
                    {
                        WatchForSwap!(() =>
                        {
                            _swapping = true;
                            Refresh();
                        });
                        return;
                    }

                    _swapping = !_swapping;
                    Refresh();
                }) { text = CanSwap ? UiText.SwapOne : ad ? UiText.SwapForAd : UiText.Swapped };
                swap.AddToClassList("chip");
                swap.AddToClassList("missions__swap");
                swap.EnableInClassList("chip--on", _swapping);
                swap.EnableInClassList("missions__swap--ad", ad);
                swap.SetEnabled(CanSwap || ad);
                var icon = new Theme.ChunkyIcon(Theme.ChunkyIconKind.Refresh);
                icon.AddToClassList("missions__swap-chunky");
                swap.Insert(0, icon);
                head.Add(swap);
            }

            _list.Add(head);
            foreach (var mission in missions)
            {
                if (!GameFilters.Shows(Navigation.GamePick.Chosen, mission.Game))
                {
                    continue;
                }

                var plate = new VisualElement();
                plate.AddToClassList("lobby-seat");
                plate.AddToClassList("mission");
                var top = new VisualElement();
                top.AddToClassList("mission__top");
                var name = new Label(UiText.MissionText(mission.Metric, mission.Target));
                name.AddToClassList("mission__name");
                top.Add(name);
                // "+50" alone did not say what it pays: the reward names coins, as gems are named.
                var reward = new Label(mission.Gems > 0 ? Strings.Format(UiText.PlusRewardGems, mission.Coins, mission.Gems) : Strings.Format(UiText.PlusCoins, mission.Coins));
                reward.AddToClassList("mission__reward");
                top.Add(reward);
                plate.Add(top);
                var bottom = new VisualElement();
                bottom.AddToClassList("mission__bottom");
                var meter = new Meter(mission.Progress, mission.Target);
                meter.AddToClassList("mission__meter");
                bottom.Add(meter);
                if (mission.Claimed)
                {
                    var done = new Label(UiText.Claimed);
                    done.AddToClassList("tag--ok");
                    bottom.Add(done);
                }
                else if (mission.Claimable)
                {
                    var id = mission.Id;
                    var claim = new Button(() => _claim(id)) { text = mission.Gems > 0 ? Strings.Format(UiText.ClaimCoinsGems, mission.Coins, mission.Gems) : Strings.Format(UiText.ClaimCoins, mission.Coins) };
                    claim.AddToClassList("chip");
                    claim.AddToClassList("chip--on");
                    claim.AddToClassList("mission__claim");
                    bottom.Add(claim);
                }
                else if (_swapping && today && CanSwap)
                {
                    var id = mission.Id;
                    var swap = new Button(() =>
                    {
                        _swapping = false;
                        _reroll(id);
                    }) { text = UiText.Swap };
                    swap.AddToClassList("chip");
                    bottom.Add(swap);
                }
                else
                {
                    var count = new Label(Strings.Format(UiText.OfCount, Math.Min(mission.Progress, mission.Target), mission.Target));
                    count.AddToClassList("mission__count");
                    bottom.Add(count);
                }

                plate.Add(bottom);
                _list.Add(plate);
            }
        }

        private static string Reward(MissionInfo mission) =>
            mission.Gems > 0 ? Strings.Format(UiText.RewardGems, mission.Coins, mission.Gems) : Strings.Format(UiText.RewardCoins, mission.Coins);
    }
}

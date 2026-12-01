using System;
using System.Collections.Generic;
using Hulla.Application.Progress;
using Hulla.Application.ViewModels;
using Hulla.Presentation.Screens.Leaderboard;
using Hulla.Presentation.Text;
using UnityEngine.UIElements;

namespace Hulla.Presentation.Screens.Pass
{
    /// <summary>
    /// The season pass (GDD 12.9): your tier and XP, the season's end, and the forty tiers with the
    /// free and premium rewards side by side, each claimable once reached.
    /// </summary>
    public sealed class PassView : IDisposable
    {
        private readonly PassViewModel _model;
        private readonly Func<long> _nowMs;
        private readonly Action<long, bool> _claim;
        private readonly VisualElement _list;
        private readonly Label _status;
        private readonly VisualElement _root;
        private readonly PurchasesViewModel? _purchases;

        /// <param name="purchases">Store purchases for Unlock Premium; null keeps the quiet note.</param>
        public PassView(VisualElement root, PassViewModel model, Func<long> nowMs, Action back, Action<long, bool> claim, PurchasesViewModel? purchases = null)
        {
            _model = model;
            _root = root;
            _purchases = purchases;
            _nowMs = nowMs;
            _claim = claim;
            root.Q<Label>("title").text = UiText.Bazaar;
            var backButton = root.Q<Button>("back");
            backButton.text = UiText.Back;
            backButton.clicked += back;
            _list = root.Q<VisualElement>("list");
            _status = root.Q<Label>("status");
            _model.Changed += Refresh;
            if (_purchases != null)
            {
                _purchases.Changed += Refresh;
            }

            Refresh();
        }

        /// <summary>Loads the pass again after an error; null hides Retry.</summary>
        public Action? Retry { get; set; }

        public void Dispose()
        {
            _model.Changed -= Refresh;
            if (_purchases != null)
            {
                _purchases.Changed -= Refresh;
            }
        }

        /// <summary>
        /// The pass (design: Pass): the top plate with the season, days left and the bar to the next
        /// tier; the track scrolls sideways with the current tier lit, free above and premium below;
        /// a reached tier's small yellow Claim, a tick once claimed, a lock on premium. Between
        /// seasons the plate says so.
        /// </summary>
        private void Refresh()
        {
            _list.Clear();
            var info = _model.Info;
            _status.text = _model.ErrorCode != null && info != null ? UiText.Error(_model.ErrorCode) : "";
            if (info == null)
            {
                if (_model.ErrorCode != null)
                {
                    ListState.Error(_list, _model.ErrorCode, Retry);
                }
                else if (!_model.NoSeason)
                {
                    ListState.Loading(_list);
                }
                else
                {
                    var plate = new VisualElement();
                    plate.AddToClassList("panel");
                    plate.AddToClassList("pass__plate");
                    var line = new Label(UiText.NoSeason);
                    line.AddToClassList("pass__empty");
                    plate.Add(line);
                    _list.Add(plate);
                }

                return;
            }

            var card = new VisualElement();
            card.AddToClassList("panel");
            card.AddToClassList("pass__plate");
            var top = new VisualElement();
            top.AddToClassList("pass__plate-row");
            var season = new Label(SeasonName(info.SeasonName));
            season.AddToClassList("pass__season");
            top.Add(season);
            var days = Math.Max(0, (int)Math.Ceiling((info.EndTs - _nowMs()) / 86400000.0));
            var left = new Label(Strings.Format(UiText.DaysLeft, days));
            left.AddToClassList("pass__days");
            top.Add(left);
            card.Add(top);
            var complete = info.Tier >= info.Tiers.Count;
            var row = new VisualElement();
            row.AddToClassList("pass__plate-row");
            var tierLine = new Label(complete ? Strings.Format(UiText.PassComplete, info.Tiers.Count) : Strings.Format(UiText.TierNext, info.Tier, info.Tier + 1));
            tierLine.AddToClassList("pass__tierline");
            row.Add(tierLine);
            var xp = new Label(complete ? "" : Strings.Format(UiText.XpOf, info.IntoTier, info.XpPerTier));
            xp.AddToClassList("pass__xp");
            row.Add(xp);
            card.Add(row);
            var meter = new Meter(complete ? 1 : info.IntoTier, complete ? 1 : info.XpPerTier);
            meter.AddToClassList("pass__meter");
            card.Add(meter);
            var track = new ScrollView(ScrollViewMode.Horizontal) { horizontalScrollerVisibility = ScrollerVisibility.Hidden, verticalScrollerVisibility = ScrollerVisibility.Hidden };
            track.AddToClassList("pass__track");
            VisualElement? current = null;
            foreach (var tier in info.Tiers)
            {
                var column = Column(tier, info.Premium, tier.Tier == info.Tier + 1 || (complete && tier.Tier == info.Tiers.Count));
                if (column.ClassListContains("pass__col--current"))
                {
                    current = column;
                }

                track.Add(column);
            }

            // Free and Premium name their rows on the left; the track scrolls beside them, the next tier
            // peeking at the edge, and the count under it says how far it goes (UI audit, 1 Dec).
            var body = new VisualElement();
            body.AddToClassList("pass__body");
            var side = new VisualElement();
            side.AddToClassList("pass__side");
            var gap = new VisualElement();
            gap.AddToClassList("pass__side-gap");
            side.Add(gap);
            var free = new Label(UiText.FreeTrack);
            free.AddToClassList("pass__track-label");
            free.AddToClassList("pass__side-label");
            side.Add(free);
            var premium = new Label(UiText.PremiumTrack);
            premium.AddToClassList("pass__track-label");
            premium.AddToClassList("pass__track-label--premium");
            premium.AddToClassList("pass__side-label");
            side.Add(premium);
            body.Add(side);
            body.Add(track);
            card.Add(body);
            var count = new Label(Strings.Format(UiText.PassTiers, info.Tiers.Count));
            count.AddToClassList("pass__count");
            card.Add(count);
            _list.Add(card);
            if (!info.Premium)
            {
                if (_purchases != null && Shop.StoreView.PremiumOnSale(_purchases))
                {
                    var unlock = new Button(() => Shop.StoreView.OpenPremium(_root, _purchases)) { text = UiText.UnlockPremium, name = "unlock-premium" };
                    unlock.AddToClassList("button");
                    unlock.AddToClassList("button--primary");
                    unlock.AddToClassList("pass__unlock");
                    unlock.SetEnabled(_purchases.Busy == null);
                    _list.Add(unlock);
                }
                else
                {
                    var note = new Label(_purchases?.Entitlements.PendingPass != null ? UiText.PassWaiting : UiText.PremiumStore);
                    note.AddToClassList("pass__note");
                    _list.Add(note);
                }
            }

            if (current != null)
            {
                var target = current;
                track.schedule.Execute(() => track.ScrollTo(target)).StartingIn(60);
            }
        }

        private VisualElement Column(PassTier tier, bool premium, bool current)
        {
            var column = new VisualElement();
            column.AddToClassList("pass__col");
            column.EnableInClassList("pass__col--current", current);
            var number = new Label(tier.Tier.ToString());
            number.AddToClassList("pass__num");
            column.Add(number);
            column.Add(Cell(tier, tier.Free, false, true));
            column.Add(Cell(tier, tier.Premium, true, premium));
            return column;
        }

        private VisualElement Cell(PassTier tier, PassReward reward, bool premiumTrack, bool unlocked)
        {
            var cell = new VisualElement();
            cell.AddToClassList("pass__cell");
            cell.EnableInClassList("pass__cell--premium", premiumTrack);
            cell.EnableInClassList("pass__cell--ahead", !tier.Reached);
            // The reward's picture (concept: Pass): the item itself, else a coin or a gem, with the amount small.
            var art = reward.Empty ? null : Art(reward);
            if (art != null)
            {
                cell.Add(art);
            }

            var text = new Label(reward.Empty ? "" : art != null && reward.Items.Count > 0 ? "" : art != null ? Amount(reward) : Describe(reward));
            text.AddToClassList("pass__reward");
            text.EnableInClassList("pass__reward--amount", art != null);
            cell.Add(text);
            cell.tooltip = reward.Empty ? "" : Describe(reward);
            if (reward.Empty)
            {
                return cell;
            }

            if (reward.Claimed)
            {
                var tick = new VisualElement { pickingMode = PickingMode.Ignore };
                tick.AddToClassList("pass__tick");
                cell.Add(tick);
            }
            else if (tier.Reached && unlocked)
            {
                // A full-size touch area; the yellow plate drawn inside sits under the reward (UI audit, 1 Dec).
                var claim = new Button(() => _claim(tier.Tier, premiumTrack)) { text = "" };
                claim.AddToClassList("pass__claim");
                var plate = new Label(UiText.Claim) { pickingMode = PickingMode.Ignore };
                plate.AddToClassList("pass__claim-plate");
                claim.Add(plate);
                cell.AddToClassList("pass__cell--claim");
                claim.SetEnabled(!_model.Busy);
                cell.Add(claim);
            }
            else if (premiumTrack && !unlocked)
            {
                var lockIcon = new VisualElement { pickingMode = PickingMode.Ignore };
                lockIcon.AddToClassList("pass__lock");
                cell.Add(lockIcon);
            }

            return cell;
        }

        /// <summary>The cell's picture: a pictured item, else coins or gems; null for a title alone.</summary>
        private static VisualElement? Art(PassReward reward)
        {
            var art = new VisualElement { pickingMode = PickingMode.Ignore };
            art.AddToClassList("pass__art");
            foreach (var item in reward.Items)
            {
                if (Theme.CosmeticArt.Has(item))
                {
                    art.AddToClassList("pass__art--item");
                    Theme.CosmeticArt.Apply(art, item);
                    return art;
                }
            }

            if (reward.Gems > 0)
            {
                art.AddToClassList("pass__art--gems");
                return art;
            }

            if (reward.Coins > 0)
            {
                art.AddToClassList("pass__art--coins");
                return art;
            }

            return null;
        }

        /// <summary>The number under a coin or gem picture.</summary>
        private static string Amount(PassReward reward) =>
            (reward.Gems > 0 ? reward.Gems : reward.Coins).ToString("N0", Strings.Culture);

        /// <summary>"60 coins", "5 gems", "Kites" or a combination.</summary>
        public static string Describe(PassReward reward)
        {
            var parts = new List<string>();
            if (reward.Coins > 0)
            {
                parts.Add(Strings.Format(UiText.CoinsOnly, reward.Coins));
            }

            if (reward.Gems > 0)
            {
                parts.Add(Strings.Format(UiText.GemsOnly, reward.Gems));
            }

            foreach (var item in reward.Items)
            {
                parts.Add(ItemText.Name(item));
            }

            if (reward.Title != null)
            {
                parts.Add(Strings.Format(UiText.TitleReward, UiText.TitleName(reward.Title)));
            }

            return string.Join(" + ", parts);
        }

        /// <summary>"season.basant_2026" → "Basant 2026" until the string tables land (#65).</summary>
        public static string SeasonName(string key)
        {
            var name = key.StartsWith("season.") ? key.Substring("season.".Length) : key;
            return UiText.TitleName(name);
        }
    }
}

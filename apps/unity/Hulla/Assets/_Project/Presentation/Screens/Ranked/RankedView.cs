using System;
using Hulla.Application.Progress;
using Hulla.Application.ViewModels;
using Hulla.Presentation.Screens.Leaderboard;
using Hulla.Presentation.Text;
using UnityEngine.UIElements;

namespace Hulla.Presentation.Screens.Ranked
{
    /// <summary>
    /// The Ranked card (GDD 7.5, 12.9): league or placement progress, rating, the season's end, Play
    /// ranked, the leagues with their season rewards, and the season's top places.
    /// </summary>
    public sealed class RankedView : IDisposable
    {
        private readonly RankedViewModel _model;
        private readonly Func<long> _nowMs;
        private readonly string? _myId;
        private readonly Label _status;
        private readonly Label _banner;
        private readonly VisualElement _card;
        private readonly Label _league;
        private readonly Label _rating;
        private readonly VisualElement _bar;
        private readonly VisualElement _fill;
        private readonly Label _progress;
        private readonly Label _season;
        private readonly Button _play;
        private readonly Label _ladderHeading;
        private readonly VisualElement _ladder;
        private readonly Label _topHeading;
        private readonly VisualElement _top;

        public RankedView(VisualElement root, RankedViewModel model, Func<long> nowMs, string? myId, Action back, Action<RankedCard> play)
        {
            _model = model;
            _nowMs = nowMs;
            _myId = myId;
            root.Q<Label>("title").text = RankedText.Title;
            var backButton = root.Q<Button>("back");
            backButton.text = UiText.Back;
            backButton.clicked += back;
            _status = root.Q<Label>("status");
            _banner = root.Q<Label>("banner");
            // Last season's result is a notice the player can put away (UI audit, 1 Dec).
            var close = new Button(() =>
            {
                if (_model.Card?.LastSeason is { } last)
                {
                    Dismissed.Add(last.SeasonId);
                }

                Refresh();
            }) { name = "banner-close", tooltip = UiText.Close };
            close.AddToClassList("ranked__banner-close");
            // The close button sits beside the words, not inside the label, so the label keeps its own height.
            var notice = new VisualElement { name = "season-notice" };
            notice.AddToClassList("ranked__notice");
            _banner.parent.Insert(_banner.parent.IndexOf(_banner), notice);
            notice.Add(_banner);
            notice.Add(close);
            _card = root.Q<VisualElement>("card");
            _league = root.Q<Label>("league");
            _rating = root.Q<Label>("rating");
            _bar = root.Q<VisualElement>("bar");
            _fill = root.Q<VisualElement>("fill");
            _progress = root.Q<Label>("progress");
            _season = root.Q<Label>("season");
            root.Q<Label>("rules").text = RankedText.Rules;
            _play = root.Q<Button>("play");
            _play.text = RankedText.Play;
            _play.clicked += () =>
            {
                if (_model.Card != null)
                {
                    play(_model.Card);
                }
            };
            _ladderHeading = root.Q<Label>("ladder-heading");
            _ladderHeading.text = RankedText.Leagues;
            _ladder = root.Q<VisualElement>("ladder");
            _topHeading = root.Q<Label>("top-heading");
            _topHeading.text = RankedText.Top;
            _top = root.Q<VisualElement>("top");
            _model.Changed += Refresh;
            Refresh();
        }

        /// <summary>Shows or hides last season's notice with its close button.</summary>
        private void ShowNotice(bool on)
        {
            _banner.EnableInClassList("ranked__banner--on", on);
            _banner.parent.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>Seasons whose end notice was put away this session.</summary>
        private static readonly System.Collections.Generic.HashSet<string> Dismissed = new System.Collections.Generic.HashSet<string>();

        /// <summary>Loads the card again after an error; null hides Retry.</summary>
        public Action? Retry { get; set; }

        public void Dispose() => _model.Changed -= Refresh;

        private void Refresh()
        {
            var card = _model.Card;
            _status.text = "";
            _ladder.Clear();
            _top.Clear();
            var shown = card != null;
            _card.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
            _ladderHeading.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
            _topHeading.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
            _play.SetEnabled(shown && !_model.Loading);
            if (_model.ErrorCode != null)
            {
                ShowNotice(false);
                ListState.Error(_ladder, _model.ErrorCode, Retry);
                return;
            }

            if (card == null)
            {
                ShowNotice(false);
                if (_model.Loading)
                {
                    ListState.Loading(_ladder);
                }

                return;
            }

            ShowBanner(card);
            _league.text = RankedText.League(card.League);
            // The league's medal: gold and up, silver, bronze; grey until placed.
            var medal = _card.Q<VisualElement>("medal");
            var tier = card.League ?? "";
            medal.EnableInClassList("ranked__medal--gold", tier.StartsWith("gold") || tier.StartsWith("platinum") || tier.StartsWith("diamond") || tier.StartsWith("ustad"));
            medal.EnableInClassList("ranked__medal--silver", tier.StartsWith("silver"));
            medal.EnableInClassList("ranked__medal--bronze", tier.StartsWith("bronze"));
            // Each league has its own medal once its art is in (Basant.uss .ranked__medal--league-*).
            foreach (var league in new[] { "bronze", "silver", "gold", "platinum", "diamond", "ustad" })
            {
                medal.EnableInClassList("ranked__medal--league-" + league, tier.StartsWith(league));
            }

            medal.EnableInClassList("ranked__medal--league-none", tier.Length == 0);
            _rating.text = Strings.Format(RankedText.Rating, card.Rating) + (card.Rank is long rank ? " · " + Strings.Format(RankedText.Rank, rank) : "");
            if (card.Placed)
            {
                _bar.style.display = DisplayStyle.None;
                _progress.text = card.ProtectedRounds > 0 ? Strings.Format(RankedText.Protected, card.ProtectedRounds) : "";
            }
            else
            {
                _bar.style.display = DisplayStyle.Flex;
                _fill.style.width = Length.Percent(card.PlacementOf == 0 ? 100f : 100f * card.PlacementPlayed / card.PlacementOf);
                _progress.text = Strings.Format(RankedText.Placement, card.PlacementPlayed, card.PlacementOf) + ". " +
                    Strings.Format(RankedText.PlacementNote, card.PlacementOf - card.PlacementPlayed);
            }

            _season.text = Strings.Format(RankedText.SeasonEnds, card.SeasonNumber, LeaderboardView.Duration(card.SeasonEndTs - _nowMs()));
            for (var i = card.Leagues.Count - 1; i >= 0; i--)
            {
                _ladder.Add(Step(card.Leagues[i], card.League));
            }

            if (_model.Top.Count == 0)
            {
                ListState.Empty(_top, RankedText.TopEmpty);
            }

            foreach (var row in _model.Top)
            {
                _top.Add(TopRow(row, row.UserId == _myId));
            }
        }

        private void ShowBanner(RankedCard card)
        {
            var last = card.LastSeason;
            var on = card.SeasonSettled && last != null && !Dismissed.Contains(last.SeasonId);
            ShowNotice(on);
            if (!on || last == null)
            {
                return;
            }

            _banner.text = last.League == null
                ? Strings.Format(RankedText.SeasonEndedUnplaced, RankedText.Season(last.SeasonId))
                : Strings.Format(RankedText.SeasonEnded, RankedText.Season(last.SeasonId), RankedText.League(last.League));
        }

        private static VisualElement Step(RankedLeague league, string? mine)
        {
            var line = new VisualElement();
            line.AddToClassList("ranked__step");
            if (league.Id == mine)
            {
                line.AddToClassList("ranked__step--me");
            }

            var name = new Label(league.Id == mine ? Strings.Format(UiText.LeagueYou, RankedText.League(league.Id)) : RankedText.League(league.Id));
            name.AddToClassList("ranked__step-name");
            line.Add(name);
            var detail = new Label(RankedText.Reward(league));
            detail.AddToClassList("ranked__step-detail");
            line.Add(detail);
            return line;
        }

        private static VisualElement TopRow(RankedRow row, bool mine)
        {
            var line = new VisualElement();
            line.AddToClassList("leaderboard__row");
            if (mine)
            {
                line.AddToClassList("leaderboard__row--me");
            }

            var rank = new Label(row.Rank.ToString());
            rank.AddToClassList("leaderboard__rank");
            line.Add(rank);
            var face = new VisualElement { pickingMode = PickingMode.Ignore };
            face.AddToClassList("board__face");
            var initial = new Label();
            initial.AddToClassList("seat__initial");
            face.Add(initial);
            TableKit.AvatarArt.Apply(face, initial, TableKit.AvatarArt.ForAccount(row.UserId), row.Name);
            line.Add(face);
            var name = new Label(mine ? UiText.You : row.Name);
            name.AddToClassList("leaderboard__name");
            line.Add(name);
            var rating = new Label(RankedText.League(row.League) + " · " + row.Rating);
            rating.AddToClassList("leaderboard__points");
            line.Add(rating);
            return line;
        }
    }
}

using System;
using Hulla.Application.Progress;
using Hulla.Application.ViewModels;
using Hulla.Presentation.Text;
using UnityEngine.UIElements;

namespace Hulla.Presentation.Screens.Leaderboard
{
    /// <summary>Baithak points this week or month, for everyone or friends, with your own rank pinned (GDD 12.8).</summary>
    public sealed class LeaderboardView : IDisposable
    {
        private readonly LeaderboardViewModel _model;
        private readonly Func<long> _nowMs;
        private readonly string? _myId;
        private readonly VisualElement _list;
        private readonly VisualElement _me;
        private readonly Label _status;
        private readonly Label _reset;
        private readonly Button _weekly;
        private readonly Button _monthly;
        private readonly Button _everyone;
        private readonly Button _friends;

        public LeaderboardView(VisualElement root, LeaderboardViewModel model, Func<long> nowMs, string? myId, Action back, Action<LeaderboardPeriod, bool> show, Action? ranked = null)
        {
            _model = model;
            _nowMs = nowMs;
            _myId = myId;
            root.Q<Label>("title").text = UiText.Leaderboard;
            var backButton = root.Q<Button>("back");
            backButton.text = UiText.Back;
            backButton.clicked += back;
            _weekly = Chip(root, "weekly", UiText.ThisWeek, () => show(LeaderboardPeriod.Weekly, _model.Friends));
            _monthly = Chip(root, "monthly", UiText.ThisMonth, () => show(LeaderboardPeriod.Monthly, _model.Friends));
            _everyone = Chip(root, "everyone", UiText.Everyone, () => show(_model.Period, false));
            _friends = Chip(root, "friends", UiText.FriendsTab, () => show(_model.Period, true));
            // Ranked has its own season board (GDD 12.9); the chip opens it.
            Chip(root, "ranked", UiText.PlayRankedShort, () => ranked?.Invoke());
            root.Q<Label>("ranked-title").text = RankedText.Title;
            // Ranked is Thulla's: the card rests while the Rung board is chosen.
            var rankedCard = root.Q<VisualElement>("ranked-card");
            void ShowRanked() => rankedCard.style.display = ranked == null || Navigation.GamePick.Chosen == GameFilter.Rung ? DisplayStyle.None : DisplayStyle.Flex;
            ShowRanked();
            _list = root.Q<VisualElement>("list");
            _me = root.Q<VisualElement>("me");
            _status = root.Q<Label>("status");
            _reset = root.Q<Label>("reset");
            Navigation.GamePick.Mount(root, () =>
            {
                ShowRanked();
                GameChanged?.Invoke(Navigation.GamePick.Chosen);
            });
            _model.Changed += Refresh;
            Refresh();
        }

        /// <summary>The player picked another game's board.</summary>
        public Action<GameFilter>? GameChanged { get; set; }

        public void Dispose() => _model.Changed -= Refresh;

        /// <summary>Loads the board again after an error; null hides Retry.</summary>
        public Action? Retry { get; set; }

        /// <summary>The empty board's one action (GDD 14.13): a round of Quick Play; null hides it.</summary>
        public Action? PlayNow { get; set; }

        private static Button Chip(VisualElement root, string name, string text, Action clicked)
        {
            var chip = root.Q<Button>(name);
            chip.text = text;
            chip.clicked += clicked;
            return chip;
        }

        private void Refresh()
        {
            _weekly.EnableInClassList("mini-seg__item--on", _model.Period == LeaderboardPeriod.Weekly);
            _monthly.EnableInClassList("mini-seg__item--on", _model.Period == LeaderboardPeriod.Monthly);
            _everyone.EnableInClassList("mini-seg__item--on", !_model.Friends);
            _friends.EnableInClassList("mini-seg__item--on", _model.Friends);
            var page = _model.Page;
            _status.text = "";
            _reset.text = page?.NextResetTs is long reset ? Strings.Format(UiText.ResetsIn, Duration(reset - _nowMs())) : "";
            _list.Clear();
            _me.Clear();
            if (_model.ErrorCode != null)
            {
                _me.style.display = DisplayStyle.None;
                ListState.Error(_list, _model.ErrorCode, Retry);
                return;
            }

            if (page == null)
            {
                _me.style.display = DisplayStyle.None;
                if (_model.Loading)
                {
                    ListState.Loading(_list);
                }

                return;
            }

            if (page.Rows.Count == 0 && !_model.Loading)
            {
                // The way onto the board is the board's own game's (a Rung board counts bazis, not rounds).
                var empty = _model.Game switch
                {
                    Hulla.Application.Progress.GameFilter.Rung => UiText.BoardEmptyRung,
                    Hulla.Application.Progress.GameFilter.All => UiText.BoardEmptyAll,
                    _ => UiText.BoardEmpty,
                };
                ListState.Empty(_list, empty, PlayNow == null ? null : UiText.PlayNow, PlayNow);
            }

            LeaderboardRow? above = null;
            foreach (var row in page.Rows)
            {
                var mine = row.UserId == _myId;
                // Your own row is pinned above the list; the list holds everyone else.
                if (!mine || page.Me == null)
                {
                    _list.Add(Row(row, mine));
                }

                if (page.Me != null && row.Rank == page.Me.Rank - 1)
                {
                    above = row;
                }
            }

            // Your own row pinned on top with how far to climb (design: Trophies · Leaderboard).
            _me.style.display = page.Me != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (page.Me != null)
            {
                var me = Row(page.Me, true);
                me.AddToClassList("board__me-row");
                // As in the concept: the face first, then the rank small over "You", then points and the climb.
                var who = me.Q(className: "board__who");
                var rank = me.Q<Label>(className: "leaderboard__rank");
                if (who != null && rank != null)
                {
                    who.Insert(0, rank);
                    var name = who.Q<Label>(className: "leaderboard__name");
                    if (name != null)
                    {
                        name.text = UiText.You;
                    }
                }

                var climb = new Label(above != null
                    ? Strings.Format(UiText.PointsToClimb, page.Me.Points, Math.Max(1, above.Points - page.Me.Points + 1))
                    : Strings.Format(UiText.PointsShort, page.Me.Points));
                climb.AddToClassList("board__climb");
                who?.Add(climb);

                _me.Add(me);
            }
        }

        private static VisualElement Row(LeaderboardRow row, bool mine)
        {
            var line = new VisualElement();
            line.AddToClassList("leaderboard__row");
            if (mine)
            {
                line.AddToClassList("leaderboard__row--me");
            }

            var rank = new Label(row.Rank.ToString());
            rank.AddToClassList("leaderboard__rank");
            if (row.Rank is >= 1 and <= 3)
            {
                rank.AddToClassList("leaderboard__rank--" + row.Rank);
            }
            line.Add(rank);
            var face = new VisualElement { pickingMode = PickingMode.Ignore };
            face.AddToClassList("board__face");
            var initial = new Label();
            initial.AddToClassList("seat__initial");
            face.Add(initial);
            TableKit.AvatarArt.Apply(face, initial, TableKit.AvatarArt.ForAccount(row.UserId), row.Name);
            line.Add(face);
            var who = new VisualElement();
            who.AddToClassList("board__who");
            var name = new Label(mine ? Strings.Format(UiText.YouAre, row.Name) : row.Name);
            name.AddToClassList("leaderboard__name");
            who.Add(name);
            line.Add(who);
            var points = new Label(Strings.Format(UiText.PointsShort, row.Points));
            points.AddToClassList("leaderboard__points");
            line.Add(points);
            return line;
        }

        /// <summary>"3d 4h", "5h 12m" or "12m".</summary>
        public static string Duration(long ms)
        {
            var span = TimeSpan.FromMilliseconds(Math.Max(0, ms));
            if (span.TotalDays >= 1)
            {
                return Strings.Get("ui.duration_days_hours", (int)span.TotalDays, span.Hours);
            }

            return span.TotalHours >= 1
                ? Strings.Get("ui.duration_hours_minutes", (int)span.TotalHours, span.Minutes)
                : Strings.Get("ui.duration_minutes", Math.Max(1, span.Minutes));
        }
    }
}

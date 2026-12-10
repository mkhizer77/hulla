using System;
using Hulla.Application.Table;
using Hulla.Presentation.Text;
using UnityEngine.UIElements;
using Sheet = Hulla.Presentation.Navigation.Sheet;

namespace Hulla.Presentation.TableKit
{
    /// <summary>
    /// The Watching sheet, the same in the lobby and at the table (owner, 10 Dec): who watches and whose
    /// friend they are, a mute toggle on every row for everyone, and for the host Seat (or Swap when the
    /// table is full), Remove, and "Move a player to watchers". It follows the table while open.
    /// </summary>
    public sealed class WatchersSheet
    {
        private readonly TableClient _client;
        private readonly VisualElement _panel;
        private readonly VisualElement _body;
        private readonly Func<string, bool>? _isMuted;
        private readonly Action<string, bool>? _setMuted;
        private readonly Action<string, string>? _openPlayer;

        private WatchersSheet(VisualElement anyInside, TableClient client, Func<string, bool>? isMuted, Action<string, bool>? setMuted, Action<string, string>? openPlayer)
        {
            _client = client;
            _isMuted = isMuted;
            _setMuted = setMuted;
            _openPlayer = openPlayer;
            _panel = Sheet.Open(anyInside, null);
            _panel.AddToClassList("watch-sheet");
            _body = new VisualElement();
            _body.AddToClassList("watch-sheet__body");
            _panel.Add(_body);
            client.Model.Changed += Fill;
            _panel.RegisterCallback<DetachFromPanelEvent>(_ => client.Model.Changed -= Fill);
            Fill();
        }

        /// <summary>Opens the sheet over <paramref name="anyInside"/>'s root.</summary>
        public static void Open(VisualElement anyInside, TableClient client, Func<string, bool>? isMuted, Action<string, bool>? setMuted, Action<string, string>? openPlayer = null)
            => _ = new WatchersSheet(anyInside, client, isMuted, setMuted, openPlayer);

        /// <summary>Free seats nobody is promised to.</summary>
        public static int FreeSeats(TableModel model)
        {
            var free = 0;
            foreach (var seat in model.Seats)
            {
                if (!seat.Occupied)
                {
                    free++;
                }
            }

            // Between rounds nobody is promised a seat: watchers first in line after a game switch are
            // plain watchers until a round ends (owner, 10 Dec).
            if (model.InRound)
            {
                foreach (var watcher in model.Spectators)
                {
                    if (watcher.SeatNext)
                    {
                        free--;
                    }
                }
            }

            return Math.Max(0, free);
        }

        /// <summary>Whether the host may move people between seats and watchers now: a private room, between rounds.</summary>
        private static bool CanMove(TableModel model) => model.IsHost && model.IsPrivate && !model.InRound;

        private void Fill()
        {
            var model = _client.Model;
            _body.Clear();
            var free = FreeSeats(model);
            var head = new VisualElement();
            head.AddToClassList("watch-sheet__head");
            var eye = new VisualElement { pickingMode = PickingMode.Ignore };
            eye.AddToClassList("watch-sheet__eye");
            head.Add(eye);
            head.Add(Line(Strings.Format(UiText.WatchingCount, model.Spectators.Count), "watch-sheet__title"));
            head.Add(Line(free > 0 ? Strings.Get("ui.seats_free", free) : UiText.WatchingNoSeats, "watch-sheet__free"));
            _body.Add(head);
            if (model.Spectators.Count == 0)
            {
                _body.Add(Line(UiText.WatchingNobody, "watch-sheet__empty"));
            }

            var list = new ScrollView(ScrollViewMode.Vertical) { verticalScrollerVisibility = ScrollerVisibility.Hidden, horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            list.AddToClassList("watch-sheet__list");
            _body.Add(list);
            foreach (var watcher in model.Spectators)
            {
                list.Add(Row(model, watcher, free));
            }

            if (model.IsHost && model.IsPrivate && model.InRound)
            {
                _body.Add(Line(UiText.WatchingBetweenRounds, "watch-sheet__foot"));
            }
            else if (CanMove(model) && HasMovablePlayer(model))
            {
                var move = new Button(() => PickPlayer(UiText.MoveToWatchersPick, null)) { text = UiText.MoveToWatchersAction };
                move.AddToClassList("watch-sheet__move");
                _body.Add(move);
            }
        }

        private VisualElement Row(TableModel model, SpectatorInfo watcher, int free)
        {
            var id = watcher.UserId;
            var name = watcher.Name;
            var mine = id == model.UserId;
            var row = new Button(() =>
            {
                if (!mine && _openPlayer != null)
                {
                    Sheet.Close(_panel);
                    _openPlayer(id, name);
                }
            }) { text = "" };
            row.AddToClassList("watch-row");
            var face = new VisualElement { pickingMode = PickingMode.Ignore };
            face.AddToClassList("seat__avatar");
            face.AddToClassList("watch-row__face");
            var initial = new Label { pickingMode = PickingMode.Ignore };
            initial.AddToClassList("seat__initial");
            face.Add(initial);
            AvatarArt.Apply(face, initial, AvatarArt.ForAccount(id), name, null);
            row.Add(face);
            var who = new VisualElement { pickingMode = PickingMode.Ignore };
            who.AddToClassList("watch-row__who");
            who.Add(Line(mine ? UiText.You : name, "watch-row__name"));
            var seatNext = watcher.SeatNext && model.InRound;
            if (seatNext)
            {
                who.Add(Line(UiText.SeatedNext, "watch-row__tag"));
            }
            else if (watcher.FriendOfSeat is long friendSeat && friendSeat < model.Seats.Count && model.Seats[(int)friendSeat].Occupied)
            {
                who.Add(Line(Strings.Format(UiText.FriendOf, model.Seats[(int)friendSeat].DisplayName ?? "?"), "watch-row__friend"));
            }

            row.Add(who);
            var actions = new VisualElement();
            actions.AddToClassList("watch-row__actions");
            row.Add(actions);
            if (!mine && _setMuted != null)
            {
                var muted = _isMuted?.Invoke(id) == true;
                var mute = IconButton(() => _setMuted(id, !muted), muted ? UiText.Unmute : UiText.Mute, muted ? "watch-row__glyph--muted" : "watch-row__glyph--mute");
                mute.EnableInClassList("watch-row__icon--muted", muted);
                actions.Add(mute);
            }

            if (model.IsHost && !seatNext)
            {
                if (free > 0)
                {
                    var seat = new Button(() => _client.SeatSpectator(id)) { text = UiText.SeatThem };
                    seat.AddToClassList("watch-row__seat");
                    actions.Add(seat);
                }
                else if (CanMove(model) && HasMovablePlayer(model))
                {
                    var swap = new Button(() => PickPlayer(Strings.Format(UiText.SwapPickTitle, name), id)) { text = UiText.SwapThem };
                    swap.AddToClassList("watch-row__seat");
                    actions.Add(swap);
                }
            }

            if (model.IsHost && !mine)
            {
                var remove = IconButton(() => Sheet.Confirm(_panel, Strings.Format(UiText.RemoveWatcherAsk, name), UiText.RemoveWatcherLine, UiText.Cancel, UiText.RemoveFromTable, () => _client.RemoveSpectator(id)), UiText.RemoveFromTable, "watch-row__glyph--remove");
                actions.Add(remove);
            }

            return row;
        }

        /// <summary>A seat the host may hand over: held by someone other than the host (a bot just goes).</summary>
        private static bool Movable(TableModel model, SeatInfo seat) => seat.Occupied && seat.Seat != model.MySeat;

        private static bool HasMovablePlayer(TableModel model)
        {
            foreach (var seat in model.Seats)
            {
                if (Movable(model, seat) && !seat.Bot)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The host picks a seated player: with <paramref name="watcherId"/> the watcher takes that seat
        /// (swap), without it the player moves to the watchers.
        /// </summary>
        private void PickPlayer(string title, string? watcherId)
        {
            var model = _client.Model;
            var picker = Sheet.Open(_panel, title);
            picker.AddToClassList("watch-sheet");
            picker.Add(Line(UiText.MoveToWatchersLineAll, "watch-sheet__line"));
            foreach (var seat in model.Seats)
            {
                if (!Movable(model, seat) || (watcherId == null && seat.Bot))
                {
                    continue;
                }

                var at = seat.Seat;
                var playerId = seat.PlayerId!;
                var row = new Button(() =>
                {
                    Sheet.Close(picker);
                    if (watcherId != null)
                    {
                        _client.SwapSpectator(watcherId, at);
                    }
                    else
                    {
                        _client.StandUp(playerId);
                    }
                }) { text = "" };
                row.AddToClassList("watch-row");
                var face = new VisualElement { pickingMode = PickingMode.Ignore };
                face.AddToClassList("seat__avatar");
                face.AddToClassList("watch-row__face");
                var initial = new Label { pickingMode = PickingMode.Ignore };
                initial.AddToClassList("seat__initial");
                face.Add(initial);
                AvatarArt.Apply(face, initial, seat.Avatar, seat.DisplayName ?? "?", seat.PhotoRef);
                row.Add(face);
                var who = new VisualElement { pickingMode = PickingMode.Ignore };
                who.AddToClassList("watch-row__who");
                who.Add(Line(seat.DisplayName ?? "?", "watch-row__name"));
                row.Add(who);
                var go = new VisualElement { pickingMode = PickingMode.Ignore };
                go.AddToClassList("watch-row__chevron");
                row.Add(go);
                picker.Add(row);
            }

            var answers = Sheet.Answers(picker);
            answers.Add(Sheet.Button(UiText.Cancel, () => Sheet.Close(picker)));
        }

        /// <summary>A round button with its icon drawn at a fixed size inside it.</summary>
        private static Button IconButton(Action click, string tooltip, string glyph)
        {
            var button = new Button(click) { text = "", tooltip = tooltip };
            button.AddToClassList("watch-row__icon");
            var icon = new VisualElement { pickingMode = PickingMode.Ignore };
            icon.AddToClassList("watch-row__glyph");
            icon.AddToClassList(glyph);
            button.Add(icon);
            return button;
        }

        private static Label Line(string text, string cls)
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            label.AddToClassList(cls);
            return label;
        }
    }
}

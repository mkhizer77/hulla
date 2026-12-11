using System;
using System.Collections.Generic;
using Hulla.Application.Services;
using Hulla.Application.Table;
using Hulla.Application.Voice;
using Hulla.Games.Shared;
using Hulla.Presentation.Accessibility;
using Hulla.Presentation.Audio;
using Hulla.Presentation.TableKit;
using Hulla.Presentation.Text;
using Hulla.Presentation.Voice;
using Hulla.Protocol;
using UnityEngine.UIElements;

namespace Hulla.Games.Rung
{
    /// <summary>
    /// The Rung table (Rung design 9) on the shared table kit: me at the bottom, my partner at the top,
    /// the trick in the centre with the pile's count under it, the rung and the two teams' tricks in a
    /// bar on the felt. The call and the court choice open as a panel over the felt for the seat that
    /// must answer. It reads the model after every message and never decides anything itself.
    /// </summary>
    public sealed class RungTableView : CardTableView, IEventPresenter, IRoundResults, IDisposable
    {
        /// <summary>How long a won trick stays face up before the next card may show (seconds).</summary>
        public const float TrickHoldSeconds = 1.5f;

        /// <summary>
        /// After the deal's last trick the table stays in view this long before the result covers it
        /// (playtest, 30 Nov: the result came up before the last trick had even been seen).
        /// </summary>
        public const float ResultWaitSeconds = 2.4f;

        private bool _playedLive;
        private string? _endPresented;
        private float _resultWait;

        private readonly PileView _pile;
        private readonly HandView _hand;
        private readonly Label _statusText;
        private readonly Label _statusSecs;
        private readonly Label _note;
        private readonly Label _toast;
        private float _stampLeft;

        /// <summary>How long a stamped word stays on the felt.</summary>
        public const float StampSeconds = 1.1f;
        private readonly VisualElement _bar = new VisualElement { name = "rung-bar" };
        private readonly VisualElement _trumpPlate = new VisualElement { name = "rung-medallion" };
        private readonly Label _trump = new Label { name = "rung-trump" };
        private readonly Label _usName = new Label { name = "rung-us" };
        private readonly Label _usCount = new Label { name = "rung-us-count" };
        private readonly Label _themName = new Label { name = "rung-them" };
        private readonly Label _themCount = new Label { name = "rung-them-count" };
        private readonly VisualElement _pileStack = new VisualElement { name = "rung-pile-cards" };
        private readonly VisualElement _resultStamp = new VisualElement { name = "rung-result-stamp" };
        private readonly Label _tricks = new Label { name = "rung-tricks" };
        private readonly Label _pileCount = new Label { name = "rung-pile" };
        private readonly Label _bazi = new Label { name = "rung-bazi" };
        private readonly Label _oneMore = new Label { name = "rung-one-more" };
        private readonly Button _lastTrickButton;
        private readonly VisualElement _ask = new VisualElement { name = "rung-ask" };
        private readonly Label _askTitle = new Label { name = "rung-ask-title" };
        private readonly VisualElement _askButtons = new VisualElement { name = "rung-ask-buttons" };
        private readonly VisualElement _result = new VisualElement { name = "rung-result" };
        private readonly Label _resultTitle = new Label { name = "rung-result-title" };
        private readonly Label _resultLine = new Label { name = "rung-result-line" };
        private readonly Label _resultBazi = new Label { name = "rung-result-bazi" };
        private readonly VisualElement _resultPanel = new VisualElement { name = "rung-result-panel" };
        private readonly VisualElement _scoreRow = new VisualElement { name = "rung-result-score" };
        private readonly VisualElement _scoreUs = new VisualElement();
        private readonly VisualElement _scoreThem = new VisualElement();
        private readonly Label _scoreUsCount = new Label { name = "rung-result-us" };
        private readonly Label _scoreThemCount = new Label { name = "rung-result-them" };
        private readonly VisualElement _scoreMedal = new VisualElement();
        private readonly Label _scoreTrump = new Label();
        private readonly VisualElement _resultQuiet = new VisualElement();
        private readonly VisualElement _tally = new VisualElement { name = "rung-tally", pickingMode = PickingMode.Ignore };
        private string? _animatedRound;
        private readonly Button _again = new Button { name = "rung-again" };
        private readonly Button _switch = new Button { name = "rung-switch" };
        private readonly Button _lobby = new Button { name = "rung-lobby" };
        private readonly Button _resultLeave = new Button { name = "rung-leave" };
        private readonly VisualElement _resultFriends = new VisualElement { name = "rung-result-friends" };
        private readonly Button _changeRules = new Button { name = "rung-change-rules" };
        private readonly Button _fair = new Button { name = "rung-fair" };
        private readonly Button _share = new Button { name = "rung-share" };
        private Action? _onShare;
        private Action? _onChangeRules;
        private Action<string, string>? _explainFairness;
        private RoundRewards _rewards = null!;
        private Func<string, bool>? _canAdd;
        private Action<string>? _addFriendChip;
        private string _friendsShownFor = "";
        private readonly List<(string Card, string Owner, long Seat)> _plays = new List<(string, string, long)>();
        private readonly List<string> _handCards = new List<string>();
        private string _askShown = "";
        private long _turnStartMs;
        private long _turnDeadlineMs;
        private bool _timedTable = true;
        private long _turnLengthMs;
        private long? _timedSeat;
        private long _timedSeatStartMs;
        private float _pulse;
        private bool _voted;
        private string _votedRound = "";
        private bool _reduceMotion;
        private readonly VisualElement _coach;
        private readonly Label _coachText;
        private readonly Button _coachButton;
        private Action? _coachAction;
        private bool _cutInTrick;

        protected override string ChatGame => ChatPhrase.Rung;

        public RungTableView(
            VisualElement root,
            TableClient client,
            IChatCatalog chat,
            Func<long> nowMs,
            Action leave,
            SoundPlayer? sounds = null,
            bool reduceMotion = false,
            bool oneTap = false,
            Action? openSettings = null,
            Action<string?>? openRules = null,
            Func<string, UnityEngine.Awaitable<Domain.Result<bool>>>? sendText = null)
            : base(root, client, chat, nowMs, leave, openSettings, openRules, sendText, sounds)
        {
            _reduceMotion = reduceMotion;
            _pile = new PileView(root.Q<VisualElement>("pile")) { ReduceMotion = reduceMotion };
            _pile.SeatBadge = seat => seat == _client.Model.MySeat ? (UnityEngine.Rect?)null : _ring.BadgeFor(seat)?.worldBound;
            _hand = new HandView(root.Q<VisualElement>("hand")) { OneTap = oneTap };
            _hand.Played += card => _client.PlayCard(card);
            _hand.Refused += card => CardRefused?.Invoke(card);
            _statusText = root.Q<Label>("status-text");
            _statusSecs = root.Q<Label>("status-secs");
            _note = root.Q<Label>("pile-note");
            _toast = root.Q<Label>("toast");
            // Thulla's own controls on the shared layout: hand-taking, the discard, the recap and its results.
            // The coach stays hidden too until the tutorial speaks.
            foreach (var name in new[] { "take-hand", "discard", "recap", "coach", "results" })
            {
                var element = root.Q<VisualElement>(name);
                if (element != null)
                {
                    element.style.display = DisplayStyle.None;
                }
            }

            _coach = root.Q<VisualElement>("coach");
            _coachText = root.Q<Label>("coach-text");
            _coachButton = root.Q<Button>("coach-next");
            _coachButton.clicked += () => _coachAction?.Invoke();
            var felt = root.Q<VisualElement>("felt");
            // On the rail, not the felt: the felt clips to its round edge and the board sits on the rim.
            var rail = root.Q<VisualElement>("rail") ?? felt;
            BuildBar(rail);
            rail.RegisterCallback<GeometryChangedEvent>(_ => PlaceBar(rail));
            BuildAsk(root);
            BuildPile(felt);
            BuildResult(root, leave);
            // Single Sar and Hokm only: in Double Sar the won tricks lie face down by rule (design 9.2).
            _lastTrickButton = AddLastTrickButton(_note.parent ?? felt, OpenLastTrick);
            _client.Model.Changed += Refresh;
            Refresh();
        }

        /// <summary>Raised when the player taps a card that can't be played (the tutorial counts these).</summary>
        public event Action<string>? CardRefused;

        /// <summary>The coach's line while the bubble shows; empty otherwise. Read by tests.</summary>
        public string CoachText => _coach.style.display == DisplayStyle.Flex ? _coachText.text : "";

        /// <summary>The tutorial coach's bubble over the table; a button when the step waits for the player.</summary>
        public void ShowCoach(string text, string? button = null, Action? onButton = null)
        {
            _coachText.text = text;
            _coachAction = onButton;
            _coachButton.text = button ?? "";
            _coachButton.style.display = button == null ? DisplayStyle.None : DisplayStyle.Flex;
            _coach.style.display = DisplayStyle.Flex;
        }

        public void HideCoach() => _coach.style.display = DisplayStyle.None;

        /// <summary>The tutorial's table: ✕ to skip, the step counter in the plate, no quick chat, mic, chat or menu.</summary>
        public void UseTutorial(Func<string> header)
        {
            UseTutorialChrome(header);
            Refresh();
        }

        /// <summary>The panel's title while it is open; empty otherwise. Read by tests.</summary>
        public string AskTitle => _ask.style.display == DisplayStyle.Flex ? _askTitle.text : "";

        public string ResultTitle => _result.style.display == DisplayStyle.Flex ? _resultTitle.text : "";

        public string StatusText => _statusText.text;

        public string ScoreText => _tricks.text;

        /// <summary>The stamp's text while it shows; empty otherwise. Read by tests.</summary>
        public string StampText => _toast.style.display == DisplayStyle.Flex ? _toast.text : "";

        /// <summary>A word stamped on the felt for a moment (kaat, court), in the skin's stamp style.</summary>
        private void Stamp(string text)
        {
            _toast.text = text;
            _toast.style.display = DisplayStyle.Flex;
            _stampLeft = StampSeconds;
        }

        /// <summary>The bazi so far, from the menu: points, deals and courts by team.</summary>
        protected override void AddMenuItems(Action<string, Action> item) => item(UiText.Score, OpenScore);

        private void OpenScore()
        {
            var model = _client.Model;
            var team = RungModel.TeamOf(model.MySeat ?? 0);
            var teams = model.Rung.Teams;
            var panel = Hulla.Presentation.Navigation.Sheet.Open(_root, RungText.ScoreTitle);
            long Of(System.Collections.Generic.IReadOnlyList<long>? values, int side) => values != null && values.Count >= 2 ? values[side] : 0;
            // The bazi's points on the pairs' own colours, as on the scoreboard (redesign, 1 Dec).
            var row = new VisualElement { name = "score-pairs" };
            row.AddToClassList("rung-score__pairs");
            row.Add(TeamPlate("rung-bar__team--us", new Label(RungText.Us), new Label(Strings.Format("{0}", Of(teams?.Points, team)))));
            row.Add(TeamPlate("rung-bar__team--them", new Label(RungText.Them), new Label(Strings.Format("{0}", Of(teams?.Points, 1 - team)))));
            panel.Add(row);
            panel.Add(Hulla.Presentation.Navigation.Sheet.Line(Strings.Format(RungText.Bazi, Of(teams?.Points, team), Of(teams?.Points, 1 - team))));
            panel.Add(Hulla.Presentation.Navigation.Sheet.Line(Strings.Format(RungText.ScoreLine, Of(teams?.DealsWon, team), Of(teams?.DealsWon, 1 - team))));
            panel.Add(Hulla.Presentation.Navigation.Sheet.Line(Strings.Format(RungText.CourtsLine, Of(teams?.Courts, team), Of(teams?.Courts, 1 - team))));
            Hulla.Presentation.Navigation.Sheet.Answers(panel).Add(Hulla.Presentation.Navigation.Sheet.Button(UiText.Close, () => Hulla.Presentation.Navigation.Sheet.Close(panel), "yes"));
        }

        public void ApplySettings(bool oneTap, bool reduceMotion, bool largeCards, bool haptics = true)
        {
            _haptics = haptics;
            TurnPointer.Still = reduceMotion;
            _hand.OneTap = oneTap;
            _hand.SetLargeCards(largeCards);
            _reduceMotion = reduceMotion;
            _pile.ReduceMotion = reduceMotion;
        }

        /// <summary>The model is already current; this only says how long the table holds the picture.</summary>
        public float Present(ServerMessage message)
        {
            switch (message.Payload)
            {
                case RungCardPlayed played:
                    _playedLive = true;
                    if (played.Cut)
                    {
                        _sounds?.Play(Sound.RungKaat);
                    }
                    else
                    {
                        _sounds?.Play(Sound.CardTap, SoundKit.TrickPitch(_client.Model.Rung.Trick.Count - 1));
                    }

                    ScreenReader.Say(Speech.Played(NameOf(played.Seat), played.Card, false));
                    if (played.Cut)
                    {
                        // The kaat (design 9.3): a rung on a suit the seat could not follow.
                        Stamp(RungText.Kaat);
                        Buzz(played.Seat == _client.Model.MySeat ? Haptic.ThullaGiven : Haptic.CardPlay);
                        _cutInTrick = true;
                        SetContext(RungChatContext.OnCut(_client.Model.MySeat, played.Seat));
                    }
                    else
                    {
                        if (played.Seat == _client.Model.MySeat)
                        {
                            Buzz(Haptic.CardPlay);
                        }

                        if (_client.Model.Rung.Trick.Count == 1)
                        {
                            _cutInTrick = false;
                            SetContext(RungChatContext.OnLead(_client.Model.MySeat, _client.Model.Rung.RunSeat != null));
                        }
                    }

                    return 0f;
                case RungTrickWon won:
                    ScreenReader.Say(Strings.Format(RungText.WonTrick, NameOf(won.Winner)));
                    if (_client.Model.Rung.RunSeat != null)
                    {
                        // One more (design 9.3): the winner's next trick in a row takes the pile (RG17).
                        _sounds?.Play(Sound.RungOneMore);
                    }

                    if (RungChatContext.OnTrickWon(_client.Model.MySeat, _client.Model.Rung.RunSeat != null, _cutInTrick) is string run)
                    {
                        SetContext(run);
                    }

                    return _reduceMotion ? 0.3f : TrickHoldSeconds;
                case RungRoundEnd end:
                    _endPresented = end.RoundId;
                    _resultWait = _reduceMotion ? 0.6f : ResultWaitSeconds;
                    SetContext(RungChatContext.OnDealEnd(_client.Model.MySeat, end.Kind != RungOutcomeKind.Win, end.WinnerTeam, end.Series?.Finished == true));
                    if (end.Kind != RungOutcomeKind.Win)
                    {
                        Stamp(end.Kind == RungOutcomeKind.Court52 ? RungText.Court52 : RungText.CourtStamp);
                        // The dealer's team's court and all thirteen tricks get the louder one (design 9.3).
                        _sounds?.Play(end.Kind == RungOutcomeKind.Court52 || !end.ByCaller ? Sound.RungGoonCourt : Sound.RungCourt);
                    }
                    else
                    {
                        var lost = _client.Model.MySeat is long mine && RungModel.TeamOf(mine) != end.WinnerTeam;
                        _sounds?.Play(lost ? Sound.RungDealLost : Sound.RungDealWon);
                    }

                    return 0f;
                case TurnStart turn when turn.Seat == _client.Model.MySeat:
                    TurnCue();
                    return 0f;
                case RungPileTaken taken:
                    _sounds?.Play(Sound.RungPile);
                    SetContext(RungChatContext.OnPile(_client.Model.MySeat, taken.Team));
                    Say(Strings.Format(RungText.PileTaken, NameOf(taken.Seat)));
                    return _reduceMotion ? 0.3f : TrickHoldSeconds;
                case RungTrumpCalled called:
                    _sounds?.Play(Sound.RungCall);
                    SetContext(RungChatContext.OnCall(_client.Model.MySeat));
                    ScreenReader.Say(Strings.Format(RungText.Called, NameOf(called.Seat), RungText.SuitName(called.Suit.ToString()[0])));
                    return 0.6f;
                case RungRedealt redealt:
                    Say(Strings.Format(RungText.Redealt, NameOf(redealt.Seat)));
                    return 0.6f;
                case RungRoundStart _:
                    _playedLive = false;
                    _endPresented = null;
                    _cutInTrick = false;
                    SetContext(RungChatContext.Any);
                    _sounds?.Play(Sound.Deal);
                    return 0f;
                default:
                    return 0f;
            }
        }

        public void Tick(float deltaSeconds)
        {
            TickShared(deltaSeconds);
            if (_stampLeft > 0f)
            {
                _stampLeft -= deltaSeconds;
                if (_stampLeft <= 0f)
                {
                    _toast.style.display = DisplayStyle.None;
                }
            }

            if (_resultWait > 0f)
            {
                _resultWait -= deltaSeconds;
                if (_resultWait <= 0f)
                {
                    Refresh();
                }
            }

            _pulse += deltaSeconds;
            var model = _client.Model;
            if (model.MyTurn && !model.Timed)
            {
                _me.ShowUntimed(TimerPhase.Breath(_pulse, _reduceMotion));
                _statusSecs.style.display = DisplayStyle.None;
                return;
            }

            if (model.MyTurn)
            {
                var left = Math.Max(0, _turnDeadlineMs - _nowMs());
                var total = Math.Max(1, _turnDeadlineMs - _turnStartMs);
                var seconds = left / 1000f;
                _me.ShowTimer((float)left / total, seconds, TimerPhase.Pulse(seconds, _pulse, _reduceMotion));
                var whole = (left + 999) / 1000;
                _statusSecs.text = Strings.Format(UiText.SecondsShort, whole);
                _statusSecs.style.display = whole <= 10 ? DisplayStyle.Flex : DisplayStyle.None;
                // The call has its own clock, shown on the call itself (owner, 10 Dec).
                if (_askShown.StartsWith("call:", StringComparison.Ordinal))
                {
                    _askHint.text = Strings.Format(RungText.ChooseHintTimed, whole);
                }

                return;
            }

            _statusSecs.style.display = DisplayStyle.None;
            if (!model.InRound || model.TurnSeat == null)
            {
                return;
            }

            if (_turnLengthMs <= 0 || !_timedTable)
            {
                _ring.BadgeFor(model.TurnSeat.Value)?.ShowUntimed(TimerPhase.Breath(_pulse, _reduceMotion));
                return;
            }

            // Another seat's deadline is its own; its ring drains over the length of my last turn.
            var theirs = Math.Max(0, _turnLengthMs - (_nowMs() - _timedSeatStartMs));
            _ring.BadgeFor(model.TurnSeat.Value)?.ShowTimer((float)theirs / _turnLengthMs, theirs / 1000f, TimerPhase.Pulse(theirs / 1000f, _pulse, _reduceMotion));
        }

        public void Dispose()
        {
            _client.Model.Changed -= Refresh;
            Hulla.Presentation.Navigation.Toasts.Hold(null);
            DisposeShared();
        }

        private void BuildBar(VisualElement felt)
        {
            // The scoreboard (two-games concept): my pair's plate, the rung in a medallion, the other pair's plate;
            // under it the pile with its count and the bazi score.
            _bar.AddToClassList("rung-bar");
            _bar.pickingMode = PickingMode.Ignore;
            var board = new VisualElement { name = "rung-board" };
            board.AddToClassList("rung-bar__board");
            _trumpPlate.AddToClassList("rung-bar__medallion");
            _trump.AddToClassList("rung-bar__trump");
            _trumpPlate.Add(_trump);
            _tricks.AddToClassList("rung-bar__tricks");
            board.Add(TeamPlate("rung-bar__team--us", _usName, _usCount, _usWon));
            board.Add(TeamPlate("rung-bar__team--them", _themName, _themCount, _themWon));
            board.Add(_trumpPlate);
            board.Add(_tricks);
            var under = new VisualElement { name = "rung-under" };
            under.AddToClassList("rung-bar__under");
            _pileStack.AddToClassList("rung-bar__pile-cards");
            _pileCount.AddToClassList("rung-bar__pile");
            _pileStack.Add(_pileCount);
            _bazi.AddToClassList("rung-bar__bazi");

            under.Add(_pileStack);
            // The bazi on a ribbon of its own, a blue and an orange dot either side: my pair's score first.
            _baziRibbon.AddToClassList("rung-bar__ribbon");
            foreach (var side in new[] { "us", "them" })
            {
                var dot = new VisualElement { pickingMode = PickingMode.Ignore };
                dot.AddToClassList("rung-bar__bazi-dot");
                dot.AddToClassList("rung-bar__bazi-dot--" + side);
                _baziRibbon.Add(dot);
                if (side == "us")
                {
                    _baziRibbon.Add(_bazi);
                }
            }

            under.Add(_baziRibbon);
            _bar.Add(board);
            _bar.Add(under);
            // "One more takes the pile" under the pile and the score, not printed over the trick.
            _oneMore.AddToClassList("rung-bar__note");
            _oneMore.style.display = DisplayStyle.None;
            _bar.Add(_oneMore);
            felt.Add(_bar);
        }

        /// <summary>How far above the table's bottom edge the board starts, in canvas pixels.</summary>
        public const float BoardLift = 96f;

        /// <summary>What the board, the won tricks and the bazi ribbon need under the rug's edge.</summary>
        private const float BelowBoard = 190f;

        /// <summary>
        /// The board straddles the bottom edge of the table, on my side: the partner's seat covers the top
        /// edge on a phone. The table is a square centred in the rail, as wide as the rail's shorter side.
        /// </summary>
        private void PlaceBar(VisualElement rail)
        {
            var width = rail.resolvedStyle.width;
            var height = rail.resolvedStyle.height;
            if (float.IsNaN(width) || float.IsNaN(height) || height <= 0f)
            {
                return;
            }

            var side = Math.Min(width, height);
            // On a short screen the board rises onto the rug so the bazi ribbon under it stays clear of the
            // player's tray (redesign, 1 Dec); there is room for it below the rug on a tall one.
            var zone = rail.parent;
            var below = zone != null && !float.IsNaN(zone.layout.height) ? zone.layout.height - (rail.layout.y + (height / 2f) + (side / 2f)) : BelowBoard;
            var lift = BoardLift + Math.Max(0f, BelowBoard - below);
            _bar.style.top = (height / 2f) + (side / 2f) - lift;
        }

        private static VisualElement TeamPlate(string side, Label name, Label count, VisualElement? won = null)
        {
            var plate = new VisualElement();
            plate.AddToClassList("rung-bar__team");
            plate.AddToClassList(side);
            name.AddToClassList("rung-bar__team-name");
            count.AddToClassList("rung-bar__team-count");
            if (won != null)
            {
                // The tricks the pair has won: a small face-down stack tucked under its half, in its colour.
                won.AddToClassList("rung-bar__won");
                for (var k = 1; k <= 3; k++)
                {
                    var back = new VisualElement { pickingMode = PickingMode.Ignore };
                    back.AddToClassList("rung-bar__won-card");
                    back.AddToClassList("rung-bar__won-card--" + k);
                    won.Add(back);
                }

                plate.Add(won);
            }

            plate.Add(name);
            plate.Add(count);
            return plate;
        }

        private readonly VisualElement _baziRibbon = new VisualElement { name = "rung-bazi-ribbon", pickingMode = PickingMode.Ignore };
        private readonly VisualElement _usWon = new VisualElement { name = "rung-won-us", pickingMode = PickingMode.Ignore };
        private readonly VisualElement _themWon = new VisualElement { name = "rung-won-them", pickingMode = PickingMode.Ignore };

        /// <summary>
        /// The call and the court choice as the app's plain popup over the table (redesign, 1 Dec): a cream
        /// card with a thin outline in the middle of the screen. The table dims under it but the hand does
        /// not: the five cards are what the rung is chosen from.
        /// </summary>
        private void BuildAsk(VisualElement root)
        {
            _ask.AddToClassList("rung-ask");
            _ask.AddToClassList("rung-ask--popup");
            _askTitle.AddToClassList("rung-ask__title");
            _askHint.AddToClassList("rung-ask__hint");
            _askHint.style.display = DisplayStyle.None;
            _askButtons.AddToClassList("rung-ask__buttons");
            _ask.Add(_askTitle);
            _ask.Add(_askHint);
            _ask.Add(_askButtons);
            _ask.style.display = DisplayStyle.None;
            _ask.style.position = Position.Absolute;
            _askDim.style.position = Position.Absolute;
            _askDim.AddToClassList("rung-ask__dim");
            _askDim.style.display = DisplayStyle.None;
            var hand = root.Q<VisualElement>("hand");
            if (hand?.parent is { } host)
            {
                host.Insert(host.IndexOf(hand), _askDim);
                host.Insert(host.IndexOf(hand), _ask);
            }
            else
            {
                root.Add(_askDim);
                root.Add(_ask);
            }
        }

        private readonly Label _askHint = new Label { name = "rung-ask-hint" };
        private readonly VisualElement _askDim = new VisualElement { name = "rung-ask-dim" };

        /// <summary>
        /// The pile in the felt's centre (redesign, 1 Dec): a fanned face-down stack with a round gold count,
        /// to the left of the trick, and "One more takes the pile" as a message pill above it.
        /// </summary>
        private void BuildPile(VisualElement felt)
        {
            var spot = new VisualElement { name = "rung-pile-spot", pickingMode = PickingMode.Ignore };
            spot.AddToClassList("rung-pile");
            _pileStack.RemoveFromHierarchy();
            _pileStack.RemoveFromClassList("rung-bar__pile-cards");
            _pileStack.AddToClassList("rung-pile__cards");
            _pileCount.RemoveFromClassList("rung-bar__pile");
            _pileCount.AddToClassList("rung-pile__count");
            spot.Add(_pileStack);
            _oneMore.RemoveFromHierarchy();
            _oneMore.RemoveFromClassList("rung-bar__note");
            _oneMore.AddToClassList("rung-pile__note");
            var icon = new VisualElement { pickingMode = PickingMode.Ignore };
            icon.AddToClassList("rung-pile__note-icon");
            _oneMore.Add(icon);
            spot.Add(_oneMore);
            felt.Add(spot);
        }

        private void AskMidBazi(string question, string act, Action go)
        {
            if (_client.Model.Rung.BaziFinished || _client.Model.Spectating)
            {
                go();
                return;
            }

            Hulla.Presentation.Navigation.Sheet.Confirm(_root, question, UiText.MidBaziLine, UiText.Stay, act, go);
        }

        private void BuildResult(VisualElement root, Action leave)
        {
            // The deal result (playtest, 1 Dec redesign): the table dims, the title, then the two pairs'
            // plates with their tricks and the rung's medallion between them, the bazi score, what the
            // deal paid, Next deal, and Switch and Leave side by side. Each part comes in in turn.
            _result.AddToClassList("rung-result");
            var panel = _resultPanel;
            panel.AddToClassList("panel");
            panel.AddToClassList("rung-result__panel");
            _resultTitle.AddToClassList("title");
            _resultTitle.AddToClassList("title--small");
            _resultTitle.AddToClassList("rung-result__title");
            _resultLine.AddToClassList("turn");
            _resultLine.AddToClassList("rung-result__line");
            _resultBazi.AddToClassList("rung-result__bazi");
            foreach (var button in new[] { _again, _switch, _lobby, _resultLeave })
            {
                button.AddToClassList("button");
            }

            _again.AddToClassList("button--primary");
            _again.AddToClassList("rung-result__again");
            _switch.AddToClassList("button--quiet");
            _switch.AddToClassList("button--small");
            _lobby.AddToClassList("button--quiet");
            _lobby.AddToClassList("button--small");
            // The host's way back to the room's lobby; the bazi score stays (playtest, 10 Dec).
            _lobby.text = UiText.BackToLobby;
            _lobby.clicked += _client.BackToLobby;
            _resultLeave.AddToClassList("button--quiet");
            _resultLeave.AddToClassList("button--small");
            _again.clicked += VoteNext;
            _switch.text = Strings.Format(RungText.SwitchTo, UiText.GameThulla);
            // In the middle of a bazi both end it for the table: one question first.
            _switch.clicked += () => AskMidBazi(UiText.SwitchMidBaziAsk, _switch.text, () => _client.ChangeGame(GameId.Thulla));
            _resultLeave.text = UiText.LeaveTable;
            _resultLeave.clicked += () => AskMidBazi(UiText.LeaveMidBaziAsk, UiText.Leave, leave);
            _resultStamp.AddToClassList("rung-result__stamp");
            _resultStamp.pickingMode = PickingMode.Ignore;

            _scoreRow.AddToClassList("rung-result__score");
            _scoreRow.pickingMode = PickingMode.Ignore;
            _scoreUs.Add(new Label(RungText.Us));
            _scoreUs.Add(_scoreUsCount);
            _scoreThem.Add(new Label(RungText.Them));
            _scoreThem.Add(_scoreThemCount);
            foreach (var (plate, side) in new[] { (_scoreUs, "rung-bar__team--us"), (_scoreThem, "rung-bar__team--them") })
            {
                plate.AddToClassList("rung-bar__team");
                plate.AddToClassList(side);
                plate.AddToClassList("rung-result__team");
                plate[0].AddToClassList("rung-bar__team-name");
                plate[1].AddToClassList("rung-bar__team-count");
            }

            _scoreMedal.AddToClassList("rung-result__medallion");
            _scoreTrump.AddToClassList("rung-bar__trump");
            _scoreMedal.Add(_scoreTrump);
            // The medallion is drawn last, over an empty slot between the plates, so neither plate covers it
            // (playtest, 10 Dec: the orange plate lay over the rung).
            var slot = new VisualElement { pickingMode = PickingMode.Ignore };
            slot.AddToClassList("rung-result__medallion-slot");
            _scoreRow.Add(_scoreUs);
            _scoreRow.Add(slot);
            _scoreRow.Add(_scoreThem);
            _scoreRow.Add(_scoreMedal);

            panel.Add(_resultStamp);
            panel.Add(_scoreRow);
            panel.Add(_resultLine);
            panel.Add(_resultBazi);
            // Deal by deal, as the game-over concept has it (owner, 2 Dec).
            _tally.AddToClassList("rung-tally");
            panel.Add(_tally);
            // What the deal paid, the 2x offer, the level bar and Add chips: the same rows as Thulla's result.
            _rewards = RoundRewards.AddTo(panel, "rung-");
            _resultFriends.AddToClassList("rung-result__friends");
            panel.Add(_resultFriends);
            // The quiet buttons in an even grid, two to a row at one width: Switch and Change rules for
            // the host, Fair deal and Share (as on Thulla's results), then Leave.
            _resultQuiet.AddToClassList("rung-result__quiet");
            _resultQuiet.AddToClassList("rung-result__grid");
            foreach (var button in new[] { _changeRules, _fair, _share })
            {
                button.AddToClassList("button");
                button.AddToClassList("button--quiet");
                button.AddToClassList("button--small");
                button.style.display = DisplayStyle.None;
            }


            _changeRules.text = UiText.ChangeRules;
            _changeRules.clicked += () => _onChangeRules?.Invoke();
            _fair.text = UiText.FairDealShort;
            _fair.clicked += () => ExplainFinishedDeal();
            _share.text = UiText.ShareResult;
            _share.clicked += () => _onShare?.Invoke();
            // The game-over screen (owner, 2 Dec, concept set B): the title on the ribbon, the boards and the
            // tally, and the same actions as Thulla's: the main button with Share beside it, Change rules and
            // Fair deal, the host's switch, then Leave table.
            _result.AddToClassList("go__screen");
            _result.Add(Hulla.Games.Shared.GameOverLayout.Ribbon(_resultTitle));
            _result.Add(panel);
            var switchRow = new VisualElement { name = "rung-switch-row" };
            switchRow.Add(_switch);
            switchRow.Add(_lobby);
            _result.Add(Hulla.Games.Shared.GameOverLayout.Actions(_again, _share, _changeRules, _fair, switchRow, _resultLeave));
            _result.style.display = DisplayStyle.None;
            root.Add(_result);
        }

        /// <summary>The result's parts come in one after another, once a deal (playtest, 1 Dec).</summary>
        private void AnimateResult(long us, long them, bool court)
        {
            Hulla.Presentation.Theme.Entrance.Play(_resultPanel, Hulla.Presentation.Theme.Entrance.Kind.Rise, 0, _reduceMotion);
            Hulla.Presentation.Theme.Entrance.Play(_resultTitle, Hulla.Presentation.Theme.Entrance.Kind.Pop, 140, _reduceMotion);
            Hulla.Presentation.Theme.Entrance.Play(_scoreUs, Hulla.Presentation.Theme.Entrance.Kind.FromLeft, 260, _reduceMotion);
            Hulla.Presentation.Theme.Entrance.Play(_scoreThem, Hulla.Presentation.Theme.Entrance.Kind.FromRight, 260, _reduceMotion);
            Hulla.Presentation.Theme.Entrance.Play(_scoreMedal, Hulla.Presentation.Theme.Entrance.Kind.Slam, 420, _reduceMotion);
            Hulla.Presentation.Theme.Entrance.Count(_scoreUsCount, us, "{0}", 520, _reduceMotion);
            Hulla.Presentation.Theme.Entrance.Count(_scoreThemCount, them, "{0}", 520, _reduceMotion);
            Hulla.Presentation.Theme.Entrance.Play(_resultBazi, Hulla.Presentation.Theme.Entrance.Kind.Rise, 760, _reduceMotion);
            if (court)
            {
                Hulla.Presentation.Theme.Entrance.Play(_resultStamp, Hulla.Presentation.Theme.Entrance.Kind.Slam, 900, _reduceMotion);
            }

            Hulla.Presentation.Theme.Entrance.Play(_again, Hulla.Presentation.Theme.Entrance.Kind.Rise, 1000, _reduceMotion);
            Hulla.Presentation.Theme.Entrance.Play(_tally, Hulla.Presentation.Theme.Entrance.Kind.Rise, 900, _reduceMotion);
        }

        private void Refresh()
        {
            var model = _client.Model;
            var rung = model.Rung;
            _info.text = _tutorialHeader?.Invoke() ?? (model.IsPrivate && model.Code.Length > 0 ? model.Code : UiText.QuickPlayTable) + (model.FairDealCommitted ? " ✓" : "");
            RefreshEye(model);
            RefreshSeats(model, rung);
            RefreshBar(model, rung);
            RefreshTrick(rung);
            RefreshHand(model, rung);
            RefreshTurn(model, rung);
            RefreshAsk(model, rung);
            RefreshResult(model, rung);
            ShowVoice();
        }

        private void RefreshSeats(TableModel model, RungModel rung)
        {
            var mySeat = model.MySeat ?? 0;
            _ring.Spectating = model.Spectating;
            _ring.Layout(RungModel.Seats, mySeat);
            var shown = model.Spectating ? RungModel.Seats : RungModel.Seats - 1;
            for (var i = 0; i < shown && i < _ring.Badges.Count; i++)
            {
                var seat = _ring.SeatAt(i);
                var info = seat < model.Seats.Count ? model.Seats[(int)seat] : default;
                var partner = !model.Spectating && seat == RungModel.PartnerOf(mySeat);
                var state = info.Bot ? UiText.BotTag : info.Occupied && !info.Connected ? (info.AutoPlay ? UiText.SeatAwayAutoPlay : UiText.SeatAwayWaiting) : info.AutoPlay ? UiText.SeatAutoPlay : partner ? RungText.Partner : "";
                // The crown marks the seat whose run is alive: one more trick takes the pile (RG17).
                _ring.Badges[i].Show(NameOf(seat), rung.HandCount((int)seat), model.InRound && model.TurnSeat == seat, state, model.InRound && rung.RunSeat == seat, null, info.Avatar, false, info.PhotoRef);
                _ring.Badges[i].EnableInClassList("seat--partner", partner);
                // Every seat wears its pair's colour, as on the scoreboard and in the lobby (design 9.2).
                var ours = RungModel.TeamOf(seat) == RungModel.TeamOf(mySeat);
                _ring.Badges[i].EnableInClassList("seat--team-us", ours);
                _ring.Badges[i].EnableInClassList("seat--team-them", !ours);
                _ring.Badges[i].ShowBack(info.CardBack);
            }

            _me.EnableInClassList("seat--team-us", model.MySeat != null);
            if (model.MySeat != null)
            {
                var me = model.Seats.Count > mySeat ? model.Seats[(int)mySeat] : default;
                _me.Show(NameOf(mySeat), me.Avatar, true, model.MyTurn, model.InRound && rung.RunSeat == mySeat, "", me.PhotoRef);
                if (!model.MyTurn)
                {
                    _me.HideTimer();
                }
            }
        }

        private void RefreshBar(TableModel model, RungModel rung)
        {
            var team = RungModel.TeamOf(model.MySeat ?? 0);
            _trump.text = rung.Trump == null ? "" : CardElement.SuitGlyph(rung.Trump.Value);
            _trump.EnableInClassList("rung-bar__trump--red", rung.Trump == 'H' || rung.Trump == 'D');
            _trump.style.display = rung.Trump == null ? DisplayStyle.None : DisplayStyle.Flex;
            // The whole line stays for the screen reader and other skins; the plates carry it in Basant.
            _tricks.text = Strings.Format(RungText.TricksLine, rung.Counts[team], rung.Counts[1 - team]);
            _usName.text = RungText.Us;
            _themName.text = RungText.Them;
            _usCount.text = Strings.Format("{0}", rung.Counts[team]);
            _themCount.text = Strings.Format("{0}", rung.Counts[1 - team]);
            _usWon.style.display = rung.Counts[team] > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _themWon.style.display = rung.Counts[1 - team] > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _pileCount.text = rung.Pile > 0 ? Strings.Format("{0}", rung.Pile) : "";
            _pileCount.style.display = rung.Pile > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _pileStack.style.display = rung.Pile > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            var points = rung.Teams?.Points;
            var has = points != null && points.Count >= 2;
            _bazi.text = has ? Strings.Format(RungText.Bazi, points![team], points[1 - team]) : "";
            _bazi.style.display = has ? DisplayStyle.Flex : DisplayStyle.None;
            _baziRibbon.style.display = _bazi.style.display;
        }

        private void RefreshTrick(RungModel rung)
        {
            var showingLast = rung.Trick.Count == 0 && rung.LastTrick.Count > 0;
            var source = showingLast ? rung.LastTrick : rung.Trick;
            _plays.Clear();
            foreach (var play in source)
            {
                _plays.Add((play.Card, NameOf(play.Seat), play.Seat));
            }

            _pile.Show(_plays, showingLast, SeatOrigin);
        }

        private UnityEngine.Rect? SeatOrigin(long seat) =>
            seat == _client.Model.MySeat ? _me.worldBound : _ring.BadgeFor(seat)?.worldBound;

        private void RefreshHand(TableModel model, RungModel rung)
        {
            _handCards.Clear();
            foreach (var card in rung.Hand)
            {
                if (card != rung.PendingCard)
                {
                    _handCards.Add(card);
                }
            }

            _hand.Show(_handCards, rung.IsLegal, model.MyTurn && rung.Phase == RungPhase.Play);
        }

        private void RefreshTurn(TableModel model, RungModel rung)
        {
            if (model.TurnSeat != _timedSeat)
            {
                _timedSeat = model.TurnSeat;
                _timedSeatStartMs = _nowMs();
                foreach (var badge in _ring.Badges)
                {
                    badge.HideTimer();
                }
            }

            if (model.MyTurn && model.DeadlineTs != _turnDeadlineMs)
            {
                _timedTable = model.Timed;
                _turnDeadlineMs = model.DeadlineTs;
                _turnStartMs = _nowMs();
                _turnLengthMs = Math.Max(1000, _turnDeadlineMs - _turnStartMs);
            }

            if (!model.InRound)
            {
                _statusText.text = "";
            }
            else if (model.MyTurn)
            {
                _statusText.text = MyTurnLine(rung);
            }
            else if (model.TurnSeat != null)
            {
                _statusText.text = Strings.Format(RungText.TurnOf, NameOf(model.TurnSeat.Value));
            }

            _statusText.parent?.EnableInClassList("table__status--mine", model.InRound && model.MyTurn);
            var note = rung.Chasing != null ? RungText.Chasing : rung.RunSeat != null && rung.Pile > 0 && model.InRound ? RungText.OneMore : "";
            _oneMore.text = note;
            _oneMore.style.display = note.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _note.text = "";
            _lastTrickButton.style.display = model.InRound && !rung.DoubleSar && rung.Phase == RungPhase.Play && rung.LastTrick.Count > 0 && _tutorialHeader == null ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>What my turn asks for (like Thulla's line): call the rung, choose at seven, follow the led suit, or lead.</summary>
        private static string MyTurnLine(RungModel rung)
        {
            switch (rung.Phase)
            {
                case RungPhase.Call:
                    return RungText.TurnCall;
                case RungPhase.CourtChoice:
                    return RungText.TurnCourt;
            }

            if (rung.LedSuit is char led)
            {
                foreach (var card in rung.Hand)
                {
                    if (card.Length > 1 && card[1] == led)
                    {
                        return Strings.Format(UiText.TurnFollow, CardElement.SuitGlyph(led));
                    }
                }

                return UiText.TurnAny;
            }

            return UiText.TurnLead;
        }

        /// <summary>The trick before this one (Single Sar and Hokm), each card with its player and the winner marked.</summary>
        public void OpenLastTrick()
        {
            var rung = _client.Model.Rung;
            if (rung.LastTrick.Count == 0)
            {
                return;
            }

            var plays = new List<(string, long, string)>();
            foreach (var play in rung.LastTrick)
            {
                plays.Add((play.Card, play.Seat, NameOf(play.Seat)));
            }

            var lines = new List<string>();
            if (rung.LastWinner is long winner)
            {
                lines.Add(Strings.Format(RungText.WonTrick, winner == _client.Model.MySeat ? UiText.You : NameOf(winner)));
            }

            ShowTrickSheet(plays, rung.LastWinner, null, lines);
        }

        /// <summary>A line under the trick for a moment (a pile taken, a redeal).</summary>
        private void Say(string text)
        {
            // The top notice, like every short note in the app (owner, 2 Dec).
            _note.text = "";
            Hulla.Presentation.Navigation.Toasts.Show(text);
            ScreenReader.Say(text);
        }

        private void RefreshAsk(TableModel model, RungModel rung)
        {
            var mine = model.MyTurn;
            var key = !model.InRound ? "" : rung.Phase == RungPhase.Call ? (mine ? "call:" + rung.CallableSuits.Count + rung.CanRedeal : "calling:" + rung.CallerSeat) : rung.Phase == RungPhase.CourtChoice && mine ? "court" : "";
            // The rung is named but the rest of the deal has not arrived: nothing to ask.
            if (rung.Phase == RungPhase.Call && rung.Trump != null)
            {
                key = "";
            }

            if (key == _askShown)
            {
                return;
            }

            _askShown = key;
            if (!key.StartsWith("calling:", StringComparison.Ordinal))
            {
                Hulla.Presentation.Navigation.Toasts.Hold(null);
            }

            _askButtons.Clear();
            // Only a choice of mine dims the table; someone else choosing is a small note.
            _askDim.style.display = key.StartsWith("call:", StringComparison.Ordinal) || key == "court" ? DisplayStyle.Flex : DisplayStyle.None;
            _ask.EnableInClassList("rung-ask--note", key.StartsWith("calling:", StringComparison.Ordinal));
            _askHint.style.display = key.StartsWith("call:", StringComparison.Ordinal) ? DisplayStyle.Flex : DisplayStyle.None;
            _askHint.text = RungText.ChooseHint;
            // The panel covers the middle of the felt, so the bar steps aside while it is open.
            _bar.style.display = key.Length == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (key.Length == 0)
            {
                _ask.style.display = DisplayStyle.None;
                return;
            }

            if (key.StartsWith("calling:", StringComparison.Ordinal))
            {
                // Someone else choosing is the top notice for as long as they choose (owner, 2 Dec).
                _ask.style.display = DisplayStyle.None;
                _bar.style.display = DisplayStyle.Flex;
                _askTitle.text = Strings.Format(RungText.Choosing, NameOf(rung.CallerSeat));
                Hulla.Presentation.Navigation.Toasts.Hold(_askTitle.text);
                return;
            }

            _ask.style.display = DisplayStyle.Flex;

            if (key == "court")
            {
                _askTitle.text = RungText.CourtTitle;
                AddAskButton(RungText.CourtStop, "court-stop", false, () => _client.CourtChoice(false));
                AddAskButton(RungText.CourtPlayOn, "court-play-on", true, () => _client.CourtChoice(true));
                return;
            }

            _askTitle.text = RungText.Choose;
            foreach (var suit in rung.CallableSuits)
            {
                var named = suit;
                var button = AddAskButton(CardElement.SuitGlyph(suit), "call-" + suit, false, () => _client.CallTrump(named));
                button.AddToClassList("rung-ask__suit");
                button.EnableInClassList("rung-ask__suit--red", suit == 'H' || suit == 'D');
            }

            // New cards (RG7): a full button under the suits, greyed with its reason when this hand can't ask.
            if (rung.Rules?.Redeal != Hulla.Protocol.Redeal.Off)
            {
                var redeal = AddAskButton(RungText.Redeal, "call-redeal", false, () => _client.Redeal());
                redeal.AddToClassList("rung-ask__redeal");
                redeal.SetEnabled(rung.CanRedeal);
                if (!rung.CanRedeal)
                {
                    var why = new Label(RungText.RedealWhy) { name = "call-redeal-why" };
                    why.AddToClassList("rung-ask__why");
                    _askButtons.Add(why);
                }
            }
        }

        private Button AddAskButton(string text, string name, bool primary, Action onTap)
        {
            var button = new Button { text = text, name = name };
            button.AddToClassList("button");
            button.AddToClassList("button--small");
            if (primary)
            {
                button.AddToClassList("button--primary");
            }

            button.clicked += () =>
            {
                _sounds?.Play(Sound.Ui);
                onTap();
            };
            _askButtons.Add(button);
            return button;
        }

        private void RefreshResult(TableModel model, RungModel rung)
        {
            var result = rung.LastResult;
            if (result == null && model.BetweenRungDeals)
            {
                ShowBetweenDeals(model, rung);
                return;
            }

            // A deal played here waits for its last trick and the pause after it; one that ended before
            // this player arrived (a rejoin) shows its result at once.
            var waiting = result != null && _playedLive && (_endPresented != result.RoundId || _resultWait > 0f);
            if (result == null || model.InRound || waiting)
            {
                ShowScreen(false);
                return;
            }

            if (_votedRound != result.RoundId)
            {
                _votedRound = result.RoundId;
                _voted = false;
                _rewards.Clear();
            }

            ShowFriendChips(model, result.RoundId);

            ShowScreen(true);
            FillTally(model, rung);
            var team = RungModel.TeamOf(model.MySeat ?? 0);
            var won = result.WinnerTeam == team;
            var finished = rung.BaziFinished;
            if (model.Spectating)
            {
                _resultTitle.text = Strings.Format(RungText.DealSeen, NameOf(result.WinnerTeam), NameOf(result.WinnerTeam + 2));
            }
            else if (finished)
            {
                _resultTitle.text = won ? RungText.BaziWon : RungText.BaziLost;
            }
            else
            {
                _resultTitle.text = result.Kind == RungOutcomeKind.Court52 ? RungText.Court52 : result.Kind == RungOutcomeKind.Court ? RungText.Court : won ? RungText.DealWon : RungText.DealLost;
            }

            var court = !finished && !model.Spectating && result.Kind != RungOutcomeKind.Win;
            _resultStamp.style.display = court ? DisplayStyle.Flex : DisplayStyle.None;
            _resultStamp.EnableInClassList("rung-result__stamp--52", result.Kind == RungOutcomeKind.Court52);
            _resultLine.text = Strings.Format(RungText.TricksLine, result.Counts[team], result.Counts[1 - team]);
            _scoreTrump.text = rung.Trump == null ? "" : CardElement.SuitGlyph(rung.Trump.Value);
            _scoreTrump.EnableInClassList("rung-bar__trump--red", rung.Trump == 'H' || rung.Trump == 'D');
            if (_animatedRound != result.RoundId)
            {
                _animatedRound = result.RoundId;
                AnimateResult(result.Counts[team], result.Counts[1 - team], court);
            }
            var points = rung.Teams?.Points;
            _resultBazi.text = points != null && points.Count >= 2 ? Strings.Format(RungText.Bazi, points[team], points[1 - team]) : "";
            var votes = model.RematchVotes.Count;
            _again.text = _voted || votes > 0
                ? Strings.Format(RungText.NextDealVotes, votes, RungModel.Seats)
                : finished ? RungText.NewBazi : RungText.NextDeal;
            _again.SetEnabled(!_voted && !model.Spectating);
            _switch.style.display = model.IsHost && model.IsPrivate ? DisplayStyle.Flex : DisplayStyle.None;
            _lobby.style.display = _switch.style.display;
            var rules = _onChangeRules != null && model.IsHost && model.IsPrivate;
            var fair = _explainFairness != null && result.Fairness != null && result.Fairness.Seed.Length > 0;
            var share = _onShare != null && !model.Spectating;
            _changeRules.style.display = rules ? DisplayStyle.Flex : DisplayStyle.None;
            _fair.style.display = fair ? DisplayStyle.Flex : DisplayStyle.None;
            _share.style.display = share ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>
        /// Back at the table between two deals with no result of its own (a relaunch after the deal ended):
        /// the bazi score and the next-deal vote, without the last deal's tricks, stamp or proof.
        /// </summary>
        private void ShowBetweenDeals(TableModel model, RungModel rung)
        {
            ShowScreen(true);
            FillTally(model, rung);
            var team = RungModel.TeamOf(model.MySeat ?? 0);
            _resultTitle.text = RungText.BetweenDeals;
            _resultStamp.style.display = DisplayStyle.None;
            _resultLine.text = "";
            _scoreTrump.text = "";
            var points = rung.Teams?.Points;
            _resultBazi.text = points != null && points.Count >= 2 ? Strings.Format(RungText.Bazi, points[team], points[1 - team]) : "";
            var votes = model.RematchVotes.Count;
            var mine = _voted || (model.MySeat is long seat && Contains(model.RematchVotes, seat));
            _again.text = mine || votes > 0 ? Strings.Format(RungText.NextDealVotes, votes, RungModel.Seats) : RungText.NextDeal;
            _again.SetEnabled(!mine && !model.Spectating);
            _switch.style.display = model.IsHost && model.IsPrivate ? DisplayStyle.Flex : DisplayStyle.None;
            _lobby.style.display = _switch.style.display;
            _changeRules.style.display = _onChangeRules != null && model.IsHost && model.IsPrivate ? DisplayStyle.Flex : DisplayStyle.None;
            _fair.style.display = DisplayStyle.None;
            _share.style.display = DisplayStyle.None;
        }

        /// <summary>The game-over screen owns the screen: the calm sky, and the table underneath steps out of view.</summary>
        private void ShowScreen(bool on)
        {
            _result.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            _result.parent?.EnableInClassList("table--results", on);
            if (on)
            {
                Hulla.Presentation.Theme.Backdrop.Set(_result, Hulla.Presentation.Theme.BackdropKind.Calm);
                _result.BringToFront();
            }
        }

        /// <summary>The last five deals of the bazi: our tricks, theirs, and a Court stamp on the side that took one.</summary>
        private void FillTally(TableModel model, RungModel rung)
        {
            _tally.Clear();
            var deals = rung.Deals;
            _tally.style.display = deals.Count == 0 ? DisplayStyle.None : DisplayStyle.Flex;
            if (deals.Count == 0)
            {
                return;
            }

            var team = RungModel.TeamOf(model.MySeat ?? 0);
            var head = TallyRow("rung-tally__head");
            head.Add(TallyCell("", "rung-tally__deal"));
            head.Add(TallyCell(RungText.Us, "rung-tally__us"));
            head.Add(TallyCell(RungText.Them, "rung-tally__them"));
            _tally.Add(head);
            for (var i = Math.Max(0, deals.Count - 5); i < deals.Count; i++)
            {
                var deal = deals[i];
                var row = TallyRow(i % 2 == 0 ? "rung-tally__row--shade" : null);
                row.Add(TallyCell(Strings.Format(RungText.DealNumber, i + 1), "rung-tally__deal"));
                for (var side = 0; side < 2; side++)
                {
                    var which = side == 0 ? team : 1 - team;
                    var cell = TallyCell(deal.Counts[which].ToString(), side == 0 ? "rung-tally__us" : "rung-tally__them");
                    if (deal.Kind != RungOutcomeKind.Win && deal.WinnerTeam == which)
                    {
                        var stamp = new VisualElement { pickingMode = PickingMode.Ignore };
                        stamp.AddToClassList("rung-tally__court");
                        cell.Add(stamp);
                    }

                    row.Add(cell);
                }

                _tally.Add(row);
            }
        }

        private static VisualElement TallyRow(string? extra)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.AddToClassList("rung-tally__row");
            if (extra != null)
            {
                row.AddToClassList(extra);
            }

            return row;
        }

        private static Label TallyCell(string text, string cls)
        {
            var cell = new Label(text) { pickingMode = PickingMode.Ignore };
            cell.AddToClassList("rung-tally__cell");
            cell.AddToClassList(cls);
            return cell;
        }

        private static bool Contains(IReadOnlyList<long> seats, long seat)
        {
            foreach (var s in seats)
            {
                if (s == seat)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Shows Share on the deal result (the share card, GDD 10.9); null hides it.</summary>
        public void UseShare(Action? share)
        {
            _onShare = share;
            Refresh();
        }

        /// <summary>Shows the fair-deal chip on the deal result (ADR-0009): the commitment and the seed.</summary>
        public void UseFairness(Action<string, string>? explain)
        {
            _explainFairness = explain;
            Refresh();
        }

        /// <summary>Lets the host change the rules from the deal result (design §8); null hides it.</summary>
        public void UseChangeRules(Action? open)
        {
            _onChangeRules = open;
            Refresh();
        }

        /// <summary>After the deal the seed is out, so the whole proof is shown (ADR-0009).</summary>
        protected override bool ExplainFinishedDeal()
        {
            var fairness = _client.Model.Rung.LastResult?.Fairness;
            if (fairness == null || fairness.Seed.Length == 0 || _explainFairness == null || _client.Model.InRound)
            {
                return false;
            }

            _explainFairness(fairness.Commitment, fairness.Seed);
            return true;
        }

        /// <summary>The deal's XP and coins (docs/design/two-games.md), once the server has paid it.</summary>
        public void ShowReward(string? text) => _rewards.ShowReward(text);

        public void ShowLevel(long level, float fraction) => _rewards.ShowLevel(level, fraction);

        public void OfferDouble(string? text, Action? onTap) => _rewards.OfferDouble(text, onTap);

        /// <summary>The reward line on the deal result; empty until the deal is paid. Read by tests.</summary>
        public string RewardText => _rewards.RewardText;

        public void SetFriendActions(Func<string, bool> canAdd, Action<string> addFriend)
        {
            UseFriendActions(canAdd, addFriend);
            _canAdd = canAdd;
            _addFriendChip = addFriend;
            _friendsShownFor = "";
            Refresh();
        }

        /// <summary>The Add chips are drawn once a deal, so a chip that says "Request sent" keeps saying it.</summary>
        private void ShowFriendChips(TableModel model, string roundId)
        {
            if (_friendsShownFor == roundId || _canAdd == null)
            {
                return;
            }

            _friendsShownFor = roundId;
            _resultFriends.Clear();
            var row = model.Spectating ? null : RoundRewards.FriendChips(model, _canAdd, _addFriendChip);
            if (row != null)
            {
                _resultFriends.Add(row);
            }
        }

        private void VoteNext()
        {
            if (_voted)
            {
                return;
            }

            _voted = true;
            _client.VoteRematch(true);
            Refresh();
        }
    }
}

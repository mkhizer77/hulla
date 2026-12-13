using System;
using System.Collections.Generic;
using Hulla.Application.Services;
using Hulla.Protocol;

namespace Hulla.Application.Table
{
    /// <summary>
    /// What this client knows about one table, built only from server messages. The server is the
    /// authority: the hand comes from table_state and is kept current by the events, the legal mask
    /// comes from turn_start, and anything the events cannot reconstruct asks for a snapshot.
    /// </summary>
    public sealed class TableModel
    {
        private readonly List<SeatInfo> _seats = new List<SeatInfo>();
        private readonly List<string> _hand = new List<string>();
        private readonly List<TrickPlay> _trick = new List<TrickPlay>();
        private readonly List<TrickPlay> _lastTrick = new List<TrickPlay>();
        private readonly HashSet<string> _legal = new HashSet<string>();
        private readonly List<long> _escapeOrder = new List<long>();
        private long[] _handCounts = new long[0];
        private bool[] _escaped = new bool[0];
        private HashSet<char>[] _voids = new HashSet<char>[0];
        private List<string>[] _pickedUp = new List<string>[0];

        /// <summary>True while this seat's turn_start was for the opening window (R13), where plays do not rotate the turn.</summary>
        private bool _simultaneous;

        public TableModel(string userId)
        {
            UserId = userId;
        }

        /// <summary>Raised after every applied message so views can refresh.</summary>
        public event Action? Changed;

        /// <summary>Raised for each quick-chat phrase or emote, so views can show it once.</summary>
        public event Action<ChatLine>? Chat;

        public string UserId { get; }

        public string Code { get; private set; } = "";

        public TableStatus Status { get; private set; } = TableStatus.Open;

        public bool Closed { get; private set; }

        public TableMode Mode { get; private set; } = TableMode.Private;

        /// <summary>The preset, overrides and table settings the table was opened with.</summary>
        public RulesSelection? Selection { get; private set; }

        /// <summary>When the rematch vote closes (R52); null when no vote is open.</summary>
        public long? RematchDeadlineTs { get; private set; }

        /// <summary>The vote after a round is open; a private room's has no deadline (owner, 10 Dec).</summary>
        public bool RematchOpen { get; private set; }

        /// <summary>The seats that voted to play again.</summary>
        public IReadOnlyList<long> RematchVotes { get; private set; } = Array.Empty<long>();

        /// <summary>The seat's resume token from the last table_state, for a rejoin after a dropped socket.</summary>
        public string? ResumeToken { get; private set; }

        /// <summary>Who is watching, and who takes a seat at the next round (GDD 7.7, 9.10).</summary>
        public IReadOnlyList<SpectatorInfo> Spectators => _spectators;

        /// <summary>The host removed this player from the watchers; the table is over for them.</summary>
        public bool RemovedByHost { get; private set; }

        /// <summary>True when this client watches rather than sits.</summary>
        public bool Spectating => MySeat == null && Seats.Count > 0;

        private readonly List<SpectatorInfo> _spectators = new List<SpectatorInfo>();

        /// <summary>The last rules change in the lobby: who changed it and which keys (E19); null when none.</summary>
        public RulesChanged? LastRulesChange { get; private set; }

        /// <summary>A hand request waiting for its answer (R33, R34); the target is asked, everyone sees it.</summary>
        public HandAsk? PendingAsk { get; private set; }

        /// <summary>How the last hand request ended, for the table's reaction.</summary>
        public HandAnswered? LastAskAnswer { get; private set; }

        /// <summary>The request is for my hand and still open.</summary>
        public bool AskedForMyHand => PendingAsk != null && MySeat != null && PendingAsk.Target == MySeat;

        /// <summary>The seat that last changed the lobby's rules, or null.</summary>
        public long? RulesChangedBy => LastRulesChange?.ChangedBy;

        /// <summary>The toggles the engine resolved for the current round; null before the first deal.</summary>
        public ThullaRules? ActiveRules { get; private set; }

        /// <summary>The game the room plays now; the host may switch it between rounds (change_game).</summary>
        public GameId Game { get; private set; } = GameId.Thulla;

        public bool IsRung => Game == GameId.Rung;

        /// <summary>The Rung deal and bazi while the room plays Rung; empty otherwise.</summary>
        public RungModel Rung { get; } = new RungModel();

        /// <summary>A switch the host asked for during a round; it happens when the round ends.</summary>
        public QueuedGame? QueuedGame { get; private set; }

        /// <summary>The last switch of game, for the lobby's note; null when the room never switched.</summary>
        public GameChanged? LastGameChange { get; private set; }

        /// <summary>The seat that last switched this room's game, or null when it has not changed.</summary>
        public long? GameChangedBy => LastGameChange?.ChangedBy;

        /// <summary>Whether the table screen has something to show: a round, or the result of the last one.</summary>
        public bool ShowsTable => InRound || LastResult != null || Rung.LastResult != null || BetweenRungDeals;

        /// <summary>
        /// A Rung bazi waits for its next deal and this client has no result to show: it came back after the
        /// deal ended (phone check, 2 Dec: a relaunch two seconds after the deal ended landed in the lobby).
        /// The table shows the bazi score and the next-deal vote instead.
        /// </summary>
        public bool BetweenRungDeals => IsRung && !InRound && Rung.LastResult == null && RematchOpen && Rung.DealsPlayed > 0 && !Rung.BaziFinished;

        public bool IsPrivate => Mode == TableMode.Private;

        public bool IsRanked => Mode == TableMode.Ranked;

        /// <summary>When a public table deals itself (GDD 9.5); null when no countdown is running.</summary>
        public long? AutoStartAtTs { get; private set; }

        public long? HostSeat { get; private set; }

        public long? MySeat { get; private set; }

        public bool IsHost => MySeat != null && MySeat == HostSeat;

        public IReadOnlyList<SeatInfo> Seats => _seats;

        public bool InRound { get; private set; }

        public string RoundId { get; private set; } = "";

        public int SeatCount => _handCounts.Length;

        public IReadOnlyList<string> Hand => _hand;

        public IReadOnlyList<TrickPlay> Trick => _trick;

        /// <summary>The cards of the trick that resolved last, kept so the view can show how it ended.</summary>
        public IReadOnlyList<TrickPlay> LastTrick => _lastTrick;

        public long? LastPicker { get; private set; }

        /// <summary>Cards out of play this round (resolved tricks nobody picked up).</summary>
        public long DiscardCount { get; private set; }

        /// <summary>
        /// The last draw by a player who won a trick with their last card (R26, R28, R38). Every seat
        /// works it out from the trick's end, so the table can be told and the counts stay right;
        /// <see cref="EmptyHandDraw.Card"/> is known only to the drawer and the seat drawn from.
        /// </summary>
        public EmptyHandDraw? Draw { get; private set; }

        /// <summary>True once the round's fairness commitment arrived (R6); the seed is revealed at round end.</summary>
        public bool FairDealCommitted { get; private set; }

        /// <summary>The round's fairness commitment (the seed's fingerprint), or empty before the deal.</summary>
        public string Commitment { get; private set; } = "";

        /// <summary>Who leads the open trick, or leads next when it is empty.</summary>
        public long? LeaderSeat => _trick.Count > 0 ? _trick[0].Seat : TurnSeat;

        /// <summary>The table's card-memory assist setting (GDD 6.13, 14.7); on unless the host turned it off.</summary>
        public bool CardMemoryAssist => Selection?.Settings?.CardMemoryAssist != false;

        /// <summary>
        /// The suits a seat is certainly void in (GDD 14.7): it played off-suit to a led suit and has not
        /// picked up a card of that suit since. Public information, mirroring what an attentive player remembers.
        /// </summary>
        public IReadOnlyCollection<char> KnownVoids(int seat) =>
            seat < _voids.Length && _voids[seat] != null ? _voids[seat] : (IReadOnlyCollection<char>)Array.Empty<char>();

        /// <summary>The cards a seat has picked up this round, in order (GDD 14.7); the tray.</summary>
        public IReadOnlyList<string> PickedUp(int seat) =>
            seat < _pickedUp.Length && _pickedUp[seat] != null ? _pickedUp[seat] : (IReadOnlyList<string>)Array.Empty<string>();

        /// <summary>The suit the open trick asks for, or null when nobody has led yet.</summary>
        public char? LedSuit => _trick.Count > 0 ? _trick[0].Card[1] : (char?)null;

        public bool HoldsSuit(char suit)
        {
            foreach (var card in _hand)
            {
                if (card[1] == suit)
                {
                    return true;
                }
            }

            return false;
        }

        public long? TurnSeat { get; private set; }

        public bool MyTurn =>
            MySeat != null && TurnSeat == MySeat &&
            (IsRung
                ? Rung.LegalCount > 0 || Rung.CallableSuits.Count > 0 || Rung.ChoiceOffered
                : _legal.Count > 0);

        public long DeadlineTs { get; private set; }

        /// <summary>Counts this player's turns as they start, so a view can tell a new turn from the same one with or without a timer.</summary>
        public int MyTurnCount { get; private set; }

        /// <summary>The turn has a deadline; zero when the host turned the timer off.</summary>
        public bool Timed => DeadlineTs > 0;

        public bool CanTakeHand { get; private set; }

        public IReadOnlyList<long> EscapeOrder => _escapeOrder;

        public RoundEnd? LastResult { get; private set; }

        private readonly Dictionary<string, int> _bhabhiTally = new Dictionary<string, int>();
        private readonly HashSet<string> _talliedRounds = new HashSet<string>();

        /// <summary>Thulla rounds finished at this table while this client has been here (the Score sheet).</summary>
        public int ThullaRoundsPlayed { get; private set; }

        /// <summary>How often the player was the Bhabhi at this table; it lasts through the lobby and a rejoin.</summary>
        public int BhabhiCount(string playerId) => _bhabhiTally.TryGetValue(playerId, out var count) ? count : 0;

        public string? LastErrorCode { get; private set; }

        public string? PendingCard { get; private set; }

        public long HandCount(int seat) => seat < _handCounts.Length ? _handCounts[seat] : 0;

        public bool IsEscaped(int seat) => seat < _escaped.Length && _escaped[seat];

        public bool IsLegal(string card) => _legal.Contains(card) && PendingCard == null;

        /// <summary>A cosmetic lift: the card leaves the hand view until move_applied or move_rejected.</summary>
        public void MarkPending(string card)
        {
            PendingCard = card;
            Raise();
        }

        public void Apply(ServerMessage message)
        {
            switch (message.Payload)
            {
                case TableState state:
                    ApplyTableState(state);
                    break;
                case Snapshot snapshot:
                    ApplyTableState(snapshot.State);
                    break;
                case RoundStart start:
                    PendingAsk = null;
                    LastAskAnswer = null;
                    ApplyRoundStart(start);
                    break;
                case TurnStart turn when IsRung:
                    if (turn.Seat == MySeat)
                    {
                        MyTurnCount++;
                        Rung.ApplyTurnStart(turn);
                        MirrorRung();
                    }

                    break;
                case TurnStart turn:
                    ApplyTurnStart(turn);
                    break;
                case GameChanged changed:
                    Game = changed.GameId;
                    Selection = changed.Rules;
                    LastGameChange = changed;
                    QueuedGame = null;
                    InRound = false;
                    LastResult = null;
                    TurnSeat = null;
                    _legal.Clear();
                    _trick.Clear();
                    Rung.Reset();
                    break;
                case MoveApplied applied:
                    PendingAsk = null;
                    ApplyMoveApplied(applied);
                    break;
                case MoveRejected _:
                    PendingCard = null;
                    Rung.ClearPending();
                    break;
                case TrickResolved resolved:
                    ApplyTrickResolved(resolved);
                    break;
                case Pickup pickup:
                    if (pickup.Seat == MySeat)
                    {
                        _hand.AddRange(pickup.Cards);
                        SortHand();
                    }

                    break;
                case Escape escape:
                    MarkEscaped(escape.Seat);
                    break;
                case PrivateDraw draw:
                    ApplyPrivateDraw(draw);
                    break;
                case HandTaken taken:
                    ApplyHandTaken(taken);
                    break;
                case HandAsked asked:
                    PendingAsk = new HandAsk { Asker = asked.Asker, Target = asked.Target, CardCount = asked.CardCount, DeadlineTs = asked.DeadlineTs };
                    break;
                case HandAnswered answered:
                    PendingAsk = null;
                    LastAskAnswer = answered;
                    break;
                case RoundEnd end:
                    PendingAsk = null;
                    TallyRound(end);
                    LastResult = end;
                    InRound = false;
                    TurnSeat = null;
                    _legal.Clear();
                    PendingCard = null;
                    break;
                case Presence presence:
                    ApplyPresence(presence);
                    break;
                case HostChanged changed:
                    HostSeat = changed.Seat;
                    break;
                case RulesChanged rules:
                    Selection = rules.Rules;
                    LastRulesChange = rules;
                    break;
                case TableClosed _:
                    Closed = true;
                    Status = TableStatus.Closed;
                    break;
                case Error error:
                    LastErrorCode = error.Code;
                    break;
                case QuickChatSent said:
                    Chat?.Invoke(new ChatLine(said.Seat, said.PhraseId, null, null));
                    break;
                case EmoteSent emote:
                    Chat?.Invoke(new ChatLine(emote.Seat, null, emote.EmoteId, emote.TargetSeat));
                    break;
                default:
                    if (Rung.Apply(message.Payload, MySeat))
                    {
                        if (message.Payload is RungRoundStart)
                        {
                            Status = TableStatus.InRound;
                            AutoStartAtTs = null;
                            LastRulesChange = null;
                        }

                        MirrorRung();
                    }

                    break;
            }

            Raise();
        }

        /// <summary>One Thulla round's Bhabhi, counted once by round id.</summary>
        private void TallyRound(RoundEnd end)
        {
            if (IsRung || string.IsNullOrEmpty(end.RoundId) || !_talliedRounds.Add(end.RoundId))
            {
                return;
            }

            ThullaRoundsPlayed++;
            if (end.BhabhiSeat >= 0 && end.BhabhiSeat < _seats.Count && _seats[(int)end.BhabhiSeat].PlayerId is string id)
            {
                _bhabhiTally[id] = BhabhiCount(id) + 1;
            }
        }

        /// <summary>
        /// A table joined or rejoined part way through: the server's series has more rounds than this client
        /// saw, so its Bhabhi counts (one per dealt seat, in seat order) take over.
        /// </summary>
        private void SeedTally(SeriesState? series)
        {
            if (series == null || series.RoundsPlayed <= ThullaRoundsPlayed || series.LoserTally == null)
            {
                return;
            }

            var players = new List<string>();
            foreach (var seat in _seats)
            {
                if (seat.PlayerId != null)
                {
                    players.Add(seat.PlayerId);
                }
            }

            if (players.Count != series.LoserTally.Count)
            {
                return;
            }

            _bhabhiTally.Clear();
            for (var i = 0; i < players.Count; i++)
            {
                if (series.LoserTally[i] > 0)
                {
                    _bhabhiTally[players[i]] = (int)series.LoserTally[i];
                }
            }

            ThullaRoundsPlayed = (int)series.RoundsPlayed;
        }

        /// <summary>True when the events cannot rebuild this client's hand and a snapshot is needed.</summary>
        public bool NeedsSnapshotAfter(object payload) =>
            payload is HandTaken taken && taken.Taker == MySeat;

        private void ApplyTableState(TableState state)
        {
            Code = state.Code;
            Status = state.Status;
            Mode = state.Mode;
            Selection = state.Rules;
            PendingAsk = state.HandAsk;
            ResumeToken = state.ResumeToken ?? ResumeToken;
            _spectators.Clear();
            if (state.Spectators != null)
            {
                foreach (var watcher in state.Spectators)
                {
                    _spectators.Add(new SpectatorInfo(watcher.UserId, watcher.DisplayName ?? "?", watcher.SeatNext, watcher.FriendOfSeat, watcher.Mic == true));
                }
            }
            RematchDeadlineTs = state.Rematch?.DeadlineTs;
            RematchOpen = state.Rematch != null;
            RematchVotes = state.Rematch?.Votes ?? (IReadOnlyList<long>)Array.Empty<long>();
            AutoStartAtTs = state.AutoStart?.StartsAtTs;
            HostSeat = state.HostSeat;
            _seats.Clear();
            MySeat = null;
            foreach (var seat in state.Seats)
            {
                _seats.Add(new SeatInfo(seat.SeatSeat, seat.PlayerId, seat.DisplayName, seat.Ready, seat.Connected, seat.AutoPlay, seat.Cosmetics?.Table, seat.Cosmetics?.CardBack, seat.Avatar, seat.Mic == true, seat.Cosmetics?.CardFace, seat.Cosmetics?.Celebration, seat.Bot == true, seat.Cosmetics?.SoundSet, seat.Photo));
                if (seat.PlayerId == UserId)
                {
                    MySeat = seat.SeatSeat;
                }
            }

            Game = state.GameId;
            QueuedGame = state.QueuedGame;
            if (IsRung)
            {
                PendingCard = null;
                LastResult = null;
                _legal.Clear();
                _trick.Clear();
                if (state.RungRound == null)
                {
                    Rung.Reset();
                }
                else
                {
                    Rung.ApplyView(state.RungRound, MySeat);
                }

                Rung.ApplySeries(state.Series);
                MirrorRung();
                InRound = InRound && state.Status == TableStatus.InRound;
                return;
            }

            Rung.Reset();
            SeedTally(state.Series);
            var round = state.Round;
            PendingCard = null;
            if (round == null)
            {
                InRound = false;
                LastResult = null;
                TurnSeat = null;
                _legal.Clear();
                _trick.Clear();
                return;
            }

            InRound = round.Phase != Phase.Ended && state.Status == TableStatus.InRound;
            ActiveRules = round.Rules;
            DiscardCount = round.DiscardCount;
            FairDealCommitted = !string.IsNullOrEmpty(round.Commitment);
            Commitment = round.Commitment ?? "";
            var count = (int)round.SeatCount;
            _handCounts = new long[count];
            _escaped = new bool[count];
            ResetMemory(count);
            _hand.Clear();
            for (var i = 0; i < count && i < round.Seats.Count; i++)
            {
                var seat = round.Seats[i];
                _handCounts[i] = seat.HandCount;
                _escaped[i] = seat.Escaped;
                if (i == MySeat && seat.Hand != null)
                {
                    _hand.AddRange(seat.Hand);
                }
            }

            SortHand();
            _escapeOrder.Clear();
            _escapeOrder.AddRange(round.EscapeOrder);
            _trick.Clear();
            _lastTrick.Clear();
            LastPicker = null;
            foreach (var play in round.Trick.Plays)
            {
                _trick.Add(new TrickPlay(play.Seat, play.Card));
            }

            TurnSeat = round.TurnSeat;
            if (TurnSeat != MySeat)
            {
                _legal.Clear();
            }
        }

        /// <summary>The shell reads the round, the turn and the clock here whatever the game is.</summary>
        private void MirrorRung()
        {
            InRound = Rung.Phase != RungPhase.Ended;
            TurnSeat = Rung.TurnSeat;
            DeadlineTs = Rung.DeadlineTs;
            if (Rung.RoundId.Length > 0)
            {
                RoundId = Rung.RoundId;
            }

            FairDealCommitted = Rung.Commitment.Length > 0;
            Commitment = Rung.Commitment;
        }

        private void ApplyRoundStart(RoundStart start)
        {
            RoundId = start.RoundId;
            Draw = null;
            InRound = true;
            _simultaneous = false;
            AutoStartAtTs = null;
            LastRulesChange = null;
            Status = TableStatus.InRound;
            LastResult = null;
            _handCounts = start.HandCounts.ToArray();
            _escaped = new bool[_handCounts.Length];
            ResetMemory(_handCounts.Length);
            _escapeOrder.Clear();
            _trick.Clear();
            _lastTrick.Clear();
            LastPicker = null;
            DiscardCount = 0;
            FairDealCommitted = !string.IsNullOrEmpty(start.Commitment);
            Commitment = start.Commitment ?? "";
            TurnSeat = start.LeaderSeat;
        }

        private void ApplyTurnStart(TurnStart turn)
        {
            if (turn.Seat != MySeat)
            {
                return;
            }

            MyTurnCount++;
            RoundId = turn.RoundId;
            TurnSeat = turn.Seat;
            DeadlineTs = turn.DeadlineTs;
            CanTakeHand = turn.CanTakeHand;
            _simultaneous = turn.Simultaneous == true;
            _legal.Clear();
            foreach (var card in turn.Legal)
            {
                _legal.Add(card);
            }
        }

        private void ApplyMoveApplied(MoveApplied applied)
        {
            var seat = (int)applied.Seat;
            if (applied.Seat == MySeat)
            {
                _legal.Clear();
                CanTakeHand = false;
                PendingCard = null;
            }

            if (applied.Move.Type != TypeEnum.PlayCard || applied.Move.Card == null)
            {
                return;
            }

            if (applied.Seat == MySeat)
            {
                _hand.Remove(applied.Move.Card);
            }

            if (seat < _handCounts.Length && _handCounts[seat] > 0)
            {
                _handCounts[seat]--;
            }

            if (_trick.Count == 0)
            {
                _lastTrick.Clear();
                LastPicker = null;
            }
            else if (seat < _voids.Length && applied.Move.Card[1] != _trick[0].Card[1])
            {
                // Off-suit to the led suit: the seat has none of it (GDD 14.7).
                _voids[seat].Add(_trick[0].Card[1]);
            }

            _trick.Add(new TrickPlay(applied.Seat, applied.Move.Card));

            if (_simultaneous)
            {
                // The opening window (R13): everyone answers at once, so another seat's play does not
                // take the turn away; this seat's own play ends its part of the window.
                if (applied.Seat == MySeat)
                {
                    TurnSeat = null;
                    _simultaneous = false;
                }

                return;
            }

            // A thulla ends the trick (R20); who leads next arrives with trick_resolved.
            TurnSeat = applied.Thulla == true ? null : NextActiveSeat(seat);
        }

        private void ApplyTrickResolved(TrickResolved resolved)
        {
            _simultaneous = false;
            _lastTrick.Clear();
            _lastTrick.AddRange(_trick);
            _trick.Clear();
            LastPicker = resolved.Picker;
            if (resolved.Picker == null)
            {
                DiscardCount += resolved.Cards.Count;
            }
            else if (resolved.Picker < _voids.Length)
            {
                // Picked-up cards are public: the picker holds those suits again and the tray grows.
                var picker = (int)resolved.Picker.Value;
                foreach (var card in resolved.Cards)
                {
                    _voids[picker].Remove(card[1]);
                    _pickedUp[picker].Add(card);
                }
            }

            _handCounts = resolved.HandCounts.ToArray();
            if (_escaped.Length != _handCounts.Length)
            {
                Array.Resize(ref _escaped, _handCounts.Length);
            }

            foreach (var escape in resolved.Escapes)
            {
                MarkEscaped(escape.Seat);
            }

            TurnSeat = resolved.NextLeader;
            Draw = InferDraw(resolved, ActiveRules);
            if (Draw != null)
            {
                CountDraw(Draw, 1);
            }
        }

        /// <summary>
        /// The draw a trick's end causes, or null: nobody picked up, the next leader holds no cards and did
        /// not escape, and someone else still holds cards (E30). The source follows the round's rules;
        /// the private draw corrects it for the two seats that receive one.
        /// </summary>
        public static EmptyHandDraw? InferDraw(TrickResolved resolved, ThullaRules? rules)
        {
            var counts = resolved.HandCounts;
            var leader = resolved.NextLeader;
            if (resolved.Picker != null || leader < 0 || leader >= counts.Count || counts[(int)leader] != 0)
            {
                return null;
            }

            foreach (var escape in resolved.Escapes ?? new List<Escape>())
            {
                if (escape.Seat == leader)
                {
                    return null;
                }
            }

            var holders = new List<long>();
            for (var step = 1; step < counts.Count; step++)
            {
                var seat = (leader + step) % counts.Count;
                if (counts[(int)seat] > 0)
                {
                    holders.Add(seat);
                }
            }

            if (holders.Count == 0)
            {
                return null;
            }

            if (holders.Count == 1)
            {
                // The two-player endgame (R38, R42).
                return (rules?.TwoPlayerEndgame ?? TwoPlayerEndgame.DrawOpponent) == TwoPlayerEndgame.DrawDiscard
                    ? new EmptyHandDraw(leader, Source.Discard, null, null)
                    : new EmptyHandDraw(leader, Source.Opponent, holders[0], null);
            }

            return (rules?.EmptyHandLeader ?? EmptyHandLeader.DrawDiscard) == EmptyHandLeader.DrawNextPlayer
                ? new EmptyHandDraw(leader, Source.NextPlayer, holders[0], null)
                : new EmptyHandDraw(leader, Source.Discard, null, null);
        }

        private void CountDraw(EmptyHandDraw draw, int sign)
        {
            var drawer = (int)draw.Seat;
            if (drawer < _handCounts.Length)
            {
                _handCounts[drawer] = Math.Max(0, _handCounts[drawer] + sign);
            }

            if (draw.From != null)
            {
                var from = (int)draw.From.Value;
                if (from < _handCounts.Length)
                {
                    _handCounts[from] = Math.Max(0, _handCounts[from] - sign);
                }
            }
            else if (draw.Source == Source.Discard)
            {
                DiscardCount = Math.Max(0, DiscardCount - sign);
            }
        }

        /// <summary>
        /// A card drawn by a player with the hand but no cards (R26, R28, R38). The drawer and, for a draw
        /// from a hand, the player drawn from both see it: the card leaves one hand and joins the other.
        /// </summary>
        private void ApplyPrivateDraw(PrivateDraw draw)
        {
            // The trick's end already counted the draw it implied; the message says what really happened.
            if (Draw != null && Draw.Seat == draw.Seat && Draw.Card == null)
            {
                CountDraw(Draw, -1);
            }

            Draw = new EmptyHandDraw(draw.Seat, draw.Source, draw.From, draw.Card);
            CountDraw(Draw, 1);
            if (draw.From != null && draw.From == MySeat)
            {
                _hand.Remove(draw.Card);
            }

            if (draw.Seat == MySeat)
            {
                _hand.Add(draw.Card);
                SortHand();
            }
        }

        private void ApplyHandTaken(HandTaken taken)
        {
            var taker = (int)taken.Taker;
            var target = (int)taken.Target;
            if (taker < _handCounts.Length)
            {
                _handCounts[taker] += taken.CardCount;
            }

            if (target < _handCounts.Length)
            {
                _handCounts[target] = 0;
            }

            if (taken.Target == MySeat)
            {
                _hand.Clear();
            }
        }

        private void ApplyPresence(Presence presence)
        {
            // The host took this player off the watchers (GDD 7.7); the socket drops right after.
            if (presence.Status == Hulla.Protocol.Status.Removed && presence.PlayerId == UserId)
            {
                RemovedByHost = true;
            }

            if (presence.Seat == null)
            {
                return;
            }

            var index = (int)presence.Seat.Value;
            if (index >= _seats.Count)
            {
                return;
            }

            var old = _seats[index];
            switch (presence.Status)
            {
                case Hulla.Protocol.Status.Joined:
                case Hulla.Protocol.Status.Reconnected:
                    // A new occupant's avatar and cosmetics arrive with the table state that follows.
                    var same = presence.PlayerId == old.PlayerId;
                    _seats[index] = new SeatInfo(old.Seat, presence.PlayerId, presence.DisplayName ?? old.DisplayName, old.Ready, true, false, same ? old.TableSurface : null, same ? old.CardBack : null, same ? old.Avatar : null, false, same ? old.CardFace : null, same ? old.Celebration : null, same && old.Bot, same ? old.SoundSet : null);
                    if (presence.PlayerId == UserId)
                    {
                        MySeat = old.Seat;
                    }

                    break;
                case Hulla.Protocol.Status.Disconnected:
                    _seats[index] = new SeatInfo(old.Seat, old.PlayerId, old.DisplayName, old.Ready, false, true, old.TableSurface, old.CardBack, old.Avatar, false, old.CardFace, old.Celebration, old.Bot, old.SoundSet);
                    break;
                case Hulla.Protocol.Status.AutoPlay:
                    _seats[index] = new SeatInfo(old.Seat, old.PlayerId, old.DisplayName, old.Ready, old.Connected, true, old.TableSurface, old.CardBack, old.Avatar, false, old.CardFace, old.Celebration, old.Bot, old.SoundSet);
                    break;
                case Hulla.Protocol.Status.Left:
                case Hulla.Protocol.Status.Kicked:
                case Hulla.Protocol.Status.Spectating:
                    _seats[index] = new SeatInfo(old.Seat, null, null, false, false, false);
                    if (presence.PlayerId == UserId)
                    {
                        MySeat = null;
                    }

                    break;
            }
        }

        private void ResetMemory(int count)
        {
            _voids = new HashSet<char>[count];
            _pickedUp = new List<string>[count];
            for (var i = 0; i < count; i++)
            {
                _voids[i] = new HashSet<char>();
                _pickedUp[i] = new List<string>();
            }
        }

        private void MarkEscaped(long seat)
        {
            if (seat < _escaped.Length && !_escaped[seat])
            {
                _escaped[seat] = true;
                _escapeOrder.Add(seat);
            }
        }

        /// <summary>The engine counts seats upward (R4); escaped seats are skipped.</summary>
        private long? NextActiveSeat(int seat)
        {
            var count = _handCounts.Length;
            for (var step = 1; step <= count; step++)
            {
                var next = (seat + step) % count;
                if (!IsEscaped(next))
                {
                    return next;
                }
            }

            return null;
        }

        private Comparison<string> _sort = CardOrder.Compare;

        /// <summary>The hand order is cosmetic and client-side (R8); a new order re-sorts at once.</summary>
        public void SetSort(Comparison<string> sort)
        {
            Rung.SetSort(sort);
            _sort = sort;
            SortHand();
            Raise();
        }

        private void SortHand() => _hand.Sort(_sort);

        private void Raise() => Changed?.Invoke();
    }

    /// <summary>A card drawn by a player who won a trick with their last card (R26, R28, R38).</summary>
    public sealed class EmptyHandDraw
    {
        public EmptyHandDraw(long seat, Source source, long? from, string? card)
        {
            Seat = seat;
            Source = source;
            From = from;
            Card = card;
        }

        public long Seat { get; }

        public Source Source { get; }

        /// <summary>The seat whose hand the card left, or null for the discard.</summary>
        public long? From { get; }

        /// <summary>The card, for the drawer and the seat drawn from; null for everyone else.</summary>
        public string? Card { get; }
    }
}

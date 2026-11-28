using System;
using System.Collections.Generic;
using System.Threading;
using Hulla.Application.Services;
using Hulla.Domain;
using Hulla.Protocol;
using UnityEngine;

namespace Hulla.Application.Tutorial
{
    /// <summary>
    /// The Rung tutorial's stand-in for the server (ARCHITECTURE 9.4, ADR-0019): it plays a scripted
    /// step as the same messages a real Rung table sends, so the normal table client, model and table
    /// show it. The script says who wins each trick and when the pile is taken; this only keeps the
    /// counts. The player's call and cards wait for what the script allows: one wrong try earns a hint,
    /// a second one and the coach plays it. Time comes in through <see cref="Tick"/>, so there is no clock.
    /// </summary>
    public sealed class ScriptedRungGateway : ITableGateway
    {
        /// <summary>The pause between scripted plays, so each one can be seen.</summary>
        public const float BeatSeconds = 0.8f;

        public const int Seats = 4;

        private const string RoundId = "tutorial";

        private static readonly string[] CoachAvatars = { "a04", "a06", "a02" };

        private readonly IReadOnlyList<RungTutorialStep> _steps;
        private readonly Func<long> _nowMs;
        private readonly string _label;
        private readonly List<string> _hand = new List<string>();
        private readonly List<string> _trick = new List<string>();
        private readonly long[] _handCounts = new long[Seats];
        private readonly long[] _counts = new long[2];
        private long _pile;
        private char? _trump;
        private int _step = -1;
        private int _beat;
        private float _wait;
        private bool _waitingForMe;
        private IReadOnlyList<string> _legal = Array.Empty<string>();
        private int _wrongTaps;
        private bool _hinted;
        private bool _autoPlayed;
        private float _stepSeconds;
        private long _seq;
        private long _trickIndex;
        private bool _stepDone;

        /// <param name="label">Shown where a real table shows its room code.</param>
        public ScriptedRungGateway(IReadOnlyList<RungTutorialStep> steps, Func<long> nowMs, string label = "")
        {
            _steps = steps;
            _nowMs = nowMs;
            _label = label;
        }

        public event Action<ServerMessage>? MessageReceived;

        /// <summary>A script never drops.</summary>
        public event Action? Disconnected
        {
            add { }
            remove { }
        }

        /// <summary>A coach line to show over the table.</summary>
        public event Action<string>? CoachSaid;

        /// <summary>A step ended: its id, outcome (clean, hinted or coached) and seconds (the ftue_step event, GDD 17.6).</summary>
        public event Action<string, string, float>? StepFinished;

        public int StepIndex => _step;

        public int StepCount => _steps.Count;

        public bool StepDone => _stepDone;

        public bool HasNextStep => _step + 1 < _steps.Count;

        /// <summary>The step's closing line, shown with a Next button once it ends.</summary>
        public string DoneText => _step >= 0 && _step < _steps.Count ? _steps[_step].Done : "";

        public bool WaitingForMe => _waitingForMe;

        /// <summary>The player's own face at the scripted table; null keeps the initial.</summary>
        public string? MyAvatar { get; set; }

        public void BeginNextStep()
        {
            _step++;
            if (_step >= _steps.Count)
            {
                return;
            }

            var step = _steps[_step];
            _hand.Clear();
            _hand.AddRange(step.MyHand);
            for (var i = 0; i < Seats; i++)
            {
                _handCounts[i] = _hand.Count;
            }

            _counts[0] = step.Counts[0];
            _counts[1] = step.Counts[1];
            _pile = step.Pile;
            _trump = step.Trump;
            _trick.Clear();
            _trickIndex = _counts[0] + _counts[1] + _pile;
            _beat = 0;
            _wait = 0f;
            _waitingForMe = false;
            _wrongTaps = 0;
            _hinted = false;
            _autoPlayed = false;
            _stepSeconds = 0f;
            _stepDone = false;
            Emit(MessageTypes.TableState, TableState(step), advance: true);
        }

        public void Tick(float deltaSeconds)
        {
            if (_step < 0 || _step >= _steps.Count || _stepDone)
            {
                return;
            }

            _stepSeconds += deltaSeconds;
            if (_waitingForMe)
            {
                return;
            }

            _wait -= deltaSeconds;
            while (_wait <= 0f && !_waitingForMe && !_stepDone)
            {
                RunBeat();
            }
        }

        /// <summary>The player tried something the script doesn't allow: a hint first, then the coach plays.</summary>
        public void WrongTap()
        {
            if (!_waitingForMe)
            {
                return;
            }

            _wrongTaps++;
            var beat = _steps[_step].Beats[_beat];
            if (_wrongTaps == 1)
            {
                _hinted = true;
                CoachSaid?.Invoke(beat.Text);
                return;
            }

            _autoPlayed = true;
            if (beat.Kind == RungBeat.BeatKind.Call)
            {
                CallMine(beat, null);
            }
            else
            {
                PlayMine(_legal[0], null);
            }
        }

        public void Send(string type, object payload)
        {
            if (!_waitingForMe)
            {
                return;
            }

            var beat = _steps[_step].Beats[_beat];
            if (type == MessageTypes.CallTrump && payload is CallTrump call && beat.Kind == RungBeat.BeatKind.Call)
            {
                if (call.Suit != SuitOf(beat.Suit ?? 'S'))
                {
                    Reject(call.ClientSeq);
                    return;
                }

                CallMine(beat, call.ClientSeq);
                return;
            }

            if (type == MessageTypes.PlayCard && payload is PlayCard play && beat.Kind == RungBeat.BeatKind.MyTurn)
            {
                if (!Contains(_legal, play.Card))
                {
                    Reject(play.ClientSeq);
                    return;
                }

                PlayMine(play.Card, play.ClientSeq);
            }
        }

        public Awaitable<Result<TableTicket>> CreateTableAsync(CancellationToken cancellation) => Done(Result<TableTicket>.Fail("tutorial"));

        public Awaitable<Result<TableTicket>> JoinByCodeAsync(string code, CancellationToken cancellation) => Done(Result<TableTicket>.Fail("tutorial"));

        public Awaitable<Result<TableTicket?>> FindMineAsync(CancellationToken cancellation) => Done(Result<TableTicket?>.Ok(null));

        public Awaitable<Result<bool>> EnterAsync(TableTicket ticket, CancellationToken cancellation) => Done(Result<bool>.Ok(true));

        public Awaitable LeaveAsync()
        {
            var source = new AwaitableCompletionSource();
            source.SetResult();
            return source.Awaitable;
        }

        private static Awaitable<T> Done<T>(T value)
        {
            var source = new AwaitableCompletionSource<T>();
            source.SetResult(value);
            return source.Awaitable;
        }

        private static bool Contains(IReadOnlyList<string> cards, string card)
        {
            foreach (var c in cards)
            {
                if (c == card)
                {
                    return true;
                }
            }

            return false;
        }

        private void Reject(long clientSeq)
        {
            Emit(MessageTypes.MoveRejected, new MoveRejected { RoundId = RoundId, ClientSeq = clientSeq, Error = new RuleError { Code = "rule.not_legal" } }, advance: false);
            WrongTap();
        }

        private void RunBeat()
        {
            var beats = _steps[_step].Beats;
            if (_beat >= beats.Count)
            {
                _stepDone = true;
                StepFinished?.Invoke(_steps[_step].Id, _autoPlayed ? "coached" : _hinted ? "hinted" : "clean", _stepSeconds);
                return;
            }

            var beat = beats[_beat];
            switch (beat.Kind)
            {
                case RungBeat.BeatKind.Coach:
                    CoachSaid?.Invoke(beat.Text);
                    _beat++;
                    _wait = BeatSeconds;
                    return;
                case RungBeat.BeatKind.Call:
                    // RG6: the caller may name any of the four suits; the script waits for one of them.
                    _waitingForMe = true;
                    _wrongTaps = 0;
                    Emit(MessageTypes.TurnStart, new TurnStart
                    {
                        RoundId = RoundId,
                        Seat = 0,
                        Legal = new List<string>(),
                        DeadlineTs = _nowMs() + 600_000,
                        Phase = "call",
                        Suits = new List<Suit> { Suit.S, Suit.H, Suit.C, Suit.D },
                        CanRedeal = false,
                    }, advance: false);
                    return;
                case RungBeat.BeatKind.Play:
                    PlayCard(beat.Seat, beat.Card, null);
                    _beat++;
                    _wait = BeatSeconds;
                    return;
                case RungBeat.BeatKind.MyTurn:
                    _legal = LegalFor(beat);
                    _waitingForMe = true;
                    _wrongTaps = 0;
                    Emit(MessageTypes.TurnStart, new TurnStart { RoundId = RoundId, Seat = 0, Legal = new List<string>(_legal), DeadlineTs = _nowMs() + 600_000, Phase = "play" }, advance: false);
                    return;
                case RungBeat.BeatKind.Won:
                    Win(beat);
                    _beat++;
                    _wait = BeatSeconds * (beat.Takes ? 2.5f : 1.5f);
                    return;
            }
        }

        private IReadOnlyList<string> LegalFor(RungBeat beat)
        {
            if (beat.Legal != null)
            {
                return beat.Legal;
            }

            var legal = new List<string>();
            if (beat.Suit != null)
            {
                foreach (var card in _hand)
                {
                    if (card[1] == beat.Suit.Value)
                    {
                        legal.Add(card);
                    }
                }
            }

            if (legal.Count == 0)
            {
                legal.AddRange(_hand);
            }

            return legal;
        }

        /// <summary>The rung is named, then everyone's hand is filled to thirteen (RG6, RG8).</summary>
        private void CallMine(RungBeat beat, long? clientSeq)
        {
            _waitingForMe = false;
            _trump = beat.Suit;
            Emit(MessageTypes.RungTrumpCalled, new RungTrumpCalled { RoundId = RoundId, Seat = 0, Suit = SuitOf(beat.Suit ?? 'S'), ClientSeq = clientSeq, Auto = clientSeq == null }, advance: true);
            _hand.Clear();
            _hand.AddRange(beat.Cards);
            for (var i = 0; i < Seats; i++)
            {
                _handCounts[i] = _hand.Count;
            }

            Emit(MessageTypes.RungHand, new RungHand { RoundId = RoundId, Cards = new List<string>(_hand) }, advance: false);
            Emit(MessageTypes.RungHandsCompleted, new RungHandsCompleted { RoundId = RoundId, HandCounts = new List<long>(_handCounts) }, advance: true);
            _beat++;
            _wait = BeatSeconds * 1.5f;
        }

        private void PlayMine(string card, long? clientSeq)
        {
            _waitingForMe = false;
            _hand.Remove(card);
            PlayCard(0, card, clientSeq);
            _beat++;
            _wait = BeatSeconds;
        }

        private void PlayCard(long seat, string card, long? clientSeq)
        {
            _handCounts[seat]--;
            // The kaat: a rung on a suit the seat could not follow (RG11).
            var cut = _trick.Count > 0 && card[1] == _trump && _trick[0][1] != _trump;
            _trick.Add(card);
            Emit(MessageTypes.RungCardPlayed, new RungCardPlayed
            {
                RoundId = RoundId,
                Seat = seat,
                Card = card,
                Cut = cut,
                TrickIndex = _trickIndex,
                ClientSeq = clientSeq,
                Auto = clientSeq == null && seat == 0,
            }, advance: true);
        }

        /// <summary>The trick goes onto the pile (RG16); a take moves the whole pile to the winner's pair (RG17).</summary>
        private void Win(RungBeat beat)
        {
            _pile++;
            Emit(MessageTypes.RungTrickWon, new RungTrickWon
            {
                RoundId = RoundId,
                Winner = beat.Winner,
                Counts = new List<long>(_counts),
                Pile = _pile,
                Cards = new List<string>(_trick),
                TrickIndex = _trickIndex,
            }, advance: true);
            if (beat.Takes)
            {
                var team = beat.Winner % 2;
                var tricks = _pile;
                _counts[team] += tricks;
                _pile = 0;
                Emit(MessageTypes.RungPileTaken, new RungPileTaken { RoundId = RoundId, Seat = beat.Winner, Team = team, Tricks = tricks, Counts = new List<long>(_counts) }, advance: true);
            }

            _trick.Clear();
            _trickIndex++;
        }

        private TableState TableState(RungTutorialStep step)
        {
            var seats = new List<Seat>();
            for (var i = 0; i < Seats; i++)
            {
                seats.Add(new Seat { SeatSeat = i, PlayerId = i == 0 ? "me" : "coach-" + i, DisplayName = step.Names[i], Connected = true, Ready = true, Avatar = i == 0 ? MyAvatar : CoachAvatars[i - 1] });
            }

            return new TableState
            {
                GameId = GameId.Rung,
                Code = _label,
                Mode = TableMode.Private,
                Status = TableStatus.InRound,
                LastSeq = _seq + 1,
                Seats = seats,
                Rules = new RulesSelection { GameId = GameId.Rung, Preset = Preset.Rung },
                Series = new SeriesState { Points = new List<long>(), LoserTally = new List<long>() },
                RungRound = new RungView
                {
                    Phase = step.Trump == null ? RungPhase.Call : RungPhase.Play,
                    SeatCount = Seats,
                    // RG4: the caller sits next after the dealer.
                    DealerSeat = (step.Leader + Seats - 1) % Seats,
                    CallerSeat = step.Leader,
                    Trump = step.Trump == null ? (Suit?)null : SuitOf(step.Trump.Value),
                    TurnSeat = step.Leader,
                    Counts = new List<long>(_counts),
                    Pile = _pile,
                    Run = _pile > 0 ? 1 : 0,
                    LastWinner = _pile > 0 ? step.RunSeat : null,
                    HandCounts = new List<long>(_handCounts),
                    Hand = new List<string>(_hand),
                    Rules = new RungRules { Collect = Collect.Double },
                    RulesVersion = RoundId,
                    Commitment = "",
                    Trick = new RungTrick { LeaderSeat = step.Leader, Plays = new List<RungPlay>() },
                    TrickIndex = _trickIndex,
                    Stats = new List<RungSeatStats>(),
                    Viewer = new RungViewer { Kind = Kind.Seat, Seat = 0 },
                },
            };
        }

        private static Suit SuitOf(char suit) => suit switch
        {
            'H' => Suit.H,
            'C' => Suit.C,
            'D' => Suit.D,
            _ => Suit.S,
        };

        /// <summary>Public messages advance the seq like a real table; seat messages carry the current one.</summary>
        private void Emit(string type, object payload, bool advance)
        {
            if (advance)
            {
                _seq++;
            }

            MessageReceived?.Invoke(new ServerMessage(type, _seq, payload));
        }
    }
}

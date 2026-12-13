using System;
using System.Collections.Generic;
using Hulla.Application.Services;
using Hulla.Protocol;

namespace Hulla.Application.Table
{
    /// <summary>
    /// The protocol session for one table (ARCHITECTURE 9.3). Public messages apply in seq order; a gap
    /// holds later messages and asks for a snapshot. Seat messages carry the current seq and apply once
    /// the public stream has reached it. Every applied message updates the model and joins the event queue.
    /// </summary>
    public sealed class TableClient : IDisposable
    {
        private readonly ITableGateway _gateway;
        private readonly SortedList<long, List<ServerMessage>> _held = new SortedList<long, List<ServerMessage>>();
        private long _lastSeq = -1;
        private bool _snapshotRequested;
        private long _clientSeq;

        /// <param name="firstClientSeq">
        /// Where this client's move numbers start. The server caches acks per seat and number for the round,
        /// so a client rebuilt after a reconnect must start above anything it sent before (the caller passes
        /// the wall clock in milliseconds).
        /// </param>
        public TableClient(ITableGateway gateway, TableTicket ticket, string userId, long firstClientSeq)
        {
            _gateway = gateway;
            _clientSeq = firstClientSeq;
            Ticket = ticket;
            Model = new TableModel(userId);
            _gateway.MessageReceived += Receive;
        }

        public TableTicket Ticket { get; }

        public TableModel Model { get; }

        public EventQueue Events { get; } = new EventQueue();

        /// <summary>Raised after each message applies, in order (analytics listens here).</summary>
        public event Action<ServerMessage>? Applied;

        public long LastSeq => _lastSeq;

        public void Receive(ServerMessage message)
        {
            switch (message.Payload)
            {
                case TableState state:
                    ApplyBaseline(message, state.LastSeq);
                    return;
                case Snapshot snapshot:
                    ApplyBaseline(message, snapshot.State.LastSeq);
                    return;
            }

            if (_lastSeq < 0)
            {
                Hold(message);
                return;
            }

            if (MessageTypes.IsPublic(message.Type))
            {
                if (message.Seq <= _lastSeq)
                {
                    return;
                }

                if (message.Seq > _lastSeq + 1)
                {
                    Hold(message);
                    RequestSnapshot();
                    return;
                }

                Apply(message);
                _lastSeq = message.Seq;
                Drain();
                if (_held.Count == 0)
                {
                    _snapshotRequested = false;
                }

                return;
            }

            if (message.Seq > _lastSeq)
            {
                Hold(message);
                return;
            }

            Apply(message);
        }

        public void SetReady(bool ready) => Send(MessageTypes.Ready, new Ready { ReadyReady = ready });

        /// <summary>Shares this seat's mic with the table, so the voice channel opens only while two are on (GDD 20.14).</summary>
        public void SetMic(bool on) => Send(MessageTypes.SetMic, new SetMic { Mic = on });

        public void StartRound() => Send(MessageTypes.StartRound, new StartRound());

        /// <summary>The host takes a private room from the game-over screen back to its lobby.</summary>
        public void BackToLobby() => Send(MessageTypes.BackToLobby, new BackToLobby());

        /// <summary>The host seats a watcher now in the lobby, or at the round's end mid-round (seat_spectator).</summary>
        public void SeatSpectator(string userId) => Send(MessageTypes.SeatSpectator, new SeatSpectator { UserId = userId });

        /// <summary>The host removes a watcher for the rest of the table's life (OQ-050).</summary>
        /// <summary>The host moves a seated player to the watchers between rounds (stand_up).</summary>
        public void StandUp(string userId) => Send(MessageTypes.StandUp, new StandUp { UserId = userId });

        /// <summary>The host gives a watcher a held seat between rounds; its player moves to the watchers (swap_spectator).</summary>
        public void SwapSpectator(string userId, long seat) => Send(MessageTypes.SwapSpectator, new SwapSpectator { UserId = userId, Seat = seat });

        public void RemoveSpectator(string userId) => Send(MessageTypes.RemoveSpectator, new RemoveSpectator { UserId = userId });

        /// <summary>The host's rules for the next deal; the server checks the host and the lobby phase.</summary>
        public void SetRules(RulesSelection rules) => Send(MessageTypes.SetRules, new SetRules { Rules = rules });

        /// <summary>The server allows one phrase and one emote per seat every few seconds and refuses the rest.</summary>
        public void SendQuickChat(string phraseId) => Send(MessageTypes.QuickChat, new QuickChat { PhraseId = phraseId });

        public void SendEmote(string emoteId, long? targetSeat = null) =>
            Send(MessageTypes.Emote, new Emote { EmoteId = emoteId, TargetSeat = targetSeat });

        public void VoteRematch(bool yes) => Send(MessageTypes.VoteRematch, new VoteRematch { Yes = yes });

        /// <summary>Plays a card the server marked legal; returns false when it is not playable now.</summary>
        public bool PlayCard(string card)
        {
            if (Model.IsRung)
            {
                if (!Model.MyTurn || !Model.Rung.IsLegal(card))
                {
                    return false;
                }

                Model.Rung.MarkPending(card);
                LastPlayLegalCount = Model.Rung.LegalCount;
                _clientSeq++;
                Send(MessageTypes.PlayCard, new PlayCard { RoundId = Model.RoundId, ClientSeq = _clientSeq, Card = card });
                return true;
            }

            if (!Model.IsLegal(card))
            {
                return false;
            }

            Model.MarkPending(card);
            LastPlayLegalCount = CountLegal();
            _clientSeq++;
            Send(MessageTypes.PlayCard, new PlayCard { RoundId = Model.RoundId, ClientSeq = _clientSeq, Card = card });
            return true;
        }

        /// <summary>Names the rung from my first five cards (RG6); false when it is not my call.</summary>
        public bool CallTrump(char suit)
        {
            if (!Model.IsRung || !Model.MyTurn || Model.Rung.Phase != RungPhase.Call || !Enum.TryParse<Suit>(suit.ToString(), out var named))
            {
                return false;
            }

            _clientSeq++;
            Send(MessageTypes.CallTrump, new CallTrump { RoundId = Model.RoundId, ClientSeq = _clientSeq, Suit = named });
            return true;
        }

        /// <summary>Asks for a new deal instead of calling (RG7); false when the server did not offer it.</summary>
        public bool Redeal()
        {
            if (!Model.IsRung || !Model.MyTurn || !Model.Rung.CanRedeal)
            {
                return false;
            }

            _clientSeq++;
            Send(MessageTypes.Redeal, new RungRedeal { RoundId = Model.RoundId, ClientSeq = _clientSeq });
            return true;
        }

        /// <summary>Stops with the court or plays on for the bigger prize (RG26).</summary>
        public bool CourtChoice(bool playOn)
        {
            if (!Model.IsRung || !Model.MyTurn || Model.Rung.Phase != RungPhase.CourtChoice)
            {
                return false;
            }

            _clientSeq++;
            Send(MessageTypes.CourtChoice, new CourtChoice { RoundId = Model.RoundId, ClientSeq = _clientSeq, PlayOn = playOn });
            return true;
        }

        /// <summary>The host moves the room to another game; mid-round it happens when the round ends.</summary>
        public void ChangeGame(GameId game) => Send(MessageTypes.ChangeGame, new ChangeGame { GameId = game });

        /// <summary>The host moves the room to the other of the two games.</summary>
        public void SwitchGame() => ChangeGame(Model.IsRung ? GameId.Thulla : GameId.Rung);

        /// <summary>The host trades two seats in the lobby, to choose who partners whom (swap_seats).</summary>
        public void SwapSeats(long a, long b) => Send(MessageTypes.SwapSeats, new SwapSeats { A = a, B = b });

        /// <summary>The host puts a bot in an empty seat of a private room (Rung).</summary>
        public void AddBot(long? seat = null) => Send(MessageTypes.AddBot, new AddBot { Seat = seat });

        public void RemoveBot(long seat) => Send(MessageTypes.RemoveBot, new RemoveBot { Seat = seat });

        /// <summary>Asks the next player for their whole hand (R32); the table applies the take if they accept.</summary>
        public bool TakeHand()
        {
            if (!Model.MyTurn || !Model.CanTakeHand || Model.PendingAsk != null)
            {
                return false;
            }

            _clientSeq++;
            Send(MessageTypes.TakeHand, new TakeHand { RoundId = Model.RoundId, ClientSeq = _clientSeq });
            return true;
        }

        /// <summary>Answers a request for my hand (R33, R34): hand everything over and sit out safe, or keep playing.</summary>
        public bool AnswerHand(bool accept)
        {
            if (!Model.AskedForMyHand)
            {
                return false;
            }

            Send(MessageTypes.AnswerHand, new AnswerHand { RoundId = Model.RoundId, Accept = accept });
            return true;
        }

        public void Dispose() => _gateway.MessageReceived -= Receive;

        /// <summary>How many cards were lit when the player last played (move_played.legal_count).</summary>
        public int LastPlayLegalCount { get; private set; }

        private int CountLegal()
        {
            var count = 0;
            foreach (var card in Model.Hand)
            {
                count += Model.IsLegal(card) || card == Model.PendingCard ? 1 : 0;
            }

            return count;
        }

        private void ApplyBaseline(ServerMessage message, long seq)
        {
            _snapshotRequested = false;
            _lastSeq = seq;

            // Anything held from before this baseline is already part of it; replaying a stale
            // turn_start would light cards for a turn that has passed.
            while (_held.Count > 0 && _held.Keys[0] <= seq)
            {
                _held.RemoveAt(0);
            }

            Apply(message);
            Drain();
        }

        private void Apply(ServerMessage message)
        {
            Model.Apply(message);
            Events.Enqueue(message);
            Applied?.Invoke(message);
            if (Model.NeedsSnapshotAfter(message.Payload))
            {
                RequestSnapshot();
            }
        }

        private void Hold(ServerMessage message)
        {
            if (!_held.TryGetValue(message.Seq, out var list))
            {
                list = new List<ServerMessage>();
                _held.Add(message.Seq, list);
            }

            list.Add(message);
        }

        private void Drain()
        {
            while (_held.Count > 0)
            {
                var seq = _held.Keys[0];
                var list = _held.Values[0];
                if (seq > _lastSeq + 1)
                {
                    return;
                }

                _held.RemoveAt(0);
                var advanced = false;
                foreach (var message in list)
                {
                    if (MessageTypes.IsPublic(message.Type))
                    {
                        if (message.Seq != _lastSeq + 1 || advanced)
                        {
                            continue;
                        }

                        Apply(message);
                        advanced = true;
                    }
                }

                if (advanced)
                {
                    _lastSeq = seq;
                }

                foreach (var message in list)
                {
                    if (!MessageTypes.IsPublic(message.Type) && message.Seq <= _lastSeq)
                    {
                        Apply(message);
                    }
                }
            }
        }

        private void RequestSnapshot()
        {
            if (_snapshotRequested)
            {
                return;
            }

            _snapshotRequested = true;
            Send(MessageTypes.RequestSnapshot, new RequestSnapshot { SinceSeq = _lastSeq });
        }

        private void Send(string type, object payload) => _gateway.Send(type, payload);
    }
}

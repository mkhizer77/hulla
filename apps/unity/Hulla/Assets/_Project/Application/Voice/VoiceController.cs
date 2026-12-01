using System;
using System.Collections.Generic;
using System.Threading;
using Hulla.Application.Settings;
using Hulla.Application.Table;
using UnityEngine;

namespace Hulla.Application.Voice
{
    /// <summary>
    /// Voice for one table (GDD 11.4). Each seat shares its mic through the server; this client is in the
    /// channel while any mic at the table is on and someone else is there to hear it, and while the app is
    /// in the foreground; a quiet spell no longer drops it (GDD 20.14, OQ-044; voice is self-hosted, so an
    /// idle room costs next to nothing, docs/design/voice-ux.md). A failure never blocks play (E25): the mic shows a retry instead. Muted players
    /// stay silent here, and the mute list lives on the server, so it survives a reconnect. The player's
    /// voice settings (on or off, the level of every voice and of each player) and the table's speaker
    /// toggle apply live.
    /// </summary>
    public sealed class VoiceController : IDisposable
    {
        /// <summary>A mic the server has not echoed back is sent again after this long (a rejoin forgets it).</summary>
        private const float ResendSeconds = 3f;

        /// <summary>
        /// A new connection waits this long after a hang-up, so the old one has left the server first.
        /// Otherwise LiveKit drops the old session as a duplicate, which aborts the app on iOS (OQ-073).
        /// </summary>
        private const float RejoinSeconds = 2f;

        /// <summary>The channel stays open this long after the last other player or mic went away, so a dropped socket does not hang everyone up.</summary>
        private const float QuietSeconds = 5f;

        private readonly IVoiceService _voice;
        private readonly IVoiceTokens _tokens;
        private readonly TableClient _client;
        private readonly Func<string?, bool> _isMuted;
        private readonly bool _enabled;
        private readonly SettingsModel? _settings;
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private readonly HashSet<string> _speaking = new HashSet<string>();
        private VoiceState _state;
        private bool _inChannel;
        private bool _joinedSeated;
        private bool _joinedWithMic;
        private bool _micOn;
        private bool _talking;
        private bool _speakerOn = true;
        private bool _suspended;
        private bool _noPermission;
        private bool _background;
        private float _resendIn;
        private float _rejoinIn;
        private float _quietFor;
        private string? _heldSignature;
        private bool _disposed;

        /// <param name="isMuted">The player's mute list (GDD 11.6); a muted player is silent here too.</param>
        /// <param name="enabled">The server's `voice` switch (GDD 22.5).</param>
        /// <param name="settings">The player's voice settings; null keeps voice on at full level.</param>
        public VoiceController(IVoiceService voice, IVoiceTokens tokens, TableClient client, Func<string?, bool> isMuted, bool enabled, SettingsModel? settings = null)
        {
            _settings = settings;
            _voice = voice;
            _tokens = tokens;
            _client = client;
            _isMuted = isMuted;
            _enabled = enabled;
            _voice.Speaking += OnSpeaking;
            _voice.Dropped += OnDropped;
            _voice.TokenExpiring += OnTokenExpiring;
            _voice.MicrophoneFailed += OnMicrophoneFailed;
            _client.Model.Changed += Evaluate;
            if (_settings != null)
            {
                _settings.Changed += Evaluate;
            }

            _state = Compute();
        }

        public event Action? Changed;

        /// <summary>The channel opened; the mode is the analytics label.</summary>
        public event Action<VoiceMode>? Joined;

        public VoiceState State => _state;

        public bool MicOn => _micOn;

        /// <summary>Push-to-talk is held.</summary>
        public bool Talking => _talking;

        /// <summary>Spectators listen only (GDD 11.4).</summary>
        /// <summary>Seats speak; in a private room the watchers do too (playtest, 1 Dec).</summary>
        public bool CanSpeak => _client.Model.MySeat != null || (_client.Model.IsPrivate && _client.Model.Spectating);

        /// <summary>The table's preset decides; without one, open mic in private rooms and push-to-talk elsewhere.</summary>
        public VoiceMode Mode => _client.Model.Selection?.Settings?.VoiceDefault switch
        {
            Protocol.VoiceDefault.Off => VoiceMode.Off,
            Protocol.VoiceDefault.OpenMic => VoiceMode.OpenMic,
            Protocol.VoiceDefault.PushToTalk => VoiceMode.PushToTalk,
            _ => _client.Model.IsPrivate ? VoiceMode.OpenMic : VoiceMode.PushToTalk,
        };

        /// <summary>The microphone is going out now.</summary>
        public bool Transmitting => _inChannel && _micOn && CanSpeak && (Mode == VoiceMode.OpenMic || _talking);

        public bool IsSpeaking(string? playerId) => playerId != null && _speaking.Contains(playerId);

        /// <summary>The microphone was refused or failed: the mic is off and the pill says how to allow it.</summary>
        public bool MicRefused => _noPermission && !_micOn;

        /// <summary>The phone won't ask for the mic again: a tap on the mic opens the app's settings page instead.</summary>
        public bool MicBlocked => MicRefused && _voice.MicrophoneBlocked;

        /// <summary>Opens the phone's settings page for this app, where the microphone can be allowed.</summary>
        public void OpenMicSettings() => _voice.OpenMicrophoneSettings();

        /// <summary>Voices are heard at this table (the speaker toggle on the voice pill).</summary>
        public bool SpeakerOn => _speakerOn;

        /// <summary>Someone else is talking and heard here: table sounds duck under it.</summary>
        public bool OthersSpeaking
        {
            get
            {
                if (!_speakerOn)
                {
                    return false;
                }

                foreach (var id in _speaking)
                {
                    if (id != _client.Model.UserId)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>Stops or restarts hearing voices here. With the mic off too, the room is left altogether.</summary>
        public void ToggleSpeaker()
        {
            if (_state == VoiceState.Hidden)
            {
                return;
            }

            _speakerOn = !_speakerOn;
            _heldSignature = null;
            Evaluate();
            Changed?.Invoke();
        }

        /// <summary>One player's voice level here, 0 to 100.</summary>
        public int PeerVolume(string playerId) => _settings?.PeerVoiceVolume(playerId) ?? 100;

        public void SetPeerVolume(string playerId, int volume) => _settings?.SetPeerVoiceVolume(playerId, volume);

        /// <summary>
        /// The mic button: turns my mic on (asking for the microphone the first time) or off. After a failure
        /// or a silence leave, the same tap brings voice back.
        /// </summary>
        public async void ToggleMic()
        {
            if (_state == VoiceState.Hidden || _state == VoiceState.Suspended || !CanSpeak)
            {
                return;
            }

            if (_micOn && _state == VoiceState.Failed)
            {
                // E25: the tap retries rather than turning the mic off.
                _heldSignature = null;
                Evaluate();
                return;
            }

            if (_micOn)
            {
                SetMic(false);
                return;
            }

            await TurnMicOn();
        }

        /// <summary>
        /// The mic on a push-to-talk table: holding it talks, and the first hold also turns the mic on (asking
        /// for the microphone the first time), so there is no separate "on" step. Releasing stops sending.
        /// </summary>
        public async void HoldToTalk(bool held)
        {
            if (_state == VoiceState.Hidden || _state == VoiceState.Suspended || !CanSpeak || Mode != VoiceMode.PushToTalk)
            {
                return;
            }

            SetTalking(held);
            if (!held)
            {
                return;
            }

            if (_micOn && _state == VoiceState.Failed)
            {
                _heldSignature = null;
                Evaluate();
                return;
            }

            if (!_micOn)
            {
                await TurnMicOn();
            }
        }

        /// <summary>The app went to the background (true) or came back: voice leaves meanwhile and returns by itself.</summary>
        public void SetBackground(bool away)
        {
            if (_background == away)
            {
                return;
            }

            _background = away;
            if (away)
            {
                SetTalking(false);
            }

            Evaluate();
        }

        private async Awaitable TurnMicOn()
        {
            if (!await _voice.AskMicrophoneAsync())
            {
                _noPermission = true;
                SetTalking(false);
                Evaluate();
                return;
            }

            if (_disposed)
            {
                return;
            }

            _noPermission = false;
            SetMic(true);
        }

        /// <summary>Push-to-talk pressed or released.</summary>
        public void SetTalking(bool held)
        {
            if (_talking == held)
            {
                return;
            }

            _talking = held;
            ApplyTransmit();
            Changed?.Invoke();
        }

        /// <summary>The mute list changed: apply it to everyone at the table.</summary>
        public void MutesChanged()
        {
            if (_inChannel)
            {
                ApplyMutes();
            }
        }

        public void Tick(float deltaSeconds)
        {
            if (_disposed)
            {
                return;
            }

            if (_resendIn > 0f)
            {
                _resendIn -= deltaSeconds;
            }

            var waited = false;
            if (_rejoinIn > 0f)
            {
                _rejoinIn -= deltaSeconds;
                waited = _rejoinIn <= 0f;
            }

            var quietEnded = false;
            if (_inChannel && WantChannel() && !SomeoneToTalkTo())
            {
                _quietFor += deltaSeconds;
                quietEnded = _quietFor >= QuietSeconds;
            }
            else
            {
                _quietFor = 0f;
            }

            if (waited || quietEnded)
            {
                Evaluate();
            }

            ResendMicIfLost();
        }

        /// <summary>
        /// Leaves voice and waits until it is gone, before the table hears that the player left: the
        /// server drops leavers from the voice room, and LiveKit aborts the app on iOS when the server
        /// ends a session that still sends a microphone (OQ-073).
        /// </summary>
        public async Awaitable HangUpAsync()
        {
            var wasIn = _inChannel && !_disposed;
            _inChannel = false;
            Dispose();
            if (wasIn)
            {
                await _voice.LeaveAsync();
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _lifetime.Cancel();
            _lifetime.Dispose();
            _voice.Speaking -= OnSpeaking;
            _voice.Dropped -= OnDropped;
            _voice.TokenExpiring -= OnTokenExpiring;
            _voice.MicrophoneFailed -= OnMicrophoneFailed;
            _client.Model.Changed -= Evaluate;
            if (_settings != null)
            {
                _settings.Changed -= Evaluate;
            }

            if (_inChannel)
            {
                _inChannel = false;
                _ = _voice.LeaveAsync();
            }
        }

        private void SetMic(bool on)
        {
            _micOn = on;
            _heldSignature = null;
            _client.SetMic(on);
            _resendIn = ResendSeconds;
            Evaluate();
        }

        /// <summary>A rejoin starts the seat with its mic off; say it again.</summary>
        private void ResendMicIfLost()
        {
            var me = MySeatInfo();
            if (_resendIn > 0f || me == null || !me.Value.Connected || me.Value.Mic == _micOn)
            {
                return;
            }

            _client.SetMic(_micOn);
            _resendIn = ResendSeconds;
        }

        private void Evaluate()
        {
            if (_disposed)
            {
                return;
            }

            if (_inChannel && _joinedSeated != CanSpeak)
            {
                // Seated or unseated: the token's right to speak changed, so join again.
                _ = Leave();
                return;
            }

            if (_inChannel && CanSpeak && _micOn && !_joinedWithMic)
            {
                // Joined to listen, so the microphone was never opened: join again to send.
                _ = Leave();
                return;
            }

            var want = WantChannel();
            var someone = SomeoneToTalkTo();
            if (want && someone && !_inChannel && _state != VoiceState.Joining && _rejoinIn <= 0f)
            {
                _ = Join();
                return;
            }

            if (_inChannel && (!want || (!someone && _quietFor >= QuietSeconds)))
            {
                _ = Leave();
                return;
            }

            if (_inChannel)
            {
                ApplyMutes();
                ApplyLevels();
                ApplyTransmit();
            }

            SetState(Compute());
        }

        private bool WantChannel()
        {
            if (!Available() || _suspended || _background)
            {
                return false;
            }

            if (_heldSignature != null)
            {
                if (_heldSignature == Signature())
                {
                    return false;
                }

                _heldSignature = null;
            }

            if (!_speakerOn && !(_micOn && CanSpeak))
            {
                // Nothing to hear and nothing to send.
                return false;
            }

            return true;
        }

        /// <summary>
        /// One mic is enough: a player who turns theirs on is heard at once, and everyone with voices on
        /// listens. Alone at the table there is nobody to hear it.
        /// </summary>
        private bool SomeoneToTalkTo() => MicsOn() >= 1 && OthersConnected() >= 1;

        /// <summary>Other seated players who are online.</summary>
        private int OthersConnected()
        {
            var count = 0;
            foreach (var seat in _client.Model.Seats)
            {
                if (seat.Seat != _client.Model.MySeat && seat.Occupied && seat.Connected)
                {
                    count++;
                }
            }

            // Watchers in a private room are company too: they hear and may talk.
            if (_client.Model.IsPrivate)
            {
                foreach (var watcher in _client.Model.Spectators)
                {
                    if (watcher.UserId != _client.Model.UserId)
                    {
                        count++;
                    }
                }
            }

            return count;
        }

        private bool Available() => _enabled && _voice.Supported && Mode != VoiceMode.Off && (_settings?.VoiceChat ?? true);

        private VoiceState Compute()
        {
            if (!Available())
            {
                return VoiceState.Hidden;
            }

            if (_suspended)
            {
                return VoiceState.Suspended;
            }

            if (_inChannel)
            {
                return VoiceState.Live;
            }

            if (_heldSignature != null)
            {
                return VoiceState.Failed;
            }

            if (_noPermission)
            {
                return VoiceState.NoPermission;
            }

            return _micOn ? VoiceState.Waiting : VoiceState.Idle;
        }

        /// <summary>Mics on at the table: the others as the server reports them, mine as I set it.</summary>
        private int MicsOn()
        {
            var count = _micOn && CanSpeak ? 1 : 0;
            foreach (var seat in _client.Model.Seats)
            {
                if (seat.Seat != _client.Model.MySeat && seat.Occupied && seat.Connected && seat.Mic)
                {
                    count++;
                }
            }

            foreach (var watcher in _client.Model.Spectators)
            {
                if (watcher.Mic && watcher.UserId != _client.Model.UserId)
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>Who has a mic on; after a failure voice waits until this changes or the mic is tapped.</summary>
        private string Signature()
        {
            var ids = new List<string>();
            foreach (var seat in _client.Model.Seats)
            {
                if (seat.Seat != _client.Model.MySeat && seat.Occupied && seat.Connected && seat.Mic)
                {
                    ids.Add(seat.PlayerId!);
                }
            }

            ids.Sort(StringComparer.Ordinal);
            return (_micOn ? "1|" : "0|") + string.Join(",", ids);
        }

        private async Awaitable Join()
        {
            SetState(VoiceState.Joining);
            var cancellation = _lifetime.Token;
            var seated = CanSpeak;
            try
            {
                var ticket = await _tokens.TokenAsync(_client.Ticket.MatchId, cancellation);
                if (_disposed)
                {
                    return;
                }

                if (!ticket.IsOk)
                {
                    _suspended = ticket.Error.Code == "voice.suspended";
                    Fail();
                    return;
                }

                // Only a seat with its mic on opens the microphone; everyone else listens.
                var withMic = seated && _micOn;
                var joined = await _voice.JoinAsync(ticket.Value, withMic, cancellation);
                _joinedWithMic = withMic;
                if (_disposed)
                {
                    if (joined.IsOk)
                    {
                        _ = _voice.LeaveAsync();
                    }

                    return;
                }

                if (!joined.IsOk)
                {
                    Fail();
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }

            _inChannel = true;
            _joinedSeated = seated;
            SetState(VoiceState.Live);
            Joined?.Invoke(Mode);
            Evaluate();
        }

        private async Awaitable Leave()
        {
            _inChannel = false;
            _quietFor = 0f;
            _rejoinIn = RejoinSeconds;
            _speaking.Clear();
            SetState(Compute());
            await _voice.LeaveAsync();
            Evaluate();
        }

        private void Fail()
        {
            _heldSignature = Signature();
            _state = VoiceState.Failed;
            SetState(Compute());
        }

        private void OnDropped()
        {
            if (!_inChannel)
            {
                return;
            }

            _inChannel = false;
            _speaking.Clear();
            Fail();
        }

        private async void OnTokenExpiring()
        {
            if (_disposed || !_inChannel)
            {
                return;
            }

            try
            {
                var ticket = await _tokens.TokenAsync(_client.Ticket.MatchId, _lifetime.Token);
                if (ticket.IsOk && _inChannel)
                {
                    _voice.RenewToken(ticket.Value.Token);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        private void OnSpeaking(string account, bool speaking)
        {
            var changed = speaking ? _speaking.Add(account) : _speaking.Remove(account);
            if (changed)
            {
                Changed?.Invoke();
            }
        }

        private void ApplyTransmit() => _voice.SetTransmit(Transmitting);

        /// <summary>The microphone would not open (permission withdrawn, or none): mic off, and the pill says why.</summary>
        private void OnMicrophoneFailed()
        {
            if (_disposed || !_micOn)
            {
                return;
            }

            _noPermission = true;
            SetMic(false);
        }

        private void ApplyMutes()
        {
            foreach (var seat in _client.Model.Seats)
            {
                if (seat.Occupied && seat.Seat != _client.Model.MySeat)
                {
                    _voice.SetPeerMuted(seat.PlayerId!, _isMuted(seat.PlayerId));
                    _voice.SetPeerVolume(seat.PlayerId!, PeerVolume(seat.PlayerId!) / 100f);
                }
            }
        }

        private void ApplyLevels()
        {
            _voice.SetOutputVolume((_settings?.VoiceVolume ?? 100) / 100f);
            _voice.SetListening(_speakerOn);
        }

        private SeatInfo? MySeatInfo()
        {
            var mine = _client.Model.MySeat;
            if (mine == null || mine.Value >= _client.Model.Seats.Count)
            {
                return null;
            }

            return _client.Model.Seats[(int)mine.Value];
        }

        private void SetState(VoiceState state)
        {
            _state = state;
            Changed?.Invoke();
        }
    }
}

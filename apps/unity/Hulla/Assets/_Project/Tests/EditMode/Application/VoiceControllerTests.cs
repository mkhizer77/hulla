using System;
using System.Collections.Generic;
using System.Threading;
using Hulla.Application.Settings;
using Hulla.Application.Table;
using Hulla.Application.Voice;
using Hulla.Domain;
using Hulla.Infrastructure.Nakama;
using Hulla.Protocol;
using NUnit.Framework;
using UnityEngine;

namespace Hulla.Application.Tests
{
    /// <summary>Voice at a table (GDD 11.4, 20.14, E25, OQ-044) against a scripted provider and token RPC.</summary>
    public sealed class VoiceControllerTests
    {
        private FakeGateway _gateway = null!;
        private TableClient _client = null!;
        private ScriptedVoice _voice = null!;
        private ScriptedTokens _tokens = null!;
        private HashSet<string> _muted = null!;
        private VoiceController _controller = null!;
        private long _seq;

        [SetUp]
        public void SetUp()
        {
            _gateway = new FakeGateway();
            _client = new TableClient(_gateway, new Services.TableTicket("m1", "ABC123", "t_ABC123"), Messages.Me, 100);
            _voice = new ScriptedVoice();
            _tokens = new ScriptedTokens();
            _muted = new HashSet<string>();
            _seq = 1;
            Deliver();
            _controller = new VoiceController(_voice, _tokens, _client, id => id != null && _muted.Contains(id), enabled: true);
        }

        [TearDown]
        public void TearDown() => _controller.Dispose();

        [Test]
        public void VoiceHidesWithoutAProviderTheServerSwitchOrOnATableWithVoiceOff()
        {
            Assert.AreEqual(VoiceState.Idle, _controller.State);
            Assert.AreEqual(VoiceState.Hidden, new VoiceController(new ScriptedVoice { Supported = false }, _tokens, _client, _ => false, true).State);
            Assert.AreEqual(VoiceState.Hidden, new VoiceController(_voice, _tokens, _client, _ => false, enabled: false).State);
            Deliver(voice: VoiceDefault.Off);
            Assert.AreEqual(VoiceState.Hidden, _controller.State);
        }

        [Test]
        public void VoiceChatOffInSettingsHidesVoiceAndLeavesTheRoom()
        {
            var settings = new SettingsModel(new MemoryStore());
            _controller.Dispose();
            _controller = new VoiceController(_voice, _tokens, _client, _ => false, true, settings);
            Deliver(mics: new[] { 1, 2 });
            Assert.AreEqual(VoiceState.Live, _controller.State);
            settings.VoiceChat = false;
            Assert.AreEqual(VoiceState.Hidden, _controller.State);
            Assert.IsNull(_voice.Channel, "off leaves the room");
            settings.VoiceChat = true;
            Assert.IsNull(_voice.Channel, "the old session leaves the server before a new one opens (OQ-073)");
            _controller.Tick(2f);
            Assert.AreEqual(VoiceState.Live, _controller.State);
        }

        [Test]
        public void VoiceLevelsApplyLiveForEveryoneAndForEachPlayer()
        {
            var settings = new SettingsModel(new MemoryStore());
            _controller.Dispose();
            _controller = new VoiceController(_voice, _tokens, _client, _ => false, true, settings);
            Deliver(mics: new[] { 1, 2 });
            Assert.AreEqual(1f, _voice.OutputVolume);
            Assert.AreEqual(1f, _voice.PeerVolumes["user-1"]);
            settings.VoiceVolume = 50;
            Assert.AreEqual(0.5f, _voice.OutputVolume);
            _controller.SetPeerVolume("user-1", 20);
            Assert.AreEqual(20, _controller.PeerVolume("user-1"));
            Assert.AreEqual(0.2f, _voice.PeerVolumes["user-1"], 0.001f);
            Assert.AreEqual(1f, _voice.PeerVolumes["user-2"]);
        }

        [Test]
        public void TheSpeakerToggleStopsHearingAndWithTheMicOffLeavesTheRoom()
        {
            Deliver(mics: new[] { 1, 2 });
            _voice.Speak("user-1", true);
            Assert.IsTrue(_controller.OthersSpeaking, "table sounds duck under speech");
            _controller.ToggleSpeaker();
            Assert.IsFalse(_controller.SpeakerOn);
            Assert.IsFalse(_controller.OthersSpeaking, "nothing heard, nothing to duck");
            Assert.IsNull(_voice.Channel, "nothing to hear and the mic is off: no room");
            _controller.ToggleSpeaker();
            _controller.Tick(2f);
            Assert.AreEqual(VoiceState.Live, _controller.State);
            Assert.IsTrue(_voice.Listening);

            _controller.ToggleMic();
            _controller.ToggleSpeaker();
            _controller.Tick(2f);
            Assert.AreEqual(VoiceState.Live, _controller.State, "my mic still goes out");
            Assert.IsFalse(_voice.Listening);
        }

        [Test]
        public void PrivateRoomsDefaultToOpenMicAndOtherTablesToPushToTalk()
        {
            Assert.AreEqual(VoiceMode.OpenMic, _controller.Mode);
            Deliver(mode: TableMode.Public);
            Assert.AreEqual(VoiceMode.PushToTalk, _controller.Mode);
            Deliver(mode: TableMode.Public, voice: VoiceDefault.OpenMic);
            Assert.AreEqual(VoiceMode.OpenMic, _controller.Mode);
        }

        [Test]
        public void MyMicAloneAtTheTableWaitsForSomeoneToHearIt()
        {
            Deliver(connected: new[] { 0 });
            _controller.ToggleMic();
            Assert.IsTrue(_controller.MicOn);
            Assert.IsTrue(LastMic(), "the seat's mic goes to the server");
            Assert.AreEqual(VoiceState.Waiting, _controller.State);
            Assert.AreEqual(0, _tokens.Asked, "nobody to hear it");
            Deliver(connected: new[] { 0, 2 });
            Assert.AreEqual(VoiceState.Live, _controller.State, "a friend sat down");
        }

        [Test]
        public void OneMicOpensTheChannelAndOpenMicSends()
        {
            _controller.ToggleMic();
            Assert.AreEqual(VoiceState.Live, _controller.State, "heard at once, no second mic needed");
            Assert.AreEqual("t_ABC123", _voice.Channel);
            Assert.IsTrue(_voice.Published, "a seat may speak");
            Assert.IsTrue(_voice.Transmitting);
        }

        [Test]
        public void AListenerJoinsWhenAnyoneElseHasTheirMicOn()
        {
            Deliver();
            Assert.AreEqual(VoiceState.Idle, _controller.State);
            Deliver(mics: new[] { 1 });
            Assert.AreEqual(VoiceState.Live, _controller.State);
            Assert.IsFalse(_voice.Transmitting, "my mic is off");
            Assert.IsFalse(_voice.Published, "a listener never opens the microphone");
        }

        [Test]
        public void AMicThatWillNotOpenTurnsItselfOffAndSaysSoWhileVoicesStayHeard()
        {
            _controller.ToggleMic();
            Deliver(mics: new[] { 0, 1 });
            _voice.FailMic();
            Assert.IsFalse(_controller.MicOn);
            Assert.IsTrue(_controller.MicRefused);
            Assert.IsFalse(LastMic(), "the table no longer shows my mic on");
            Deliver(mics: new[] { 1 });
            Assert.AreEqual(VoiceState.Live, _controller.State, "still hearing the others");
            _controller.ToggleMic();
            Assert.IsFalse(_controller.MicRefused, "a granted retry clears it");
        }

        [Test]
        public void AListenerWhoTurnsTheirMicOnJoinsAgainToSend()
        {
            Deliver(mics: new[] { 1, 2 });
            Assert.IsFalse(_voice.Published, "a listener never opens the microphone");
            _controller.ToggleMic();
            Deliver(mics: new[] { 0, 1, 2 });
            _controller.Tick(2f);
            Assert.AreEqual(VoiceState.Live, _controller.State);
            Assert.AreEqual(2, _voice.Joins);
            Assert.IsTrue(_voice.Published);
            Assert.IsTrue(_voice.Transmitting);
        }

        [Test]
        public void PushToTalkTheFirstHoldTurnsTheMicOnAndOnlyAHoldSends()
        {
            Deliver(mode: TableMode.Public);
            _controller.HoldToTalk(true);
            Assert.IsTrue(_controller.MicOn, "no separate on step");
            Assert.IsTrue(LastMic());
            Deliver(mode: TableMode.Public, mics: new[] { 0 });
            Assert.AreEqual(VoiceState.Live, _controller.State);
            Assert.IsTrue(_voice.Transmitting, "still held once the room opened");
            _controller.HoldToTalk(false);
            Assert.IsFalse(_voice.Transmitting);
            Assert.IsTrue(_controller.MicOn, "releasing keeps the mic ready");
            _controller.HoldToTalk(true);
            Assert.IsTrue(_voice.Transmitting);
            _controller.HoldToTalk(false);
            Assert.IsFalse(_voice.Transmitting);
        }

        [Test]
        public void AHoldDoesNothingOnAnOpenMicTableOrForAWatcher()
        {
            _controller.HoldToTalk(true);
            Assert.IsFalse(_controller.MicOn, "open mic is a tap");
            Assert.IsFalse(_controller.Talking);
        }

        [Test]
        public void ARefusedFirstHoldStopsAndSaysSo()
        {
            Deliver(mode: TableMode.Public);
            _voice.AllowMic = false;
            _controller.HoldToTalk(true);
            Assert.IsFalse(_controller.MicOn);
            Assert.IsFalse(_controller.Talking);
            Assert.AreEqual(VoiceState.NoPermission, _controller.State);
        }

        [Test]
        public void AQuietTableKeepsVoiceAndTheBackgroundLeavesUntilTheAppReturns()
        {
            Deliver(mics: new[] { 1, 2 });
            _controller.Tick(600f);
            Assert.AreEqual(VoiceState.Live, _controller.State, "ten quiet minutes, still in the room");
            _controller.SetBackground(true);
            Assert.IsNull(_voice.Channel, "the app went to the background");
            _controller.SetBackground(false);
            _controller.Tick(2f);
            Assert.AreEqual(VoiceState.Live, _controller.State, "back by itself, no tap needed");
            Assert.AreEqual(2, _voice.Joins);
        }

        [Test]
        public void E25_AFailedChannelNeverBlocksPlayAndATapRetries()
        {
            _tokens.Next = Result<VoiceTicket>.Fail("voice.unavailable");
            _controller.ToggleMic();
            Deliver(mics: new[] { 0, 1 });
            Assert.AreEqual(VoiceState.Failed, _controller.State);
            _tokens.Next = null;
            _controller.ToggleMic();
            Assert.AreEqual(VoiceState.Live, _controller.State);
            Assert.IsTrue(_controller.MicOn, "the retry kept the mic on");

            _voice.Drop();
            Assert.AreEqual(VoiceState.Failed, _controller.State);
            Assert.IsNull(_voice.Channel);
        }

        [Test]
        public void ASuspendedPlayerNeverJoins()
        {
            _tokens.Next = Result<VoiceTicket>.Fail("voice.suspended");
            Deliver(mics: new[] { 1, 2 });
            Assert.AreEqual(VoiceState.Suspended, _controller.State);
            Deliver(mics: new[] { 1, 2, 3 });
            Assert.AreEqual(1, _tokens.Asked);
        }

        [Test]
        public void MutedPlayersAreSilentOnJoinAndWhenTheListChanges()
        {
            _muted.Add("user-1");
            Deliver(mics: new[] { 1, 2 });
            Assert.IsTrue(_voice.Muted["user-1"]);
            Assert.IsFalse(_voice.Muted["user-2"]);
            _muted.Add("user-2");
            _controller.MutesChanged();
            Assert.IsTrue(_voice.Muted["user-2"]);
        }

        [Test]
        public void AMicTheServerForgotIsSentAgain()
        {
            _controller.ToggleMic();
            var sent = _gateway.Sent.FindAll(s => s.Type == MessageTypes.SetMic).Count;
            Deliver();
            _controller.Tick(1f);
            Assert.AreEqual(sent, _gateway.Sent.FindAll(s => s.Type == MessageTypes.SetMic).Count, "waits for the echo");
            _controller.Tick(3f);
            Assert.AreEqual(sent + 1, _gateway.Sent.FindAll(s => s.Type == MessageTypes.SetMic).Count);
            Assert.IsTrue(LastMic());
        }

        [Test]
        public void ARefusedMicrophoneLeavesTheMicOffAndSaysSo()
        {
            _voice.AllowMic = false;
            _controller.ToggleMic();
            Assert.IsFalse(_controller.MicOn);
            Assert.AreEqual(VoiceState.NoPermission, _controller.State);
            Assert.IsFalse(_gateway.Sent.Exists(s => s.Type == MessageTypes.SetMic));
        }

        [Test]
        public void AMicThePhoneWontAskForAgainOffersTheAppsSettings()
        {
            _voice.AllowMic = false;
            _controller.ToggleMic();
            Assert.IsFalse(_controller.MicBlocked, "a plain refusal asks again next time");
            _voice.MicrophoneBlocked = true;
            Assert.IsTrue(_controller.MicBlocked);
            _controller.OpenMicSettings();
            Assert.AreEqual(1, _voice.SettingsOpened);
        }

        [Test]
        public void ATokenNearItsEndIsRenewedAndLeavingTheTableLeavesTheChannel()
        {
            Deliver(mics: new[] { 1, 2 });
            _voice.ExpireSoon();
            Assert.AreEqual(2, _tokens.Asked);
            Assert.AreEqual("token-2", _voice.Token);
            _controller.Dispose();
            Assert.IsNull(_voice.Channel);
        }

        [Test]
        public void AShortDropOfTheOthersKeepsTheChannelOpen()
        {
            Deliver(mics: new[] { 1, 2 });
            Assert.AreEqual(1, _voice.Joins);
            Deliver(mics: new int[0]);
            _controller.Tick(4f);
            Assert.IsNotNull(_voice.Channel, "a socket blip does not hang everyone up (OQ-073)");
            Deliver(mics: new[] { 1, 2 });
            _controller.Tick(4f);
            Assert.AreEqual(1, _voice.Joins, "no reconnect");
            Deliver(mics: new int[0]);
            _controller.Tick(3f);
            _controller.Tick(3f);
            Assert.IsNull(_voice.Channel, "nobody left to talk to: the room closes");
        }

        [Test]
        public void HangingUpLeavesTheChannelAndNothingRejoinsIt()
        {
            Deliver(mics: new[] { 1, 2 });
            Assert.IsNotNull(_voice.Channel);
            _ = _controller.HangUpAsync();
            Assert.IsNull(_voice.Channel, "voice is gone before the table hears the player left (OQ-073)");
            Deliver(mics: new[] { 1, 2 });
            Assert.IsNull(_voice.Channel);
            _controller.Dispose();
        }

        [Test]
        public void TheSpeakingSetFollowsTheProvider()
        {
            Deliver(mics: new[] { 1, 2 });
            _voice.Speak("user-2", true);
            Assert.IsTrue(_controller.IsSpeaking("user-2"));
            _voice.Speak("user-2", false);
            Assert.IsFalse(_controller.IsSpeaking("user-2"));
        }

        [Test]
        public void TheTokenReplyNeedsEveryField()
        {
            var ok = NakamaVoiceTokens.Parse(@"{""ok"":true,""provider"":""livekit"",""url"":""wss://voice.test"",""channel"":""t_X"",""account"":""u1"",""token"":""a.b.c"",""expiresTs"":5}");
            Assert.IsTrue(ok.IsOk);
            Assert.AreEqual("u1", ok.Value.Account);
            Assert.AreEqual("wss://voice.test", ok.Value.Url);
            Assert.AreEqual("voice.suspended", NakamaVoiceTokens.Parse(@"{""ok"":false,""error"":{""code"":""voice.suspended""}}").Error.Code);
            Assert.IsFalse(NakamaVoiceTokens.Parse(@"{""ok"":true,""channel"":""t_X""}").IsOk);
        }

        private sealed class MemoryStore : ISettingsStore
        {
            private readonly Dictionary<string, int> _values = new Dictionary<string, int>();

            public int GetInt(string key, int fallback) => _values.TryGetValue(key, out var v) ? v : fallback;

            public void SetInt(string key, int value) => _values[key] = value;

            public void Save()
            {
            }
        }

        private bool LastMic() => ((SetMic)_gateway.Sent.FindLast(s => s.Type == MessageTypes.SetMic).Payload).Mic;

        private void Deliver(int[]? mics = null, TableMode mode = TableMode.Private, VoiceDefault? voice = null, int[]? connected = null)
        {
            var message = Messages.TableState(_seq++);
            var state = (TableState)message.Payload;
            state.Mode = mode;
            if (voice != null)
            {
                state.Rules = new RulesSelection { GameId = GameId.Thulla, Settings = new Protocol.Settings { VoiceDefault = voice } };
            }

            foreach (var seat in state.Seats)
            {
                seat.Mic = mics != null && Array.IndexOf(mics, (int)seat.SeatSeat) >= 0;
                seat.Connected = connected == null || Array.IndexOf(connected, (int)seat.SeatSeat) >= 0;
            }

            _gateway.Deliver(message);
        }

        private static Awaitable<T> Done<T>(T value)
        {
            var source = new AwaitableCompletionSource<T>();
            source.SetResult(value);
            return source.Awaitable;
        }

        private sealed class ScriptedTokens : IVoiceTokens
        {
            public int Asked { get; private set; }

            public Result<VoiceTicket>? Next { get; set; }

            public Awaitable<Result<VoiceTicket>> TokenAsync(string matchId, CancellationToken cancellation)
            {
                Asked++;
                return Done(Next ?? Result<VoiceTicket>.Ok(new VoiceTicket("wss://voice.test", "t_ABC123", Messages.Me, "token-" + Asked, 0)));
            }
        }

        private sealed class ScriptedVoice : IVoiceService
        {
            public bool Supported { get; set; } = true;

            public bool AllowMic { get; set; } = true;

            public string? Channel { get; private set; }

            public string? Token { get; private set; }

            public bool Published { get; private set; }

            public bool Transmitting { get; private set; }

            public int Joins { get; private set; }

            public Dictionary<string, bool> Muted { get; } = new Dictionary<string, bool>();

            public event Action<string, bool>? Speaking;

            public event Action? Dropped;

            public event Action? TokenExpiring;

            public event Action? MicrophoneFailed;

            public void FailMic() => MicrophoneFailed?.Invoke();

            public Awaitable<bool> AskMicrophoneAsync() => Done(AllowMic);

            public bool MicrophoneBlocked { get; set; }

            public int SettingsOpened { get; private set; }

            public void OpenMicrophoneSettings() => SettingsOpened++;

            public Awaitable<Result<bool>> JoinAsync(VoiceTicket ticket, bool publish, CancellationToken cancellation)
            {
                Joins++;
                Channel = ticket.Channel;
                Token = ticket.Token;
                Published = publish;
                return Done(Result<bool>.Ok(true));
            }

            public Awaitable LeaveAsync()
            {
                Channel = null;
                Transmitting = false;
                var source = new AwaitableCompletionSource();
                source.SetResult();
                return source.Awaitable;
            }

            public void RenewToken(string token) => Token = token;

            public void SetTransmit(bool on) => Transmitting = on;

            public void SetPeerMuted(string account, bool muted) => Muted[account] = muted;

            public Dictionary<string, float> PeerVolumes { get; } = new Dictionary<string, float>();

            public float OutputVolume { get; private set; } = 1f;

            public bool Listening { get; private set; } = true;

            public void SetPeerVolume(string account, float volume) => PeerVolumes[account] = volume;

            public void SetOutputVolume(float volume) => OutputVolume = volume;

            public void SetListening(bool on) => Listening = on;

            public void Speak(string account, bool speaking) => Speaking?.Invoke(account, speaking);

            public void Drop()
            {
                Channel = null;
                Dropped?.Invoke();
            }

            public void ExpireSoon() => TokenExpiring?.Invoke();
        }
    }
}

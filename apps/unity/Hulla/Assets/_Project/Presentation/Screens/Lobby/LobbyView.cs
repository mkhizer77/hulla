using System;
using System.Collections.Generic;
using Hulla.Application.Services;
using Hulla.Application.Social;
using Hulla.Application.Table;
using Hulla.Application.Voice;
using UnityEngine;
using Hulla.Presentation.Text;
using Hulla.Presentation.Theme;
using Hulla.Presentation.Voice;
using UnityEngine.UIElements;

namespace Hulla.Presentation.Screens.Lobby
{
    /// <summary>
    /// The private room before a round (docs/design/basant-lobby.md): Leave and the rulebook, the room
    /// code with Share and copy, the seats on the rug, the rules line, the chat strip with the mic and
    /// chat, and one yellow button: READY, or START for a ready host. Drawn on a 1080 x 1936 stage.
    /// </summary>
    public sealed class LobbyView : IDisposable
    {
        public const float StageHeight = 1936f;

        /// <summary>The seat count the rug shows while the server has not sent the table yet.</summary>
        public const int DefaultSeats = 6;

        /// <summary>The seat's box on the stage; the art is 200 wide inside it.</summary>
        public const float SeatSize = 200f;

        private readonly TableClient _client;
        private readonly Label _code;
        private readonly Label _codeLabel;
        private readonly VisualElement _seats;
        private readonly List<LobbySeat> _slots = new List<LobbySeat>();
        private readonly Button _ready;
        private readonly Label _readyLabel;
        private readonly Button _start;
        private readonly Label _startLabel;
        private readonly Label _status;
        private readonly Label _countdown;
        private readonly Func<long> _nowMs;
        private long _shownSeconds = -1;
        private readonly Button _shareButton;
        private readonly Func<string, Awaitable<Domain.Result<bool>>>? _sendText;
        private readonly VisualElement _chatSheet;
        private readonly VisualElement _chatLog;
        private readonly Label _chatLast;
        private readonly TextField _chatInput;
        private readonly Label _chatStatus;
        private readonly bool _canShare;
        private readonly Label _rules;
        private readonly Label _rulesChanged;
        private readonly Button _editRules;
        private readonly Func<string>? _rulesSummary;
        private readonly Action? _openEditor;
        private readonly VisualElement _root;
        private readonly Button _copyButton;
        private readonly Button _mic;
        private readonly Label _voicePill;
        private readonly Button _speaker;
        private readonly VisualElement _micIcon;
        private readonly Button _watchers;
        private readonly Label _watchersCount;
        private readonly HashSet<string> _seen = new HashSet<string>();
        private bool _firstRefresh = true;
        private Func<Awaitable<IReadOnlyList<FriendEntry>>>? _friends;
        private Func<string, Awaitable<string?>>? _invite;

        /// <param name="share">Shares the room code; returns false when it was copied instead of shared.</param>
        /// <param name="toggleMic">Voice in the lobby; null hides the mic.</param>
        public LobbyView(VisualElement root, TableClient client, Func<long> nowMs, Action leave, Func<string, bool>? share = null, Func<string, Awaitable<Domain.Result<bool>>>? sendText = null, Func<string>? rulesSummary = null, Action? editRules = null, Action? openRulebook = null, Action? toggleMic = null)
        {
            _client = client;
            _sendText = sendText;
            _rulesSummary = rulesSummary;
            _openEditor = editRules;
            _root = root;
            BuildGameRow(root.Q<VisualElement>("stage"));
            Stage.Fit(root.Q<VisualElement>("stage-holder"), root.Q<VisualElement>("stage"), Stage.Width, StageHeight, root.Q<VisualElement>("leave"), root.Q<VisualElement>("title"), root.Q<VisualElement>("rulebook"));
            root.Q<Label>("title").text = UiText.PrivateTable;
            var rulebook = root.Q<Button>("rulebook");
            rulebook.text = "";
            rulebook.tooltip = Strings.Text("rulebook.title");
            // The book is the rulebook for everyone; the host changes the rules with the pencil by the rules line.
            rulebook.clicked += () =>
            {
                if (openRulebook == null)
                {
                    _openEditor?.Invoke();
                    return;
                }

                openRulebook();
            };
            rulebook.style.display = openRulebook == null && editRules == null ? DisplayStyle.None : DisplayStyle.Flex;
            _rules = root.Q<Label>("rules");
            _rulesChanged = root.Q<Label>("rules-changed");
            // The note card shows only while it has something to say (audit 1 Dec: an empty card sat on the code).
            _rulesChanged.style.display = DisplayStyle.None;
            _editRules = root.Q<Button>("edit-rules");
            _editRules.text = "";
            _editRules.tooltip = UiText.EditRules;
            _editRules.clicked += () => _openEditor?.Invoke();
            BuildLower(root.Q<VisualElement>("stage"));

            _chatSheet = root.Q<VisualElement>("chat-sheet");
            _chatSheet.style.display = DisplayStyle.None;
            _chatLog = root.Q<VisualElement>("chat-log");
            _chatLast = root.Q<Label>("chat-last");
            _chatInput = root.Q<TextField>("chat-input");
            _chatInput.maxLength = ITableChat.MaxLength;
            _chatStatus = root.Q<Label>("chat-status");
            var send = root.Q<Button>("chat-send");
            // A tap on Send leaves the field focused: the keyboard stays and the sheet stays above it (owner, 2 Dec).
            send.focusable = false;
            send.AddToClassList(Navigation.KeyboardAvoidance.KeepsKeyboard);
            send.text = UiText.Send;
            send.clicked += SendTyped;
            var chatOpen = root.Q<Button>("chat-open");
            chatOpen.text = "";
            chatOpen.tooltip = UiText.Chat;
            chatOpen.clicked += OpenChat;
            _chatLast.pickingMode = PickingMode.Position;
            _chatLast.RegisterCallback<ClickEvent>(_ => OpenChat());
            _chatLast.text = UiText.ChatPlaceholder;
            _chatLast.AddToClassList("lobby__strip-text--empty");
            root.Q<VisualElement>("chat").style.display = sendText == null ? DisplayStyle.None : DisplayStyle.Flex;
            _voicePill = root.Q<Label>("voice-pill");
            _voicePill.style.display = DisplayStyle.None;
            _speaker = root.Q<Button>("voice-speaker");
            _speaker.style.display = DisplayStyle.None;
            _mic = root.Q<Button>("mic");
            _mic.text = "";
            _micIcon = root.Q<VisualElement>("mic-icon");
            _toggleMic = toggleMic;
            _mic.clicked += () => _toggleMic?.Invoke();
            // The mic always sits in the chat bar (design: Lobby); without voice it is shown off and inert.
            _mic.SetEnabled(toggleMic != null);
            SetMic(false);

            _shareButton = root.Q<Button>("share");
            _shareButton.text = "";
            root.Q<Label>("share-label").text = UiText.Share;
            _shareButton.clicked += () =>
            {
                var code = _client.Model.Code.Length > 0 ? _client.Model.Code : _client.Ticket.Code;
                if (share != null && !share(code))
                {
                    ShowCopied();
                }
            };
            _canShare = share != null;
            _copyButton = root.Q<Button>("copy");
            _copyButton.text = "";
            _copyButton.tooltip = UiText.Copy;
            _copyButton.clicked += () =>
            {
                GUIUtility.systemCopyBuffer = _client.Model.Code.Length > 0 ? _client.Model.Code : _client.Ticket.Code;
                ShowCopied();
            };
            _nowMs = nowMs;
            _countdown = root.Q<Label>("countdown");
            _countdown.style.display = DisplayStyle.None;
            _codeLabel = root.Q<Label>("code-label");
            _codeLabel.text = UiText.RoomCode;
            _code = root.Q<Label>("code");
            _seats = root.Q<VisualElement>("seats");
            _watchers = root.Q<Button>("watchers");
            _watchersCount = root.Q<Label>("watchers-count");
            _watchers.text = "";
            _watchers.tooltip = UiText.WatchersButton;
            _watchers.clicked += () => Hulla.Presentation.TableKit.WatchersSheet.Open(_root, _client, id => IsMuted?.Invoke(id) == true, SetMuted == null ? null : (id, muted) => SetMuted(id, muted));
            _ready = root.Q<Button>("ready");
            _ready.text = "";
            _readyLabel = root.Q<Label>("ready-label");
            _start = root.Q<Button>("start");
            _start.text = "";
            _startLabel = root.Q<Label>("start-label");
            _status = root.Q<Label>("status");
            var leaveButton = root.Q<Button>("leave");
            leaveButton.text = "";
            root.Q<Label>("leave-label").text = UiText.Leave;
            leaveButton.clicked += () =>
            {
                // A host leaving people behind is asked first and told the room stays (UI audit, 9 Dec).
                var model = _client.Model;
                var others = 0;
                foreach (var seat in model.Seats)
                {
                    if (seat.Occupied && !seat.Bot && seat.Seat != model.MySeat)
                    {
                        others++;
                    }
                }

                if (model.IsHost && others > 0)
                {
                    Navigation.Sheet.Confirm(_root, UiText.LeaveRoomTitle, UiText.LeaveRoomBody, UiText.Stay, UiText.Leave, leave);
                    return;
                }

                leave();
            };
            _ready.clicked += ToggleReady;
            _start.clicked += () =>
            {
                // The server deals once every seat is ready, the host's included: Start readies the host too.
                if (!MeReady())
                {
                    _client.SetReady(true);
                }

                _client.StartRound();
            };
            _client.Model.Changed += Refresh;
            Refresh();
        }

        public void Dispose()
        {
            _client.Model.Changed -= Refresh;
            _client.Model.Chat -= OnChatLine;
            if (_voice != null)
            {
                _voice.Changed -= ShowVoice;
                _micControl?.Dispose();
                _voice.SetTalking(false);
            }
        }

        private IChatCatalog? _catalog;

        /// <summary>Phrases and emotes for the chat sheet's tabs; their lines join the log (design: Chat).</summary>
        public void UseChat(IChatCatalog catalog)
        {
            _catalog = catalog;
            _client.Model.Chat += OnChatLine;
        }

        private void OnChatLine(ChatLine line)
        {
            var model = _client.Model;
            if (line.Seat >= model.Seats.Count)
            {
                return;
            }

            var seat = model.Seats[(int)line.Seat];
            if (IsMuted?.Invoke(seat.PlayerId) == true)
            {
                return;
            }

            var emote = line.PhraseId == null && !string.IsNullOrEmpty(line.EmoteId) ? line.EmoteId : null;
            var text = line.PhraseId != null ? _catalog?.TextFor(line.PhraseId) ?? line.PhraseId : UiText.EmoteLabel(line.EmoteId ?? "");
            var slot = SlotOf(line.Seat);
            if (emote != null)
            {
                slot?.SayEmote(emote);
            }
            else
            {
                slot?.Say(text);
            }

            AddLine(seat.PlayerId, seat.Seat == model.MySeat ? UiText.You : seat.DisplayName ?? "", text, seat.Seat == model.MySeat, emote);
        }

        /// <summary>The host seats a watcher (seat_spectator); null hides the Seat buttons.</summary>
        public Action<string>? SeatSpectator { get; set; }

        /// <summary>Mutes or unmutes a player for this account (chat and voice), from the Watching sheet.</summary>
        public Action<string, bool>? SetMuted { get; set; }

        /// <summary>Which emote packs the player owns (GDD 11.3); null allows only the free pack.</summary>
        public Func<string, bool>? OwnsEmotePack { get; set; }

        /// <summary>Muted players' lines are not shown (GDD 11.6).</summary>
        public Func<string?, bool>? IsMuted { get; set; }

        private Action? _toggleMic;
        private VoiceController? _voice;
        private MicControl? _micControl;

        /// <summary>
        /// Voice in the lobby, as at the table (docs/design/voice-ux.md): the mic in the chat bar, the voice
        /// line and the speaker chip under the room code, and a ring round whoever is talking.
        /// </summary>
        public void UseVoice(VoiceController voice)
        {
            _voice = voice;
            _toggleMic = null;
            _micControl = new MicControl(_mic, voice, ShowVoice, "lobby__mic-tip");
            _speaker.clicked += voice.ToggleSpeaker;
            voice.Changed += ShowVoice;
            ShowVoice();
        }

        /// <summary>The voice line's text; empty when it is hidden. Read by tests.</summary>
        public string VoiceNote => _voiceNote;

        private string _voiceNote = "";

        private void ShowVoice()
        {
            var voice = _voice;
            if (voice == null || _micControl == null)
            {
                return;
            }

            var state = voice.State;
            var hidden = state == VoiceState.Hidden;
            _mic.SetEnabled(!hidden && voice.CanSpeak);
            var sending = voice.MicOn && state != VoiceState.Failed && (!_micControl.HoldMode || voice.Talking);
            SetMic(sending);
            _mic.EnableInClassList("lobby__mic--held", voice.Talking);
            _mic.tooltip = _micControl.Label();
            var note = MicControl.Line(voice, _micControl.Render());
            // Said once in the top notice, like every short note (owner, 2 Dec), not in a pill of its own.
            _voicePill.style.display = DisplayStyle.None;
            if (note != _voiceNote)
            {
                _voiceNote = note;
                Hulla.Presentation.Navigation.Toasts.Show(note);
            }
            // No floating speaker button: a green ring on the mic says the voice room is live (playtest, 1 Dec).
            _speaker.style.display = DisplayStyle.None;
            _mic.EnableInClassList("lobby__mic--live", state == VoiceState.Live && voice.SpeakerOn);
            ShowSpeaking();
        }

        private void ShowSpeaking()
        {
            var model = _client.Model;
            for (var i = 0; i < _slots.Count; i++)
            {
                var seat = SeatAt(i, model);
                var id = seat < model.Seats.Count ? model.Seats[(int)seat].PlayerId : null;
                _slots[i].SetSpeaking(_voice != null && _voice.State != VoiceState.Hidden && _voice.IsSpeaking(id));
            }
        }

        /// <summary>The mic icon follows the voice state.</summary>
        public void SetMic(bool on)
        {
            _micIcon.EnableInClassList("lobby__icon--mic", on);
            _micIcon.EnableInClassList("lobby__icon--mic-off", !on);
        }

        /// <summary>The copy button shows a tick for two seconds.</summary>
        private void ShowCopied()
        {
            _copyButton.EnableInClassList("lobby__copy--done", true);
            _copyButton.schedule.Execute(() => _copyButton.EnableInClassList("lobby__copy--done", false)).StartingIn(2000);
        }

        /// <summary>A free-text line on the table channel: the latest on the strip, the last five in the sheet.</summary>
        public void ShowText(TextLine line)
        {
            if (IsMuted?.Invoke(line.SenderId) == true)
            {
                return;
            }

            var name = line.SenderName;
            foreach (var seat in _client.Model.Seats)
            {
                if (seat.PlayerId == line.SenderId)
                {
                    name = seat.Seat == _client.Model.MySeat ? UiText.You : seat.DisplayName ?? name;
                }
            }

            AddLine(line.SenderId, name, line.Text, line.SenderId == _client.Model.UserId);
        }

        /// <summary>The slot that shows table seat <paramref name="seat"/>, or null while it is off the rug.</summary>
        private LobbySeat? SlotOf(long seat)
        {
            for (var i = 0; i < _slots.Count; i++)
            {
                if (_slots[i].style.display != DisplayStyle.None && SeatAt(i, _client.Model) == seat)
                {
                    return _slots[i];
                }
            }

            return null;
        }

        private void AddLine(string? senderId, string name, string text, bool mine, string? emote = null)
        {
            // An emote shows as its sticker after the name, never as its name in words (playtest, 30 Nov).
            _chatLast.text = emote != null ? name + ":" : name + ": " + text;
            _chatSticker ??= NewChatSticker();
            Theme.EmoteArt.Apply(_chatSticker, emote);
            _chatSticker.style.display = emote != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (emote != null)
            {
                var size = _chatLast.MeasureTextSize(_chatLast.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined);
                _chatSticker.style.left = _chatLast.layout.x + size.x + 12f;
            }
            _chatLast.RemoveFromClassList("lobby__strip-text--empty");
            _lines.Add((senderId, name, text, mine, emote));
            while (_lines.Count > 30)
            {
                _lines.RemoveAt(0);
            }

            if (_sheetLog != null)
            {
                _sheetLog.Q(className: "chat-sheet__empty")?.RemoveFromHierarchy();
                _sheetLog.Add(ChatBubble(name, text, mine, AvatarOf(senderId), emote));
                _sheetLog.schedule.Execute(() => _sheetLog.scrollOffset = new Vector2(0, float.MaxValue)).StartingIn(30);
            }
        }

        /// <summary>The face a sender shows at this table, if they are seated.</summary>
        private string? AvatarOf(string? playerId)
        {
            foreach (var seat in _client.Model.Seats)
            {
                if (playerId != null && seat.PlayerId == playerId)
                {
                    return seat.Avatar;
                }
            }

            return null;
        }

        private VisualElement? _chatSticker;

        private VisualElement NewChatSticker()
        {
            var sticker = new VisualElement { pickingMode = PickingMode.Ignore };
            sticker.AddToClassList("lobby__strip-sticker");
            var strip = _chatLast.parent;
            strip.Insert(strip.IndexOf(_chatLast) + 1, sticker);
            return sticker;
        }

        private readonly List<(string? Id, string Name, string Text, bool Mine, string? Emote)> _lines = new List<(string?, string, string, bool, string?)>();
        private ScrollView? _sheetLog;
        private TextField? _sheetInput;
        private Label? _sheetStatus;

        /// <summary>
        /// The chat sheet (design: Chat, lobby form): the lines as bubbles, mine on the right, the field
        /// and the send arrow; Return sends, a tap on the dim closes it.
        /// </summary>
        private void OpenChat()
        {
            if (_sendText == null)
            {
                return;
            }

            var panel = Navigation.Sheet.Open(_root, null, () =>
            {
                _sheetLog = null;
                _sheetInput = null;
                _sheetStatus = null;
            });
            panel.AddToClassList("chat-sheet");
            // Chat, Phrases and Emotes, as at the table (design: Chat).
            var tabs = new VisualElement();
            tabs.AddToClassList("segment");
            tabs.AddToClassList("chat-sheet__tabs");
            panel.Add(tabs);
            var picks = new ScrollView { verticalScrollerVisibility = ScrollerVisibility.Hidden, horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            picks.AddToClassList("chat-sheet__picks");
            var chipsBox = new VisualElement();
            chipsBox.AddToClassList("chips");
            picks.Add(chipsBox);
            // The list fades into the sheet at its bottom edge instead of cutting a row in half; the chips keep
            // room under their last row so it scrolls clear of the fade.
            var fade = new VisualElement { pickingMode = PickingMode.Ignore };
            fade.AddToClassList("chat-sheet__fade");
            picks.hierarchy.Add(fade);
            _sheetLog = new ScrollView { verticalScrollerVisibility = ScrollerVisibility.Hidden, horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            _sheetLog.AddToClassList("chat-sheet__log");
            if (_lines.Count == 0)
            {
                _sheetLog.Add(Navigation.Sheet.Line(UiText.ChatPlaceholder, "chat-sheet__empty"));
            }

            foreach (var (id, name, text, mine, emote) in _lines)
            {
                _sheetLog.Add(ChatBubble(name, text, mine, AvatarOf(id), emote));
            }

            panel.Add(_sheetLog);
            panel.Add(picks);
            var compose = new VisualElement();
            compose.AddToClassList("chat-sheet__compose");
            _sheetInput = new TextField { maxLength = ITableChat.MaxLength };
            _sheetInput.AddToClassList("chat-sheet__input");
            _sheetInput.textEdition.placeholder = UiText.ChatPlaceholder;
            _sheetInput.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.KeypadEnter || evt.character == '\n')
                {
                    SendFromSheet();
                    evt.StopPropagation();
                }
            }, TrickleDown.TrickleDown);
            compose.Add(_sheetInput);
            var send = new Button(SendFromSheet) { text = "", tooltip = UiText.Send, focusable = false };
            send.AddToClassList(Navigation.KeyboardAvoidance.KeepsKeyboard);
            send.AddToClassList("chat-sheet__send");
            var arrow = new VisualElement { pickingMode = PickingMode.Ignore };
            arrow.AddToClassList("chat-sheet__send-icon");
            send.Add(arrow);
            compose.Add(send);
            panel.Add(compose);
            _sheetStatus = new Label();
            _sheetStatus.AddToClassList("chat-sheet__status");
            panel.Add(_sheetStatus);
            var log = _sheetLog;
            var status = _sheetStatus;
            // The keyboard is for typing only (owner, 2 Dec): the Chat tab opened by hand brings it up, the
            // phrase and emote tabs put it away, and going back to the log after sending one leaves it down.
            void Show(string tab, bool type = false)
            {
                if (tab != "chat" || !type)
                {
                    Navigation.KeyboardAvoidance.Dismiss(_sheetInput);
                }
                else
                {
                    _sheetInput?.schedule.Execute(() => _sheetInput?.Focus()).StartingIn(50);
                }

                foreach (var item in tabs.Children())
                {
                    item.EnableInClassList("segment__item--on", item.name == "lobby-chat-" + tab);
                }

                var chat = tab == "chat";
                log.style.display = chat ? DisplayStyle.Flex : DisplayStyle.None;
                compose.style.display = chat ? DisplayStyle.Flex : DisplayStyle.None;
                status.style.display = chat ? DisplayStyle.Flex : DisplayStyle.None;
                picks.style.display = chat ? DisplayStyle.None : DisplayStyle.Flex;
                chipsBox.Clear();
                if (tab == "phrases" && _catalog != null)
                {
                    foreach (var phrase in ChatPhrase.For(_catalog.Phrases, _client.Model.IsRung ? ChatPhrase.Rung : ChatPhrase.Thulla))
                    {
                        var id = phrase.Id;
                        var chip = new Button(() => { _client.SendQuickChat(id); Show("chat"); }) { text = phrase.Text, tooltip = phrase.Translation };
                        chip.AddToClassList("chip");
                        chipsBox.Add(chip);
                    }
                }
                else if (tab == "emotes" && _catalog != null)
                {
                    foreach (var emote in _catalog.Emotes)
                    {
                        var id = emote;
                        var pack = _catalog.EmotePack(id) ?? EmoteArt.FreePack;
                        var owned = OwnsEmotePack?.Invoke(pack) ?? pack == EmoteArt.FreePack;
                        chipsBox.Add(EmoteArt.Tile(id, UiText.EmoteLabel(id), !owned, () =>
                        {
                            if (owned)
                            {
                                _client.SendEmote(id);
                                Show("chat");
                            }
                            else
                            {
                                EmoteArt.ShowLockNote(chipsBox, Strings.Format(UiText.EmotePackLocked, ItemText.Name(pack)));
                            }
                        }));
                    }
                }
            }

            foreach (var (tabName, label) in new[] { ("chat", UiText.Chat), ("phrases", UiText.Phrases), ("emotes", UiText.Emotes) })
            {
                var tab = tabName;
                var item = new Button(() => Show(tab, type: true)) { name = "lobby-chat-" + tab, text = label };
                item.AddToClassList("segment__item");
                item.style.display = tab == "chat" || _catalog != null ? DisplayStyle.Flex : DisplayStyle.None;
                tabs.Add(item);
            }

            Show("chat", type: true);
            _sheetLog.schedule.Execute(() => _sheetLog!.scrollOffset = new Vector2(0, float.MaxValue)).StartingIn(30);
        }

        /// <summary>One chat line as a bubble; an emote line shows its sticker instead of words (GDD 11.3).</summary>
        public static VisualElement ChatBubble(string name, string text, bool mine, string? avatar = null, string? emote = null)
        {
            var row = new VisualElement();
            row.AddToClassList("chat-bubble__row");
            row.EnableInClassList("chat-bubble__row--mine", mine);
            if (!mine)
            {
                var who = new Label(name);
                who.AddToClassList("chat-bubble__name");
                row.Add(who);
            }

            var bubble = new Label(emote != null ? "" : text) { tooltip = text };
            bubble.AddToClassList("chat-bubble");
            bubble.EnableInClassList("chat-bubble--mine", mine);
            if (emote != null)
            {
                EmoteArt.Apply(bubble, emote);
                bubble.AddToClassList("chat-bubble--emote");
            }
            if (mine)
            {
                row.Add(bubble);
                return row;
            }

            // Someone else's line: their face beside the bubble (design: Chat).
            var line = new VisualElement();
            line.AddToClassList("chat-bubble__line");
            var face = new VisualElement { pickingMode = PickingMode.Ignore };
            face.AddToClassList("seat__avatar");
            face.AddToClassList("chat-bubble__face");
            var initial = new Label { pickingMode = PickingMode.Ignore };
            initial.AddToClassList("seat__initial");
            face.Add(initial);
            Hulla.Presentation.TableKit.AvatarArt.Apply(face, initial, avatar, name);
            line.Add(face);
            line.Add(bubble);
            row.Add(line);
            return row;
        }

        private async void SendFromSheet()
        {
            var input = _sheetInput;
            if (_sendText == null || input == null || string.IsNullOrWhiteSpace(input.value))
            {
                return;
            }

            var text = input.value;
            input.value = "";
            // Still typing: the field keeps the keyboard, and the sheet stays above it.
            input.Focus();
            var sent = await _sendText(text);
            if (!sent.IsOk && _sheetStatus != null)
            {
                _sheetStatus.text = UiText.ChatProblem(sent.Error.Code);
                input.value = text;
            }
        }

        private async void SendTyped()
        {
            var text = _chatInput.value;
            if (_sendText == null || string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            _chatStatus.text = "";
            _chatInput.Focus();
            var sent = await _sendText(text);
            if (sent.IsOk)
            {
                _chatInput.value = "";
                return;
            }

            _chatStatus.text = UiText.ChatProblem(sent.Error.Code);
        }

        /// <summary>Per frame: the auto-start countdown of a public table, redrawn when the second changes.</summary>
        public void Tick()
        {
            if (_micControl is { Stale: true })
            {
                ShowVoice();
            }

            var startsAt = _client.Model.AutoStartAtTs;
            if (startsAt == null)
            {
                if (_shownSeconds != -1)
                {
                    _shownSeconds = -1;
                    _countdown.text = "";
                }

                _countdown.style.display = DisplayStyle.None;
                return;
            }

            _countdown.style.display = DisplayStyle.Flex;
            var seconds = Math.Max(0, (startsAt.Value - _nowMs() + 999) / 1000);
            if (seconds != _shownSeconds)
            {
                _shownSeconds = seconds;
                _countdown.text = Strings.Format(UiText.StartsIn, seconds);
            }
        }

        private bool MeReady()
        {
            var model = _client.Model;
            return model.MySeat != null && model.MySeat < model.Seats.Count && model.Seats[(int)model.MySeat].Ready;
        }

        private void ToggleReady() => _client.SetReady(!MeReady());

        private readonly VisualElement _games = new VisualElement { name = "games" };
        private readonly Button _switchGame = new Button { name = "switch-game" };
        private readonly Button _addBot = new Button { name = "add-bot" };
        private readonly Button _swap = new Button { name = "swap-partners" };
        private int _swaps;

        public bool ShowsSwapPartners => _swap.style.display == DisplayStyle.Flex;

        /// <summary>
        /// The host's next partner: swapping the seats beside and across in turn walks through all three
        /// possible partners, so a few taps reach any pairing.
        /// </summary>
        public void SwapPartners()
        {
            var model = _client.Model;
            if (model.MySeat is not long mine || model.Seats.Count != 4)
            {
                return;
            }

            var first = _swaps % 2 == 0 ? 1 : 2;
            _swaps++;
            _client.SwapSeats((mine + first) % 4, (mine + first + 1) % 4);
        }

        private VisualElement? _stage;
        private string _noteShown = "";

        /// <summary>How long a note such as "Khizer switched the room to Rung" stays up.</summary>
        public const int NoteMs = 4000;
        private Navigation.SegmentBar? _gamePick;
        private bool? _pickShowsRung;

        /// <summary>Whether the host's game switch (Thulla | Rung in the title's place) shows; read by tests.</summary>
        public bool ShowsSwitchGame => _gamePick != null && _gamePick.style.display == DisplayStyle.Flex;

        public bool ShowsAddBot => _addBot.style.display == DisplayStyle.Flex;

        public string SwitchGameText => _switchGame.text;

        /// <summary>
        /// The host's row under the rules: move the room to the other game, and fill an empty seat
        /// with a bot. The room, its code, the chat and the voice stay as they are (Rung design 8).
        /// </summary>
        private void BuildGameRow(VisualElement? stage)
        {
            _stage = stage;
            _games.style.position = Position.Relative;
            // The host's tools sit in the lower block, under the rules card (redesign, 1 Dec).
            _games.AddToClassList("lobby__tools");
            _games.style.flexDirection = FlexDirection.Row;
            _games.style.justifyContent = Justify.Center;
            _games.style.alignItems = Align.Center;
            _swap.text = UiText.SwapPartners;
            _swap.clicked += SwapPartners;
            foreach (var chip in new[] { _switchGame, _swap, _addBot })
            {
                // Full-size secondary buttons (audit 1 Dec: the small chips were hard to hit and to read).
                chip.AddToClassList("lobby__game-chip");
                chip.style.flexShrink = 0;
                chip.style.display = DisplayStyle.None;
                _games.Add(chip);
            }

            _switchGame.clicked += () => _client.SwitchGame();
            _addBot.text = UiText.AddBot;
            _addBot.clicked += () => _client.AddBot();
            ToolIcon(_addBot, Theme.ChunkyIconKind.Robot);
            ToolIcon(_swap, Theme.ChunkyIconKind.Swap);
        }

        private static void ToolIcon(Button button, Theme.ChunkyIconKind kind)
        {
            var icon = new Theme.ChunkyIcon(kind);
            icon.AddToClassList("lobby__tool-icon");
            button.Add(icon);
        }

        private readonly VisualElement _rulesCard = new VisualElement { name = "rules-card" };
        private readonly Label _rulesTitle = new Label { name = "rules-title" };
        // One line that scrolls sideways, never a second row: the card keeps one height whatever the rules say.
        private readonly ScrollView _rulesChips = new ScrollView(ScrollViewMode.Horizontal)
        {
            name = "rules-chips",
            horizontalScrollerVisibility = ScrollerVisibility.Hidden,
            verticalScrollerVisibility = ScrollerVisibility.Hidden,
        };
        private string _chipsShown = "";

        /// <summary>The rules card's contents from the room's settings; null shows the summary line.</summary>
        public Func<LobbyRules?>? Rules { get; set; }

        /// <summary>
        /// The block under the rug (redesign, 1 Dec): one cream card with the room's rules as chips and the
        /// host's pencil inside it, then the host's tools.
        /// </summary>
        private void BuildLower(VisualElement? stage)
        {
            var lower = new VisualElement { name = "lobby-lower", pickingMode = PickingMode.Ignore };
            lower.AddToClassList("lobby__lower");
            _rulesCard.AddToClassList("lobby__rules-card");
            _rulesTitle.AddToClassList("lobby__rules-title");
            _rulesCard.Add(_rulesTitle);
            _rules.RemoveFromClassList("lobby__rules");
            _rules.AddToClassList("lobby__rules-line");
            _rulesCard.Add(_rules);
            _rulesChips.AddToClassList("lobby__rules-chips");
            _rulesCard.Add(_rulesChips);
            _editRules.RemoveFromClassList("lobby__round");
            _editRules.AddToClassList("lobby__rules-edit");
            _rulesCard.Add(_editRules);
            lower.Add(_rulesCard);
            lower.Add(_games);
            if (stage == null)
            {
                return;
            }

            // Everything under the rug in one column (phone check, 2 Dec): the rules card, the host's tools,
            // a gap that takes the spare height, then chat, Ready or Start and the hint. Each keeps its own
            // height and the column pushes the next one down, so nothing can sit on top of another.
            var dock = new VisualElement { name = "lobby-dock", pickingMode = PickingMode.Ignore };
            dock.AddToClassList("lobby__dock");
            dock.Add(lower);
            var gap = new VisualElement { name = "lobby-dock-gap", pickingMode = PickingMode.Ignore };
            gap.AddToClassList("lobby__dock-gap");
            dock.Add(gap);
            foreach (var name in new[] { "chat", "ready", "start", "status" })
            {
                if (stage.Q<VisualElement>(name) is { } part)
                {
                    dock.Add(part);
                }
            }

            stage.Add(dock);
            dock.RegisterCallback<GeometryChangedEvent>(_ => FitDock(dock));
        }

        /// <summary>
        /// The last guard: if a long translation or a big text size makes the column taller than the room
        /// under the rug, the whole column shrinks to fit rather than run past the screen's foot.
        /// </summary>
        private static void FitDock(VisualElement dock)
        {
            var need = 0f;
            foreach (var child in dock.Children())
            {
                if (child.resolvedStyle.display == DisplayStyle.None || child.ClassListContains("lobby__dock-gap"))
                {
                    continue;
                }

                need += child.layout.height + child.resolvedStyle.marginTop + child.resolvedStyle.marginBottom;
            }

            var room = dock.layout.height;
            var scale = need > room && need > 0f && room > 0f ? room / need : 1f;
            if (Math.Abs(dock.resolvedStyle.scale.value.x - scale) > 0.001f)
            {
                dock.style.transformOrigin = new TransformOrigin(Length.Percent(50), 0);
                dock.style.scale = new Scale(new UnityEngine.Vector2(scale, scale));
            }
        }

        /// <summary>The lower column's scale: 1 unless it had to shrink to fit. Read by tests.</summary>
        public float DockScale => _root.Q<VisualElement>("lobby-dock")?.resolvedStyle.scale.value.x ?? 1f;

        private void RefreshRulesCard()
        {
            var rules = Rules?.Invoke();
            _rulesTitle.text = rules?.Title ?? UiText.RoomRules;
            _rules.text = rules == null ? _rulesSummary?.Invoke() ?? "" : rules.Line ?? "";
            _rules.style.display = _rules.text.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
            var key = "";
            if (rules != null)
            {
                foreach (var chip in rules.Chips)
                {
                    key += chip.Icon + ":" + chip.Text + "|";
                }
            }

            if (key != _chipsShown)
            {
                _chipsShown = key;
                _rulesChips.Clear();
                foreach (var chip in rules?.Chips ?? Array.Empty<RuleChip>())
                {
                    var pill = new VisualElement { pickingMode = PickingMode.Ignore };
                    pill.AddToClassList("lobby__rule-chip");
                    var icon = new Theme.ChunkyIcon(chip.Icon);
                    icon.AddToClassList("lobby__rule-icon");
                    pill.Add(icon);
                    var words = new Label(chip.Text) { pickingMode = PickingMode.Ignore };
                    words.AddToClassList("lobby__rule-text");
                    pill.Add(words);
                    _rulesChips.Add(pill);
                }
            }

            _rulesChips.style.display = _rulesChips.childCount == 0 ? DisplayStyle.None : DisplayStyle.Flex;
            // A rule set with its one line (Rung) is centred, the way a title card reads.
            _rulesCard.EnableInClassList("lobby__rules-card--set", rules?.Line != null);
            _rulesCard.style.display = _rules.text.Length == 0 && _rulesChips.childCount == 0 && rules == null ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private void RefreshGameRow(TableModel model, int seated)
        {
            var host = model.IsHost && model.IsPrivate && !model.Spectating;
            var other = model.IsRung ? UiText.GameThulla : UiText.GameRung;
            // The switch is a Thulla | Rung control where the room's title sits, the game in play lit
            // (playtest, 1 Dec: a small "Switch to Rung" chip was easy to miss and hard to read).
            _switchGame.style.display = DisplayStyle.None;
            _switchGame.text = Strings.Format(UiText.SwitchGameTo, other);
            ShowGamePick(host && RungOffered, model.IsRung);
            var bots = 0;
            foreach (var seat in model.Seats)
            {
                if (seat.Bot)
                {
                    bots++;
                }
            }

            // Either game: the host fills an empty seat with a bot, up to the server's three.
            _addBot.style.display = host && seated < model.Seats.Count && bots < MaxBots ? DisplayStyle.Flex : DisplayStyle.None;
            _swap.style.display = host && model.IsRung && seated >= 3 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void ShowGamePick(bool show, bool rung)
        {
            var title = _root.Q<Label>("title");
            if (!show)
            {
                if (_gamePick != null)
                {
                    _gamePick.style.display = DisplayStyle.None;
                }

                title.style.visibility = Visibility.Visible;
                return;
            }

            title.style.visibility = Visibility.Hidden;
            if (_gamePick == null || _pickShowsRung != rung)
            {
                _gamePick?.RemoveFromHierarchy();
                _pickShowsRung = rung;
                _gamePick = new Navigation.SegmentBar(new[]
                {
                    new Navigation.SegmentBar.Entry("thulla", UiText.GameThulla, () => Pick(false)),
                    new Navigation.SegmentBar.Entry("rung", UiText.GameRung, () => Pick(true)),
                }, rung ? "rung" : "thulla");
                _gamePick.name = "game-pick";
                _gamePick.AddToClassList("lobby__game-pick");
                MarkGame("thulla", UiText.GameThulla);
                MarkGame("rung", UiText.GameRung);
                (_stage ?? _root).Add(_gamePick);
                // In the title's slot, it rises with the top row on a tall phone like the title does.
                _gamePick.style.translate = title.style.translate;
                if (!_pickFollowsTitle)
                {
                    _pickFollowsTitle = true;
                    title.RegisterCallback<GeometryChangedEvent>(_ => FollowTitle(title));
                    _root.Q<VisualElement>("stage-holder")?.RegisterCallback<GeometryChangedEvent>(_ => FollowTitle(title));
                }
            }

            _gamePick.style.display = DisplayStyle.Flex;
        }

        private bool _pickFollowsTitle;

        /// <summary>Each side of the switch carries its game's kite from Home beside the name, so the two read as
        /// the two games at a glance. The words move into a label of their own; the button keeps its spoken name.</summary>
        private void MarkGame(string game, string name)
        {
            var item = _gamePick?.Q<Button>("segment-" + game);
            if (item == null)
            {
                return;
            }

            item.text = string.Empty;
            item.AddToClassList("lobby__game-side");
            var kite = new VisualElement { pickingMode = PickingMode.Ignore };
            kite.AddToClassList("lobby__game-kite");
            kite.AddToClassList("lobby__game-kite--" + game);
            var label = new Label(name) { pickingMode = PickingMode.Ignore };
            label.AddToClassList("lobby__game-name");
            item.Add(kite);
            item.Add(label);
            Accessibility.Accessible.Set(item, name);
        }

        private void FollowTitle(Label title)
        {
            if (_gamePick != null)
            {
                _gamePick.style.translate = title.style.translate;
            }
        }

        /// <summary>The host taps a game: after one question the room moves to it, unless it is already there.</summary>
        private void Pick(bool rung)
        {
            if (_client.Model.IsRung == rung)
            {
                return;
            }

            var game = rung ? UiText.GameRung : UiText.GameThulla;
            var moved = false;
            var panel = Navigation.Sheet.Confirm(_root, Strings.Format(UiText.SwitchRoomAsk, game), UiText.SwitchRoomLine, UiText.Cancel, Strings.Format(UiText.SwitchRoomTo, game), () =>
            {
                moved = true;
                _client.SwitchGame();
            }, "yes");
            // A cancelled switch puts the segments back on the room's game.
            panel.RegisterCallback<DetachFromPanelEvent>(_ => _root.schedule.Execute(() =>
            {
                if (!moved && _gamePick != null)
                {
                    _gamePick.RemoveFromHierarchy();
                    _gamePick = null;
                    ShowGamePick(true, _client.Model.IsRung);
                }
            }));
        }

        /// <summary>Bots a room may hold (server `match/bots.ts`).</summary>
        private const int MaxBots = 3;

        /// <summary>The `rung` remote flag: the switch to Rung shows only when the server offers it.</summary>
        public bool RungOffered { get; set; }

        /// <summary>An empty seat invites; a taken seat does nothing here (the player sheet is the table's).</summary>
        private void OnSeatTapped(long seat)
        {
            var model = _client.Model;
            if (seat < model.Seats.Count && model.Seats[(int)seat].Occupied)
            {
                var info = model.Seats[(int)seat];
                // The host sends a bot home by tapping its seat, after one question.
                if (info.Bot && model.IsHost && model.IsPrivate)
                {
                    Navigation.Sheet.Confirm(_root, Strings.Format(UiText.RemoveBotAsk, info.DisplayName ?? ""), null, UiText.Cancel, UiText.RemoveBot, () => _client.RemoveBot(seat));
                }
                else if (model.IsHost && model.IsPrivate && seat != model.MySeat && info.PlayerId is string player)
                {
                    // And moves a player to the watchers, who keep the room's voice and chat (playtest, 1 Dec).
                    OfferStandUp(player, info.DisplayName ?? "");
                }

                return;
            }

            if (_friends != null && _invite != null)
            {
                OpenInvites();
            }
            else if (_canShare)
            {
                using var click = NavigationSubmitEvent.GetPooled();
                click.target = _shareButton;
                _shareButton.SendEvent(click);
            }
        }

        private void OfferStandUp(string player, string name)
        {
            var panel = Navigation.Sheet.Open(_root, name);
            panel.Add(Navigation.Sheet.Line(Strings.Format(UiText.MoveToWatchersLine, name)));
            var answers = Navigation.Sheet.Answers(panel);
            answers.Add(Navigation.Sheet.Button(UiText.Cancel, () => Navigation.Sheet.Close(panel)));
            answers.Add(Navigation.Sheet.Button(UiText.MoveToWatchers, () =>
            {
                Navigation.Sheet.Close(panel);
                _client.StandUp(player);
            }, "yes"));
        }

        /// <summary>The seats around the rug, the player's own at the bottom and the rest clockwise from it.</summary>
        private void RefreshSeats(TableModel model, out int seated)
        {
            seated = 0;
            var count = model.Seats.Count > 0 ? model.Seats.Count : DefaultSeats;
            while (_slots.Count < count)
            {
                var slot = new LobbySeat();
                var index = _slots.Count;
                slot.clicked += () => OnSeatTapped(SeatAt(index, _client.Model));
                _slots.Add(slot);
                _seats.Add(slot);
            }

            for (var i = 0; i < _slots.Count; i++)
            {
                var slot = _slots[i];
                slot.style.display = i < count ? DisplayStyle.Flex : DisplayStyle.None;
                if (i >= count)
                {
                    continue;
                }

                var (x, y) = LobbySeat.Centre(i, count);
                // My own seat is tucked against the rug's bottom edge, its plate on the border.
                if (i == 0)
                {
                    y += OwnSeatDrop;
                }

                slot.style.left = x - SeatSize / 2f;
                slot.style.top = y - SeatSize / 2f;
                var seat = SeatAt(i, model);
                var info = seat < model.Seats.Count ? model.Seats[(int)seat] : default;
                // Rung is two pairs (RG1): the seat across is my partner, and each pair wears its colour.
                var pairs = model.IsRung && count == 4;
                slot.SetTeam(pairs ? i % 2 : (int?)null);
                if (!info.Occupied)
                {
                    slot.ShowEmpty();
                    continue;
                }

                seated++;
                slot.Show(info.DisplayName ?? "", info.Seat == model.HostSeat, info.Ready, info.Avatar, seat == model.MySeat, info.Bot, pairs && i == 2 && !model.Spectating, info.PhotoRef);
                if (info.PlayerId != null && _seen.Add(info.PlayerId) && !_firstRefresh)
                {
                    slot.AddToClassList("seat--enter");
                    slot.schedule.Execute(() => slot.RemoveFromClassList("seat--enter")).StartingIn(16);
                }
            }

            _firstRefresh = false;
            ShowSpeaking();
        }

        /// <summary>How much lower than the ring my own seat sits, on the rug's bottom edge.</summary>
        private const float OwnSeatDrop = 20f;

        /// <summary>Slot 0 is the player's own seat (or seat 0 while watching); the rest follow in table order.</summary>
        private static long SeatAt(int slot, TableModel model)
        {
            var count = model.Seats.Count > 0 ? model.Seats.Count : DefaultSeats;
            return (slot + (model.MySeat ?? 0)) % count;
        }

        private void Refresh()
        {
            var model = _client.Model;
            RefreshSeats(model, out var seated);
            // The seats sit on the player's own equipped table (GDD 12.11).
            var mine = model.MySeat is long own && own < model.Seats.Count ? model.Seats[(int)own].TableSurface : null;
            var rug = _root.Q<VisualElement>("rug");
            if (rug != null)
            {
                CosmeticArt.Apply(rug, mine);
            }

            var matchmade = !model.IsPrivate && model.Seats.Count > 0;
            _code.text = matchmade ? UiText.QuickPlayTable : model.Code.Length > 0 ? model.Code : _client.Ticket.Code;
            _codeLabel.style.display = matchmade ? DisplayStyle.None : DisplayStyle.Flex;
            // A Quick Play table has no code to share: its name goes in the title and the code card steps aside.
            _root.Q<Label>("title").text = matchmade ? UiText.QuickPlayTable : model.IsRung ? UiText.RoomRung : model.Seats.Count > 0 ? UiText.RoomThulla : UiText.PrivateTable;
            var card = _root.Q<VisualElement>("code-card");
            if (card != null)
            {
                card.style.visibility = matchmade ? Visibility.Hidden : Visibility.Visible;
            }
            var unready = 0;
            foreach (var seat in model.Seats)
            {
                if (seat.Occupied && !seat.Ready && seat.Seat != model.MySeat)
                {
                    unready++;
                }
            }

            // Rung is four in pairs (RG1); Thulla deals to three or more.
            var need = model.IsRung ? 4 : 3;
            var canStart = seated >= need && unready == 0;
            _start.SetEnabled(canStart);
            // Too few seated: a hint line says what is missing instead of a greyed-out button (audit 1 Dec).
            var tooFew = seated < need;
            _startLabel.text = Upper(seated < need ? (model.IsRung ? UiText.NeedFour : Strings.Format(UiText.SeatedOfThree, seated)) : unready > 0 ? Strings.Format(UiText.WaitingReady, unready) : model.IsRung ? UiText.StartDeal : UiText.Start);
            RefreshGameRow(model, seated);
            _startLabel.EnableInClassList("lobby__play-label--small", !canStart);
            RefreshRulesCard();
            // The eye opens the Watching sheet: when someone watches, and always for the host of a private room.
            var watching = model.Spectators.Count;
            _watchers.style.display = watching > 0 || (model.IsHost && model.IsPrivate) ? DisplayStyle.Flex : DisplayStyle.None;
            _watchersCount.text = watching > 0 ? Strings.Format("{0}", watching) : "";
            _watchersCount.style.display = watching > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            _watchers.parent.EnableInClassList("lobby__strip--eye", _watchers.style.display == DisplayStyle.Flex);

            var edits = model.IsHost && model.IsPrivate && _openEditor != null && !model.Spectating;
            _editRules.style.display = edits ? DisplayStyle.Flex : DisplayStyle.None;
            // The pencil sits inside the rules card's corner, for the host only.
            _rulesCard.EnableInClassList("lobby__rules-card--host", edits);
            var changedBy = model.RulesChangedBy;
            string SeatName(long seat) => seat < model.Seats.Count ? model.Seats[(int)seat].DisplayName ?? "?" : "?";
            var switchedBy = model.GameChangedBy;
            // Everyone but the host hears that the room moved to the other game; a rules change says who.
            _rulesChanged.text = switchedBy is long by && by != model.MySeat
                ? Strings.Format(UiText.GameSwitchedBy, SeatName(by), model.IsRung ? UiText.GameRung : UiText.GameThulla)
                : changedBy == null || changedBy == model.MySeat
                    ? ""
                    : Strings.Format(UiText.RulesChangedBy, SeatName(changedBy.Value));
            // A new note shows for a few seconds, then gets out of the way.
            if (_rulesChanged.text != _noteShown)
            {
                _noteShown = _rulesChanged.text;
                _rulesChanged.style.display = DisplayStyle.None;
                Navigation.Toasts.Show(_noteShown, Navigation.BannerTone.Normal, NoteMs / 1000f);
            }

            // One yellow button: READY for a player, START for a host who is ready (three or more seated).
            var ready = MeReady();
            var hostStarts = model.IsHost && !matchmade && !model.Spectating;
            _readyLabel.text = Upper(ready ? UiText.NotReady : UiText.Ready);
            // The host gets ready like everyone (design: Lobby), then the same button starts the round.
            _ready.style.display = matchmade || model.Spectating || (hostStarts && ready) ? DisplayStyle.None : DisplayStyle.Flex;
            _start.style.display = hostStarts && ready && !tooFew ? DisplayStyle.Flex : DisplayStyle.None;
            // With no yellow button the hint takes its place, so the bottom never looks empty.
            _status.EnableInClassList("lobby__hint--alone", _ready.style.display == DisplayStyle.None && _start.style.display == DisplayStyle.None);
            _shareButton.style.display = matchmade || !_canShare ? DisplayStyle.None : DisplayStyle.Flex;
            _copyButton.style.display = matchmade ? DisplayStyle.None : DisplayStyle.Flex;

            var host = model.HostSeat is long h && h < model.Seats.Count ? model.Seats[(int)h].DisplayName ?? "" : "";
            _status.text = model.LastErrorCode != null ? UiText.Error(model.LastErrorCode)
                : model.Spectating ? UiText.WatchingLobby
                : matchmade ? (seated < (model.IsRung ? 4 : 3) ? UiText.Waiting : "")
                : model.IsHost && model.IsRung ? (tooFew ? UiText.NeedFourHint : "")
                : model.IsHost ? (ready ? UiText.LobbyHintHost : UiText.LobbyHintHostReady)
                : Strings.Format(model.IsRung ? UiText.LobbyHintRung : UiText.LobbyHint, host);
        }

        private static string Upper(string text) => text.ToUpper(Strings.Culture);

        /// <summary>
        /// Shows "Invite friends" (GDD 10.5): the friend list, online first, each with Invite.
        /// <paramref name="invite"/> answers null when sent, or why not (a skip reason or an error code).
        /// </summary>
        public void UseInvites(Func<Awaitable<IReadOnlyList<FriendEntry>>> friends, Func<string, Awaitable<string?>> invite)
        {
            _friends = friends;
            _invite = invite;
            Refresh();
        }

        /// <summary>
        /// The invite sheet (design: Invite sheet): friends online first, one Invite per row that turns to
        /// "Sent ✓"; Share link is the yellow button with the code beside it to copy.
        /// </summary>
        private async void OpenInvites()
        {
            if (_friends == null || _invite == null)
            {
                return;
            }

            var panel = Navigation.Sheet.Open(_root, UiText.InviteGroup);
            panel.AddToClassList("invite-sheet");
            var list = new ScrollView { verticalScrollerVisibility = ScrollerVisibility.Hidden, horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            list.AddToClassList("invite-sheet__list");
            panel.Add(list);
            var bottom = new VisualElement();
            bottom.AddToClassList("sheet__answers");
            var code = _client.Model.Code.Length > 0 ? _client.Model.Code : _client.Ticket.Code;
            if (_canShare)
            {
                var share = Navigation.Sheet.Button(UiText.ShareLink, () =>
                {
                    using var click = NavigationSubmitEvent.GetPooled();
                    click.target = _shareButton;
                    _shareButton.SendEvent(click);
                }, "yes");
                // Orange with the share arrow before the words (concept: Invite your group).
                share.AddToClassList("invite-sheet__share");
                var arrow = new VisualElement { pickingMode = PickingMode.Ignore };
                arrow.AddToClassList("invite-sheet__icon");
                arrow.AddToClassList("invite-sheet__icon--share");
                share.text = "";
                share.Add(arrow);
                share.Add(new Label(UiText.ShareLink) { pickingMode = PickingMode.Ignore });
                bottom.Add(share);
            }

            var copy = Navigation.Sheet.Button(code, () =>
            {
                GUIUtility.systemCopyBuffer = code;
                ShowCopied();
            });
            copy.AddToClassList("invite-sheet__code");
            var copyIcon = new VisualElement { pickingMode = PickingMode.Ignore };
            copyIcon.AddToClassList("invite-sheet__icon");
            copyIcon.AddToClassList("invite-sheet__icon--copy");
            copy.text = "";
            copy.tooltip = UiText.Copy;
            copy.Add(copyIcon);
            copy.Add(new Label(code) { pickingMode = PickingMode.Ignore });
            bottom.Add(copy);
            panel.Add(bottom);

            var friends = new List<FriendEntry>(await _friends());
            friends.Sort((a, b) => a.Online == b.Online ? string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase) : a.Online ? -1 : 1);
            if (friends.Count == 0)
            {
                list.Add(Navigation.Sheet.Line(UiText.NoFriendsToInvite));
                return;
            }

            var seated = new HashSet<string>();
            foreach (var seat in _client.Model.Seats)
            {
                if (seat.PlayerId != null)
                {
                    seated.Add(seat.PlayerId);
                }
            }

            foreach (var friend in friends)
            {
                var row = new VisualElement();
                row.AddToClassList("invite-row");
                var face = new VisualElement { pickingMode = PickingMode.Ignore };
                face.AddToClassList("friend-row__face");
                var initial = new Label();
                initial.AddToClassList("seat__initial");
                face.Add(initial);
                TableKit.AvatarArt.Apply(face, initial, TableKit.AvatarArt.ForAccount(friend.UserId), friend.Name);
                row.Add(face);
                var text = new VisualElement();
                text.AddToClassList("invite-row__text");
                var name = new Label(friend.Name);
                name.AddToClassList("invite-row__name");
                text.Add(name);
                var state = new Label(friend.Online ? UiText.Online : UiText.Offline);
                state.AddToClassList("invite-row__state");
                state.EnableInClassList("invite-row__state--online", friend.Online);
                text.Add(state);
                row.Add(text);
                var id = friend.UserId;
                var at = seated.Contains(id);
                var button = Navigation.Sheet.Button(at ? UiText.AtTable : UiText.Invite, () => { }, at ? "" : "teal");
                button.AddToClassList("invite-row__button");
                button.SetEnabled(!at);
                button.clicked += async () =>
                {
                    button.SetEnabled(false);
                    var problem = await _invite(id);
                    button.text = problem == null ? UiText.SentTick : UiText.InviteProblem(problem);
                    button.RemoveFromClassList("sheet__answer--teal");
                };
                row.Add(button);
                list.Add(row);
            }
        }
    }
}

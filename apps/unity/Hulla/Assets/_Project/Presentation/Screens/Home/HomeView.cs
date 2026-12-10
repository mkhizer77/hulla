using System;
using Hulla.Application.Social;
using Hulla.Application.ViewModels;
using Hulla.Presentation.TableKit;
using Hulla.Presentation.Text;
using Hulla.Presentation.Theme;
using UnityEngine.UIElements;

namespace Hulla.Presentation.Screens.Home
{
    /// <summary>
    /// Home (GDD 14.10, docs/design/basant-home.md): the gear, who you are with your level and coins,
    /// friends online with Invite, a friend's table to join, the Thulla card (seat size, Casual or
    /// Ranked, Play now), Create Room and Join by Code, the daily reward and Rung to come. Everything
    /// sits on one stage drawn at 1080 x 1736 and scaled to fit, so it keeps the concept's layout.
    /// </summary>
    public sealed class HomeView : IDisposable
    {
        /// <summary>The stage's design size; the dock sits under it.</summary>
        public const float StageWidth = 1080f;

        public const float StageHeight = 1736f;

        /// <summary>
        /// Where the shared top bar centres its gear and coins on every other screen (the screen's 24 px
        /// padding, the button's 8 px inset, half its 132 px): Home's header lines up with it.
        /// </summary>
        public const float TopBarCentre = 98f;

        /// <summary>The gear's centre on the stage (concept: Home).</summary>
        private const float StageGearCentre = 103f;

        /// <summary>The friends panel's foot and the body under it (the Thulla kite's tip to the daily card's foot).</summary>
        private const float FriendsFoot = 397f;
        private const float BodyTop = 547f;

        /// <summary>The table banner's middle on the stage; it sits in the gap between friends and the cards.</summary>
        private const float BannerMiddle = 500f;

        /// <summary>How many friends the panel shows before Invite.</summary>
        public const int PartySize = 4;

        private readonly HomeViewModel _model;
        private readonly TextField _name;
        private readonly Label _nameLabel;
        private readonly VisualElement _namePanel;
        private readonly VisualElement _avatar;
        private readonly Label _avatarInitial;
        private readonly TextField _code;
        private readonly VisualElement _joinPanel;
        private readonly Button _create;
        private readonly Button _join;
        private readonly Label _status;
        private readonly HomeFriendsViewModel? _friendsOnline;
        private readonly ProgressViewModel? _progress;
        private readonly Label _level;
        private readonly Label _coins;
        private readonly Label _gems;
        private readonly VisualElement _wallet;
        private readonly Button _hero;
        private readonly Label _heroText;
        private readonly VisualElement _heroJoin;
        private readonly Button _rejoin;
        private readonly Label _rejoinText;
        private Action? _onRejoin;
        private readonly VisualElement _party;
        private readonly Action _inviteFriends;
        private readonly Button _quick;
        private bool _quickAvailable = true;
        private string? _note;
        private int _seats = 4;
        private bool _ranked;
        private Action<string, string, string?>? _join2;
        private Action<string, string, string?>? _watch;
        private Action<string, string?>? _openFriends;

        /// <param name="server">Kept for the callers' signature: the server field lives in Settings now, so a null is passed.</param>
        public HomeView(VisualElement root, HomeViewModel model, string? server, Action<string, string?> create, Action<string, string, string?> join, Action<string, int, string?> quickPlay, Action? openSettings = null, Action<string, string?>? openFriends = null, Action<string, string?>? openProfile = null, HomeFriendsViewModel? friendsOnline = null, Action? howToPlay = null, string? howToPlayText = null, Action<string, string, string?>? watch = null, ProgressViewModel? progress = null, Action<string, string?>? openMissions = null, Action<string, string?>? openLeaderboard = null, Action<string, string?>? openShop = null, Action<string, string?>? openPass = null, Action<string, string?>? openRanked = null, Action<string, string?>? invite = null)
        {
            _model = model;
            _progress = progress;
            Fit(root);
            _level = root.Q<Label>("level");
            _coins = root.Q<Label>("coins");
            _gems = root.Q<Label>("gems");
            _wallet = root.Q<VisualElement>("wallet");
            _homeRoot = root;
            _avatar = root.Q<VisualElement>("avatar");
            _avatarInitial = root.Q<Label>("avatar-initial");
            _nameLabel = root.Q<Label>("name-label");
            _namePanel = root.Q<VisualElement>("name-panel");
            if (_progress != null)
            {
                _progress.Changed += RefreshProgress;
            }

            var how = root.Q<Button>("how-to-play");
            how.text = howToPlayText ?? "";
            how.clicked += () => howToPlay?.Invoke();
            _friendsOnline = friendsOnline;
            _hero = root.Q<Button>("hero");
            _heroText = root.Q<Label>("hero-text");
            _heroJoin = root.Q<VisualElement>("hero-join");
            TextArt.Mark(root.Q<Label>("hero-join-label"), "join").text = UiText.JoinTable;
            _rejoin = root.Q<Button>("rejoin");
            _rejoinText = root.Q<Label>("rejoin-text");
            _rejoin.style.display = DisplayStyle.None;
            _rejoin.clicked += () => _onRejoin?.Invoke();
            _party = root.Q<VisualElement>("party");
            TextArt.Mark(root.Q<Label>("friends-title"), "friends-online").text = UiText.FriendsOnline;
            TextArt.Mark(root.Q<Label>("invite-label"), "invite").text = UiText.Invite;
            var settings = root.Q<Button>("settings");
            settings.text = "";
            settings.tooltip = UiText.Settings;
            settings.clicked += () => openSettings?.Invoke();
            settings.style.display = openSettings == null ? DisplayStyle.None : DisplayStyle.Flex;
            _name = root.Q<TextField>("name");
            _name.label = UiText.NameLabel;
            _name.value = model.LastName;
            _name.maxLength = 16;
            _name.RegisterValueChangedCallback(_ => RefreshName());

            // The name is asked once (GDD 17.2); afterwards it sits in the header, the avatar opens the
            // profile and a tap on the name edits it.
            _namePanel.style.display = model.LastName.Length == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            // The name board, the avatar and the level star open the profile (docs/design/design-direction.md 5.1);
            // until a name exists, the board opens the field.
            _nameLabel.RegisterCallback<ClickEvent>(_ =>
            {
                if (_name.value.Trim().Length == 0)
                {
                    _namePanel.style.display = _namePanel.style.display == DisplayStyle.Flex ? DisplayStyle.None : DisplayStyle.Flex;
                    return;
                }

                openProfile?.Invoke(_name.value, null);
            });
            _avatar.RegisterCallback<ClickEvent>(_ => openProfile?.Invoke(_name.value, null));
            _level.pickingMode = PickingMode.Position;
            _level.RegisterCallback<ClickEvent>(_ => openProfile?.Invoke(_name.value, null));
            // The coin plate opens the shop.
            var wallet = root.Q<VisualElement>("wallet");
            wallet.pickingMode = PickingMode.Position;
            wallet.RegisterCallback<ClickEvent>(_ => openShop?.Invoke(_name.value, null));
            _code = root.Q<TextField>("code");
            _code.label = UiText.CodeLabel;
            _code.maxLength = 8;
            _joinPanel = root.Q<VisualElement>("join-panel");
            _joinPanel.style.display = DisplayStyle.None;
            var joinToggle = root.Q<Button>("join-toggle");
            joinToggle.text = "";
            TextArt.Mark(root.Q<Label>("join-toggle-label"), "join-by-code").text = UiText.JoinByCode;
            joinToggle.clicked += () => OpenJoinSheet(root, join);
            _create = root.Q<Button>("create");
            _create.text = "";
            TextArt.Mark(root.Q<Label>("create-label"), "create-room").text = UiText.CreateRoom;
            _join = root.Q<Button>("join");
            _join.text = UiText.JoinTable;
            _status = root.Q<Label>("status");
            _create.clicked += () => WithName(name =>
            {
                if (Page == Rung)
                {
                    CreateRung?.Invoke(name, RungSet, null);
                    return;
                }

                create(name, null);
            });
            _join.clicked += () => WithName(name => join(name, _code.value, null));
            var inviteButton = root.Q<Button>("invite");
            inviteButton.text = "";
            inviteButton.tooltip = UiText.Invite;
            _inviteFriends = () => (invite ?? openFriends)?.Invoke(_name.value, null);
            inviteButton.clicked += _inviteFriends;
            _join2 = join;
            _watch = watch;
            _openFriends = openFriends;
            BuildCard(root);
            BuildGames(root);
            BuildSeats(root);
            BuildMode(root, openRanked != null);
            _quick = root.Q<Button>("quick");
            _quick.text = "";
            TextArt.Mark(root.Q<Label>("quick-label"), "play-now").text = UiText.PlayNow;
            _quick.clicked += () => WithName(name =>
            {
                if (Page == Rung)
                {
                    PlayRung?.Invoke(name, RungSet, null);
                    return;
                }

                if (_ranked && openRanked != null)
                {
                    openRanked(name, null);
                    return;
                }

                quickPlay(name, _seats, null);
            });
            _hero.clicked += () => WithName(name =>
            {
                var code = _friendsOnline?.Hero?.TableCode;
                if (code != null)
                {
                    join(name, code, null);
                    return;
                }

                var watching = _friendsOnline?.WatchHero?.TableCode;
                if (watching != null)
                {
                    watch?.Invoke(name, watching, null);
                }
            });
            if (_friendsOnline != null)
            {
                _friendsOnline.Changed += RefreshFriends;
            }

            Link(root, "missions", UiText.Missions, openMissions);
            Link(root, "leaderboard", UiText.Leaderboard, openLeaderboard);
            Link(root, "shop", UiText.Shop, openShop);
            Link(root, "pass", UiText.SeasonPass, openPass);
            Link(root, "friends", UiText.Friends, openFriends);
            Link(root, "profile", UiText.Profile, openProfile);
            _model.Changed += Refresh;
            RefreshName();
            RefreshProgress();
            RefreshFriends();
            Refresh();
        }

        private Label? _sheetHint;
        private string? _dismissedError;

        /// <summary>
        /// Join by code as a sheet over Home (design: Join by code): six boxes with the keyboard up at
        /// once, a code on the clipboard offered on one line, Join in yellow, and a refused join in the
        /// hint's place with the boxes kept for a retry.
        /// </summary>
        private void OpenJoinSheet(VisualElement root, Action<string, string, string?> join)
        {
            var panel = Navigation.Sheet.Open(root, UiText.JoinByCode, () =>
            {
                // A refusal said on the sheet is not repeated on Home once the sheet closes.
                _sheetHint = null;
                _dismissedError = _model.ErrorCode;
                Refresh();
            });
            panel.AddToClassList("join-sheet");
            var boxes = new VisualElement();
            boxes.AddToClassList("join-sheet__boxes");
            var cells = new Label[CodeLength];
            for (var i = 0; i < CodeLength; i++)
            {
                cells[i] = new Label { pickingMode = PickingMode.Ignore };
                cells[i].AddToClassList("join-sheet__box");
                boxes.Add(cells[i]);
            }

            Button? go = null;
            var field = new TextField { maxLength = CodeLength, name = "join-code" };
            field.AddToClassList("join-sheet__field");
            boxes.Add(field);
            panel.Add(boxes);
            void Show(string code)
            {
                for (var i = 0; i < CodeLength; i++)
                {
                    cells[i].text = i < code.Length ? code.Substring(i, 1) : "";
                    cells[i].EnableInClassList("join-sheet__box--filled", i < code.Length);
                    cells[i].EnableInClassList("join-sheet__box--next", i == code.Length);
                }
            }

            field.RegisterValueChangedCallback(evt =>
            {
                var clean = Clean(evt.newValue);
                if (clean != evt.newValue)
                {
                    field.SetValueWithoutNotify(clean);
                }

                Show(clean);
                go?.SetEnabled(clean.Length == CodeLength);
            });
            if (InviteLink.CodeIn(UnityEngine.GUIUtility.systemCopyBuffer) is { } clipboard)
            {
                var paste = Navigation.Sheet.Line(Strings.Format(UiText.PasteCode, clipboard), "join-sheet__paste");
                paste.RegisterCallback<ClickEvent>(_ => field.value = clipboard);
                panel.Add(paste);
            }

            void Submit()
            {
                var code = Clean(field.value);
                if (code.Length == CodeLength)
                {
                    WithName(name => join(name, code, null));
                }
            }

            go = Navigation.Sheet.Button(UiText.JoinTable, Submit, "yes");
            // Join waits for all six characters; Return (or the keyboard's Go) joins like the button.
            go.SetEnabled(false);
            field.RegisterCallback<KeyDownEvent>(evt =>
            {
                if (evt.keyCode == UnityEngine.KeyCode.Return || evt.keyCode == UnityEngine.KeyCode.KeypadEnter)
                {
                    Submit();
                }
            }, TrickleDown.TrickleDown);
            go.AddToClassList("join-sheet__join");
            panel.Add(go);
            _sheetHint = Navigation.Sheet.Line(UiText.CodeHint, "join-sheet__hint");
            panel.Add(_sheetHint);
            Show("");
            field.schedule.Execute(() => field.Focus()).StartingIn(50);
        }

        private const int CodeLength = 6;

        private static string Clean(string text)
        {
            var builder = new System.Text.StringBuilder();
            foreach (var c in text.ToUpperInvariant())
            {
                if (char.IsLetterOrDigit(c) && c < 128 && builder.Length < CodeLength)
                {
                    builder.Append(c);
                }
            }

            return builder.ToString();
        }

        /// <summary>Ranked is on: Play now opens Ranked instead of Quick Play.</summary>
        public bool RankedChosen => _ranked;

        /// <summary>The seat count Quick Play asks for.</summary>
        public int Seats => _seats;

        /// <summary>
        /// The stage keeps its design size and scales to the room above the dock, centred. On a tall
        /// screen the spare height splits above and below it, so the header and friends panel are lifted
        /// to the top bar's line on the other screens instead of floating lower.
        /// </summary>
        private static void Fit(VisualElement root)
        {
            var holder = root.Q<VisualElement>("stage-holder");
            var stage = root.Q<VisualElement>("stage");
            // The daily reward is a small button under the wallet, so it moves with the header (owner, 10 Dec).
            var top = new[] { root.Q<VisualElement>("settings"), root.Q<VisualElement>("me"), root.Q<VisualElement>("wallet"), root.Q<VisualElement>("daily"), root.Q<VisualElement>("friends-panel") };
            var body = new[] { root.Q<VisualElement>("card-thulla"), root.Q<VisualElement>("card-rung"), root.Q<VisualElement>("join-toggle") };
            var banners = new[] { root.Q<VisualElement>("hero"), root.Q<VisualElement>("rejoin") };
            holder.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                var size = holder.contentRect.size;
                if (size.x <= 0f || size.y <= 0f)
                {
                    return;
                }

                // A landscape tablet: two columns, the header and friends on the left and the games on the
                // right, so Home uses the width instead of a narrow strip in the middle (UI audit, 1 Dec).
                var wide = size.x > size.y * 1.15f;
                stage.EnableInClassList("home__stage--wide", wide);
                if (wide)
                {
                    FitWide(stage, size, top, body, banners);
                    return;
                }

                if (stage.style.width.keyword != StyleKeyword.Null)
                {
                    stage.style.width = StyleKeyword.Null;
                    stage.style.height = StyleKeyword.Null;
                }

                var scale = Math.Min(size.x / StageWidth, size.y / StageHeight);
                stage.style.scale = new Scale(new UnityEngine.Vector3(scale, scale, 1f));
                var spare = (size.y - (StageHeight * scale)) / 2f;
                var lift = Math.Min(0f, ((TopBarCentre - spare) / scale) - StageGearCentre);
                foreach (var element in top)
                {
                    if (element != null)
                    {
                        element.style.translate = new Translate(0, lift);
                    }
                }

                // The header rose to the top bar's line and a tall phone has room to spare: the two cards and
                // the row under them stay together as one block, with the spare height split above and below
                // it, so the gaps inside the block never open up (owner, 9 Dec).
                var extra = Math.Max(0f, (StageHeight + (spare / scale)) - (FriendsFoot + lift) - (StageHeight - FriendsFoot));
                var steps = new[] { 0.5f, 0.5f, 0.5f };
                for (var i = 0; i < body.Length; i++)
                {
                    if (body[i] != null)
                    {
                        body[i].style.translate = new Translate(0, lift + (extra * steps[i]));
                    }
                }

                var drop = lift + (extra * steps[0]);
                var bannerDrop = ((FriendsFoot + lift + BodyTop + drop) / 2f) - BannerMiddle;
                foreach (var element in banners)
                {
                    if (element != null)
                    {
                        element.style.translate = new Translate(0, bannerDrop);
                    }
                }
            });
        }

        /// <summary>How much of a tall phone's spare height goes above a game page's options (the rest below them).</summary>
        private const float OptionsShare = 0.3f;

        /// <summary>The body's height on the stage: the Thulla card's kite tip to the daily card's foot.</summary>
        private const float BodyHeight = StageHeight - BodyTop;

        /// <summary>
        /// Two columns side by side: the stage doubles in width and is as tall as the body; the header
        /// column sits in the middle of its height, the games keep their own order on the right.
        /// </summary>
        private static void FitWide(VisualElement stage, UnityEngine.Vector2 size, VisualElement?[] top, VisualElement?[] body, VisualElement?[] banners)
        {
            const float width = StageWidth * 2f;
            const float height = BodyHeight + 60f;
            if (Math.Abs(stage.resolvedStyle.width - width) > 1f)
            {
                stage.style.width = width;
                stage.style.height = height;
            }

            var scale = Math.Min(size.x / width, size.y / height);
            stage.style.scale = new Scale(new UnityEngine.Vector3(scale, scale, 1f));
            var down = (height - BannerMiddle - 90f) / 2f;
            foreach (var element in top)
            {
                if (element != null)
                {
                    element.style.translate = new Translate(0, down);
                }
            }

            foreach (var element in banners)
            {
                if (element != null)
                {
                    element.style.translate = new Translate(0, down);
                }
            }

            foreach (var element in body)
            {
                if (element != null)
                {
                    element.style.translate = new Translate(StageWidth - 60f, 30f - BodyTop);
                }
            }
        }

        /// <summary>
        /// A game's page hangs from the top like every screen; on a tall phone the spare height goes
        /// under the options (half) and under Play now, Create Room and the numbers (all), so the buttons
        /// sit low in reach of the thumb and the options stay centred between the title and them.
        /// </summary>
        private static void FitPage(VisualElement root)
        {
            var holder = root.Q<VisualElement>("page-holder");
            var stage = root.Q<VisualElement>("page-stage");
            var options = new[] { stage.Q(className: "home__seat-panel"), stage.Q("mode"), stage.Q("rung-sets"), stage.Q("rung-set-line"), stage.Q(className: "home__page-pairs"), stage.Q("page-rules") };
            var buttons = new[] { stage.Q("page-how"), stage.Q("quick"), stage.Q("create"), stage.Q("page-stats") };
            holder.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                var size = holder.contentRect.size;
                if (size.x <= 0f || size.y <= 0f)
                {
                    return;
                }

                var scale = Math.Min(size.x / StageWidth, size.y / StageHeight);
                stage.style.scale = new Scale(new UnityEngine.Vector3(scale, scale, 1f));
                var extra = Math.Max(0f, (size.y / scale) - StageHeight);
                foreach (var element in options)
                {
                    if (element != null)
                    {
                        element.style.translate = new Translate(0, extra * OptionsShare);
                    }
                }

                foreach (var element in buttons)
                {
                    if (element != null)
                    {
                        element.style.translate = new Translate(0, extra);
                    }
                }

                FitRules(stage, extra);
            });
            stage.Q("page-rules")?.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                var size = holder.contentRect.size;
                var scale = Math.Min(size.x / StageWidth, size.y / StageHeight);
                if (scale > 0f)
                {
                    FitRules(stage, Math.Max(0f, (size.y / scale) - StageHeight));
                }
            });
        }

        /// <summary>
        /// How the game goes fills the middle of a tall phone's page (UI audit, 1 Dec); where the options
        /// and the buttons leave no room for it, it stays out of the way.
        /// </summary>
        private static void FitRules(VisualElement stage, float extra)
        {
            var rules = stage.Q("page-rules");
            var play = stage.Q("quick");
            if (rules == null || play == null || float.IsNaN(rules.layout.height) || rules.layout.height <= 0f)
            {
                return;
            }

            // Room down to How to play, which sits just over Play now.
            var room = play.layout.y - 106f + extra - (rules.layout.y + (extra * OptionsShare));
            var fits = rules.layout.height <= room;
            var visibility = fits ? Visibility.Visible : Visibility.Hidden;
            if (rules.style.visibility != visibility)
            {
                rules.style.visibility = visibility;
            }
        }

        /// <summary>The two game cards (docs/design/two-games.md): each game's name in its own lettering, its line and who it seats.</summary>
        private static void BuildCard(VisualElement root)
        {
            root.Q<Label>("game-thulla-name").text = UiText.GameThulla;
            TextArt.Mark(root.Q<Label>("game-thulla-line"), "tagline-thulla").text = UiText.GameThullaLine;
            root.Q<Label>("game-thulla-players").text = UiText.PlayersThreeToSix;
            root.Q<Label>("game-rung-name").text = UiText.GameRung;
            TextArt.Mark(root.Q<Label>("game-rung-line"), "tagline-rung").text = UiText.GameRungLine;
            root.Q<Label>("game-rung-players").text = UiText.PlayersFour;
        }

        public const string Thulla = "thulla";
        public const string Rung = "rung";

        private static readonly string[] RungSets = { "rung", "courtPiece", "hokm" };

        private VisualElement _page = null!;
        private VisualElement _stageHolder = null!;
        private Label _pageTitle = null!;
        private Label _pageLine = null!;
        private Label _pageStats = null!;
        private Label _setLine = null!;
        private VisualElement _sets = null!;
        private Button _cardRung = null!;
        private Label _rungPlayers = null!;
        private bool _rungLive;
        private Button _pageHow = null!;
        private Action<string>? _howToPlay;

        /// <summary>The game whose page is open ("thulla" or "rung"); null on Home itself.</summary>
        public string? Page { get; private set; }

        /// <summary>The rule set chosen on Rung's page: rung, courtPiece or hokm.</summary>
        public string RungSet { get; private set; } = "rung";

        /// <summary>Raised when a game's page opens or closes, so the shell hides or shows the dock.</summary>
        public event Action<bool>? PageChanged;

        /// <summary>Rung Quick Play from its page with the rule set chosen there (name, rule set, server).</summary>
        public Action<string, string, string?>? PlayRung { get; set; }

        /// <summary>A tap on Rung's "Coming soon" card: ask the server's switches again; null does nothing.</summary>
        public Action? RetryRung { get; set; }

        /// <summary>A private Rung room with the chosen rule set (name, rule set, server).</summary>
        public Action<string, string, string?>? CreateRung { get; set; }

        /// <summary>Opens a game's rulebook from its page; null hides the book.</summary>
        public Action<string>? OpenRulebook { get; set; }

        /// <summary>The line of the player's own numbers on a game's page; null shows the first-game line.</summary>
        public Func<string, string?>? MyNumbers { get; set; }

        /// <summary>"How to play" on a game's page starts that game's tutorial ("thulla" or "rung"); null hides the line.</summary>
        public Action<string>? HowToPlay
        {
            get => _howToPlay;
            set
            {
                _howToPlay = value;
                _pageHow.style.display = value == null ? DisplayStyle.None : DisplayStyle.Flex;
            }
        }

        /// <summary>The `rung` remote flag: off shows Rung's card dimmed with "Coming soon".</summary>
        public bool RungLive
        {
            get => _rungLive;
            set
            {
                _rungLive = value;
                _cardRung.EnableInClassList("home__game--soon", !value);
                _rungPlayers.text = value ? UiText.PlayersFour : UiText.ComingSoon;
            }
        }

        private void BuildGames(VisualElement root)
        {
            _page = root.Q<VisualElement>("game-page");
            _pageTitle = root.Q<Label>("page-title");
            _pageLine = root.Q<Label>("page-line");
            _pageStats = root.Q<Label>("page-stats");
            _setLine = root.Q<Label>("rung-set-line");
            _sets = root.Q<VisualElement>("rung-sets");
            _cardRung = root.Q<Button>("card-rung");
            _rungPlayers = root.Q<Label>("game-rung-players");
            FitPage(root);
            _stageHolder = root.Q<VisualElement>("stage-holder");
            var cardThulla = root.Q<Button>("card-thulla");
            cardThulla.text = "";
            cardThulla.tooltip = UiText.GameThulla;
            cardThulla.clicked += () => OpenPage(Thulla);
            _cardRung.text = "";
            _cardRung.tooltip = UiText.GameRung;
            _cardRung.clicked += () =>
            {
                if (_rungLive)
                {
                    OpenPage(Rung);
                    return;
                }

                // "Coming soon" is often a server that wasn't reached at launch: a tap asks again.
                RetryRung?.Invoke();
            };
            var back = root.Q<Button>("page-back");
            back.text = "";
            back.tooltip = UiText.Back;
            back.clicked += ClosePage;
            var book = root.Q<Button>("page-book");
            book.text = "";
            book.tooltip = Strings.Text("rulebook.title");
            book.clicked += () =>
            {
                if (Page != null)
                {
                    OpenRulebook?.Invoke(Page);
                }
            };
            _pageHow = root.Q<Button>("page-how");
            _pageHow.text = Strings.Text("tutorial.how_to_play");
            // A ghost button with the book, so it reads as something to tap (UI audit, 1 Dec).
            var howIcon = new ChunkyIcon(ChunkyIconKind.Book);
            howIcon.AddToClassList("home__page-how-icon");
            _pageHow.Add(howIcon);
            // The page's middle: how the game goes in three lines, under the book.
            var rulesIcon = new ChunkyIcon(ChunkyIconKind.Book);
            rulesIcon.AddToClassList("home__page-rules-icon");
            root.Q<VisualElement>("page-rules-head").Insert(0, rulesIcon);
            _pageHow.style.display = DisplayStyle.None;
            _pageHow.clicked += () =>
            {
                if (Page != null)
                {
                    _howToPlay?.Invoke(Page);
                }
            };
            foreach (var set in RungSets)
            {
                var id = set;
                var chip = new Button { name = "set-" + id, text = Strings.Text(id == "courtPiece" ? "preset.courtPiece.name" : id == "hokm" ? "preset.hokm.name" : "preset.rung.name") };
                chip.AddToClassList("home__set");
                chip.clicked += () => ChooseSet(id);
                _sets.Add(chip);
            }

            ChooseSet("rung");
            RungLive = false;
        }

        private void ChooseSet(string set)
        {
            RungSet = set;
            foreach (var chip in _sets.Children())
            {
                chip.EnableInClassList("home__set--on", chip.name == "set-" + set);
            }

            _setLine.text = Strings.Text(set == "courtPiece" ? "preset.courtPiece.description" : set == "hokm" ? "preset.hokm.description" : "preset.rung.description");
        }

        /// <summary>Opens a game's page over Home: its options, Play now and Create Room.</summary>
        public void OpenPage(string game)
        {
            Page = game == Rung ? Rung : Thulla;
            _page.EnableInClassList("home__page--rung", Page == Rung);
            _page.EnableInClassList("home__page--thulla", Page == Thulla);
            _page.AddToClassList("home__page--open");
            // The page is the calm sky on the whole screen: the shell paints it under the notch and the
            // home bar too, and Home's stage steps out from under it.
            _stageHolder.style.display = DisplayStyle.None;
            Backdrop.Set(_page, BackdropKind.Calm);
            _pageTitle.text = Page == Rung ? UiText.GameRung : UiText.GameThulla;
            _pageLine.text = Page == Rung ? UiText.GameRungLine : UiText.GameThullaLine;
            _pageLine.ClearClassList();
            _pageLine.AddToClassList("home__page-line");
            TextArt.Mark(_pageLine, Page == Rung ? "tagline-rung" : "tagline-thulla");
            var numbers = MyNumbers?.Invoke(Page);
            _pageStats.text = numbers == null ? UiText.YourGameNew : UiText.BigNumbers(numbers);
            var rung = Page == Rung;
            _page.Q<Label>("page-rules-title").text = Strings.Text(rung ? "rulebook.rung.goal" : "rulebook.basics");
            _page.Q<Label>("page-rule-1").text = Strings.Text(rung ? "rulebook.rung.goal1" : "rulebook.basic1");
            _page.Q<Label>("page-rule-2").text = Strings.Text(rung ? "rulebook.rung.goal2" : "rulebook.basic2");
            _page.Q<Label>("page-rule-3").text = Strings.Text(rung ? "rulebook.rung.goal3" : "rulebook.basic3");
            PageChanged?.Invoke(true);
        }

        /// <summary>The open page's numbers again, once the profile has loaded.</summary>
        public void RefreshNumbers()
        {
            if (Page != null)
            {
                _pageStats.text = MyNumbers?.Invoke(Page) ?? UiText.YourGameNew;
            }
        }

        public void ClosePage()
        {
            if (Page == null)
            {
                return;
            }

            Page = null;
            _page.RemoveFromClassList("home__page--open");
            _stageHolder.style.display = StyleKeyword.Null;
            Backdrop.Set(_page, BackdropKind.Festival);
            PageChanged?.Invoke(false);
        }

        /// <summary>Four enamel medallions, 3 to 6; the chosen one wears the gold rim.</summary>
        private void BuildSeats(VisualElement root)
        {
            // The hero's fan (concept: Home): six cards on one pivot below them, so they arc like a held hand.
            var fan = root.Q<VisualElement>(className: "home__fan");
            if (fan != null && fan.childCount == 0)
            {
                string[] faces = { "AH", "AS", "AD", "AC", "KS", "QH" };
                for (var i = 0; i < faces.Length; i++)
                {
                    var card = new CardElement().Show(faces[i]);
                    card.pickingMode = PickingMode.Ignore;
                    card.AddToClassList("home__fan-card");
                    card.style.rotate = new Rotate(-30f + 12f * i);
                    fan.Add(card);
                }
            }

            root.Q<Label>("seats-label").text = UiText.Players;
            var seats = root.Q<VisualElement>("seats");
            for (var n = 3; n <= 6; n++)
            {
                var count = n;
                var medal = new Button { name = "seat-" + count };
                medal.AddToClassList("home__medal");
                medal.AddToClassList("home__medal--" + count);
                var face = new VisualElement { pickingMode = PickingMode.Ignore };
                face.AddToClassList("home__face");
                face.Add(TextArt.Mark(new Label(Strings.Format("{0}", count)) { pickingMode = PickingMode.Ignore }, "digit-" + count));
                var ring = new VisualElement { pickingMode = PickingMode.Ignore };
                ring.AddToClassList("home__medal-ring");
                face.Add(ring);
                medal.Add(face);
                medal.clicked += () =>
                {
                    _seats = count;
                    foreach (var other in seats.Children())
                    {
                        other.EnableInClassList("home__medal--on", other == medal);
                    }
                };
                medal.EnableInClassList("home__medal--on", count == _seats);
                seats.Add(medal);
            }
        }

        /// <summary>Casual or Ranked; Ranked plays four seats, so the medallions rest while it is on.</summary>
        private void BuildMode(VisualElement root, bool rankedAvailable)
        {
            var mode = root.Q<VisualElement>("mode");
            // Left to the stylesheet when available: the Rung page hides it (Ranked is Thulla only).
            mode.style.display = rankedAvailable ? StyleKeyword.Null : DisplayStyle.None;
            var casual = TextArt.Mark(root.Q<Label>("mode-casual"), "casual");
            var ranked = TextArt.Mark(root.Q<Label>("mode-ranked"), "ranked");
            var toggle = root.Q<VisualElement>("mode-switch");
            casual.text = UiText.Casual;
            ranked.text = UiText.Ranked;
            void Set(bool on)
            {
                _ranked = on;
                toggle.EnableInClassList("home__switch--on", on);
                casual.EnableInClassList("home__mode-label--on", !on);
                ranked.EnableInClassList("home__mode-label--on", on);
                root.Q<VisualElement>("seats").SetEnabled(!on);
            }

            toggle.RegisterCallback<ClickEvent>(_ => Set(!_ranked));
            casual.RegisterCallback<ClickEvent>(_ => Set(false));
            ranked.RegisterCallback<ClickEvent>(_ => Set(true));
            Set(false);
        }

        /// <summary>Invites the friend to the player's own table; null hides the button.</summary>
        public Action<string, string>? InviteToMine { get; set; }

        /// <summary>Opens Friends with the friend's full sheet (Favourite, Remove, Block); null hides More.</summary>
        public Action<string, string>? OpenFriend { get; set; }

        /// <summary>
        /// The player sheet over Home (design: Home, friend avatar): face, name and where they are, then
        /// one yellow action (Join or Watch their table, else Invite to mine), and More for the rest.
        /// </summary>
        private void OpenFriendSheet(string name, FriendPresence friend)
        {
            var panel = Navigation.Sheet.Open(_party, null);
            panel.AddToClassList("player-card");
            var head = new VisualElement();
            head.AddToClassList("player-card__head");
            var face = new VisualElement { pickingMode = PickingMode.Ignore };
            face.AddToClassList("player-card__face");
            var initial = new Label { pickingMode = PickingMode.Ignore };
            initial.AddToClassList("seat__initial");
            face.Add(initial);
            AvatarArt.Apply(face, initial, AvatarArt.ForAccount(friend.UserId), friend.Name, PhotoRef.From(friend.UserId, friend.Photo));
            var dot = new VisualElement { pickingMode = PickingMode.Ignore };
            dot.AddToClassList("player-card__dot");
            face.Add(dot);
            head.Add(face);
            var who = new VisualElement();
            who.AddToClassList("player-card__who");
            var title = new Label(friend.Name);
            title.AddToClassList("player-card__name");
            who.Add(title);
            head.Add(who);
            panel.Add(head);
            var code = friend.TableCode;
            Button? main = null;
            string where;
            if (code != null && friend.Joinable)
            {
                where = Strings.Format(UiText.WhereTable, UiText.GameName(friend.Game), friend.OpenSeats);
                main = Navigation.Sheet.Button(Strings.Format(UiText.JoinTheirTable, friend.Name), () => { Navigation.Sheet.Close(panel); _join2?.Invoke(name, code, null); }, "yes");
            }
            else if (code != null && friend.Watchable && _watch != null)
            {
                where = UiText.WhereWatching;
                main = Navigation.Sheet.Button(UiText.Watch, () => { Navigation.Sheet.Close(panel); _watch(name, code, null); }, "yes");
            }
            else
            {
                where = code != null ? UiText.InARound : UiText.OnHome;
                if (InviteToMine != null && code == null)
                {
                    main = Navigation.Sheet.Button(UiText.InviteToMine, () => { Navigation.Sheet.Close(panel); InviteToMine(name, friend.UserId); }, "yes");
                }
            }

            var line = new Label(where);
            line.AddToClassList("player-card__where");
            panel.Add(line);
            if (main != null)
            {
                main.AddToClassList("player-card__main");
                panel.Add(main);
            }

            if (OpenFriend != null)
            {
                var links = new VisualElement();
                links.AddToClassList("player-card__links");
                var more = new Button(() => { Navigation.Sheet.Close(panel); OpenFriend(name, friend.UserId); }) { text = UiText.MoreForFriend };
                more.AddToClassList("player-card__link");
                links.Add(more);
                panel.Add(links);
            }
        }

        /// <summary>The server keeps names of 2 to 20 characters (GDD 9.4); a shorter one is refused here with the reason.</summary>
        public const int MinNameLength = 2;

        private void WithName(Action<string> go)
        {
            var name = _name.value.Trim();
            if (name.Length > 0 && name.Length < MinNameLength)
            {
                _namePanel.style.display = DisplayStyle.Flex;
                _status.text = UiText.NameTooShort;
                return;
            }

            go(name);
        }

        private void Link(VisualElement root, string name, string text, Action<string, string?>? open)
        {
            var button = root.Q<Button>(name);
            button.text = text;
            button.clicked += () => open?.Invoke(_name.value, null);
        }

        /// <summary>
        /// Offers the table the player left while their seat is held (GDD 9.8) in the banner's place; a
        /// null code hides the offer, an empty one is a matchmade table without a room code.
        /// </summary>
        public void ShowRejoin(string? code, Action? rejoin)
        {
            _onRejoin = rejoin;
            _rejoinText.text = code == null ? "" : code.Length == 0 ? UiText.RejoinGame : Strings.Format(UiText.RejoinTable, code);
            _rejoin.style.display = code == null || rejoin == null ? DisplayStyle.None : DisplayStyle.Flex;
            RefreshFriends();
        }

        public void Dispose()
        {
            _model.Changed -= Refresh;
            if (_progress != null)
            {
                _progress.Changed -= RefreshProgress;
            }

            if (_friendsOnline != null)
            {
                _friendsOnline.Changed -= RefreshFriends;
            }
        }

        private string? _avatarId;

        /// <summary>The player's own face on the profile pill; null keeps the tinted initial.</summary>
        public void SetAvatar(string? avatarId)
        {
            _avatarId = avatarId;
            RefreshName();
        }

        private void RefreshName()
        {
            var name = _name.value;
            _nameLabel.text = name.Length == 0 ? UiText.NameLabel : name;
            // Generated names run long ("Pindi Cheetah 82"): the board steps the type down instead of cutting them.
            _nameLabel.EnableInClassList("home__name--long", name.Length > 11);
            _nameLabel.EnableInClassList("home__name--longer", name.Length > 15);
            AvatarArt.Apply(_avatar, _avatarInitial, _avatarId, name.Length == 0 ? "?" : name);
        }

        private void RefreshProgress()
        {
            var info = _progress?.Info;
            _level.text = info == null ? "" : Strings.Format("{0}", info.Level);
            // Until the numbers arrive the star and the pills stay in place, greyed (UI audit, 1 Dec):
            // the header keeps its shape instead of filling in a second later.
            _level.EnableInClassList("home__level--loading", info == null);
            var known = _progress?.BalancesKnown == true;
            if (known && _coinsHeld)
            {
                // Coins are on their way to the pill: the number waits for them and then counts up.
                _gems.text = _progress!.Gems.ToString("N0", Strings.Culture);
                return;
            }

            _shownCoins = known ? _progress!.Coins : -1;
            _coins.text = known ? _progress!.Coins.ToString("N0", Strings.Culture) : "";
            _gems.text = known ? _progress!.Gems.ToString("N0", Strings.Culture) : "";
            _wallet.tooltip = known ? Strings.Format(UiText.Balances, _progress!.Coins, _progress.Gems) : "";
            _wallet.EnableInClassList("home__wallet--loading", !known);
        }

        private readonly VisualElement _homeRoot;
        private bool _coinsHeld;
        private long _shownCoins = -1;

        /// <summary>
        /// A paid reward (owner, 9 Dec): coins burst out of <paramref name="from"/> and fly into the coin pill,
        /// which bumps as each lands while its number counts up to the new balance. <paramref name="landed"/>
        /// runs per coin with its index (a tick that climbs). Under reduce motion the number just updates.
        /// </summary>
        public void CelebrateCoins(VisualElement from, long amount, Action<int>? landed = null)
        {
            var target = _wallet.Q(className: "home__coin") ?? _coins;
            var layer = _homeRoot.panel?.visualTree;
            if (layer == null || amount <= 0 || DailyRewardCard.Reduced(_homeRoot) || float.IsNaN(from.worldBound.x))
            {
                return;
            }

            var start = _shownCoins >= 0 ? _shownCoins : (_progress?.Coins ?? 0) - amount;
            _coinsHeld = true;
            var count = (int)Math.Min(10, 4 + amount / 20);
            // A little larger than the pill's coin, so they read as coins on the way.
            var size = (target.worldBound.width > 0 ? target.worldBound.width : 40f) * 1.5f;
            var origin = layer.WorldToLocal(from.worldBound.center);
            var goal = layer.WorldToLocal(target.worldBound.center);
            var random = new System.Random();
            const long burst = 200, fly = 560, gap = 55;
            for (var i = 0; i < count; i++)
            {
                var index = i;
                var coin = new VisualElement { pickingMode = PickingMode.Ignore };
                coin.AddToClassList("coin-fly");
                coin.style.position = Position.Absolute;
                coin.style.left = origin.x - size / 2f;
                coin.style.top = origin.y - size / 2f;
                coin.style.width = size;
                coin.style.height = size;
                coin.style.scale = new Scale(new UnityEngine.Vector2(0.4f, 0.4f));
                layer.Add(coin);
                var angle = random.NextDouble() * Math.PI * 2;
                var reach = size * (1.2f + (float)random.NextDouble() * 1.4f);
                var dx = (float)Math.Cos(angle) * reach;
                var dy = (float)Math.Sin(angle) * reach - size;
                // Out of the gift in a small burst, then one after another into the pill.
                coin.schedule.Execute(() =>
                {
                    coin.style.translate = new Translate(dx, dy);
                    coin.style.scale = new Scale(UnityEngine.Vector2.one);
                }).StartingIn(20);
                coin.schedule.Execute(() =>
                {
                    coin.AddToClassList("coin-fly--go");
                    coin.style.translate = new Translate(goal.x - origin.x, goal.y - origin.y);
                    coin.style.scale = new Scale(new UnityEngine.Vector2(0.6f, 0.6f));
                }).StartingIn(burst + index * gap);
                coin.schedule.Execute(() =>
                {
                    coin.RemoveFromHierarchy();
                    _wallet.AddToClassList("home__wallet--bump");
                    _wallet.schedule.Execute(() => _wallet.RemoveFromClassList("home__wallet--bump")).StartingIn(110);
                    landed?.Invoke(index);
                }).StartingIn(burst + index * gap + fly);
            }

            // The number counts from the old balance to the new one while the coins land.
            var countFrom = burst + fly;
            var countFor = (count - 1) * gap + 120;
            var began = 0L;
            IVisualElementScheduledItem? counter = null;
            counter = _coins.schedule.Execute(timer =>
            {
                began += timer.deltaTime;
                var end = _progress?.BalancesKnown == true ? Math.Max(_progress.Coins, start + amount) : start + amount;
                var t = Math.Min(1f, began / (float)countFor);
                var value = start + (long)Math.Round((end - start) * t);
                _coins.text = value.ToString("N0", Strings.Culture);
                if (t >= 1f)
                {
                    counter?.Pause();
                    _coinsHeld = false;
                    RefreshProgress();
                }
            }).StartingIn(countFrom).Every(30);
        }

        /// <summary>Friends online as faces with a green dot, the table banner under them when a friend has seats open.</summary>
        private void RefreshFriends()
        {
            var hero = _friendsOnline?.Hero;
            var watchHero = _friendsOnline?.WatchHero;
            var rejoining = _rejoin.style.display == DisplayStyle.Flex;
            _hero.style.display = rejoining || (hero == null && watchHero == null) ? DisplayStyle.None : DisplayStyle.Flex;
            _heroJoin.style.display = hero != null ? DisplayStyle.Flex : DisplayStyle.None;
            _hero.text = "";
            if (hero != null)
            {
                _heroText.text = Strings.Format(UiText.FriendTableBanner, hero.Name, hero.OpenSeats);
            }
            else if (watchHero != null)
            {
                _heroText.text = Strings.Format(UiText.WatchFriendTable, watchHero.Name);
            }

            _hero.tooltip = _heroText.text;
            _party.Clear();
            var online = _friendsOnline?.Online;
            var shown = online == null ? 0 : Math.Min(online.Count, PartySize);
            for (var i = 0; i < shown; i++)
            {
                var friend = online![i];
                var face = new VisualElement { tooltip = friend.Name + " (" + UiText.Presence(friend.State) + ")" };
                face.AddToClassList("party__face");
                // A face opens the player sheet over Home (design: Home, friend avatar).
                face.RegisterCallback<ClickEvent>(_ => WithName(name => OpenFriendSheet(name, friend)));
                var avatar = new VisualElement { pickingMode = PickingMode.Ignore };
                avatar.AddToClassList("seat__avatar");
                avatar.AddToClassList("party__avatar");
                var initial = new Label();
                initial.AddToClassList("seat__initial");
                initial.AddToClassList("party__initial");
                avatar.Add(initial);
                AvatarArt.Apply(avatar, initial, AvatarArt.ForAccount(friend.UserId), friend.Name, PhotoRef.From(friend.UserId, friend.Photo));
                face.Add(avatar);
                var frame = new VisualElement { pickingMode = PickingMode.Ignore };
                frame.AddToClassList("party__frame");
                face.Add(frame);
                var dot = new VisualElement { pickingMode = PickingMode.Ignore };
                dot.AddToClassList("party__dot");
                dot.EnableInClassList("party__dot--busy", friend.TableCode != null);
                face.Add(dot);
                // The name under each face, first word only, so the panel says who is online.
                var first = friend.Name.Split(' ')[0];
                var label = new Label(first) { pickingMode = PickingMode.Ignore };
                label.AddToClassList("party__name");
                face.Add(label);
                _party.Add(face);
            }

            // Nobody online: the panel's one action is a full "Invite friends" button (UI audit, 1 Dec).
            _party.parent.EnableInClassList("home__friends--empty", shown == 0);
            if (shown == 0)
            {
                var empty = new Button(_inviteFriends) { text = UiText.InviteFriends };
                empty.AddToClassList("party__invite");
                _party.Add(empty);
            }
        }

        /// <summary>The server can rest Quick Play (remote config, maintenance); the note says why.</summary>
        public void SetQuickPlay(bool available, string? note)
        {
            _quickAvailable = available;
            _note = note;
            Refresh();
        }

        private void Refresh()
        {
            _create.SetEnabled(!_model.Busy);
            _join.SetEnabled(!_model.Busy);
            _quick.SetEnabled(!_model.Busy && _quickAvailable);
            var error = _model.ErrorCode != null && _model.ErrorCode != _dismissedError && _sheetHint == null ? _model.ErrorCode : null;
            if (_model.ErrorCode == null)
            {
                _dismissedError = null;
            }

            _status.text = _model.Busy ? UiText.Connecting : error != null ? UiText.Error(error) : _note ?? "";
            if (_sheetHint != null)
            {
                _sheetHint.text = _model.Busy ? UiText.Connecting : _model.ErrorCode != null ? UiText.Error(_model.ErrorCode) : UiText.CodeHint;
                _sheetHint.EnableInClassList("join-sheet__hint--error", _model.ErrorCode != null && !_model.Busy);
            }
        }
    }
}

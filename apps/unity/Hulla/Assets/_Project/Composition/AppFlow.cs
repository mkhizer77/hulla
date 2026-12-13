using System;
using System.Collections.Generic;
using Hulla.Application.Services;
using Hulla.Application.Table;
using Hulla.Application.Tutorial;
using Hulla.Application.ViewModels;
using Hulla.Domain;
using Hulla.Protocol;
using Hulla.Games.Thulla;
using Hulla.Presentation.Navigation;
using Hulla.Presentation.Screens.Loading;
using Hulla.Presentation.Screens.Home;
using Hulla.Presentation.Screens.Friends;
using Hulla.Presentation.Screens.Lobby;
using Hulla.Presentation.Screens.Achievements;
using Hulla.Presentation.Screens.Leaderboard;
using Hulla.Presentation.Screens.Ranked;
using Hulla.Presentation.Screens.Pass;
using Hulla.Presentation.Screens.Phone;
using Hulla.Presentation.Screens.Shop;
using Hulla.Presentation.Screens.Missions;
using Hulla.Presentation.Screens.Profile;
using Hulla.Presentation.Screens.QuickPlay;
using Hulla.Presentation.Screens.Rulebook;
using Hulla.Presentation.Screens.Settings;
using Hulla.Presentation.Share;
using Hulla.Presentation.Theme;
using Hulla.Application.Settings;
using Hulla.Application.Social;
using Hulla.Presentation.Text;
using UnityEngine;

namespace Hulla.Composition
{
    /// <summary>
    /// Moves between the home, lobby and table screens. Which screen shows follows the table model:
    /// a round in play or a result on screen means the table, otherwise the lobby; a closed table or
    /// a dropped socket returns home (reconnection is #19).
    /// </summary>
    public sealed partial class AppFlow : IDisposable
    {
        private enum Screen
        {
            None,
            Home,
            Lobby,
            Table,
            QuickPlay,
        }

        private const float ReconnectWindowSeconds = 30f;
        private const float RetrySeconds = 2f;

        /// <summary>The name the player last signed in with, offered next launch.</summary>
        private const string NamePrefKey = "hulla.name";

        /// <summary>The private table the player is at, kept so they can rejoin after leaving mid-round.</summary>
        private const string LastTableCodeKey = "hulla.lastTable.code";
        private const string LastTableAtKey = "hulla.lastTable.at";

        /// <summary>A room lives 30 minutes after its last human leaves (GDD 7.5).</summary>
        private const long RejoinWindowSeconds = 30 * 60;


        private readonly AppScope _app;
        private readonly ShellView _shell;
        private Screen _screen;
        private IDisposable? _view;
        private AnimationScheduler? _scheduler;
        private ThullaTableView? _tableView;
        private Hulla.Games.Rung.RungTableView? _rungView;

        /// <summary>The result of the table on screen, whichever game it plays.</summary>
        private Hulla.Games.Shared.IRoundResults? Results => (Hulla.Games.Shared.IRoundResults?)_tableView ?? _rungView;
        private bool _reconnecting;
        private SettingsView? _settingsView;
        private bool _updateAsked;
        private bool _contentSynced;
        private PhoneView? _phoneView;
        private bool _tutorialRefresher;
        private LobbyView? _lobbyView;
        private string _friendsForRound = "";
        private readonly BigThullaOffer _bigThulla = new BigThullaOffer();
        private DailyRewardCard? _daily;
        private AnalyticsTracker? _tracker;

        /// <summary>The table's placeholder sounds (GDD 16.2); the SFX setting sets its level.</summary>
        private readonly Hulla.Presentation.Audio.SoundPlayer _sounds = new Hulla.Presentation.Audio.SoundPlayer();

        /// <summary>When the invite link being joined arrived, for invite_seated.</summary>
        private float? _inviteLinkAt;
        private ScriptedTableGateway? _tutorial;
        private ScriptedRungGateway? _rungTutorial;
        private TableClient? _tutorialClient;

        /// <summary>1 once the player has answered "Do you know Bhabhi?" or finished the tutorial.</summary>
        private const string TutorialSeenPrefKey = "hulla.tutorial_seen";

        /// <summary>1 once the player has answered "Do you know Rung?" or finished Rung's tutorial.</summary>
        private const string RungTutorialSeenPrefKey = "hulla.rung_tutorial_seen";

        public AppFlow(AppScope app, ShellView shell)
        {
            _app = app;
            _shell = shell;
            Hulla.Presentation.Audio.SoundPlayer.EnsureListener();
            Hulla.Infrastructure.Platform.AudioMeter.Attach();
            _shell.Ticked += Tick;
            // Every short note in the app is the notice at the top (owner, 2 Dec).
            Hulla.Presentation.Navigation.Toasts.Sink = (text, tone, seconds) => ShowBriefly(text, seconds, tone);
            Hulla.Presentation.Navigation.Toasts.HoldSink = HoldNotice;
            _shell.NavChosen += OnNav;
            _shell.BackPressed += OnBack;
            _app.Settings.Changed += ApplySettings;
            _app.QuickPlay.Found += OnQuickPlayFound;
            _app.Phone.Switched += OnPhoneSwitched;
            _app.TableChat.Received += OnText;
            _app.Tables.Disconnected += OnDisconnected;
            _app.Sessions.Notified += OnNotice;
            _app.Links.InviteOpened += OnInviteLink;
            _app.Links.ReferralOpened += OnReferralLink;
            _app.Friends.Changed += RefreshBadges;
            _app.Pass.Changed += RefreshBadges;
            _app.Missions.Changed += RefreshBadges;
            _app.Purchases.Granted += OnPurchaseGranted;
            _app.Purchases.Failed += OnPurchaseRefused;
            _app.RemoteConfig.Changed += ApplyShopSwitch;
            _app.Home.SignedIn += OnSignedIn;
            WireAnalytics();
        }

        /// <summary>The remote shop switch (GDD 22.5): off hides the Shop tab and leaves the shop if it is open.</summary>
        private void ApplyShopSwitch()
        {
            _shell.SetNavTabShown(Hulla.Presentation.Navigation.NavTab.Shop, _app.RemoteConfig.Shop);
        }

        /// <summary>
        /// <c>-hulla-name &lt;name&gt;</c> on the command line, so several local instances (each with its own
        /// <c>-hulla-device</c>) sit down under different names; null without it.
        /// </summary>
        private static int? BirthYearFromCommandLine()
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-hulla-birth-year" && int.TryParse(args[i + 1], out var year))
                {
                    return year;
                }
            }

            return null;
        }

        private static string? NameFromCommandLine()
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-hulla-name" && args[i + 1].Trim().Length > 0)
                {
                    return args[i + 1].Trim();
                }
            }

            return null;
        }

        /// <summary>The bottom navigation (GDD 14.1); every tab opens from wherever the player is.</summary>
        /// <summary>
        /// Back with nothing over the screen: a game's page closes to Home, the table closes its chat or
        /// player sheet, and any other screen presses its own back, close or leave button (Leave still asks
        /// first at the table). On Home itself back does nothing, so a stray press never quits the app.
        /// </summary>
        private void OnBack()
        {
            if (_view is HomeView home)
            {
                home.ClosePage();
                return;
            }

            if ((_tableView as Hulla.Games.Shared.CardTableView ?? _rungView)?.Back() == true)
            {
                return;
            }

            // A tab (Friends, Trophies, Shop) or any other screen without its own back steps back to Home.
            if (!Hulla.Presentation.Navigation.ShellView.PressBack(_shell.Current) && _screen != Screen.Table && _screen != Screen.Lobby && _screen != Screen.QuickPlay)
            {
                ShowHome();
            }
        }

        private void OnNav(Hulla.Presentation.Navigation.NavTab tab)
        {
            var name = _app.Home.LastName;
            switch (tab)
            {
                case Hulla.Presentation.Navigation.NavTab.Friends:
                    OnFriends(name, null);
                    break;
                case Hulla.Presentation.Navigation.NavTab.Trophies:
                    OnTrophies(name, null);
                    break;
                case Hulla.Presentation.Navigation.NavTab.Shop:
                    OnShop(name, null);
                    break;
                default:
                    ShowHome();
                    break;
            }
        }

        /// <summary>Badges on the tabs: requests on Friends, claimable missions on Trophies, claimable pass tiers on Shop.</summary>
        private void RefreshBadges()
        {
            _shell.SetNavBadge(Hulla.Presentation.Navigation.NavTab.Friends, _app.Friends.Received.Count);
            _shell.SetNavBadge(Hulla.Presentation.Navigation.NavTab.Trophies, _app.Missions.Claimable);
            _shell.SetNavBadge(Hulla.Presentation.Navigation.NavTab.Shop, _app.Pass.Claimable);
        }

        private async Awaitable<IReadOnlyList<Hulla.Application.Social.FriendEntry>> FriendsToInviteAsync()
        {
            await _app.Friends.RefreshAsync(_app.Lifetime);
            return _app.Friends.Friends;
        }

        /// <returns>Null when the invite went, else the skip reason or error code.</returns>
        private async Awaitable<string?> InviteAsync(string userId)
        {
            var result = await _app.NotificationsService.InviteAsync(new[] { userId }, _app.Lifetime);
            if (!result.IsOk)
            {
                return result.Error.Code;
            }

            if (result.Value.Sent.Count > 0)
            {
                return null;
            }

            return result.Value.Skipped.TryGetValue(userId, out var reason) ? reason : "unknown";
        }

        /// <summary>
        /// A friend's invite (GDD 10.5): off a table it asks to join; at a table it only shows the code
        /// briefly, so a round isn't interrupted.
        /// </summary>
        private async void OnInvite(string content)
        {
            var invite = Hulla.Infrastructure.Nakama.ServerNotices.Invite(content);
            if (invite == null)
            {
                return;
            }

            var (from, code, _) = invite.Value;
            // The invite names the game: a Rung table says Rung.
            var rungInvite = Hulla.Infrastructure.Nakama.ServerNotices.InviteGame(content) == "rung";
            var text = Strings.Format(rungInvite ? UiText.InviteReceivedRung : UiText.InviteReceived, from, code);
            if (_screen == Screen.Table || _screen == Screen.Lobby)
            {
                // Kept, and offered again once the player is back on Home (not an invite to this very room).
                if (code != _app.Session?.Table?.Client.Model.Code)
                {
                    _heldInvite = (from, code);
                }

                _shell.SetBanner(text);
                await Awaitable.WaitForSecondsAsync(5f);
                if (UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Label>(_shell.Root, "shell-banner")?.text == text)
                {
                    _shell.SetBanner(null);
                }

                return;
            }

            _shell.ShowDialog(text, UiText.JoinTable, UiText.NotNow, () => AcceptInvite(code), () => { });
        }

        /// <summary>The last invite that arrived while the player was seated: who sent it (null for a link) and the room.</summary>
        private (string? From, string Code)? _heldInvite;

        /// <summary>Back on Home after a table: the invite kept meanwhile, in the pill at the top; a tap joins.</summary>
        private async void OfferHeldInvite()
        {
            if (_heldInvite is not { } held || _screen != Screen.Home)
            {
                return;
            }

            _heldInvite = null;
            var text = held.From != null ? Strings.Format(UiText.HeldInvite, held.From, held.Code) : Strings.Format(UiText.HeldInviteLink, held.Code);
            _shell.SetBanner(text, BannerTone.Normal, () =>
            {
                _shell.SetBanner(null);
                AcceptInvite(held.Code);
            });
            await Awaitable.WaitForSecondsAsync(10f);
            if (UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Label>(_shell.Root, "shell-banner")?.text == text)
            {
                _shell.SetBanner(null);
            }
        }

        /// <summary>Joins the friend's table; a search still running is cancelled first, so it can't pull the player out again.</summary>
        private async void AcceptInvite(string code)
        {
            if (_screen == Screen.QuickPlay)
            {
                await _app.QuickPlay.CancelAsync();
            }

            OnJoin(_app.Home.LastName, code, null);
        }

        /// <summary>
        /// An invite link (GDD 10.5): it joins the table straight away, unless the player is already at
        /// one; then it only names the waiting table, so a round isn't interrupted.
        /// </summary>
        private async void OnInviteLink(string code, float receivedAt)
        {
            _app.Analytics.Track(AnalyticsEvents.InviteOpened(Time.realtimeSinceStartup - receivedAt));
            if (_screen == Screen.Table || _screen == Screen.Lobby)
            {
                var text = Strings.Format(UiText.InviteLinkWhileSeated, code);
                if (code != _app.Session?.Table?.Client.Model.Code)
                {
                    _heldInvite = (null, code);
                }

                _shell.SetBanner(text);
                await Awaitable.WaitForSecondsAsync(5f);
                if (UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Label>(_shell.Root, "shell-banner")?.text == text)
                {
                    _shell.SetBanner(null);
                }

                return;
            }

            if (_screen == Screen.QuickPlay)
            {
                await _app.QuickPlay.CancelAsync();
            }

            _inviteLinkAt = receivedAt;
            OnJoin(_app.Home.LastName, code, null);
        }

        /// <summary>
        /// A referral link from a share card (GDD 10.9): it offers to add the sharer as a friend. At a
        /// table it only says so, so a round isn't interrupted.
        /// </summary>
        private void OnReferralLink(string friendCode)
        {
            if (friendCode == _app.Profile.Profile?.FriendCode)
            {
                return;
            }

            if (_screen == Screen.Table || _screen == Screen.Lobby)
            {
                ShowBriefly(UiText.ReferralWhileSeated);
                return;
            }

            AskReferral(friendCode);
        }

        /// <summary>"Add Sara as a friend?": the sharer's name when the server can say it, else their code.</summary>
        private async void AskReferral(string friendCode)
        {
            var who = await ReferrerNameAsync(friendCode) ?? friendCode;
            if (_screen == Screen.Table || _screen == Screen.Lobby)
            {
                return;
            }

            _shell.ShowDialog(Strings.Format(UiText.ReferralAsk, who), UiText.AddFriend, UiText.NotNow,
                () =>
                {
                    AddReferrer(friendCode);
                    FirstStepsOnHome();
                },
                () => FirstStepsOnHome());
        }

        /// <summary>The sharer's name for the referral question (signing in for it); null when it can't be read.</summary>
        private async Awaitable<string?> ReferrerNameAsync(string friendCode)
        {
            try
            {
                var signedIn = await _app.Home.SignInAsync(_app.Home.LastName, _app.Lifetime);
                if (!signedIn.IsOk)
                {
                    _app.Home.ClearError();
                    return null;
                }

                var profile = await _app.Social.ProfileByFriendCodeAsync(friendCode, _app.Lifetime);
                return profile.IsOk && !string.IsNullOrWhiteSpace(profile.Value.DisplayName) ? profile.Value.DisplayName : null;
            }
            catch (OperationCanceledException)
            {
                return null;
            }
        }

        private async void AddReferrer(string friendCode)
        {
            if (!await SignedInAsync(_app.Home.LastName, null))
            {
                return;
            }

            _app.Analytics.Track(AnalyticsEvents.FriendAdd("referral"));
            await _app.Friends.AddByCodeAsync(friendCode, _app.Lifetime);
            ShowBriefly(
                _app.Friends.RequestSent ? UiText.RequestSent : UiText.Error(_app.Friends.ErrorCode ?? ""),
                tone: _app.Friends.RequestSent ? BannerTone.Good : BannerTone.Error);
        }

        /// <summary>
        /// A pill at the top for a few seconds. It only takes down its own text, and hands the pill back to
        /// "Reconnecting" when a table is still reconnecting underneath.
        /// </summary>
        private async void ShowBriefly(string text, float seconds = 5f, BannerTone tone = BannerTone.Normal)
        {
            _shell.SetBanner(text, tone);
            await Awaitable.WaitForSecondsAsync(seconds);
            if (UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Label>(_shell.Root, "shell-banner")?.text == text)
            {
                _shell.SetBanner(_reconnecting && _app.Session?.Table != null ? UiText.Reconnecting : null);
            }
        }

        private string? _heldNotice;

        /// <summary>A note that stays at the top while it lasts, then gives the card back.</summary>
        private void HoldNotice(string? text)
        {
            if (text != null)
            {
                _heldNotice = text;
                _shell.SetBanner(text);
                return;
            }

            var shown = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Label>(_shell.Root, "shell-banner")?.text;
            if (_heldNotice != null && shown == _heldNotice)
            {
                _shell.SetBanner(_reconnecting && _app.Session?.Table != null ? UiText.Reconnecting : null);
            }

            _heldNotice = null;
        }

        /// <summary>
        /// A refusal in plain words where the player is. Home shows its own errors; anywhere else the pill
        /// says it, and the error is taken off Home so it does not turn up there later.
        /// </summary>
        private void ShowErrorHere(string code)
        {
            _app.Analytics.Track(AnalyticsEvents.ErrorShown(code, _lastScreen));
            // Home's status line sits under a game's page: there the pill says it.
            if (_view is HomeView { Page: null })
            {
                _app.Home.ShowError(code);
                return;
            }

            _app.Home.ClearError();
            ShowBriefly(UiText.Error(code), tone: BannerTone.Error);
        }

        /// <summary>An unlock shows briefly at the top of whatever screen is open (GDD 12.7).</summary>
        private async void OnNotice(string subject, string content)
        {
            if (subject == Hulla.Infrastructure.Nakama.ServerNotices.TableInvite)
            {
                OnInvite(content);
                return;
            }

            if (subject != Hulla.Infrastructure.Nakama.ServerNotices.AchievementUnlocked)
            {
                return;
            }

            // An unlock can pay coins or gems: the balance on Home and the Shop follows at once (UI audit, 9 Dec).
            _ = _app.Progress.RefreshAsync(LocalOffsetMinutes(), _app.Lifetime);

            // The round's game, not the table's: the notice can arrive after the player moved on.
            var game = Hulla.Infrastructure.Nakama.ServerNotices.UnlockedGame(content);
            foreach (var id in Hulla.Infrastructure.Nakama.ServerNotices.UnlockedIds(content))
            {
                _app.Analytics.Track(AnalyticsEvents.AchievementUnlock(id, game));
                var text = Strings.Format(UiText.AchievementUnlocked, AchievementText.Name(id, "", 0));
                _shell.SetBanner(text, BannerTone.Good);
                await Awaitable.WaitForSecondsAsync(4f);
                if (UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Label>(_shell.Root, "shell-banner")?.text == text)
                {
                    _shell.SetBanner(null);
                }
            }
        }

        /// <summary>How long the loading screen waits for the quiet sign-in before Home opens without it.</summary>
        private const float SignInWaitSeconds = 2.5f;

        /// <summary>The loading screen stays at least this long, so the kite does not flash.</summary>
        private const float LoadingMinSeconds = 0.6f;

        private bool _signInSettled;

        public async void Start()
        {
            ApplySettings();
            // The age question comes before anything else, even a held invite (GDD 24.6, #87).
            if (_app.Settings.AgeBlocked)
            {
                ShowAgeBlocked();
                return;
            }

            if (_app.Settings.BirthYear == null && UnityEngine.Debug.isDebugBuild && BirthYearFromCommandLine() is int given)
            {
                // Development windows on the Mac QA rig skip the question (`-hulla-birth-year 1990`).
                _app.Settings.BirthYear = given;
            }

            if (_app.Settings.BirthYear == null && _app.Settings.AgeGiven == null && !await AskAgeAsync())
            {
                ShowAgeBlocked();
                return;
            }

            // A held invite or referral link opens its own dialog once the flow is ready.
            var invited = _app.Links.HasPending;
            _app.Analytics.Track(AnalyticsEvents.AppOpen(true, _app.Links.PendingType));
            _app.Home.LastName = NameFromCommandLine() ?? PlayerPrefs.GetString(Hulla.Infrastructure.Settings.DeviceProfile.Key(NamePrefKey), "");
            var returning = _app.Home.LastName.Length > 0;
            if (!returning)
            {
                _app.Home.LastName = GeneratedName();
            }

            var loading = new LoadingView(_shell.Show(_shell.Catalog.Loading));
            var opened = Time.realtimeSinceStartup;
            // Joining signs in, so a quiet sign-in alongside it would race.
            var signingIn = returning && !invited;
            if (signingIn)
            {
                SignInQuietly();
            }

            try
            {
                await _app.Content.OpenAsync(_app.Lifetime);
                loading.Set(1, 4);
                await _app.Chat.LoadAsync(_app.Lifetime);
                loading.Set(2, 4);
                await _app.Presets.LoadAsync(_app.Lifetime);
                loading.Set(3, 4);
                // Home opens with the balance and friends when the sign-in is quick; a slow network does not hold the door.
                while ((signingIn && !_signInSettled && Time.realtimeSinceStartup - opened < SignInWaitSeconds)
                    || Time.realtimeSinceStartup - opened < LoadingMinSeconds)
                {
                    await Awaitable.NextFrameAsync(_app.Lifetime);
                }

                loading.Set(4, 4);
                await Awaitable.NextFrameAsync(_app.Lifetime);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            ShowHome();
            // A new player picks a name first, even one who came in on a link (the join waits for it).
            // Then the consent question and "Do you know Bhabhi?", each until answered; a player who came
            // in on a link gets them on their first return to Home instead (FirstLaunch has the order).
            if (!returning)
            {
                AskName(() =>
                {
                    if (invited)
                    {
                        _firstStepsOnHome = true;
                    }
                    else
                    {
                        // Sign in behind the welcome questions, so the server's switches (Rung among them)
                        // are in before the player reaches Home (playtest, 30 Nov).
                        SignInQuietly();
                        FirstSteps();
                    }

                    _app.Links.Ready();
                });
            }
            else
            {
                if (invited)
                {
                    _firstStepsOnHome = true;
                }
                else
                {
                    FirstSteps();
                }

                _app.Links.Ready();
            }

            _app.PushDevice.Opened += OpenFromPush;
            OpenFromPush();
        }

        public void Dispose()
        {
            _shell.Ticked -= Tick;
            _shell.NavChosen -= OnNav;
            _shell.BackPressed -= OnBack;
            _app.Friends.Changed -= RefreshBadges;
            _app.Pass.Changed -= RefreshBadges;
            _app.Missions.Changed -= RefreshBadges;
            _app.Settings.Changed -= ApplySettings;
            _app.QuickPlay.Found -= OnQuickPlayFound;
            _app.Phone.Switched -= OnPhoneSwitched;
            _app.PushDevice.Opened -= OpenFromPush;
            _phoneView?.Dispose();
            _app.Links.InviteOpened -= OnInviteLink;
            _app.Links.ReferralOpened -= OnReferralLink;
            _app.Purchases.Granted -= OnPurchaseGranted;
            _app.Purchases.Failed -= OnPurchaseRefused;
            _app.RemoteConfig.Changed -= ApplyShopSwitch;
            _app.Home.SignedIn -= OnSignedIn;
            UnwireAnalytics();
            _app.TableChat.Received -= OnText;
            _app.Tables.Disconnected -= OnDisconnected;
            _app.Sessions.Notified -= OnNotice;
            StopFollowing(_app.Session?.Table);
            CloseView();
            _sounds.Dispose();
        }

        private void ShowHome()
        {
            CloseView();
            _screen = Screen.Home;
            var root = _shell.Show(_shell.Catalog.Home);
            _shell.ShowNav(Hulla.Presentation.Navigation.NavTab.Home);
            var home = new HomeView(root, _app.Home, null, OnCreate, OnJoin, OnQuickPlay, OpenSettings, OnFriends, OnProfile, _app.HomeFriends, () => StartTutorial(false), TutorialText.HowToPlay, OnWatch, _app.Progress, OnMissions, OnLeaderboard, OnShop, OnPass, OnRanked, InviteFriend);
            home.InviteToMine = (name, id) => InviteToRoom(name, null, id);
            // Two games (docs/design/two-games.md): each card opens its page; the dock steps aside for it.
            home.RungLive = _app.RemoteConfig.Rung;
            Hulla.Presentation.Navigation.GamePick.Enabled = _app.RemoteConfig.Rung;
            home.PlayRung = OnQuickPlayRung;
            home.RetryRung = RetryRemoteConfig;
            home.CreateRung = OnCreateRung;
            home.OpenRulebook = game => OpenRules(null, game);
            home.MyNumbers = GameNumbers;
            // Not while seated somewhere: the tutorial would take the seat's screen away.
            home.HowToPlay = _app.Session?.Table != null ? null : game =>
            {
                if (game == HomeView.Rung)
                {
                    StartRungTutorial(false);
                }
                else
                {
                    StartTutorial(false);
                }
            };
            home.PageChanged += open =>
            {
                _returnPage = open ? home.Page : null;
                if (open)
                {
                    _shell.HideNav();
                    if (home.Page == HomeView.Rung)
                    {
                        AskRungOnce();
                    }
                }
                else if (_screen == Screen.Home)
                {
                    _shell.ShowNav(Hulla.Presentation.Navigation.NavTab.Home);
                }
            };
            home.OpenFriend = OnFriend;
            _view = home;
            home.SetQuickPlay(_app.RemoteConfig.QuickPlay, QuickPlayNote());
            var left = LastTableCode();
            home.ShowRejoin(left, left == null ? null : () => Rejoin(home, left));
            RefreshRejoin(home);
            _daily = new DailyRewardCard(UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.VisualElement>(root, "daily"), _app.DailyReward, ClaimDailyReward, (gift, coins) =>
            {
                // Paid: a chime, a buzz, and the coins fly to the balance with a tick each, climbing.
                _sounds.Play(Hulla.Presentation.Audio.Sound.Escape);
                if (_app.Settings.Haptics)
                {
                    Hulla.Presentation.TableKit.Haptics.Play(Hulla.Presentation.TableKit.Haptic.Escape);
                }

                home.CelebrateCoins(gift, coins, i => _sounds.Play(Hulla.Presentation.Audio.Sound.Tick, 1f + i * 0.06f));
            });
            _app.HomeFriends.Active = _app.Sessions.Current != null;
            _app.HomeFriends.RefreshSoon();
            if (_app.Sessions.Current != null)
            {
                _ = _app.Progress.RefreshAsync(LocalOffsetMinutes(), _app.Lifetime);
                _ = _app.DailyReward.RefreshAsync(LocalOffsetMinutes(), _app.Lifetime);
            }

            home.SetAvatar(_app.Profile.Card?.Avatar ?? (_app.Sessions.Current != null ? Hulla.Presentation.TableKit.AvatarArt.ForAccount(_app.Sessions.Current.UserId) : null));
            RefreshHomeAvatar(home);
            // Back from a table, a search or a tutorial started on a game's page: that page again.
            if (_returnPage != null && (_returnPage != HomeView.Rung || _app.RemoteConfig.Rung))
            {
                home.OpenPage(_returnPage);
            }

            if (!FirstStepsOnHome())
            {
                RungTutorialOnHome();
            }

            OfferHeldInvite();
        }

        /// <summary>The game page Home last left from (Play now, Create Room, How to play); null from Home itself.</summary>
        private string? _returnPage;

        /// <summary>The player's own avatar: the profile's choice, else the account's starting one.</summary>
        private string? MyAvatar() =>
            _app.Profile.Card?.Avatar ?? (_app.Sessions.Current != null ? Hulla.Presentation.TableKit.AvatarArt.ForAccount(_app.Sessions.Current.UserId) : null);

        /// <summary>The face on Home's profile pill: the profile's chosen avatar once it has loaded.</summary>
        private async void RefreshHomeAvatar(HomeView home)
        {
            if (_app.Sessions.Current == null || (_app.Profile.Card != null && !_profileStale))
            {
                return;
            }

            _profileStale = false;
            await _app.Profile.RefreshAsync(_app.Lifetime);
            if (_view == home)
            {
                home.RefreshNumbers();
            }

            if (_view == home && _app.Profile.Card?.Avatar is string avatar)
            {
                home.SetAvatar(avatar);
            }
        }

        /// <summary>A round was played since the profile loaded: the game pages' numbers are read again.</summary>
        private bool _profileStale;

        private async void ClaimDailyReward()
        {
            if (await _app.DailyReward.ClaimAsync(_app.Lifetime))
            {
                if (_app.DailyReward.Claimed is { } day)
                {
                    _app.Analytics.Track(AnalyticsEvents.DailyRewardClaim(day.Day, day.Coins, day.Gems));
                }

                await _app.Progress.RefreshAsync(LocalOffsetMinutes(), _app.Lifetime);
            }
        }

        /// <summary>
        /// Invite to mine (design: Friends, player sheet): open a room for the game the player is on, then
        /// invite the friend into it; an offline friend gets the invite as a notification. The pill at the
        /// top says whether it went.
        /// </summary>
        private async void InviteToRoom(string name, string? server, string userId)
        {
            ApplyServer(server);
            var game = CurrentGame();
            var ticket = game == HomeView.Rung ? await _app.Home.CreateAsync(name, HomeView.Rung, _app.Lifetime) : await _app.Home.CreateAsync(name, _app.Lifetime);
            _joinVia = "create";
            await EnterAsync(ticket);
            if (!ticket.IsOk)
            {
                return;
            }

            _app.Analytics.Track(AnalyticsEvents.TableCreate("private"));
            var friend = FriendNamed(userId);
            var problem = await InviteAsync(userId);
            var who = friend?.Name ?? "";
            ShowBriefly(
                problem != null ? Strings.Format(UiText.InviteNotSentNotice, who, UiText.InviteProblem(problem))
                    : friend?.Online == false ? Strings.Format(UiText.InviteSentOffline, who)
                    : Strings.Format(UiText.InviteSentNotice, who),
                tone: problem == null ? BannerTone.Good : BannerTone.Error);
        }

        private Hulla.Application.Social.FriendEntry? FriendNamed(string userId)
        {
            foreach (var friend in _app.Friends.Friends)
            {
                if (friend.UserId == userId)
                {
                    return friend;
                }
            }

            return null;
        }

        /// <summary>The last game the player played a round of, kept on the device.</summary>
        private const string LastGameKey = "hulla.last_game";

        /// <summary>
        /// The game a room or a search from outside a game's page is for: the page open on Home, else the
        /// Trophies filter on its screens, else the game last played; Thulla while Rung is off.
        /// </summary>
        private string CurrentGame()
        {
            string? game = (_view as HomeView)?.Page;
            if (game == null && (_view is MissionsView || _view is LeaderboardView || _view is Hulla.Presentation.Screens.Achievements.AchievementsView)
                && Hulla.Presentation.Navigation.GamePick.Enabled && Hulla.Presentation.Navigation.GamePick.Chosen != Hulla.Application.Progress.GameFilter.All)
            {
                game = Hulla.Presentation.Navigation.GamePick.Chosen == Hulla.Application.Progress.GameFilter.Rung ? HomeView.Rung : HomeView.Thulla;
            }

            game ??= PlayerPrefs.GetString(Hulla.Infrastructure.Settings.DeviceProfile.Key(LastGameKey), HomeView.Thulla);
            return game == HomeView.Rung && _app.RemoteConfig.Rung ? HomeView.Rung : HomeView.Thulla;
        }

        private static void RememberGame(bool rung)
        {
            PlayerPrefs.SetString(Hulla.Infrastructure.Settings.DeviceProfile.Key(LastGameKey), rung ? HomeView.Rung : HomeView.Thulla);
            PlayerPrefs.Save();
        }

        /// <summary>
        /// The player's own numbers for a game's page; null before their first game of it, and empty while
        /// the profile is still loading (so a regular never reads "Your first game is one tap away").
        /// </summary>
        private string? GameNumbers(string game)
        {
            var card = _app.Profile.Card;
            if (card == null)
            {
                return "";
            }

            if (game == HomeView.Rung)
            {
                // Bazis and the share won only once a bazi is finished; before that, the deals played.
                return card.Rung == null || card.Rung.Deals == 0 ? null
                    : card.Rung.Bazis == 0 ? Strings.Get("ui.your_rung_deals", card.Rung.Deals)
                    : Strings.Format(UiText.YourRung, card.Rung.Bazis, card.Rung.BaziWinPercent);
            }

            return card.Rounds == 0 ? null : Strings.Format(UiText.YourThulla, card.Rounds);
        }

        /// <summary>A private Rung room from Rung's page, with the rule set chosen there.</summary>
        private async void OnCreateRung(string name, string ruleSet, string? server)
        {
            ApplyServer(server);
            _rungSetOnEnter = ruleSet == "courtPiece" ? Preset.CourtPiece : ruleSet == "hokm" ? Preset.Hokm : (Preset?)null;
            var ticket = await _app.Home.CreateAsync(name, HomeView.Rung, _app.Lifetime);
            if (ticket.IsOk)
            {
                _app.Analytics.Track(AnalyticsEvents.TableCreate("private"));
            }

            _joinVia = "create";
            await EnterAsync(ticket);
        }

        /// <summary>The rule set to give a Rung room once its host is seated; null keeps the room's own.</summary>
        private Preset? _rungSetOnEnter;

        /// <summary>Rung Quick Play with the rule set picked on Rung's page: four seats, bots after 15 s (Rung design 4).</summary>
        private async void OnQuickPlayRung(string name, string ruleSet, string? server)
        {
            ApplyServer(server);
            var signedIn = await _app.Home.SignInAsync(name, _app.Lifetime);
            if (!signedIn.IsOk)
            {
                ShowErrorHere(signedIn.Error.Code);
                return;
            }

            AfterSignIn();
            CloseView();
            _screen = Screen.QuickPlay;
            _shell.HideNav();
            _view = new QuickPlayView(_shell.Show(_shell.Catalog.QuickPlay), _app.QuickPlay, CancelQuickPlay, MyAvatar(), _app.Home.LastName, SearchAgain);
            await _app.QuickPlay.StartRungAsync(ruleSet, _app.Lifetime);
        }

        private async void OnCreate(string name, string? server)
        {
            ApplyServer(server);
            // The room has the seats picked on the Thulla page, not always six (UI audit, 9 Dec).
            var ticket = await _app.Home.CreateAsync(name, (_view as HomeView)?.Seats, _app.Lifetime);
            if (ticket.IsOk)
            {
                _app.Analytics.Track(AnalyticsEvents.TableCreate("private"));
            }

            _joinVia = "create";
            await EnterAsync(ticket);
        }

        private async void OnJoin(string name, string code, string? server)
        {
            ApplyServer(server);
            var ticket = await _app.Home.JoinAsync(name, code, _app.Lifetime);
            await EnterAsync(ticket);
        }

        /// <summary>Watch a friend's round (GDD 7.7): join by the table's code as a spectator.</summary>
        private async void OnWatch(string name, string code, string? server)
        {
            ApplyServer(server);
            var ticket = await _app.Home.JoinAsync(name, code, _app.Lifetime);
            await EnterAsync(ticket.IsOk ? Result<TableTicket>.Ok(ticket.Value.Watching()) : ticket);
        }

        private async void OnQuickPlay(string name, int seats, string? server)
        {
            ApplyServer(server);
            var signedIn = await _app.Home.SignInAsync(name, _app.Lifetime);
            if (!signedIn.IsOk)
            {
                // Play now from a game's page or an empty list: the refusal shows where the player is.
                ShowErrorHere(signedIn.Error.Code);
                return;
            }

            AfterSignIn();
            CloseView();
            _screen = Screen.QuickPlay;
            _shell.HideNav();
            _view = new QuickPlayView(_shell.Show(_shell.Catalog.QuickPlay), _app.QuickPlay, CancelQuickPlay, MyAvatar(), _app.Home.LastName, SearchAgain);
            await _app.QuickPlay.StartAsync(seats, _app.Lifetime);
        }

        /// <summary>Friends with that friend's full sheet open (from "More" on a face's sheet on Home).</summary>
        private async void OnFriend(string name, string userId)
        {
            OnFriends(name, null);
            for (var i = 0; i < 20; i++)
            {
                if (_view is not FriendsView view || view.OpenPlayer(userId))
                {
                    return;
                }

                await Awaitable.WaitForSecondsAsync(0.25f, _app.Lifetime);
            }
        }

        private async void OnFriends(string name, string? server)
        {
            if (!await SignedInAsync(name, server))
            {
                return;
            }

            CloseView();
            _screen = Screen.Home;
            var friends = _app.Friends;
            var lifetime = _app.Lifetime;
            _view = new FriendsView(_shell.Show(_shell.Catalog.Friends), friends, ShowHome, new FriendsView.Actions(
                code =>
                {
                    _app.Analytics.Track(AnalyticsEvents.FriendAdd("code"));
                    _ = friends.AddByCodeAsync(code, lifetime);
                },
                id => _ = friends.AddAsync(id, lifetime),
                id => _ = friends.RemoveAsync(id, lifetime),
                id => _ = friends.BlockAsync(id, lifetime),
                entry => _ = friends.ToggleFavouriteAsync(entry, lifetime),
                id => _ = friends.UnblockAsync(id, lifetime)),
                () => _ = friends.RefreshAsync(lifetime),
                () => InviteFriend(name, server));
            var friendsView = (FriendsView)_view;
            friendsView.PresenceOf = id =>
            {
                foreach (var presence in _app.HomeFriends.Online)
                {
                    if (presence.UserId == id)
                    {
                        return presence;
                    }
                }

                return null;
            };
            friendsView.Join = code => OnJoin(name, code, server);
            friendsView.WatchTable = code => OnWatch(name, code, server);
            friendsView.InviteToMine = id => InviteToRoom(name, server, id);
            friendsView.LookUpProfile = LookUpCardAsync;
            friendsView.MyCode = () => _app.Profile.Profile?.FriendCode;
            var suggestions = _app.FriendSuggestions;
            friendsView.UseSuggestions(suggestions,
                () => _ = suggestions.FromContactsAsync(lifetime),
                FindFacebookFriends,
                id =>
                {
                    var source = "contacts";
                    foreach (var found in suggestions.Suggestions)
                    {
                        if (found.UserId == id && found.Source == SuggestionSource.Facebook)
                        {
                            source = "facebook";
                        }
                    }

                    _app.Analytics.Track(AnalyticsEvents.FriendAdd(source));
                    suggestions.MarkRequested(id);
                    _ = friends.AddAsync(id, lifetime);
                });
            _ = suggestions.RefreshAsync(lifetime);
            _app.HomeFriends.Active = true;
            _app.HomeFriends.RefreshSoon();
            if (_app.Profile.Profile == null)
            {
                _ = _app.Profile.RefreshAsync(lifetime);
            }
            TabTop(_shell.Root, Hulla.Presentation.Navigation.NavTab.Friends);
            _shell.ShowNav(Hulla.Presentation.Navigation.NavTab.Friends);
            await friends.RefreshAsync(lifetime);
        }

        private async void OnPass(string name, string? server)
        {
            // No season is open (owner, 11 Dec): Pass stays where it is and says so instead of opening.
            if (!_app.RemoteConfig.SeasonPass)
            {
                Hulla.Presentation.Navigation.Toasts.Show(UiText.SeasonPassNone);
                return;
            }

            if (!await SignedInAsync(name, server) || !_app.RemoteConfig.Shop)
            {
                return;
            }

            CloseView();
            _screen = Screen.Home;
            var pass = _app.Pass;
            var passRoot = _shell.Show(_shell.Catalog.Pass);
            PassView? passView = null;
            // A claim pays coins or gems: read the wallet again so the pill on the top shows them.
            async void Claim(long tier, bool premium)
            {
                if (await pass.ClaimAsync(tier, premium, _app.Lifetime))
                {
                    _app.Analytics.Track(AnalyticsEvents.PassTier(tier.ToString(System.Globalization.CultureInfo.InvariantCulture), premium));
                }

                await _app.Progress.RefreshAsync(LocalOffsetMinutes(), _app.Lifetime);
                if (ReferenceEquals(_view, passView))
                {
                    Hulla.Presentation.Navigation.TopBar.Wallet(passRoot, _app.Progress.Coins, _app.Progress.Gems);
                }
            }

            passView = new PassView(passRoot, pass, () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ShowHome, Claim, _app.Purchases);
            passView.Retry = () => _ = pass.RefreshAsync(_app.Lifetime);
            _view = passView;
            Hulla.Presentation.Navigation.SegmentBar.Mount(passRoot, ShopSegments(name, server), "pass");
            TabTop(passRoot, Hulla.Presentation.Navigation.NavTab.Shop);
            Hulla.Presentation.Navigation.TopBar.Wallet(passRoot, _app.Progress.Coins, _app.Progress.Gems);
            _shell.ShowNav(Hulla.Presentation.Navigation.NavTab.Shop);
            await pass.RefreshAsync(_app.Lifetime);
        }

        private async void OnShop(string name, string? server)
        {
            if (!await SignedInAsync(name, server) || !_app.RemoteConfig.Shop)
            {
                return;
            }

            CloseView();
            _screen = Screen.Home;
            var shop = _app.Shop;
            var shopRoot = _shell.Show(_shell.Catalog.Shop);
            // Buy & equip from the item sheet: the sheet is the one confirm (design: Shop).
            var shopView = new ShopView(shopRoot, shop, ShowHome, item => BuyAndEquip(shop, item.Id),
                item => _ = shop.EquipAsync(item.Id, _app.Lifetime), _app.Purchases);
            shopView.Retry = () => _ = shop.RefreshAsync(_app.Lifetime);
            shopView.EarnCoins = () => OnMissions(name, server);
            shopView.StoreRetry = () => _ = _app.Purchases.StartAsync(_app.Lifetime);
            WireAds(shopView);
            Hulla.Presentation.Navigation.SegmentBar.Mount(shopRoot, ShopSegments(name, server), "shop");
            TabTop(shopRoot, Hulla.Presentation.Navigation.NavTab.Shop);
            _view = shopView;
            _shell.ShowNav(Hulla.Presentation.Navigation.NavTab.Shop);
            // The balances the app already has show at once; unknown ones stay blank, never zero.
            if (_app.Progress.BalancesKnown)
            {
                shop.SetBalances(_app.Progress.Coins, _app.Progress.Gems);
            }

            await _app.Progress.RefreshAsync(LocalOffsetMinutes(), _app.Lifetime);
            if (_app.Progress.BalancesKnown)
            {
                shop.SetBalances(_app.Progress.Coins, _app.Progress.Gems);
            }

            await shop.RefreshAsync(_app.Lifetime);
        }

        private async void BuyAndEquip(ShopViewModel shop, string itemId)
        {
            if (await shop.BuyAsync(itemId, _app.Lifetime))
            {
                TrackShopPurchase(shop, itemId);
                await shop.EquipAsync(itemId, _app.Lifetime);
                await _app.Progress.RefreshAsync(LocalOffsetMinutes(), _app.Lifetime);
            }
        }

        private async void OnLeaderboard(string name, string? server)
        {
            if (!await SignedInAsync(name, server))
            {
                return;
            }

            CloseView();
            _screen = Screen.Home;
            var board = _app.Leaderboard;
            var boardRoot = _shell.Show(_shell.Catalog.Leaderboard);
            var boardView = new LeaderboardView(boardRoot, board, () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), _app.Sessions.Current?.UserId, ShowHome,
                (period, friends) => _ = board.ShowAsync(period, friends, _app.Lifetime),
                () => OnRanked(name, server, () => OnLeaderboard(name, server)));
            boardView.GameChanged = game => _ = board.ShowAsync(board.Period, board.Friends, game, _app.Lifetime);
            boardView.Retry = () => _ = board.RefreshAsync(_app.Lifetime);
            boardView.PlayNow = PlayNowFrom(name, server);
            Hulla.Presentation.Navigation.SegmentBar.Mount(boardRoot, TrophiesSegments(name, server), "leaderboard");
            TabTop(boardRoot, Hulla.Presentation.Navigation.NavTab.Trophies);
            _view = boardView;
            _shell.ShowNav(Hulla.Presentation.Navigation.NavTab.Trophies);
            if (Hulla.Presentation.Navigation.GamePick.Enabled)
            {
                await board.ShowAsync(board.Period, board.Friends, Hulla.Presentation.Navigation.GamePick.Chosen, _app.Lifetime);
                return;
            }

            await board.RefreshAsync(_app.Lifetime);
        }

        /// <summary>Ranked from Home: Back goes Home again.</summary>
        private void OnRanked(string name, string? server) => OnRanked(name, server, ShowHome);

        /// <param name="back">Where Back leads: the screen Ranked was opened from.</param>
        private async void OnRanked(string name, string? server, Action back)
        {
            if (!await SignedInAsync(name, server))
            {
                return;
            }

            CloseView();
            _screen = Screen.Home;
            var ranked = _app.Ranked;
            var rankedView = new RankedView(_shell.Show(_shell.Catalog.Ranked), ranked, () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), _app.Sessions.Current?.UserId,
                back, card => OnRankedPlay(name, server, card));
            rankedView.Retry = () => _ = ranked.RefreshAsync(_app.Lifetime);
            // Ranked is Thulla only, so its book is Thulla's.
            Hulla.Presentation.Navigation.TopBar.On(_shell.Root, "rules", RulebookText.Title, () => OpenRules(null, HomeView.Thulla));
            _view = rankedView;
            _shell.HideNav();
            await ranked.RefreshAsync(_app.Lifetime);
        }

        /// <summary>The Ranked queue (GDD 7.5): the Quick Play search screen with the ranked band.</summary>
        private async void OnRankedPlay(string name, string? server, Hulla.Application.Progress.RankedCard card)
        {
            if (!await SignedInAsync(name, server))
            {
                return;
            }

            CloseView();
            _screen = Screen.QuickPlay;
            _shell.HideNav();
            _view = new QuickPlayView(_shell.Show(_shell.Catalog.QuickPlay), _app.QuickPlay, CancelQuickPlay, MyAvatar(), _app.Home.LastName, SearchAgain);
            await _app.QuickPlay.StartRankedAsync(card.Band, card.WidenBy, card.MaxBand, _app.Lifetime);
        }

        /// <summary>A tab screen's top: the gear for Settings and the tab's own name as the title.</summary>
        private void TabTop(UnityEngine.UIElements.VisualElement root, Hulla.Presentation.Navigation.NavTab tab) =>
            Hulla.Presentation.Navigation.TopBar.Tab(root, tab == Hulla.Presentation.Navigation.NavTab.Shop ? UiText.Bazaar : UiText.NavLabel(tab), OpenSettings);

        /// <summary>The segments under Trophies (docs/design/basant-tabs.md).</summary>
        private Hulla.Presentation.Navigation.SegmentBar.Entry[] TrophiesSegments(string name, string? server) => new[]
        {
            new Hulla.Presentation.Navigation.SegmentBar.Entry("missions", UiText.Missions, () => OnMissions(name, server)),
            new Hulla.Presentation.Navigation.SegmentBar.Entry("achievements", UiText.Achievements, () => OpenAchievements(name, server, ShowHome)),
            new Hulla.Presentation.Navigation.SegmentBar.Entry("leaderboard", UiText.Leaderboard, () => OnLeaderboard(name, server)),
        };

        /// <summary>The segments under Shop: the shop and the season pass.</summary>
        private Hulla.Presentation.Navigation.SegmentBar.Entry[] ShopSegments(string name, string? server) => new[]
        {
            new Hulla.Presentation.Navigation.SegmentBar.Entry("shop", UiText.Shop, () => OnShop(name, server)),
            new Hulla.Presentation.Navigation.SegmentBar.Entry("pass", UiText.SeasonPass, () => OnPass(name, server)),
        };

        /// <summary>The Trophies tab opens on Missions; the segments lead to the rest.</summary>
        private void OnTrophies(string name, string? server) => OnMissions(name, server);

        private async void OnMissions(string name, string? server)
        {
            if (!await SignedInAsync(name, server))
            {
                return;
            }

            CloseView();
            _screen = Screen.Home;
            var missions = _app.Missions;
            var tz = LocalOffsetMinutes();
            var missionsRoot = _shell.Show(_shell.Catalog.Missions);
            var missionsView = new MissionsView(missionsRoot, missions, ShowHome,
                async id =>
                {
                    await missions.ClaimAsync(id, tz, _app.Lifetime);
                    if (missions.ErrorCode == null)
                    {
                        _app.Analytics.Track(AnalyticsEvents.MissionComplete(id));
                    }
                },
                id => _ = missions.RerollAsync(id, tz, _app.Lifetime));
            missionsView.Retry = () => _ = missions.RefreshAsync(tz, _app.Lifetime);
            missionsView.PlayNow = PlayNowFrom(name, server);
            WireAds(missionsView, tz);
            Hulla.Presentation.Navigation.SegmentBar.Mount(missionsRoot, TrophiesSegments(name, server), "missions");
            TabTop(missionsRoot, Hulla.Presentation.Navigation.NavTab.Trophies);
            _view = missionsView;
            _shell.ShowNav(Hulla.Presentation.Navigation.NavTab.Trophies);
            await missions.RefreshAsync(tz, _app.Lifetime);
        }

        private async void OnProfile(string name, string? server)
        {
            if (!await SignedInAsync(name, server))
            {
                return;
            }

            CloseView();
            _screen = Screen.Home;
            var profile = _app.Profile;
            var profileView = new ProfileView(_shell.Show(_shell.Catalog.Profile), profile, ShowHome, (display, handle, bio) => SaveProfile(display, handle, bio), () => OpenAchievements(name, server, () => OnProfile(name, server)));
            profileView.PickAvatar = avatar => _ = profile.SaveAvatarAsync(avatar, _app.Lifetime);
            if (profile.PhotosOn)
            {
                profileView.ChoosePhoto = _app.PhotoPicker.Available ? ChoosePhoto : null;
                profileView.UseSocialPicture = UseSocialPicture;
                profileView.SocialPictureProviders = SocialPictureProviders;
                profileView.RemovePhoto = () => _ = profile.ClearPhotoAsync(_app.Lifetime);
            }

            _view = profileView;
            profileView.ShareCode = () => InviteFriend(name, server);
            profileView.Retry = () => _ = profile.RefreshAsync(_app.Lifetime);
            profileView.FallbackAvatar = MyAvatar();
            profileView.Level = () => _app.Progress.Info?.Level;
            profileView.Medals = () =>
            {
                var achievements = _app.Achievements;
                if (achievements.Total == 0)
                {
                    return null;
                }

                var first = new List<bool>();
                foreach (var (_, items) in achievements.Groups)
                {
                    foreach (var item in items)
                    {
                        if (item.Unlocked)
                        {
                            first.Insert(0, true);
                        }
                        else
                        {
                            first.Add(false);
                        }
                    }
                }

                return (achievements.UnlockedCount, achievements.Total, first.GetRange(0, Math.Min(5, first.Count)));
            };
            profileView.RankedText = () => _app.Ranked.Card?.League is string league ? Strings.Format(UiText.RankedLine, RankedText.League(league)) : null;
            profileView.ShowAccount(AccountOptionsHere());
            RefreshSocialLinks();
            _ = _app.Phone.RefreshAsync(_app.Lifetime);
            _shell.HideNav();
            await profile.RefreshAsync(_app.Lifetime);
            await _app.Achievements.RefreshAsync(_app.Lifetime);
            await _app.Progress.RefreshAsync(LocalOffsetMinutes(), _app.Lifetime);
            if (_view == profileView)
            {
                profileView.Redraw();
            }
        }

        /// <summary>A saved name becomes the name Home shows and the next sign-in uses.</summary>
        private async void SaveProfile(string display, string handle, string bio)
        {
            await _app.Profile.SaveAsync(display, handle, bio, _app.Lifetime);
            var name = display.Trim();
            if (_app.Profile.Saved && name.Length >= HomeView.MinNameLength)
            {
                _app.Home.LastName = name;
                RememberName(name);
            }
        }

        /// <param name="back">Where Back leads: Home from the Trophies tab, the profile from its medals.</param>
        private async void OpenAchievements(string name, string? server, Action back)
        {
            CloseView();
            _screen = Screen.Home;
            var achievements = _app.Achievements;
            var achievementsRoot = _shell.Show(_shell.Catalog.Achievements);
            var achievementsView = new AchievementsView(achievementsRoot, achievements, back);
            achievementsView.Retry = () => _ = achievements.RefreshAsync(_app.Lifetime);
            Hulla.Presentation.Navigation.SegmentBar.Mount(achievementsRoot, TrophiesSegments(name, server), "achievements");
            TabTop(achievementsRoot, Hulla.Presentation.Navigation.NavTab.Trophies);
            _view = achievementsView;
            _shell.ShowNav(Hulla.Presentation.Navigation.NavTab.Trophies);
            await achievements.RefreshAsync(_app.Lifetime);
        }

        private async Awaitable<bool> SignedInAsync(string name, string? server)
        {
            ApplyServer(server);
            var signedIn = await _app.Home.SignInAsync(name, _app.Lifetime);
            var ok = signedIn.IsOk;
            if (ok)
            {
                RememberName(name);
                SyncContent();
                SyncAge();
                RegisterPush();
                // A first sign-in (a new player's first room) fills Home's coins and level for the way back.
                _ = _app.Progress.RefreshAsync(LocalOffsetMinutes(), _app.Lifetime);
                StartPurchases();
                StartAds();
                AfterSignIn();
            }
            else
            {
                ShowErrorHere(signedIn.Error.Code);
            }

            return ok;
        }

        /// <summary>The account the once-per-sign-in work last ran for.</summary>
        private string? _signedInUser;

        /// <summary>
        /// Once per signed-in account, however the sign-in happened (at launch, from a tab, with a first
        /// room): the tab badges load, and a tutorial bonus earned before any account existed is claimed.
        /// </summary>
        private void AfterSignIn()
        {
            var user = _app.Sessions.Current?.UserId;
            if (user == null || user == _signedInUser)
            {
                return;
            }

            _signedInUser = user;
            TrackSignIn();
            RefreshBadgeCounts();
            if (_app.Store.GetInt(TutorialBonusDueKey, 0) == 1)
            {
                PayTutorial();
            }

            if (_app.Store.GetInt(RungTutorialBonusDueKey, 0) == 1)
            {
                PayTutorial(RungGame);
            }
        }

        /// <summary>
        /// Reads what the tab badges count (friend requests, claimable missions and pass tiers), so they
        /// show without each screen having been opened: after sign-in and after every round.
        /// </summary>
        private async void RefreshBadgeCounts(float afterSeconds = 0f)
        {
            if (_app.Sessions.Current == null)
            {
                return;
            }

            try
            {
                if (afterSeconds > 0f)
                {
                    // A round end already sends several calls at once; these can wait a moment.
                    await Awaitable.WaitForSecondsAsync(afterSeconds, _app.Lifetime);
                }

                await _app.Missions.RefreshAsync(LocalOffsetMinutes(), _app.Lifetime);
                if (_app.RemoteConfig.Shop)
                {
                    await _app.Pass.RefreshAsync(_app.Lifetime);
                }

                // The table's Add chips read the friends list at round end; elsewhere the badge needs it.
                if (_app.Session?.Table == null)
                {
                    await _app.Friends.RefreshAsync(_app.Lifetime);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        /// <summary>The phone's push token goes to the server for the signed-in player (GDD 10.10).</summary>
        private void RegisterPush()
        {
            var player = _app.Sessions.Current;
            if (player != null)
            {
                _app.PushRegistration?.SignedIn(player.UserId, _app.Lifetime);
            }
        }

        /// <summary>Newer signed content downloads once a launch, in the background, for the next launch (ADR-0011).</summary>
        private async void SyncContent()
        {
            if (_contentSynced)
            {
                return;
            }

            _contentSynced = true;
            try
            {
                if (await _app.Content.SyncAsync(_app.Lifetime) == ContentSyncOutcome.Unavailable)
                {
                    _contentSynced = false;
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        /// <summary>A returning player is signed in at launch so Home can show friends' tables (GDD 14.10).</summary>
        /// <summary>
        /// The server's switches arrive after the first sign-in of a launch, whichever way it happens: a new
        /// player, an invite link or Quick Play sign in without <see cref="SignInQuietly"/>, and before this
        /// they kept the built-in defaults (Rung "coming soon") until the next launch. The quiet path loads
        /// them itself, before the rest of its work.
        /// </summary>
        private async void OnSignedIn()
        {
            if (_quietSignIn || _configLoading || _app.RemoteConfig.Loaded)
            {
                return;
            }

            _configLoading = true;
            try
            {
                await _app.RemoteConfig.RefreshAsync(UnityEngine.Application.version, "*", _app.Lifetime);
            }
            finally
            {
                _configLoading = false;
            }

            if (_app.RemoteConfig.Loaded)
            {
                ApplyRemoteConfig();
            }
        }

        private bool _quietSignIn;
        private bool _configLoading;

        private async void SignInQuietly()
        {
            Result<PlayerSession> signedIn;
            _quietSignIn = true;
            try
            {
                signedIn = await _app.Home.SignInAsync(_app.Home.LastName, _app.Lifetime);
            }
            finally
            {
                _signInSettled = true;
                _quietSignIn = false;
            }

            if (signedIn.IsOk)
            {
                SyncContent();
                SyncAge();
                RegisterPush();
                await _app.RemoteConfig.RefreshAsync(UnityEngine.Application.version, "*", _app.Lifetime);
                ApplyRemoteConfig();
                AfterSignIn();
                await _app.Progress.RefreshAsync(LocalOffsetMinutes(), _app.Lifetime);
                await _app.DailyReward.RefreshAsync(LocalOffsetMinutes(), _app.Lifetime);
            }

            if (signedIn.IsOk && _view is HomeView shown)
            {
                RefreshRejoin(shown);
            }

            if (signedIn.IsOk && _screen == Screen.Home)
            {
                _app.HomeFriends.Active = true;
                _app.HomeFriends.RefreshSoon();
            }
        }

        /// <summary>
        /// The server's switches (GDD 22.5, 20.15): an old client is asked once a launch to update (the
        /// server already refuses its joins); maintenance or a Quick Play switch-off rests Play now.
        /// </summary>
        private void ApplyRemoteConfig()
        {
            var config = _app.RemoteConfig;
            _app.Packs.UseRemoteRoot(config.Current.Text("content_cdn_url", ""));
            AskToUpdate(config.UpdateFor(UnityEngine.Application.version));

            // The config arrives after the first Home is drawn: Rung's card and the game pick follow it.
            Hulla.Presentation.Navigation.GamePick.Enabled = config.Rung;
            if (_view is HomeView home)
            {
                home.SetQuickPlay(config.QuickPlay, QuickPlayNote());
                home.RungLive = config.Rung;
            }
        }

        /// <summary>
        /// A tap on Rung's "Coming soon" card: the switches are asked for again (signing in first if
        /// needed), and a server that still can't be reached says so in the pill.
        /// </summary>
        private async void RetryRemoteConfig()
        {
            if (_configLoading)
            {
                return;
            }

            _configLoading = true;
            bool reached;
            try
            {
                var signedIn = await _app.Home.SignInAsync(_app.Home.LastName, _app.Lifetime);
                _app.Home.ClearError();
                reached = signedIn.IsOk && await _app.RemoteConfig.RefreshAsync(UnityEngine.Application.version, "*", _app.Lifetime);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                _configLoading = false;
            }

            if (reached)
            {
                ApplyRemoteConfig();
                return;
            }

            ShowBriefly(UiText.ServerUnreachable, tone: BannerTone.Error);
        }

        /// <summary>An empty list's one action (GDD 14.13): four-seat Quick Play, unless the server has rested it.</summary>
        private Action? PlayNowFrom(string name, string? server) =>
            _app.RemoteConfig.QuickPlay ? () =>
            {
                if (CurrentGame() == HomeView.Rung)
                {
                    OnQuickPlayRung(name, "rung", server);
                }
                else
                {
                    OnQuickPlay(name, 4, server);
                }
            } : null;

        private string? QuickPlayNote()
        {
            var config = _app.RemoteConfig;
            return config.Maintenance ? UiText.MaintenanceNote(config.MaintenanceUntilMs, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                : config.QuickPlay ? null : Strings.Text("config.quick_play_off");
        }


        /// <summary>Days since 1970 on this phone's calendar: a suggested update is offered at most once a day.</summary>
        private const string UpdateSuggestedDayKey = "update_suggested_day";

        /// <summary>
        /// An update the server requires locks the app behind a sheet with only Update (owner, 11 Dec): the
        /// server already refuses this build's joins. A suggested one (the config's suggested_client_version)
        /// is a sheet the player may put off, shown at most once a day.
        /// </summary>
        private void AskToUpdate(Hulla.Application.ViewModels.UpdateNeed need)
        {
            if (need == Hulla.Application.ViewModels.UpdateNeed.None || _updateAsked)
            {
                return;
            }

            var required = need == Hulla.Application.ViewModels.UpdateNeed.Required;
            var today = (int)(DateTime.Now.Date - new DateTime(1970, 1, 1)).TotalDays;
            if (!required && _app.Store.GetInt(UpdateSuggestedDayKey, -1) == today)
            {
                return;
            }

            _updateAsked = true;
            var panel = Hulla.Presentation.Navigation.Sheet.Open(_shell.Root, Strings.Text(required ? "config.update_required_title" : "config.update_suggested_title"), closeOnDim: !required);
            panel.name = required ? "update-required" : "update-suggested";
            if (required)
            {
                // Its own name, so a later sheet (which closes "the" sheet) never lifts the lock.
                panel.parent.name = "update-gate";
            }

            panel.Add(Hulla.Presentation.Navigation.Sheet.Line(Strings.Text(required ? "config.update_required_line" : "config.update_suggested_line")));
            var answers = Hulla.Presentation.Navigation.Sheet.Answers(panel);
            if (!required)
            {
                _app.Store.SetInt(UpdateSuggestedDayKey, today);
                _app.Store.Save();
                answers.Add(Hulla.Presentation.Navigation.Sheet.Button(UiText.NotNow, () => Hulla.Presentation.Navigation.Sheet.Close(panel)));
            }

            // A required update keeps its sheet open after the store opens: coming back without updating finds it still there.
            answers.Add(Hulla.Presentation.Navigation.Sheet.Button(Strings.Text("config.update"), () =>
            {
                if (!required)
                {
                    Hulla.Presentation.Navigation.Sheet.Close(panel);
                }

                OpenStore();
            }, "yes"));
        }

        /// <summary>The store page: the config's update_url, else this app on the phone's own store.</summary>
        private void OpenStore() =>
            UnityEngine.Application.OpenURL(_app.RemoteConfig.Current.Text("update_url", StorePage(UnityEngine.Application.platform)));

        /// <summary>The app's page on the platform's store: the App Store on Apple devices, Google Play elsewhere.</summary>
        internal static string StorePage(RuntimePlatform platform) =>
            platform == RuntimePlatform.IPhonePlayer || platform == RuntimePlatform.OSXPlayer || platform == RuntimePlatform.OSXEditor
                ? "https://apps.apple.com/app/id" + AppConfig.AppStoreId
                : "market://details?id=" + UnityEngine.Application.identifier;

        /// <summary>"Lahori Lion 42": a friendly starting name the player can change (GDD 17.2).</summary>
        /// <summary>
        /// First launch, step one (design: First launch): a generated name on a plate with Another and
        /// Type my own; Continue is the one yellow button. The two-character guard shows under the field.
        /// </summary>
        private void AskName(Action next)
        {
            var plate = _shell.ShowGate(UiText.YourName);
            // The hulla mark over the card, which sits a little higher (UI audit, 1 Dec).
            var mark = new UnityEngine.UIElements.VisualElement { pickingMode = UnityEngine.UIElements.PickingMode.Ignore };
            mark.AddToClassList("gate__mark");
            plate.parent.Insert(0, mark);
            plate.parent.AddToClassList("gate--name");
            plate.Add(Line(UiText.ChangeAnyTime, "gate__line"));
            var field = new UnityEngine.UIElements.TextField { maxLength = 16, value = _app.Home.LastName };
            field.AddToClassList("gate__name");
            field.isReadOnly = true;
            plate.Add(field);
            var guard = Line("", "gate__guard");
            var row = new UnityEngine.UIElements.VisualElement();
            row.AddToClassList("gate__row");
            var another = new UnityEngine.UIElements.Button(() =>
            {
                field.isReadOnly = true;
                field.value = GeneratedName();
                guard.text = "";
            }) { text = UiText.AnotherName };
            another.AddToClassList("gate__small");
            another.Add(GateIcon(Hulla.Presentation.Theme.ChunkyIconKind.Refresh));
            row.Add(another);
            var own = new UnityEngine.UIElements.Button(() =>
            {
                field.isReadOnly = false;
                field.value = "";
                field.Focus();
            }) { text = UiText.TypeMyOwn };
            own.AddToClassList("gate__small");
            own.Add(GateIcon(Hulla.Presentation.Theme.ChunkyIconKind.Pencil));
            row.Add(own);
            plate.Add(row);
            plate.Add(guard);
            var go = new UnityEngine.UIElements.Button(() =>
            {
                var name = field.value.Trim();
                if (name.Length < HomeView.MinNameLength)
                {
                    guard.text = UiText.NameTooShort;
                    return;
                }

                _app.Home.LastName = name;
                RememberName(name);
                _shell.CloseGate();
                if (_view is HomeView home)
                {
                    ShowHome();
                }

                next();
            }) { text = UiText.Continue };
            go.AddToClassList("gate__go");
            plate.Add(go);
        }

        /// <summary>First launch, step two: "Do you know Bhabhi?" with two round answers.</summary>
        private void AskBhabhi() =>
            AskKnowGame(TutorialText.Gate, TutorialText.GateYes, TutorialText.GateNo, new[] { "JD", "KS", "QH" }, MarkTutorialSeen, () => StartTutorial(false));

        /// <summary>
        /// "Do you know this game?" as one bottom sheet for both games, wherever it is asked (owner, 9 Dec:
        /// a popup from the bottom, not a full screen): a fan of three cards drawn with the table's own
        /// faces, "I know it" on the left and the way in on the right. One question, no second
        /// refresher question: How to play starts the tutorial again.
        /// </summary>
        private void AskKnowGame(string question, string knowText, string teachText, string[] faces, Action know, Action teach)
        {
            var panel = Hulla.Presentation.Navigation.Sheet.Open(_shell.Root, question, closeOnDim: false);
            panel.AddToClassList("know-sheet");
            var fan = new UnityEngine.UIElements.VisualElement { pickingMode = UnityEngine.UIElements.PickingMode.Ignore };
            fan.AddToClassList("know-sheet__fan");
            for (var i = 0; i < faces.Length; i++)
            {
                var card = new Hulla.Presentation.TableKit.CardElement().Show(faces[i]);
                card.AddToClassList("gate__card");
                card.AddToClassList("know-sheet__card");
                card.AddToClassList("know-sheet__card--" + i);
                card.pickingMode = UnityEngine.UIElements.PickingMode.Ignore;
                fan.Add(card);
            }

            panel.Add(fan);
            var answers = Hulla.Presentation.Navigation.Sheet.Answers(panel);
            answers.Add(Hulla.Presentation.Navigation.Sheet.Button(knowText, () =>
            {
                Hulla.Presentation.Navigation.Sheet.Close(panel);
                know();
            }));
            answers.Add(Hulla.Presentation.Navigation.Sheet.Button(teachText, () =>
            {
                Hulla.Presentation.Navigation.Sheet.Close(panel);
                teach();
            }, "yes"));
        }

        /// <summary>A small icon after the word on a first-launch choice (design: First launch).</summary>
        private static UnityEngine.UIElements.VisualElement GateIcon(Hulla.Presentation.Theme.ChunkyIconKind kind)
        {
            var icon = new Hulla.Presentation.Theme.ChunkyIcon(kind);
            icon.AddToClassList("gate__icon");
            return icon;
        }

        private static UnityEngine.UIElements.Label Line(string text, string cls)
        {
            var label = new UnityEngine.UIElements.Label(text);
            label.AddToClassList(cls);
            return label;
        }

        private static string GeneratedName() =>
            UiText.NamePlaces[UnityEngine.Random.Range(0, UiText.NamePlaces.Length)] + " "
            + UiText.NameAnimals[UnityEngine.Random.Range(0, UiText.NameAnimals.Length)] + " "
            + UnityEngine.Random.Range(10, 100);

        private static void RememberName(string name)
        {
            PlayerPrefs.SetString(Hulla.Infrastructure.Settings.DeviceProfile.Key(NamePrefKey), name.Trim());
            PlayerPrefs.Save();
        }

        /// <summary>The app went to the background or came back: friends see Away meanwhile (GDD 10.4).</summary>
        public void SetAway(bool away)
        {
            if (away)
            {
                TrackPerf();
                _app.Analytics.Flush();
            }
            else
            {
                OpenFromPush();
            }

            // Voice leaves while a phone app is in the background and comes back by itself (docs/design/voice-ux.md).
            // A desktop window reports a pause whenever it loses focus, so it keeps its voice.
            if (UnityEngine.Application.isMobilePlatform)
            {
                _app.Session?.Table?.Voice.SetBackground(away);
            }
            if (_app.Sessions.Current != null)
            {
                _ = _app.Social.SetAwayAsync(away, _app.Lifetime);
                if (!away && !_app.Sessions.IsConnected)
                {
                    // iOS closes the socket while suspended without always raising Closed.
                    OnDisconnected();
                }
            }
        }

        /// <summary>Retry on a failed search, Keep searching on a Ranked one that found nobody in time.</summary>
        private async void SearchAgain()
        {
            // The socket may be the thing that failed: it is reopened first. Still down, the search stays stopped.
            if (!(await _app.Home.SignInAsync(_app.Home.LastName, _app.Lifetime)).IsOk)
            {
                _app.Home.ClearError();
                return;
            }

            if (_screen == Screen.QuickPlay && _app.QuickPlay.Stopped)
            {
                await _app.QuickPlay.RetryAsync(_app.Lifetime);
            }
        }

        private async void CancelQuickPlay()
        {
            _app.Analytics.Track(AnalyticsEvents.MatchSearch(_app.QuickPlay.Seats, _app.QuickPlay.Elapsed, "abandoned"));
            await _app.QuickPlay.CancelAsync();
            ShowHome();
        }

        private async void OnQuickPlayFound(TableTicket ticket)
        {
            _app.Analytics.Track(AnalyticsEvents.MatchSearch(_app.QuickPlay.Seats, _app.QuickPlay.Elapsed, _app.QuickPlay.WithBots ? "backfilled" : "humans"));
            await EnterAsync(Result<TableTicket>.Ok(ticket), quickPlay: !_app.QuickPlay.Ranked);
        }

        private void ApplyServer(string? server)
        {
            if (server == null)
            {
                return;
            }

            var config = AppConfig.WithServer(server);
            PlayerPrefs.SetString(AppConfig.ServerPrefKey, config.Address);
            PlayerPrefs.SetString(AppConfig.ServerKeyPrefKey, config.ServerKey);
            PlayerPrefs.Save();
            _app.UseServer(config);
        }

        private async Awaitable EnterAsync(Result<TableTicket> ticket, bool quickPlay = false)
        {
            _quickPlayTable = quickPlay;
            var invitedAt = _inviteLinkAt;
            _inviteLinkAt = null;
            var via = _joinVia;
            _joinVia = null;
            if (ticket.IsOk)
            {
                RememberName(_app.Home.LastName);
            }

            var player = _app.Sessions.Current;
            if (!ticket.IsOk)
            {
                // "home.busy" is a second tap while the first is still on its way: nothing to say.
                if (ticket.Error.Code != "home.busy")
                {
                    // A search that was dropped for this join has nothing left to show.
                    if (_screen == Screen.QuickPlay)
                    {
                        ShowHome();
                    }

                    // A join from a link or a tapped notification was not asked for on Home, so its refusal
                    // goes in the pill at the top, where the player looks after coming in from outside.
                    if (invitedAt != null)
                    {
                        _app.Home.ClearError();
                        ShowBriefly(UiText.Error(ticket.Error.Code), tone: BannerTone.Error);
                    }
                    else
                    {
                        ShowErrorHere(ticket.Error.Code);
                    }
                }

                // A first launch that came in on a link which failed: the first questions now.
                FirstStepsOnHome();
                return;
            }

            if (player == null)
            {
                return;
            }

            AfterSignIn();
            var session = _app.BeginSession(player);
            StopFollowing(session.Table);
            var table = session.BeginTable(ticket.Value);
            table.Client.Model.SetSort(_app.Settings.HandSort == HandSort.RankThenSuit ? CardOrder.CompareByRank : CardOrder.Compare);
            table.Client.Model.Changed += FollowModel;
            _tracker?.Dispose();
            _tracker = new AnalyticsTracker(_app.Analytics, table.Client, IsFriend);
            var entered = await _app.Tables.EnterAsync(ticket.Value, table.Lifetime);
            if (!entered.IsOk)
            {
                Debug.LogWarning($"could not enter the table: {entered.Error}");
                EndTable();
                // On a tab screen (Friends, Shop) the player stays there and the pill says why; from Home or a
                // search the way back is Home, which shows the refusal in its own place.
                if (_screen != Screen.Home || _view == null || _view is HomeView)
                {
                    ShowHome();
                }

                if (invitedAt != null)
                {
                    _app.Home.ClearError();
                    ShowBriefly(UiText.Error(entered.Error.Code), tone: BannerTone.Error);
                }
                else
                {
                    ShowErrorHere(entered.Error.Code);
                }

                return;
            }

            FollowModel();
            if (!ticket.Value.IsMatchmade && !ticket.Value.AsSpectator)
            {
                PlayerPrefs.SetString(Hulla.Infrastructure.Settings.DeviceProfile.Key(LastTableCodeKey), ticket.Value.Code);
                PlayerPrefs.SetString(Hulla.Infrastructure.Settings.DeviceProfile.Key(LastTableAtKey), DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString());
                PlayerPrefs.Save();
            }

            if (invitedAt != null)
            {
                _app.Analytics.Track(AnalyticsEvents.InviteSeated(Time.realtimeSinceStartup - invitedAt.Value));
            }

            var mode = table.Client.Model.Mode;
            _app.Analytics.Track(AnalyticsEvents.TableJoin(
                ticket.Value.AsSpectator ? "watch"
                    : invitedAt != null ? "link"
                    : quickPlay ? "quick_play"
                    : mode == TableMode.Ranked ? "ranked"
                    : via ?? "code",
                mode == TableMode.Ranked ? "ranked" : mode == TableMode.Public ? "public" : "private",
                ticket.Value.AsSpectator));

            await _app.TableChat.JoinAsync(ticket.Value.MatchId, table.Lifetime);
            await _app.Mutes.RefreshAsync(table.Lifetime);
        }

        private void Leave() => LeaveWith(null);

        /// <summary>True while a leave is on its way, so a second one (a model change on a closed table) does nothing.</summary>
        private bool _leaving;

        /// <param name="notice">Why the player is back on Home when they did not ask to leave; null when they did.</param>
        private async void LeaveWith(string? notice)
        {
            if (_leaving)
            {
                return;
            }

            _leaving = true;
            bool betweenRounds;
            try
            {
                // Leaving mid-round keeps the table on Home to rejoin; leaving between rounds is final.
                if (_app.Session?.Table?.Client.Model.InRound != true)
                {
                    ForgetLastTable();
                }

                var leaving = _app.Session?.Table?.Client.Model;
                // Back to the page of the game the room was playing, which the host may have switched
                // since the room was opened (UI audit, 9 Dec).
                if (_returnPage != null && leaving != null)
                {
                    _returnPage = leaving.IsRung ? HomeView.Rung : HomeView.Thulla;
                }

                _tracker?.Left(leaving?.RemovedByHost == true ? "removed" : leaving?.Closed == true ? "closed" : "left");
                var voice = _app.Session?.Table?.Voice;
                if (voice != null)
                {
                    await voice.HangUpAsync();
                }

                await _app.TableChat.LeaveAsync();
                await _app.Tables.LeaveAsync();
                betweenRounds = _app.Session?.Table?.Client.Model.InRound != true;
                EndTable();
            }
            finally
            {
                _leaving = false;
            }

            var firstSteps = _firstStepsOnHome || _rungTutorialOnHome;
            ShowHome();
            if (notice != null)
            {
                ShowBriefly(notice);
            }

            // The first questions of a player who came in on a link are enough for one return.
            if (firstSteps)
            {
                return;
            }

            if (betweenRounds && InterstitialAfterLeaving())
            {
                return;
            }

            if (!AskForPushIfDue())
            {
                OfferWelcomePrompt();
            }
        }

        /// <summary>
        /// After the first live round (GDD 17.2 step 6), one soft prompt per return to Home: keep your
        /// progress with a phone number, then play with your group.
        /// </summary>
        private async void OfferWelcomePrompt()
        {
            var name = _app.Home.LastName;
            await _app.Phone.RefreshAsync(_app.Lifetime);
            var linked = _app.Phone.Current == PhoneViewModel.Stage.Linked;
            if (_screen != Screen.Home)
            {
                return;
            }

            switch (_app.WelcomePrompts.Next(linked))
            {
                case WelcomePrompts.Prompt.KeepProgress:
                    _shell.ShowDialog(Strings.Text("welcome.keep_progress"), Strings.Text("welcome.add_phone"), UiText.NotNow, OpenPhone, () => { });
                    break;
                case WelcomePrompts.Prompt.Invite:
                    // The room is for the game the player just played (or the page they are on), and says so.
                    var rung = CurrentGame() == HomeView.Rung;
                    _shell.ShowDialog(Strings.Format(Strings.Text("welcome.invite"), rung ? UiText.GameRung : UiText.GameThulla), UiText.CreateRoom, UiText.NotNow,
                        () =>
                        {
                            if (rung)
                            {
                                OnCreateRung(name, (_view as HomeView)?.RungSet ?? "rung", null);
                            }
                            else
                            {
                                OnCreate(name, null);
                            }
                        },
                        () => { });
                    break;
            }
        }

        /// <summary>Ends the table on screen and takes this flow's listeners off it.</summary>
        private void EndTable()
        {
            StopFollowing(_app.Session?.Table);
            _tracker?.Dispose();
            _tracker = null;
            _app.Session?.EndTable();
        }

        /// <summary>The table model and its voice no longer drive the screens.</summary>
        private void StopFollowing(TableScope? table)
        {
            if (table == null)
            {
                return;
            }

            table.Client.Model.Changed -= FollowModel;
            table.Voice.Changed -= DuckForVoice;
        }

        /// <summary>Table sounds duck while someone else talks (GDD 11.4), whichever game's table shows.</summary>
        private void DuckForVoice() =>
            _sounds.Ducked = (_tableView != null || _rungView != null) && _app.Session?.Table?.Voice.OthersSpeaking == true;

        /// <summary>One listener per table's voice, however often its table view is rebuilt.</summary>
        private void FollowVoice(Hulla.Application.Voice.VoiceController voice)
        {
            voice.Changed -= DuckForVoice;
            voice.Changed += DuckForVoice;
        }

        /// <returns>The code of the table the player left mid-round in the last 30 minutes, else null.</returns>
        private static string? LastTableCode()
        {
            var code = PlayerPrefs.GetString(Hulla.Infrastructure.Settings.DeviceProfile.Key(LastTableCodeKey), "");
            if (code.Length == 0 || !long.TryParse(PlayerPrefs.GetString(Hulla.Infrastructure.Settings.DeviceProfile.Key(LastTableAtKey), ""), out var at))
            {
                return null;
            }

            return DateTimeOffset.UtcNow.ToUnixTimeSeconds() - at <= RejoinWindowSeconds ? code : null;
        }

        private static void ForgetLastTable()
        {
            PlayerPrefs.DeleteKey(Hulla.Infrastructure.Settings.DeviceProfile.Key(LastTableCodeKey));
            PlayerPrefs.DeleteKey(Hulla.Infrastructure.Settings.DeviceProfile.Key(LastTableAtKey));
            PlayerPrefs.Save();
        }

        /// <summary>Back to the table the player left: the server gives them their seat back (R46).</summary>
        private async void Rejoin(HomeView home, string code)
        {
            var ticket = await _app.Home.JoinAsync(_app.Home.LastName, code, _app.Lifetime);
            if (!ticket.IsOk)
            {
                // The table has closed; the home screen shows why.
                ForgetLastTable();
                home.ShowRejoin(null, null);
                return;
            }

            _joinVia = "rejoin";
            await EnterAsync(ticket);
        }

        /// <summary>
        /// Rejoin stays on Home while the server still holds the player's seat, Quick Play included
        /// (GDD 9.8): until the round they left ends and the seat is given up or the table closes.
        /// </summary>
        private async void RefreshRejoin(HomeView home)
        {
            TableTicket? mine;
            try
            {
                mine = await _app.Home.FindMineAsync(_app.Lifetime);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (mine != null && _view == home)
            {
                home.ShowRejoin(mine.Code, () =>
                {
                    _joinVia = "rejoin";
                    _ = EnterAsync(Result<TableTicket>.Ok(mine));
                });
            }
        }

        /// <summary>A tapped notification (GDD 10.10) opens its screen; an invite joins like a link.</summary>
        private void OpenFromPush()
        {
            var tap = PushTap.From(_app.PushDevice.TakeOpenedData());
            if (tap == null)
            {
                return;
            }

            _app.Analytics.Track(AnalyticsEvents.PushOpen(tap.Value.Route switch
            {
                PushRoute.Lobby => "lobby",
                PushRoute.Friends => "friends",
                PushRoute.Pass => "pass",
                _ => "home",
            }));
            if (tap.Value.Route == PushRoute.Lobby)
            {
                _app.Links.Receive(InviteLink.For(tap.Value.Code!), Time.realtimeSinceStartup);
                return;
            }

            // A tap on a friend or reward notice never pulls the player away from a table.
            if (_screen == Screen.Table || _screen == Screen.Lobby || _screen == Screen.QuickPlay)
            {
                return;
            }

            switch (tap.Value.Route)
            {
                case PushRoute.Friends:
                    OnFriends(_app.Home.LastName, null);
                    break;
                case PushRoute.Pass:
                    OnPass(_app.Home.LastName, null);
                    break;
                default:
                    ShowHome();
                    break;
            }
        }

        /// <summary>The one-line ask before the system's notification dialog (PushPrompt has the timing).</summary>
        /// <returns>True when the ask was shown.</returns>
        private bool AskForPushIfDue()
        {
            var now = DateTimeOffset.Now;
            var day = (int)((now.ToUnixTimeSeconds() + (long)now.Offset.TotalSeconds) / 86400);
            if (!_app.PushPrompt.ShouldAsk(_app.PushDevice.CanAsk, day))
            {
                return false;
            }

            _app.PushPrompt.Asked(day);
            _shell.ShowDialog(
                PushText.AskTitle,
                PushText.AskYes,
                PushText.AskNo,
                () =>
                {
                    _app.Analytics.Track(AnalyticsEvents.PushPrompt("yes"));
                    _app.PushDevice.Ask(_ => { });
                },
                () => _app.Analytics.Track(AnalyticsEvents.PushPrompt("no")));
            return true;
        }

        /// <summary>
        /// The socket dropped (a locked phone, a network change). At a table the screen stays and the
        /// client reconnects and rejoins inside the server's 30 s window (GDD R43); the server answers
        /// with table_state and any open turn_start. Away from a table the socket is simply reopened.
        /// </summary>
        private async void OnDisconnected()
        {
            if (_reconnecting)
            {
                return;
            }

            _reconnecting = true;
            var table = _app.Session?.Table;
            try
            {
                if (table == null)
                {
                    var reopened = await _app.Sessions.ReconnectAsync(_app.Lifetime);
                    // A search lost its ticket with the socket: ask again, or say the search stopped.
                    if (_screen == Screen.QuickPlay)
                    {
                        if (reopened.IsOk)
                        {
                            await _app.QuickPlay.ResumeAsync(_app.Lifetime);
                        }
                        else
                        {
                            _app.QuickPlay.ConnectionLost(reopened.Error.Code);
                        }
                    }

                    return;
                }

                _shell.SetBanner(UiText.Reconnecting);
                var started = Time.realtimeSinceStartup;
                var deadline = started + ReconnectWindowSeconds;
                while (Time.realtimeSinceStartup < deadline && _app.Session?.Table == table)
                {
                    var socket = await _app.Sessions.ReconnectAsync(table.Lifetime);
                    var rejoin = table.Ticket.WithResume(table.Client.Model.ResumeToken);
                    if (socket.IsOk && (await _app.Tables.EnterAsync(rejoin, table.Lifetime)).IsOk)
                    {
                        await _app.TableChat.JoinAsync(table.Ticket.MatchId, table.Lifetime);
                        _app.Analytics.Track(AnalyticsEvents.Reconnect("rejoined", Time.realtimeSinceStartup - started));
                        _shell.SetBanner(null);
                        return;
                    }

                    await Awaitable.WaitForSecondsAsync(RetrySeconds, table.Lifetime);
                }

                _shell.SetBanner(null);
                _app.Analytics.Track(AnalyticsEvents.Reconnect("gave_up", Time.realtimeSinceStartup - started));
                if (_app.Session?.Table == table)
                {
                    EndTable();
                    ShowHome();
                    // Home offers Rejoin while the seat is held; the pill says why the table went away.
                    ShowBriefly(UiText.ConnectionLost, tone: BannerTone.Error);
                }
            }
            catch (OperationCanceledException)
            {
                _shell.SetBanner(null);
            }
            finally
            {
                _reconnecting = false;
            }
        }

        /// <summary>The host removed this watcher (GDD 7.7): back on Home with the reason in plain words.</summary>
        private async void ShowRemovedByHost()
        {
            var text = UiText.RemovedByHost;
            _shell.SetBanner(text);
            await Awaitable.WaitForSecondsAsync(5f);
            if (UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Label>(_shell.Root, "shell-banner")?.text == text)
            {
                _shell.SetBanner(null);
            }
        }

        private void FollowModel()
        {
            var client = _app.Session?.Table?.Client;
            if (client == null)
            {
                return;
            }

            var model = client.Model;
            if (model.Closed)
            {
                LeaveWith(UiText.TableClosed);
                return;
            }

            if (model.RemovedByHost)
            {
                if (!_leaving)
                {
                    Leave();
                    ShowRemovedByHost();
                }

                return;
            }

            if (model.Seats.Count == 0)
            {
                return;
            }

            // A Thulla round or a Rung deal has ended: both get the reward line and the same follow-ups.
            var endedRound = model.IsRung ? model.Rung.LastResult?.RoundId : model.LastResult?.RoundId;
            if (endedRound != null && endedRound != _friendsForRound)
            {
                _friendsForRound = endedRound;
                RememberGame(model.IsRung);
                ShowReward(endedRound);
                _app.PushPrompt.RoundFinished();
                OfferFriends();
                // The round moved missions, the pass and the player's own numbers.
                _profileStale = true;
                RefreshBadgeCounts(3f);
                if (!model.IsRung)
                {
                    new ThullaHints(_app.Store).RoundEnded();
                    OfferBigThulla(client);
                }
            }

            if (_rungSetOnEnter is Preset chosen && model.IsHost && model.IsRung)
            {
                // The room was opened from Rung's page with another rule set: the host sets it once.
                _rungSetOnEnter = null;
                client.SetRules(new RulesSelection { GameId = GameId.Rung, Preset = chosen });
            }

            if (model.IsRung && FirstLaunch.AskRung(RungTutorialSeen, !model.Spectating && model.MySeat != null, model.InRound))
            {
                // Asked once, in the lobby or between deals; shown after this call has put the right screen
                // up, which clears it.
                MarkRungTutorialSeen();
                _shell.Root.schedule.Execute(AskRungAtTable);
            }

            var wanted = model.ShowsTable ? Screen.Table : Screen.Lobby;
            // The table on screen must be the one for the game the room plays now.
            var rightTable = wanted != Screen.Table || model.IsRung == (_rungView != null);
            if (wanted == _screen && rightTable)
            {
                return;
            }

            CloseView();
            _screen = wanted;
            _shell.HideNav();
            if (wanted == Screen.Lobby)
            {
                _lobbyView = new LobbyView(_shell.Show(_shell.Catalog.Lobby), client, () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Leave, code => ShareCode(code, client.Model.IsRung), text => _app.TableChat.SendAsync(text, _app.Lifetime), () => client.Model.IsRung ? Hulla.Games.Rung.RungRulesEditor.Summary(client.Model) : ThullaRulesEditor.Summary(client.Model, _app.Presets), () => OpenRulesEditor(client), () => OpenRules(null));
                _lobbyView.RungOffered = _app.RemoteConfig.Rung || client.Model.IsRung;
                _lobbyView.Rules = () => client.Model.IsRung ? Hulla.Games.Rung.RungRulesEditor.LobbyRules(client.Model) : ThullaRulesEditor.LobbyRules(client.Model, _app.Presets);
                _lobbyView.IsMuted = _app.Mutes.IsMuted;
                _lobbyView.OwnsEmotePack = OwnsEmotePack;
                LoadEmotePacks();
                _lobbyView.SeatSpectator = client.SeatSpectator;
                _lobbyView.SetMuted = (id, muted) => _ = _app.Mutes.SetAsync(id, muted, _app.Lifetime);
                _lobbyView.UseChat(_app.Chat);
                if (_app.Session?.Table is { } lobbyTable)
                {
                    _lobbyView.UseVoice(lobbyTable.Voice);
                }

                if (client.Model.IsPrivate)
                {
                    _lobbyView.UseInvites(FriendsToInviteAsync, InviteAsync);
                }
                _view = _lobbyView;
                return;
            }

            client.Events.Clear();
            if (model.IsRung)
            {
                var settings = _app.Settings;
                _rungView = new Hulla.Games.Rung.RungTableView(_shell.Show(_shell.Catalog.Table), client, _app.Chat, () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Leave, _sounds, settings.ReduceMotion, settings.OneTapPlay, OpenSettings, OpenRules, text => _app.TableChat.SendAsync(text, _app.Lifetime));
                _rungView.ApplySettings(settings.OneTapPlay, settings.ReduceMotion, settings.LargeCards, settings.Haptics);
                _rungView.TurnBuzz = settings.TurnBuzz;
                _rungView.UseEmotePacks(OwnsEmotePack);
                LoadEmotePacks();
                _rungView.UseMutes(_app.Mutes.IsMuted, (id, muted) => _ = _app.Mutes.SetAsync(id, muted, _app.Lifetime));
                if (_app.Session?.Table is { } rungTable)
                {
                    // The same voice room as the lobby and as Thulla before it: the match never changed.
                    var voice = rungTable.Voice;
                    _rungView.UseVoice(voice);
                    _rungView.UseVoiceLevels(voice.PeerVolume, voice.SetPeerVolume);
                    FollowVoice(voice);
                }

                _rungView.UseModeration(BlockPlayer, (id, reason, done) => ReportPlayer(client, id, reason, done));
                _rungView.LookUpProfile = LookUpProfileAsync;
                _rungView.SeatSpectator = client.SeatSpectator;
                _rungView.RemoveSpectator = client.RemoveSpectator;
                // What Thulla's table has too: invite from the menu, Share and the fair deal.
                _rungView.InviteFromTable = () => ShareCode(client.Model.Code, true);
                _rungView.UseShare(() => AskShareRatio(client));
                _rungView.UseFairness(ExplainFairDeal);

                _scheduler = new AnimationScheduler(client.Events, _rungView);
                _view = _rungView;
                return;
            }

            _tableView = new ThullaTableView(_shell.Show(_shell.Catalog.Table), client, _app.Chat, () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Leave, openSettings: OpenSettings, openRules: OpenRules, sendText: text => _app.TableChat.SendAsync(text, _app.Lifetime), sounds: _sounds);
            _tableView.Invite = () => ShareCode(client.Model.Code);
            _tableView.InviteFromTable = () => ShareCode(client.Model.Code);
            _tableView.UseEmotePacks(OwnsEmotePack);
            LoadEmotePacks();
            ApplySettings();
            var hints = new ThullaHints(_app.Store);
            if (hints.Active)
            {
                _tableView.UseHints(hints);
            }

            _tableView.UseMutes(_app.Mutes.IsMuted, (id, muted) => _ = _app.Mutes.SetAsync(id, muted, _app.Lifetime));
            if (_app.Session?.Table is { } voiceTable)
            {
                var voice = voiceTable.Voice;
                _tableView.UseVoice(voice);
                _tableView.UseVoiceLevels(voice.PeerVolume, voice.SetPeerVolume);
                FollowVoice(voice);
            }

            _tableView.UseModeration(BlockPlayer, (id, reason, done) => ReportPlayer(client, id, reason, done));
            _tableView.LookUpProfile = LookUpProfileAsync;
            _tableView.UseShare(() => AskShareRatio(client));
            _tableView.UseFairness(ExplainFairDeal);
            _tableView.SeatSpectator = client.SeatSpectator;
            _tableView.RemoveSpectator = client.RemoveSpectator;
            _scheduler = new AnimationScheduler(client.Events, _tableView);
            _view = _tableView;
        }

        /// <summary>Another player's public profile for the table's player sheet; null when it cannot be read.</summary>
        private async Awaitable<Profile?> LookUpProfileAsync(string userId)
        {
            var result = await _app.Social.ProfileAsync(userId, _app.Lifetime);
            return result.IsOk ? result.Value : null;
        }

        /// <summary>Another player's public profile as a card, for the Friends player sheet.</summary>
        private async Awaitable<ProfileCard?> LookUpCardAsync(string userId)
        {
            var profile = await LookUpProfileAsync(userId);
            return profile == null
                ? null
                : new ProfileCard(profile.DisplayName, profile.Handle, profile.Bio ?? "", profile.FriendCode ?? "", profile.Stats?.Rounds ?? 0, profile.Stats?.Escapes ?? 0, profile.Stats?.Bhabhis ?? 0, profile.Stats?.ThullasGiven ?? 0, profile.Avatar, profile.Title, profile.Level) { Rung = Hulla.Application.ViewModels.ProfileViewModel.RungOf(profile.Stats?.Rung) };
        }

        /// <summary>The fair deal in plain words (ADR-0009): the commitment, the seed, and a copy of the seed to check elsewhere.</summary>
        private void ExplainFairDeal(Fairness fairness) => ExplainFairDeal(fairness.Commitment, fairness.Seed);

        /// <summary>The same for any game's deal: the commitment before it and the seed revealed after it.</summary>
        private void ExplainFairDeal(string commitment, string seed)
        {
            var text = Strings.Format(UiText.FairDealExplained, Short(commitment), Short(seed));
            _shell.ShowDialog(text, UiText.Close, UiText.CopySeed, () => { }, () => GUIUtility.systemCopyBuffer = seed);

            static string Short(string value) => value.Length > 16 ? value.Substring(0, 8) + "…" + value.Substring(value.Length - 8) : value;
        }

        /// <summary>After a round, co-players who aren't friends or pending get an "Add" chip (GDD 14.8, 10.3).</summary>
        private async void OfferFriends()
        {
            var friends = _app.Friends;
            await friends.RefreshAsync(_app.Lifetime);
            var known = new HashSet<string>();
            foreach (var list in new[] { friends.Friends, friends.Sent, friends.Received, friends.Blocked })
            {
                foreach (var entry in list)
                {
                    known.Add(entry.UserId);
                }
            }

            var me = _app.Sessions.Current?.UserId;
            Results?.SetFriendActions(id => id != me && !known.Contains(id), id =>
            {
                _app.Analytics.Track(AnalyticsEvents.FriendAdd("results"));
                _ = friends.AddAsync(id, _app.Lifetime);
            });
        }

        /// <summary>A block hides the player at once and holds both ways on the server (GDD 10.11).</summary>
        private async void BlockPlayer(string userId)
        {
            _app.Analytics.Track(AnalyticsEvents.Block("table"));
            await _app.Mutes.SetAsync(userId, true, _app.Lifetime);
            await _app.Social.BlockAsync(userId, _app.Lifetime);
        }

        private async void ReportPlayer(TableClient client, string userId, string reason, Action<bool> done)
        {
            var model = client.Model;
            var tableId = client.Ticket.TableId.Length > 0 ? client.Ticket.TableId : model.Code.Length > 0 ? "t_" + model.Code : null;
            var sent = await _app.Social.ReportAsync(userId, reason, tableId, model.RoundId.Length > 0 ? model.RoundId : null, _app.Lifetime);
            if (sent.IsOk)
            {
                _app.Analytics.Track(AnalyticsEvents.Report("table", reason));
            }

            done(sent.IsOk);
        }

        private void AskShareRatio(TableClient client) =>
            _shell.ShowDialog(UiText.ShareAs, UiText.SharePost, UiText.ShareStory, () => ShareResult(client, CardRatio.Feed), () => ShareResult(client, CardRatio.Story));

        /// <summary>Once a session, a round with the night's biggest pick-up offers its card (GDD 10.9).</summary>
        private void OfferBigThulla(TableClient client)
        {
            var result = client.Model.LastResult;
            if (result == null || client.Model.Spectating)
            {
                return;
            }

            var (seat, cards) = ThullaShareCard.BiggestPickUp(result);
            if (seat >= 0 && _bigThulla.Consider(cards))
            {
                _tableView?.OfferBigThulla(result.RoundId);
            }
        }

        private async void ShareResult(TableClient client, CardRatio ratio)
        {
            var model = client.Model;
            if (model.IsRung)
            {
                ShareRungResult(client, ratio);
                return;
            }

            var result = model.LastResult;
            if (result == null)
            {
                return;
            }

            var code = model.IsPrivate && model.Code.Length > 0 ? model.Code : null;
            var friendCode = code == null ? await MyFriendCodeAsync() : null;
            var footer = code != null ? Strings.Format(UiText.ShareFooterCode, code)
                : friendCode != null ? Strings.Format(UiText.ShareFooterFriend, friendCode)
                : UiText.ShareFooter;
            var png = await CardRenderer.RenderAsync(_shell.PanelSettings, ratio, root => ThullaShareCard.Build(root, model, seat => SeatName(model, seat), footer, ratio == CardRatio.Story));
            var loser = SeatName(model, result.BhabhiSeat);
            var title = ThullaShareCard.LoserTitle(model);
            var text = code != null ? Strings.Format(UiText.ShareResultWithCode, loser, title, code, InviteLink.For(code))
                : friendCode != null ? Strings.Format(UiText.ShareResultReferral, loser, title, InviteLink.ReferralFor(friendCode))
                : Strings.Format(UiText.ShareResultText, loser, title);
            var shared = _app.ShareSheet.ShareImage(UiText.ShareResultTitle, text, png, "hulla-" + result.RoundId + ".png");
            _app.Analytics.Track(AnalyticsEvents.ShareResult(ratio == CardRatio.Story ? "story" : "feed", shared));
            if (!shared)
            {
                ShowCopied();
            }
        }

        /// <summary>The Rung deal result as a card (GDD 10.9): the winning pair, the tricks and the bazi, with the code or a referral.</summary>
        private async void ShareRungResult(TableClient client, CardRatio ratio)
        {
            var model = client.Model;
            var result = model.Rung.LastResult;
            if (result == null)
            {
                return;
            }

            var code = model.IsPrivate && model.Code.Length > 0 ? model.Code : null;
            var friendCode = code == null ? await MyFriendCodeAsync() : null;
            var footer = code != null ? Strings.Format(UiText.ShareFooterCode, code)
                : friendCode != null ? Strings.Format(UiText.ShareFooterFriend, friendCode)
                : Hulla.Games.Rung.RungText.ShareFooter;
            var png = await CardRenderer.RenderAsync(_shell.PanelSettings, ratio, root => Hulla.Games.Rung.RungShareCard.Build(root, model, seat => SeatName(model, seat), footer, ratio == CardRatio.Story));
            var first = SeatName(model, result.WinnerTeam);
            var second = SeatName(model, result.WinnerTeam + 2);
            var text = code != null ? Strings.Format(Hulla.Games.Rung.RungText.ShareResultWithCode, first, second, code, InviteLink.For(code))
                : friendCode != null ? Strings.Format(Hulla.Games.Rung.RungText.ShareResultReferral, first, second, InviteLink.ReferralFor(friendCode))
                : Strings.Format(Hulla.Games.Rung.RungText.ShareResultText, first, second);
            var shared = _app.ShareSheet.ShareImage(Hulla.Games.Rung.RungText.ShareTitle, text, png, "hulla-" + result.RoundId + ".png");
            _app.Analytics.Track(AnalyticsEvents.ShareResult(ratio == CardRatio.Story ? "story" : "feed", shared));
            if (!shared)
            {
                ShowCopied();
            }
        }

        /// <summary>An emote pack the player owns, from the shop catalog (GDD 11.3); before it loads, the free pack only.</summary>
        private bool OwnsEmotePack(string pack)
        {
            foreach (var item in _app.Shop.Catalog?.Items ?? Array.Empty<Hulla.Application.Economy.ShopItem>())
            {
                if (item.Id == pack)
                {
                    return item.Owned;
                }
            }

            return pack == EmoteArt.FreePack;
        }

        /// <summary>Loads the shop catalog once if needed, then unlocks the owned packs' emotes at the table.</summary>
        private async void LoadEmotePacks()
        {
            if (_app.Shop.Catalog != null)
            {
                return;
            }

            try
            {
                await _app.Shop.RefreshAsync(_app.Lifetime);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            _tableView?.UseEmotePacks(OwnsEmotePack);
            _rungView?.UseEmotePacks(OwnsEmotePack);
        }

        /// <summary>Where no share sheet opened, the text went to the clipboard: say so for a moment.</summary>
        private async void ShowCopied()
        {
            _shell.SetBanner(UiText.Copied, BannerTone.Good);
            await Awaitable.WaitForSecondsAsync(2f);
            if (_shell != null && UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Label>(_shell.Root, "shell-banner")?.text == UiText.Copied)
            {
                _shell.SetBanner(null);
            }
        }

        /// <summary>The player's friend code for a referral link, loading the profile once; null when it can't.</summary>
        private async Awaitable<string?> MyFriendCodeAsync()
        {
            if (_app.Profile.Profile == null)
            {
                await _app.Profile.RefreshAsync(_app.Lifetime);
            }

            var friendCode = _app.Profile.Profile?.FriendCode;
            return string.IsNullOrEmpty(friendCode) ? null : friendCode;
        }

        private static string SeatName(TableModel model, long seat) =>
            seat >= 0 && seat < model.Seats.Count ? model.Seats[(int)seat].DisplayName ?? "?" : "?";

        /// <summary>Invite on Home shares the player's friend code as a link (GDD 10.9); without one yet, the Friends screen opens.</summary>
        private void InviteFriend(string name, string? server)
        {
            var friendCode = _app.Profile.Profile?.FriendCode;
            if (friendCode == null)
            {
                OnFriends(name, server);
                return;
            }

            var shared = _app.ShareSheet.Share(UiText.ShareTitle, Strings.Format(UiText.ShareFriendText, friendCode, InviteLink.ReferralFor(friendCode)));
            _app.Analytics.Track(AnalyticsEvents.InviteSent(shared ? "share" : "copy"));
            if (!shared)
            {
                ShowCopied();
            }
        }

        /// <summary>Shares the room's code as a link; the line names the game the room plays.</summary>
        private bool ShareCode(string code, bool rung = false)
        {
            var shared = _app.ShareSheet.Share(UiText.ShareTitle, Strings.Format(rung ? UiText.ShareTextRung : UiText.ShareText, code, InviteLink.For(code)));
            _app.Analytics.Track(AnalyticsEvents.InviteSent(shared ? "share" : "copy"));
            return shared;
        }

        private static int LocalOffsetMinutes() => (int)TimeZoneInfo.Local.GetUtcOffset(DateTime.Now).TotalMinutes;

        /// <summary>
        /// The server pays at round end; the reward line appears once progress_get carries this round. The
        /// round end sends several calls at once, so a refresh can fail or come early: keep asking for a while,
        /// and show the level bar on its own if the reward never arrives.
        /// </summary>
        private async void ShowReward(string roundId)
        {
            for (var attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    await _app.Progress.RefreshAsync(LocalOffsetMinutes(), _app.Lifetime);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception)
                {
                    // A refused or failed refresh is tried again below.
                }

                var reward = _app.Progress.RewardFor(roundId);
                if (reward != null)
                {
                    var text = Strings.Format(UiText.RewardLine, reward.Xp, reward.Coins) + (reward.Capped ? UiText.RewardCapped : "");
                    if (reward.WelcomeCoins > 0)
                    {
                        text += "\n" + Strings.Get("welcome.first_round_bonus", reward.WelcomeCoins);
                    }

                    _app.WelcomePrompts.FirstRoundFinished();
                    RoundFinishedForAds(roundId, reward.Coins);
                    if (reward.LevelTo > reward.LevelFrom)
                    {
                        _app.Analytics.Track(AnalyticsEvents.LevelUp(reward.LevelTo));
                        text += "\n" + Strings.Format(UiText.LevelUp, reward.LevelFrom, reward.LevelTo);
                    }

                    Results?.ShowReward(text);
                    if (_app.Progress.Info is { } info)
                    {
                        var span = Math.Max(1, info.ToNext);
                        Results?.ShowLevel(info.Level, info.IntoLevel / (float)span);
                    }
                    return;
                }

                await Awaitable.WaitForSecondsAsync(1.5f, _app.Lifetime);
            }

            if (_app.Progress.Info is { } last)
            {
                Results?.ShowLevel(last.Level, last.IntoLevel / (float)Math.Max(1, last.ToNext));
            }
        }

        private void OnText(TextLine line)
        {
            _tableView?.ShowText(line);
            _rungView?.ShowText(line);
            _lobbyView?.ShowText(line);
        }

        private void HideRecap() => _app.Settings.ShowRulesRecap = false;

        /// <summary>Settings open over the current screen, so play goes on underneath (GDD 14.12).</summary>
        private void OpenSettings()
        {
            _settingsView?.Dispose();
            var social = _app.SocialAccounts.Available.Count == 0 ? null : new SettingsView.SocialRows(_app.SocialAccounts.Available, p => _socialLinked.Contains(p), LinkSocial);
            var account = _app.Sessions.Current == null ? null : new SettingsView.AccountActions(ExportData, DeleteAccount, CancelDeletion, PendingDeletion, OpenPhone, social)
            {
                RestorePurchases = RestorePurchasesAction(),
            };
            var signedIn = _app.Sessions.Current != null;
            if (signedIn && social != null)
            {
                RefreshSocialLinks();
            }
            _settingsView = new SettingsView(_shell.ShowOverlay(_shell.Catalog.Settings), _app.Settings, CloseSettings, account,
                signedIn ? _app.NotificationSettings : null,
                change => _ = _app.NotificationSettings.ChangeAsync(change, _app.Lifetime),
                Debug.isDebugBuild ? _app.Config.Address : null,
                server =>
                {
                    if (server.Length > 0 && server != _app.Config.Address)
                    {
                        ApplyServer(server);
                    }
                });
            // Help (design: Settings): the tutorial and the rulebook open from here again.
            // Not from a table: the tutorial would take the seat's screen away.
            _settingsView.HowToPlay = _app.Session?.Table != null ? null : () =>
            {
                CloseSettings();
                AskWhichTutorial();
            };
            _settingsView.Rulebook = () => OpenRules(null);
            // The legal pages appear once the owner publishes them and sets their URLs in remote config (#87).
            var privacyUrl = _app.RemoteConfig.Current.Text("privacy_url", "");
            var termsUrl = _app.RemoteConfig.Current.Text("terms_url", "");
            _settingsView.PrivacyPolicy = privacyUrl.Length == 0 ? null : () => UnityEngine.Application.OpenURL(privacyUrl);
            _settingsView.Terms = termsUrl.Length == 0 ? null : () => UnityEngine.Application.OpenURL(termsUrl);
            if (signedIn)
            {
                _settingsView.Blocked = () => _app.Friends.Blocked;
                _settingsView.Unblock = id => _ = _app.Friends.UnblockAsync(id, _app.Lifetime);
                _ = _app.NotificationSettings.RefreshAsync(_app.Lifetime);
                _ = _app.Friends.RefreshAsync(_app.Lifetime);
            }
        }

        private readonly HashSet<SocialProvider> _socialLinked = new HashSet<SocialProvider>();

        /// <summary>Reads which providers the account has linked, then redraws the account page if it is showing.</summary>
        private async void RefreshSocialLinks()
        {
            var linked = await _app.SocialAccounts.LinkedAsync(_app.Lifetime);
            if (!linked.IsOk)
            {
                return;
            }

            _socialLinked.Clear();
            _socialLinked.UnionWith(linked.Value);
            AccountChanged();
        }

        /// <summary>Redraws whatever shows the linked methods: the Settings account page and the Profile card.</summary>
        private void AccountChanged()
        {
            if (_settingsView != null && _settingsView.Current == SettingsView.Page.Account)
            {
                _settingsView.ShowPage(SettingsView.Page.Account);
            }

            (_view as ProfileView)?.Redraw();
        }

        /// <summary>Facebook and Google, when linked and this build can reach them: their picture can be the photo (OQ-074).</summary>
        private IReadOnlyList<SocialProvider> SocialPictureProviders()
        {
            var providers = new List<SocialProvider>();
            foreach (var provider in new[] { SocialProvider.Facebook, SocialProvider.Google })
            {
                if (_socialLinked.Contains(provider) && _app.SocialPictures.Supports(provider))
                {
                    providers.Add(provider);
                }
            }

            return providers;
        }

        /// <summary>A photo from the gallery, cropped and saved as the player's picture (OQ-074).</summary>
        private async void ChoosePhoto()
        {
            var picked = await _app.PhotoPicker.PickAsync(_app.Lifetime);
            await SavePictureAsync(picked, PhotoSource.Upload);
        }

        /// <summary>The linked account's picture as the player's photo (OQ-074).</summary>
        private async void UseSocialPicture(SocialProvider provider)
        {
            var picture = await _app.SocialPictures.PictureAsync(provider, _app.Lifetime);
            await SavePictureAsync(picture, provider == SocialProvider.Facebook ? PhotoSource.Facebook : PhotoSource.Google);
        }

        private async Awaitable SavePictureAsync(Hulla.Domain.Result<UnityEngine.Texture2D> picture, PhotoSource source)
        {
            if (!picture.IsOk)
            {
                // Backing out of the picker or the sign-in says nothing; anything else says why.
                if (picture.Error.Code != "photo.cancelled" && picture.Error.Code != "auth.cancelled")
                {
                    Notice(UiText.Error(picture.Error.Code));
                }

                return;
            }

            try
            {
                await _app.Profile.SavePhotoAsync(picture.Value, source, _app.Lifetime);
            }
            finally
            {
                UnityEngine.Object.Destroy(picture.Value);
            }
        }

        /// <summary>The sign-in methods for the Profile card and the Your account sheet.</summary>
        private Hulla.Presentation.Screens.Account.AccountOptions AccountOptionsHere() => new Hulla.Presentation.Screens.Account.AccountOptions(
            _app.SocialAccounts.Available,
            p => _socialLinked.Contains(p),
            () => _app.Phone.Current == PhoneViewModel.Stage.Linked,
            p => LinkSocial(p, Notice),
            OpenPhone);

        /// <summary>A short pill at the top for results away from Settings (linked, or why not).</summary>
        private void Notice(string text) => ShowBriefly(text, 3f);

        /// <summary>
        /// From Facebook on Friends: the account links Facebook first, so friends who play can find this
        /// player too, then the friends list is read.
        /// </summary>
        private void FindFacebookFriends()
        {
            if (_socialLinked.Contains(SocialProvider.Facebook))
            {
                _ = _app.FriendSuggestions.FromFacebookAsync(_app.Lifetime);
                return;
            }

            LinkSocial(SocialProvider.Facebook, Notice, () => _ = _app.FriendSuggestions.FromFacebookAsync(_app.Lifetime));
        }

        /// <summary>
        /// Links Apple, Google or Facebook (GDD 10.2, #38). When another account already holds it, the player
        /// may switch to that account, and what this phone has moves there first (the new-phone sign-in).
        /// </summary>
        private void LinkSocial(SocialProvider provider, Action<string> status) => LinkSocial(provider, status, null);

        private async void LinkSocial(SocialProvider provider, Action<string> status, Action? then)
        {
            var name = UiText.Provider(provider);
            var linked = await _app.SocialAccounts.LinkAsync(provider, _app.Lifetime);
            if (!linked.IsOk)
            {
                if (linked.Error.Code != "auth.cancelled")
                {
                    _app.Analytics.Track(AnalyticsEvents.AccountLink(ProviderName(provider), "failed"));
                    status(UiText.Error(linked.Error.Code) + (Debug.isDebugBuild && linked.Error.Detail != null ? " (" + linked.Error.Detail + ")" : ""));
                }

                return;
            }

            var token = linked.Value.Token;
            if (linked.Value.Linked || token == null)
            {
                _socialLinked.Add(provider);
                _app.Analytics.Track(AnalyticsEvents.AccountLink(ProviderName(provider), "linked"));
                AccountChanged();
                status(Strings.Format(UiText.SocialLinkedDone, name));
                then?.Invoke();
                return;
            }

            _app.Analytics.Track(AnalyticsEvents.AccountLink(ProviderName(provider), "in_use"));
            _shell.ShowDialog(Strings.Format(UiText.SocialInUse, name), UiText.SocialSwitch, UiText.NotNow, async () =>
            {
                var switched = await _app.SocialAccounts.SwitchAsync(provider, token, _app.Lifetime);
                if (!switched.IsOk)
                {
                    status(UiText.Error(switched.Error.Code));
                    return;
                }

                _app.Analytics.Track(AnalyticsEvents.AccountLink(ProviderName(provider), "switched"));
                _signInMethod = ProviderName(provider);
                CloseSettings();
                AccountSwitched(switched.Value);
            }, () => { });
        }

        /// <summary>The phone number screen over Home (GDD 10.2, #99); a switch to the number's account starts over at Home.</summary>
        private void OpenPhone()
        {
            CloseSettings();
            var phone = _app.Phone;
            var lifetime = _app.Lifetime;
            _phoneView?.Dispose();
            _phoneView = new PhoneView(_shell.ShowOverlay(_shell.Catalog.Phone), phone, ClosePhone, new PhoneView.PhoneActions(
                number => _ = phone.SendAsync(number, lifetime),
                code => _ = phone.VerifyAsync(code, lifetime),
                () => _ = phone.RemoveAsync(lifetime),
                () => _ = phone.SwitchAsync(lifetime),
                phone.StartOver)
            {
                SendBySms = () => _ = phone.SendBySmsAsync(lifetime),
            });
            _ = phone.RefreshAsync(lifetime);
        }

        private void ClosePhone()
        {
            _phoneView?.Dispose();
            _phoneView = null;
            _shell.CloseOverlay();
            AccountChanged();
        }

        /// <summary>Signed in to the number's account: its name, a fresh session scope, Home again.</summary>
        private void OnPhoneSwitched(PlayerSession player)
        {
            _signInMethod = "phone";
            ClosePhone();
            AccountSwitched(player);
        }

        /// <summary>
        /// Another account is signed in on this phone (a phone or social switch): its name, a fresh session
        /// scope, nothing kept of the last account, then Home with the new account's data loading.
        /// </summary>
        private void AccountSwitched(PlayerSession player)
        {
            _app.Home.LastName = player.DisplayName;
            RememberName(player.DisplayName);
            StopFollowing(_app.Session?.Table);
            _app.EndSession();
            _app.BeginSession(player);
            _app.ResetAccountData();
            _socialLinked.Clear();
            _profileStale = false;
            _friendsForRound = "";
            ForgetLastTable();
            ShowHome();
            SyncAge();
            RegisterPush();
            StartPurchases();
            StartAds();
            AfterSignIn();
        }

        /// <summary>
        /// The rulebook opens over the table, so play goes on underneath (GDD 14.11). It is the book of the
        /// game in question: the one asked for, else the table's, else the game page open on Home, else
        /// Thulla. Away from a table, with both games live, a chip at the top turns to the other game's book.
        /// </summary>
        private void OpenRules(string? section) => OpenRules(section, null);

        private void OpenRules(string? section, string? game)
        {
            var model = _app.Session?.Table?.Client.Model;
            CloseSettings();
            var rung = game != null ? game == HomeView.Rung
                : model != null ? model.IsRung
                : (_view as HomeView)?.Page == HomeView.Rung;
            // A table's own rules close the book only when it is that table's game.
            var atTable = model != null && model.IsRung == rung ? model : null;
            var both = _app.RemoteConfig.Rung || rung;
            var sections = rung ? Hulla.Games.Rung.RungRulebook.Build(atTable) : ThullaRulebook.Build(atTable, _app.Presets);
            var title = rung ? RulebookText.TitleRung : both ? RulebookText.TitleThulla : RulebookText.Title;
            (string, Action)? other = model == null && both
                ? (rung ? RulebookText.TitleThulla : RulebookText.TitleRung, () => OpenRules(null, rung ? HomeView.Thulla : HomeView.Rung))
                : ((string, Action)?)null;
            _ = new RulebookView(_shell.ShowOverlay(_shell.Catalog.Rulebook), title, sections, _shell.CloseOverlay, section, other);
        }

        /// <summary>The host edits the next deal's rules over the lobby (GDD 14.9).</summary>
        private void OpenRulesEditor(TableClient client)
        {
            CloseSettings();
            if (client.Model.IsRung)
            {
                _ = new Hulla.Games.Rung.RungRulesEditor(_shell.ShowOverlay(_shell.Catalog.Settings), client.Model, client.SetRules, _shell.CloseOverlay);
                return;
            }

            _ = new ThullaRulesEditor(_shell.ShowOverlay(_shell.Catalog.Settings), client.Model, _app.Presets, client.SetRules, _shell.CloseOverlay);
        }

        /// <summary>When a requested deletion happens (Unix ms), kept on the device to show and cancel it.</summary>
        private const string DeleteAtPrefKey = "hulla.delete_at";

        private async void ExportData(Action<string> status)
        {
            var export = await _app.Account.ExportAsync(_app.Lifetime);
            if (!export.IsOk)
            {
                status(UiText.Error(export.Error.Code));
                return;
            }

            status(_app.ShareSheet.Share(UiText.ExportData, export.Value) ? UiText.ExportShared : UiText.ExportCopied);
        }

        private void DeleteAccount(Action<string> status) =>
            _shell.ShowDialog(UiText.DeleteConfirm, UiText.DeleteYes, UiText.DeleteNo, async () =>
            {
                var deleted = await _app.Account.DeleteAsync(_app.Lifetime);
                if (!deleted.IsOk)
                {
                    status(UiText.Error(deleted.Error.Code));
                    return;
                }

                PlayerPrefs.SetString(Hulla.Infrastructure.Settings.DeviceProfile.Key(DeleteAtPrefKey), deleted.Value.ToString());
                PlayerPrefs.Save();
                status(PendingDeletion() ?? "");
            }, () => { }, danger: true);

        private async void CancelDeletion(Action<string> status)
        {
            var cancelled = await _app.Account.CancelDeleteAsync(_app.Lifetime);
            if (!cancelled.IsOk)
            {
                status(UiText.Error(cancelled.Error.Code));
                return;
            }

            PlayerPrefs.DeleteKey(Hulla.Infrastructure.Settings.DeviceProfile.Key(DeleteAtPrefKey));
            PlayerPrefs.Save();
            status(UiText.DeletionCancelled);
        }

        private static string? PendingDeletion()
        {
            if (!long.TryParse(PlayerPrefs.GetString(Hulla.Infrastructure.Settings.DeviceProfile.Key(DeleteAtPrefKey), ""), out var at) || at <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            {
                return null;
            }

            return Strings.Format(UiText.DeletePending, DateTimeOffset.FromUnixTimeMilliseconds(at).ToLocalTime().ToString(Strings.Text("format.date_long"), Strings.Culture));
        }

        private void CloseSettings()
        {
            _settingsView?.Dispose();
            _settingsView = null;
            _shell.CloseOverlay();
        }

        private void ApplySettings()
        {
            var settings = _app.Settings;
            _app.Analytics.SetConsent(settings.AnalyticsConsent == true);
            DescribePlayer();
            _app.Firebase.SetConsent(settings.AnalyticsConsent == true);
            Hulla.Infrastructure.Social.NativeSocialSignIn.SetUsageConsent(settings.AnalyticsConsent == true);
            ThemeClasses.Apply(_shell.Root, settings);
            _shell.ApplySkin(settings.Skin, settings.ReduceMotion);
            _sounds.Volume = settings.SfxVolume / 100f;
            _tableView?.ApplySettings(settings.OneTapPlay, settings.ReduceMotion, settings.LargeCards, settings.Haptics, settings.ShowRulesRecap ? HideRecap : null);
            _rungView?.ApplySettings(settings.OneTapPlay, settings.ReduceMotion, settings.LargeCards, settings.Haptics);
            if (_tableView != null)
            {
                _tableView.TurnBuzz = settings.TurnBuzz;
            }

            if (_rungView != null)
            {
                _rungView.TurnBuzz = settings.TurnBuzz;
            }
            _app.Session?.Table?.Client.Model.SetSort(settings.HandSort == HandSort.RankThenSuit ? CardOrder.CompareByRank : CardOrder.Compare);
        }

        private void Tick(float deltaSeconds)
        {
            _app.QuickPlay.Tick(deltaSeconds);
            _app.Analytics.Tick(deltaSeconds);
            CountFrame(deltaSeconds);
            _tutorial?.Tick(deltaSeconds);
            _rungTutorial?.Tick(deltaSeconds);
            _app.HomeFriends.Tick(deltaSeconds, _app.Lifetime);
            _lobbyView?.Tick();
            _scheduler?.Tick(deltaSeconds);
            _app.Session?.Table?.Voice.Tick(deltaSeconds);
            _tableView?.Tick(deltaSeconds);
            _rungView?.Tick(deltaSeconds);
        }

        /// <summary>Analytics only after the player says yes (GDD 23.6); asked once, then a setting.</summary>
        private void AskConsent(Action then) =>
            _shell.ShowDialog(UiText.AnalyticsAsk, UiText.AnalyticsYes, UiText.AnalyticsNo,
                () =>
                {
                    _app.Settings.AnalyticsConsent = true;
                    then();
                },
                () =>
                {
                    _app.Settings.AnalyticsConsent = false;
                    then();
                });

        /// <summary>The first session's questions still due (FirstLaunch): consent, then "Do you know Bhabhi?".</summary>
        private void FirstSteps()
        {
            _firstStepsOnHome = false;
            switch (FirstLaunch.Next(_app.Settings.AnalyticsConsent, TutorialSeen))
            {
                case FirstLaunch.Step.Consent:
                    AskConsent(FirstSteps);
                    break;
                case FirstLaunch.Step.KnowThulla:
                    AskBhabhi();
                    break;
            }
        }

        /// <summary>A player who came in on a link answers the first questions on their first return to Home.</summary>
        private bool _firstStepsOnHome;

        /// <returns>True when the first questions were due and are now showing, so nothing else asks over them.</returns>
        private bool FirstStepsOnHome()
        {
            if (!_firstStepsOnHome || _screen != Screen.Home || _app.Session?.Table != null)
            {
                return false;
            }

            FirstSteps();
            return true;
        }

        private static bool TutorialSeen =>
            PlayerPrefs.GetInt(Hulla.Infrastructure.Settings.DeviceProfile.Key(TutorialSeenPrefKey), 0) != 0;

        /// <summary>The scripted mini-hands through the normal table (GDD 17.3); the refresher is the thulla steps only.</summary>
        private void StartTutorial(bool refresher)
        {
            CloseView();
            _screen = Screen.Table;
            _shell.HideNav();
            _tutorialRefresher = refresher;
            var steps = ThullaTutorial.Steps();
            var chosen = refresher ? new[] { steps[1], steps[2] } : steps;
            var gateway = new ScriptedTableGateway(chosen, () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), TutorialText.HowToPlay);
            gateway.MyAvatar = MyAvatar();
            var client = new TableClient(gateway, new TableTicket("tutorial", "", ""), "me", 1);
            var view = new ThullaTableView(_shell.Show(_shell.Catalog.Table), client, _app.Chat, () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), EndTutorial, sounds: _sounds, autoPlaySingle: false);
            var settings = _app.Settings;
            view.ApplySettings(settings.OneTapPlay, settings.ReduceMotion, settings.LargeCards, settings.Haptics, null);
            view.UseTutorial(() => Strings.Format(UiText.HowToPlayStep, Math.Min(gateway.StepIndex + 1, gateway.StepCount), gateway.StepCount));
            view.CardRefused += _ => gateway.WrongTap();
            gateway.CoachSaid += text => view.ShowCoach(text);
            gateway.StepFinished += (id, outcome, seconds) =>
            {
                // The ftue_step event (GDD 17.6).
                _app.Analytics.Track(AnalyticsEvents.FtueStep(id, outcome, seconds));
                if (gateway.HasNextStep)
                {
                    view.ShowCoach(gateway.DoneText, TutorialText.Next, () =>
                    {
                        view.HideCoach();
                        gateway.BeginNextStep();
                    });
                }
                else
                {
                    view.ShowCoach(gateway.DoneText, TutorialText.Finish, EndTutorial);
                }
            };
            _tutorial = gateway;
            _tutorialClient = client;
            _tableView = view;
            _scheduler = new AnimationScheduler(client.Events, view);
            _view = view;
            gateway.BeginNextStep();
        }

        /// <summary>The first time Rung's page opens on this device: "Do you know Rung?" (Rung design 9).</summary>
        private void AskRungOnce()
        {
            var key = Hulla.Infrastructure.Settings.DeviceProfile.Key(RungTutorialSeenPrefKey);
            if (PlayerPrefs.GetInt(key, 0) != 0 || _app.Session?.Table != null)
            {
                return;
            }

            // Asked once whatever the answer: "How to play" on the page starts it again. Yes offers the
            // short refresher, as Thulla's question does.
            MarkRungTutorialSeen();
            AskKnowGame(Hulla.Games.Rung.RungTutorialText.Gate, Hulla.Games.Rung.RungTutorialText.GateYes, Hulla.Games.Rung.RungTutorialText.GateNo, new[] { "AS", "KH", "AD" },
                () => { }, () => StartRungTutorial(false));
        }

        private static bool RungTutorialSeen =>
            PlayerPrefs.GetInt(Hulla.Infrastructure.Settings.DeviceProfile.Key(RungTutorialSeenPrefKey), 0) != 0;

        /// <summary>A Rung tutorial owed to a player who met Rung at a table: offered when they are back on Home.</summary>
        private bool _rungTutorialOnHome;

        /// <summary>
        /// A Rung room for a player who never met Rung's page (invited, or the host switched the room): the
        /// same question as a sheet over the lobby or the table between deals, since the tutorial can't take
        /// the seat's screen. "No" opens Rung's rules now and offers the tutorial back on Home.
        /// </summary>
        private void AskRungAtTable()
        {
            if (_app.Session?.Table == null)
            {
                return;
            }

            // The same sheet as on Rung's page; the tutorial can't take the seat's screen, so the way in is
            // the rules now and the tutorial back on Home.
            AskKnowGame(Hulla.Games.Rung.RungTutorialText.Gate, Hulla.Games.Rung.RungTutorialText.GateYes, UiText.RungShowRules, new[] { "AS", "KH", "AD" },
                () => { },
                () =>
                {
                    _rungTutorialOnHome = true;
                    OpenRules(null, HomeView.Rung);
                });
        }

        /// <summary>Back on Home after a table where Rung's rules were asked for: its tutorial, once.</summary>
        private bool RungTutorialOnHome()
        {
            if (!_rungTutorialOnHome || _screen != Screen.Home || _app.Session?.Table != null)
            {
                return false;
            }

            _rungTutorialOnHome = false;
            _shell.ShowDialog(UiText.RungTutorialOffer, TutorialText.Next, TutorialText.Skip, () => StartRungTutorial(false), () => { });
            return true;
        }

        /// <summary>Settings, How to play: with both games live, which game's tutorial first.</summary>
        private void AskWhichTutorial()
        {
            if (!_app.RemoteConfig.Rung)
            {
                StartTutorial(false);
                return;
            }

            var panel = Hulla.Presentation.Navigation.Sheet.Open(_shell.Root, UiText.HowToPlayWhich);
            var answers = Hulla.Presentation.Navigation.Sheet.Answers(panel);
            answers.Add(Hulla.Presentation.Navigation.Sheet.Button(UiText.GameThulla, () =>
            {
                Hulla.Presentation.Navigation.Sheet.Close(panel);
                StartTutorial(false);
            }));
            answers.Add(Hulla.Presentation.Navigation.Sheet.Button(UiText.GameRung, () =>
            {
                Hulla.Presentation.Navigation.Sheet.Close(panel);
                StartRungTutorial(false);
            }));
        }

        /// <summary>Rung's six scripted moments through the normal Rung table; its end pays the tutorial bonus once. The refresher is the pile and the court.</summary>
        private void StartRungTutorial(bool refresher)
        {
            CloseView();
            _screen = Screen.Table;
            _shell.HideNav();
            var steps = Hulla.Games.Rung.RungTutorial.Steps();
            IReadOnlyList<RungTutorialStep> chosen = refresher ? new[] { steps[steps.Count - 2], steps[steps.Count - 1] } : steps;
            var gateway = new ScriptedRungGateway(chosen, () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Hulla.Games.Rung.RungTutorialText.HowToPlay);
            gateway.MyAvatar = MyAvatar();
            var client = new TableClient(gateway, new TableTicket("tutorial", "", ""), "me", 1);
            var settings = _app.Settings;
            var view = new Hulla.Games.Rung.RungTableView(_shell.Show(_shell.Catalog.Table), client, _app.Chat, () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), EndRungTutorial, _sounds, settings.ReduceMotion, settings.OneTapPlay);
            view.ApplySettings(settings.OneTapPlay, settings.ReduceMotion, settings.LargeCards, settings.Haptics);
            view.UseTutorial(() => Strings.Format(UiText.HowToPlayStep, Math.Min(gateway.StepIndex + 1, gateway.StepCount), gateway.StepCount));
            view.CardRefused += _ => gateway.WrongTap();
            gateway.CoachSaid += text => view.ShowCoach(text);
            gateway.StepFinished += (id, outcome, seconds) =>
            {
                // The ftue_step event (GDD 17.6); Rung's step ids start with "rung-".
                _app.Analytics.Track(AnalyticsEvents.FtueStep(id, outcome, seconds));
                if (gateway.HasNextStep)
                {
                    view.ShowCoach(gateway.DoneText, Hulla.Games.Rung.RungTutorialText.Next, () =>
                    {
                        view.HideCoach();
                        gateway.BeginNextStep();
                    });
                }
                else
                {
                    view.ShowCoach(gateway.DoneText, Hulla.Games.Rung.RungTutorialText.Finish, EndRungTutorial);
                }
            };
            _rungTutorial = gateway;
            _tutorialClient = client;
            _rungView = view;
            _scheduler = new AnimationScheduler(client.Events, view);
            _view = view;
            gateway.BeginNextStep();
        }

        private void EndRungTutorial()
        {
            MarkRungTutorialSeen();
            ShowHome();
            // The same one-time bonus as Thulla's tutorial, paid once per account for Rung's own (OQ-075).
            if (_app.Sessions.Current != null)
            {
                PayTutorial(RungGame);
                return;
            }

            _app.Store.SetInt(RungTutorialBonusDueKey, 1);
            _app.Store.Save();
        }

        private const string RungGame = "rung";

        /// <summary>1 while a finished Rung tutorial's bonus is still to be claimed after the next sign-in.</summary>
        public const string RungTutorialBonusDueKey = "hulla.tutorial_rung_bonus_due";

        private static void MarkRungTutorialSeen()
        {
            PlayerPrefs.SetInt(Hulla.Infrastructure.Settings.DeviceProfile.Key(RungTutorialSeenPrefKey), 1);
            PlayerPrefs.Save();
        }

        private void EndTutorial()
        {
            MarkTutorialSeen();
            ShowHome();
            if (_tutorialRefresher)
            {
                return;
            }

            if (_app.Sessions.Current != null)
            {
                PayTutorial();
                return;
            }

            // A new player has no account until their first room: the bonus waits for the first sign-in.
            _app.Store.SetInt(TutorialBonusDueKey, 1);
            _app.Store.Save();
        }

        /// <summary>1 while a finished tutorial's bonus is still to be claimed after the first sign-in.</summary>
        public const string TutorialBonusDueKey = "hulla.tutorial_bonus_due";

        /// <summary>The tutorial's one-time reward (GDD 17.2), said in the top pill for a few seconds.</summary>
        private async void PayTutorial(string game = "thulla")
        {
            var due = game == RungGame ? RungTutorialBonusDueKey : TutorialBonusDueKey;
            var paid = await _app.Welcome.TutorialCompleteAsync(game, _app.Lifetime);
            if (!paid.IsOk)
            {
                // Still owed: the next sign-in asks again (the server pays it once whatever happens).
                _app.Store.SetInt(due, 1);
                _app.Store.Save();
                return;
            }

            _app.Store.SetInt(due, 0);
            _app.Store.Save();
            if (paid.Value <= 0)
            {
                return;
            }

            _ = _app.Progress.RefreshAsync(LocalOffsetMinutes(), _app.Lifetime);
            ShowBriefly(Strings.Get("welcome.tutorial_bonus", paid.Value), 4f, BannerTone.Good);
        }

        private static void MarkTutorialSeen()
        {
            PlayerPrefs.SetInt(Hulla.Infrastructure.Settings.DeviceProfile.Key(TutorialSeenPrefKey), 1);
            PlayerPrefs.Save();
        }

        private void CloseView()
        {
            _app.HomeFriends.Active = false;
            _daily?.Dispose();
            _daily = null;
            _tutorialClient?.Dispose();
            _tutorialClient = null;
            _tutorial = null;
            _rungTutorial = null;
            _view?.Dispose();
            _view = null;
            _tableView = null;
            _rungView = null;
            _sounds.Ducked = false;
            _lobbyView = null;
            _scheduler = null;
            _screen = Screen.None;
        }
    }
}

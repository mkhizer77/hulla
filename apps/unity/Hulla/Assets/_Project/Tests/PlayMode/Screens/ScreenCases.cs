#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Hulla.Application.Services;
using Hulla.Application.Settings;
using Hulla.Application.Table;
using Hulla.Application.ViewModels;
using Hulla.Games.Thulla;
using Hulla.Presentation.Navigation;
using Hulla.Presentation.Screens.Achievements;
using Hulla.Presentation.Screens.Friends;
using Hulla.Presentation.Screens.Home;
using Hulla.Presentation.Screens.Leaderboard;
using Hulla.Presentation.Screens.Lobby;
using Hulla.Presentation.Screens.Missions;
using Hulla.Presentation.Screens.Pass;
using Hulla.Presentation.Screens.Profile;
using Hulla.Presentation.Screens.QuickPlay;
using Hulla.Presentation.Screens.Ranked;
using Hulla.Presentation.Screens.Rulebook;
using Hulla.Presentation.Screens.Settings;
using Hulla.Presentation.Screens.Shop;
using Hulla.Presentation.Text;
using Hulla.Protocol;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Hulla.Screens.Tests
{
    /// <summary>Every main screen bound to fakes, for the checks that lay each one out (pseudo-locales, accessibility).</summary>
    internal static class ScreenCases
    {
        private static readonly SegmentBar.Entry[] Trophies =
        {
            new SegmentBar.Entry("missions", "Missions", () => { }),
            new SegmentBar.Entry("achievements", "Achievements", () => { }),
            new SegmentBar.Entry("leaderboard", "Leaderboard", () => { }),
        };

        private static readonly SegmentBar.Entry[] ShopTabs =
        {
            new SegmentBar.Entry("shop", "Shop", () => { }),
            new SegmentBar.Entry("pass", "Pass", () => { }),
        };

        public sealed class Case
        {
            public Case(string name, VisualTreeAsset? screen, System.Action<VisualElement> bind)
            {
                Name = name;
                Screen = screen;
                Bind = bind;
            }

            public string Name { get; }

            public VisualTreeAsset? Screen { get; }

            public System.Action<VisualElement> Bind { get; }
        }

        /// <summary>The classes the shell puts on its root for a table theme (ThemeClasses.Apply).</summary>
        public static void Skin(VisualElement root, Hulla.Application.Settings.TableSkin skin)
        {
            root.AddToClassList(Hulla.Presentation.Theme.ThemeClasses.Skinned);
            root.AddToClassList(Hulla.Presentation.Theme.ThemeClasses.ClassOf(skin));
            root.AddToClassList(Hulla.Presentation.Theme.TextArt.LanguageClass(Hulla.Presentation.Text.Strings.Locale));
        }

        public static IEnumerable<Case> All()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ScreenCatalog>("Assets/Settings/UI/ScreenCatalog.asset");
            yield return new Case("loading", catalog.Loading, r => new Presentation.Screens.Loading.LoadingView(r).Set(3, 4));
            yield return new Case("home", catalog.Home, r =>
            {
                var friends = new HomeFriendsViewModel(new Fakes.Social());
                var progress = new ProgressViewModel(new Fakes.Progress());
                new HomeView(r, new HomeViewModel(new Fakes.Session(), new Fakes.Gateway()) { LastName = "Khizer" }, null, (_, _) => { }, (_, _, _) => { }, (_, _, _) => { }, () => { }, (_, _) => { }, (_, _) => { }, friends, () => { }, TutorialText.HowToPlay, progress: progress);
                _ = progress.RefreshAsync(0, default);
                _ = friends.RefreshAsync(default);
                var daily = new DailyRewardViewModel(new Fakes.Daily());
                new DailyRewardCard(r.Q<VisualElement>("daily"), daily, () => { });
                _ = daily.RefreshAsync(0, default);
            });
            yield return new Case("lobby", catalog.Lobby, r =>
            {
                var gateway = new Fakes.Gateway();
                var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
                new LobbyView(r, client, () => 0, () => { }, _ => true, null, () => "Standard · 20 s turns · loser: Bhabhi", () => { })
                {
                    Rules = () => ThullaRulesEditor.LobbyRules(client.Model, new NoPresets()),
                };
                var state = Fakes.InRound(3);
                state.Status = TableStatus.Open;
                state.Round = null;
                gateway.Deliver(MessageTypes.TableState, 3, state);
            });
            yield return new Case("table", catalog.Table, r =>
            {
                var gateway = new Fakes.Gateway();
                var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
                new ThullaTableView(r, client, new Fakes.Chat(), () => 0, () => { });
                gateway.Deliver(MessageTypes.TableState, 5, Fakes.InRound(5));
                gateway.Deliver(MessageTypes.TurnStart, 5, new TurnStart { RoundId = "r", Seat = 0, Legal = new List<string> { "AS", "KS" }, DeadlineTs = 1 });
            });
            yield return new Case("results", catalog.Table, r =>
            {
                var gateway = new Fakes.Gateway();
                var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
                // Reduce motion: the screen as it settles, not its first frame of the entrance.
                var view = new ThullaTableView(r, client, new Fakes.Chat(), () => 0, () => { }, reduceMotion: true);
                view.UseShare(() => { });
                view.UseFairness(_ => { });
                view.UseChangeRules(() => { });
                gateway.Deliver(MessageTypes.TableState, 5, Fakes.InRound(5));
                gateway.Deliver(MessageTypes.RoundEnd, 6, new RoundEnd { RoundId = "r", BhabhiSeat = 2, EscapeOrder = new List<long> { 0, 1, 3 }, Points = new List<long>(), Stats = new List<SeatStats>(), Fairness = new Fairness { Seed = "s", Commitment = "c", DeckOrder = new List<string>() } });
            });
            yield return new Case("hand-asked", catalog.Table, r =>
            {
                var gateway = new Fakes.Gateway();
                var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
                var view = new ThullaTableView(r, client, new Fakes.Chat(), () => 0, () => { });
                gateway.Deliver(MessageTypes.TableState, 5, Fakes.InRound(5));
                var asked = new HandAsked { RoundId = "r", Asker = 3, Target = 0, CardCount = 4, DeadlineTs = 20000 };
                gateway.Deliver(MessageTypes.HandAsked, 6, asked);
                view.Present(new ServerMessage(MessageTypes.HandAsked, 6, asked));
            });
            yield return new Case("watching-sheet", catalog.Table, r =>
            {
                var gateway = new Fakes.Gateway();
                var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
                var view = new ThullaTableView(r, client, new Fakes.Chat(), () => 0, () => { })
                {
                    SeatSpectator = _ => { },
                    RemoveSpectator = _ => { },
                };
                var state = Fakes.InRound(4);
                state.Spectators = new List<Spectator>
                {
                    new Spectator { UserId = "w1", DisplayName = "Hamza", SeatNext = false, FriendOfSeat = 1 },
                    new Spectator { UserId = "w2", DisplayName = "Zara", SeatNext = true, FriendOfSeat = 2 },
                };
                gateway.Deliver(MessageTypes.TableState, 5, state);
                view.OpenWatchers();
            });
            yield return new Case("results-double", catalog.Table, r =>
            {
                var gateway = new Fakes.Gateway();
                var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
                var view = new ThullaTableView(r, client, new Fakes.Chat(), () => 0, () => { });
                gateway.Deliver(MessageTypes.TableState, 5, Fakes.InRound(5));
                gateway.Deliver(MessageTypes.RoundEnd, 6, new RoundEnd { RoundId = "r", BhabhiSeat = 2, EscapeOrder = new List<long> { 0, 1, 3 }, Points = new List<long>(), Stats = new List<SeatStats>(), Fairness = new Fairness { Seed = "s", Commitment = "c", DeckOrder = new List<string>() } });
                view.ShowReward(Strings.Format(UiText.RewardLine, 120, 40));
                view.OfferDouble(UiText.DoubleForAd, () => { });
            });
            yield return new Case("missions-swap-ad", catalog.Missions, r =>
            {
                var model = new MissionsViewModel(new Fakes.Missions { Swapped = true });
                var view = new MissionsView(r, model, () => { }, _ => { }, _ => { })
                {
                    SwapAdOffered = () => true,
                    WatchForSwap = _ => { },
                };
                SegmentBar.Mount(r, Trophies, "missions");
                _ = model.RefreshAsync(0, default);
            });
            yield return new Case("quick-play", catalog.QuickPlay, r =>
            {
                var model = new QuickPlayViewModel(new Fakes.Matchmaker());
                new QuickPlayView(r, model, () => { });
                _ = model.StartAsync(5, default);
            });
            yield return new Case("quick-play-timed-out", catalog.QuickPlay, r =>
            {
                var model = new QuickPlayViewModel(new Fakes.Matchmaker());
                new QuickPlayView(r, model, () => { }, null, "", () => { });
                _ = model.StartRankedAsync(150, 150, 600, default);
                model.Tick(QuickPlayViewModel.RankedTimeoutSeconds);
            });
            yield return new Case("quick-play-failed", catalog.QuickPlay, r =>
            {
                var model = new QuickPlayViewModel(new Fakes.Matchmaker());
                new QuickPlayView(r, model, () => { }, null, "", () => { });
                _ = model.StartAsync(4, default);
                model.ConnectionLost("session.unavailable");
            });
            yield return new Case("settings", catalog.Settings, r =>
                new SettingsView(r, new SettingsModel(new MemoryStore()), () => { }, new SettingsView.AccountActions(_ => { }, _ => { }, _ => { }, () => null)));
            yield return new Case("rulebook", catalog.Rulebook, r =>
                new RulebookView(r, RulebookText.Title, ThullaRulebook.Build(new TableModel("me"), new NoPresets()), () => { }));
            yield return new Case("rulebook-rung", catalog.Rulebook, r =>
                new RulebookView(r, RulebookText.TitleRung, Hulla.Games.Rung.RungRulebook.Build(null), () => { }, null, (RulebookText.TitleThulla, () => { })));
            yield return new Case("rung-result-reward", catalog.Table, r =>
            {
                var (gateway, client) = RungScreens.NewClient();
                var view = new Hulla.Games.Rung.RungTableView(r, client, new Fakes.Chat(), () => 0, () => { }, reduceMotion: true);
                RungScreens.DeliverResultAtSeven(gateway);
                view.ShowReward(Strings.Format(UiText.RewardLine, 12, 18) + "\n" + Strings.Format(UiText.LevelUp, 3, 4));
                view.ShowLevel(4, 0.35f);
                view.OfferDouble(UiText.DoubleForAd, () => { });
                view.SetFriendActions(_ => true, _ => { });
                view.UseShare(() => { });
                view.UseFairness((_, _) => { });
                view.UseChangeRules(() => { });
            });
            yield return new Case("profile", catalog.Profile, r =>
            {
                var model = new ProfileViewModel(new Fakes.Social());
                new ProfileView(r, model, () => { }, (_, _, _) => { });
                _ = model.RefreshAsync(default);
            });
            yield return new Case("profile-guest", catalog.Profile, r =>
            {
                var model = new ProfileViewModel(new Fakes.Social());
                var view = new ProfileView(r, model, () => { }, (_, _, _) => { });
                view.ShowAccount(new Hulla.Presentation.Screens.Account.AccountOptions(
                    new[] { SocialProvider.Google, SocialProvider.Facebook }, _ => false, () => false, _ => { }, () => { }));
                _ = model.RefreshAsync(default);
            });
            yield return new Case("profile-linked", catalog.Profile, r =>
            {
                var model = new ProfileViewModel(new Fakes.Social());
                var view = new ProfileView(r, model, () => { }, (_, _, _) => { });
                view.ShowAccount(new Hulla.Presentation.Screens.Account.AccountOptions(
                    new[] { SocialProvider.Google, SocialProvider.Facebook }, p => p == SocialProvider.Google, () => true, _ => { }, () => { }));
                _ = model.RefreshAsync(default);
            });
            yield return new Case("friends-suggestions", catalog.Friends, r =>
            {
                var model = new FriendsViewModel(new Fakes.Social());
                var view = new FriendsView(r, model, () => { }, new FriendsView.Actions(_ => { }, _ => { }, _ => { }, _ => { }, _ => { }));
                var suggestions = new FriendSuggestionsViewModel(new Fakes.Suggestions(), new Fakes.Contacts(), new Fakes.SignIn(), new MemoryStore(), "92");
                view.UseSuggestions(suggestions, () => { }, () => { }, _ => { });
                _ = suggestions.FromContactsAsync(default);
                suggestions.MarkRequested("s2");
            });
            yield return new Case("friends", catalog.Friends, r =>
            {
                var model = new FriendsViewModel(new Fakes.Social());
                new FriendsView(r, model, () => { }, new FriendsView.Actions(_ => { }, _ => { }, _ => { }, _ => { }, _ => { }));
                _ = model.RefreshAsync(default);
            });
            yield return new Case("leaderboard", catalog.Leaderboard, r =>
            {
                var model = new LeaderboardViewModel(new Fakes.Boards());
                new LeaderboardView(r, model, () => 1_000_000_000_000, "me", () => { }, (_, _) => { }, () => { });
                SegmentBar.Mount(r, Trophies, "leaderboard");
                _ = model.RefreshAsync(default);
            });
            yield return new Case("ranked", catalog.Ranked, r =>
            {
                var model = new RankedViewModel(new Fakes.Ranked());
                new RankedView(r, model, () => 1_000_000_000_000, "me", () => { }, _ => { });
                _ = model.RefreshAsync(default);
            });
            yield return new Case("achievements", catalog.Achievements, r =>
            {
                var model = new AchievementsViewModel(new Fakes.Achievements());
                new AchievementsView(r, model, () => { });
                SegmentBar.Mount(r, Trophies, "achievements");
                _ = model.RefreshAsync(default);
            });
            yield return new Case("shop", catalog.Shop, r =>
            {
                var model = new ShopViewModel(new Fakes.Shop());
                new ShopView(r, model, () => { }, _ => { }, _ => { });
                model.SetBalances(12480, 35);
                SegmentBar.Mount(r, ShopTabs, "shop");
                _ = model.RefreshAsync(default);
            });
            yield return new Case("pass", catalog.Pass, r =>
            {
                var model = new PassViewModel(new Fakes.Pass());
                new PassView(r, model, () => 1_000_000_000_000, () => { }, (_, _) => { });
                TopBar.Wallet(r, 12480, 35);
                SegmentBar.Mount(r, ShopTabs, "pass");
                SegmentBar.Mount(r, ShopTabs, "pass");
                _ = model.RefreshAsync(default);
            });
            yield return new Case("shop-gems", catalog.Shop, r =>
            {
                var model = new ShopViewModel(new Fakes.Shop());
                new ShopView(r, model, () => { }, _ => { }, _ => { }, Fakes.ReadyPurchases());
                model.SetBalances(12480, 8000);
                SegmentBar.Mount(r, ShopTabs, "shop");
                _ = model.RefreshAsync(default);
                model.Show(StoreView.Category);
            });
            yield return new Case("store-product", catalog.Shop, r =>
            {
                var model = new ShopViewModel(new Fakes.Shop());
                var purchases = Fakes.ReadyPurchases();
                new ShopView(r, model, () => { }, _ => { }, _ => { }, purchases);
                model.Show(StoreView.Category);
                StoreView.OpenProduct(r, purchases, purchases.Info("starter_bundle")!);
            });
            yield return new Case("pass-premium", catalog.Pass, r =>
            {
                var model = new PassViewModel(new Fakes.Pass());
                var purchases = Fakes.ReadyPurchases();
                new PassView(r, model, () => 1_000_000_000_000, () => { }, (_, _) => { }, purchases);
                SegmentBar.Mount(r, ShopTabs, "pass");
                _ = model.RefreshAsync(default);
            });
            yield return new Case("premium-sheet", catalog.Pass, r =>
            {
                var model = new PassViewModel(new Fakes.Pass());
                var purchases = Fakes.ReadyPurchases();
                new PassView(r, model, () => 1_000_000_000_000, () => { }, (_, _) => { }, purchases);
                _ = model.RefreshAsync(default);
                StoreView.OpenPremium(r, purchases);
            });
            yield return new Case("phone", catalog.Phone, r =>
            {
                var model = new PhoneViewModel(new Fakes.Phone());
                new Hulla.Presentation.Screens.Phone.PhoneView(r, model, () => { }, new Hulla.Presentation.Screens.Phone.PhoneView.PhoneActions(_ => { }, _ => { }, () => { }, () => { }, () => { }));
                _ = model.RefreshAsync(default);
            });
            yield return new Case("phone-whatsapp", catalog.Phone, r =>
            {
                var model = new PhoneViewModel(new Fakes.Phone { WhatsApp = true });
                new Hulla.Presentation.Screens.Phone.PhoneView(r, model, () => { }, new Hulla.Presentation.Screens.Phone.PhoneView.PhoneActions(_ => { }, _ => { }, () => { }, () => { }, () => { })
                {
                    SendBySms = () => { },
                });
                _ = model.RefreshAsync(default);
                _ = model.SendAsync("+923001234567", default);
            });
            yield return new Case("missions", catalog.Missions, r =>
            {
                var model = new MissionsViewModel(new Fakes.Missions());
                new MissionsView(r, model, () => { }, _ => { }, _ => { });
                SegmentBar.Mount(r, Trophies, "missions");
                SegmentBar.Mount(r, Trophies, "missions");
                _ = model.RefreshAsync(0, default);
            });
        }

        /// <summary>
        /// Every list screen with the server down and with nothing to show (#82, GDD 14.13): a down list
        /// says so in plain words with Retry; an empty list has one sentence and one action.
        /// </summary>
        public static IEnumerable<Case> States()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ScreenCatalog>("Assets/Settings/UI/ScreenCatalog.asset");
            yield return new Case("missions-down", catalog.Missions, r =>
            {
                var model = new MissionsViewModel(new Fakes.Missions { Down = true });
                new MissionsView(r, model, () => { }, _ => { }, _ => { }) { Retry = () => { }, PlayNow = () => { } };
                _ = model.RefreshAsync(0, default);
            });
            yield return new Case("missions-empty", catalog.Missions, r =>
            {
                var model = new MissionsViewModel(new Fakes.Missions { Empty = true });
                new MissionsView(r, model, () => { }, _ => { }, _ => { }) { Retry = () => { }, PlayNow = () => { } };
                _ = model.RefreshAsync(0, default);
            });
            yield return new Case("leaderboard-down", catalog.Leaderboard, r =>
            {
                var model = new LeaderboardViewModel(new Fakes.Boards { Down = true });
                new LeaderboardView(r, model, () => 1_000_000_000_000, "me", () => { }, (_, _) => { }, () => { }) { Retry = () => { }, PlayNow = () => { } };
                _ = model.RefreshAsync(default);
            });
            yield return new Case("leaderboard-empty", catalog.Leaderboard, r =>
            {
                var model = new LeaderboardViewModel(new Fakes.Boards { Empty = true });
                new LeaderboardView(r, model, () => 1_000_000_000_000, "me", () => { }, (_, _) => { }, () => { }) { Retry = () => { }, PlayNow = () => { } };
                _ = model.RefreshAsync(default);
            });
            yield return new Case("ranked-down", catalog.Ranked, r =>
            {
                var model = new RankedViewModel(new Fakes.Ranked { Down = true });
                new RankedView(r, model, () => 1_000_000_000_000, "me", () => { }, _ => { }) { Retry = () => { } };
                _ = model.RefreshAsync(default);
            });
            yield return new Case("achievements-down", catalog.Achievements, r =>
            {
                var model = new AchievementsViewModel(new Fakes.Achievements { Down = true });
                new AchievementsView(r, model, () => { }) { Retry = () => { } };
                _ = model.RefreshAsync(default);
            });
            yield return new Case("shop-down", catalog.Shop, r =>
            {
                var model = new ShopViewModel(new Fakes.Shop { Down = true });
                new ShopView(r, model, () => { }, _ => { }, _ => { }) { Retry = () => { } };
                _ = model.RefreshAsync(default);
            });
            yield return new Case("shop-empty", catalog.Shop, r =>
            {
                var model = new ShopViewModel(new Fakes.Shop());
                new ShopView(r, model, () => { }, _ => { }, _ => { }) { Retry = () => { } };
                _ = model.RefreshAsync(default);
                model.Show("voPack");
            });
            yield return new Case("pass-down", catalog.Pass, r =>
            {
                var model = new PassViewModel(new Fakes.Pass { Down = true });
                new PassView(r, model, () => 1_000_000_000_000, () => { }, (_, _) => { }) { Retry = () => { } };
                _ = model.RefreshAsync(default);
            });
            yield return new Case("friends-down", catalog.Friends, r =>
            {
                var model = new FriendsViewModel(new Fakes.Social { Down = true });
                new FriendsView(r, model, () => { }, new FriendsView.Actions(_ => { }, _ => { }, _ => { }, _ => { }, _ => { }), () => { });
                _ = model.RefreshAsync(default);
            });
            yield return new Case("friends-empty", catalog.Friends, r =>
            {
                var model = new FriendsViewModel(new Fakes.Social { NoFriends = true });
                new FriendsView(r, model, () => { }, new FriendsView.Actions(_ => { }, _ => { }, _ => { }, _ => { }, _ => { }), () => { }, () => { });
                _ = model.RefreshAsync(default);
            });
            yield return new Case("profile-down", catalog.Profile, r =>
            {
                var model = new ProfileViewModel(new Fakes.Social { Down = true });
                new ProfileView(r, model, () => { }, (_, _, _) => { }) { Retry = () => { } };
                _ = model.RefreshAsync(default);
            });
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

        private sealed class NoPresets : IPresetCatalog
        {
            public (ThullaRules Rules, Hulla.Protocol.Settings Settings)? Find(string presetId) => null;

            public Awaitable LoadAsync(System.Threading.CancellationToken cancellation)
            {
                var source = new AwaitableCompletionSource();
                source.SetResult();
                return source.Awaitable;
            }
        }
    }
}
#endif

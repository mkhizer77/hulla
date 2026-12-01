#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Hulla.Application.Services;
using Hulla.Application.Settings;
using Hulla.Application.Table;
using Hulla.Application.ViewModels;
using Hulla.Games.Thulla;
using Hulla.Presentation.Navigation;
using Hulla.Presentation.Screens.Home;
using Hulla.Presentation.Screens.Lobby;
using Hulla.Presentation.Share;
using Hulla.Presentation.Theme;
using Hulla.Protocol;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Hulla.Screens.Tests
{
    /// <summary>
    /// Draws Home, the lobby, the table at the thulla moment and the results to PNGs for eyeballing
    /// the look, once per table theme; explicit, so it only runs on request:
    /// <c>-testFilter Hulla.Screens.Tests.ScreenSnapshots</c>, files in HULLA_SNAPSHOT_DIR.
    /// </summary>
    public sealed class ScreenSnapshots
    {
        private static ScreenCatalog Catalog => AssetDatabase.LoadAssetAtPath<ScreenCatalog>("Assets/Settings/UI/ScreenCatalog.asset");

        private static PanelSettings Settings => AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/Settings/UI/PanelSettings.asset");

        private static string Dir => System.Environment.GetEnvironmentVariable("HULLA_SNAPSHOT_DIR") ?? "Temp";

        public static IEnumerable<TableSkin> Skins => new[] { TableSkin.Basant };

        private static IEnumerator Snap(string name, TableSkin skin, VisualTreeAsset? screen, System.Action<VisualElement> bind, bool nav = false) =>
            Snap(name, skin, screen, bind, nav, CardRenderer.Width, SnapSize.Height(1920), null);

        /// <summary>At a canvas size in panel units, with that size's class and, when given, safe-area padding.</summary>
        private static IEnumerator Snap(string name, TableSkin skin, VisualTreeAsset? screen, System.Action<VisualElement> bind, bool nav, int width, int height, Insets? insets)
        {
            SnapSize.UseFaces();
            name += "-" + skin.ToString().ToLowerInvariant();
            var task = CardRenderer.RenderAsync(Settings, width, height, root =>
            {
                if (insets != null)
                {
                    ScreenLayout.Apply(root, ScreenLayout.ClassOf(width), insets.Value);
                }

                root.AddToClassList(ThemeClasses.Skinned);
                root.AddToClassList(ThemeClasses.ClassOf(skin));
                root.AddToClassList(TextArt.LanguageClass(Presentation.Text.Strings.Locale));
                var instance = screen!.Instantiate();
                instance.style.flexGrow = 1;
                root.Add(instance);
                bind(instance);
                var layer = instance.Q(className: "screen");
                AmbientLayer.Decorate(layer, skin, reduceMotion: true);
                (layer?.Q(AmbientLayer.ScreenName) as AmbientLayer)?.Advance(1.3f);
                (layer?.Q(AmbientLayer.TableName) as AmbientLayer)?.Advance(1.3f);
                if (nav)
                {
                    var bar = new NavBar(Presentation.Text.UiText.NavLabel);
                    bar.Select(NavTab.Home);
                    bar.SetBadge(NavTab.Friends, 2);
                    root.Add(bar);
                }
            });
            var awaiter = task.GetAwaiter();
            while (!awaiter.IsCompleted)
            {
                yield return null;
            }

            Directory.CreateDirectory(Dir);
            File.WriteAllBytes(Path.Combine(Dir, name + ".png"), awaiter.GetResult());
        }

        [UnityTest, Explicit]
        public IEnumerator Home([ValueSource(nameof(Skins))] TableSkin skin)
        {
            var friends = new HomeFriendsViewModel(new Fakes.Social());
            yield return Snap("home", skin, Catalog.Home, r =>
            {
                new HomeView(r, new HomeViewModel(new Fakes.Session(), new Fakes.Gateway()) { LastName = "Khizer" }, null, (_, _) => { }, (_, _, _) => { }, (_, _, _) => { }, () => { }, (_, _) => { }, (_, _) => { }, friends, () => { }, "How to play");
                _ = friends.RefreshAsync(default);
                var daily = new DailyRewardViewModel(new Fakes.Daily());
                new DailyRewardCard(r.Q<VisualElement>("daily"), daily, () => { });
                _ = daily.RefreshAsync(0, default);
            }, nav: true);
        }

        /// <summary>Home at the Basant concept's own size (1080 x 1936 with the dock), to lay over the concept.</summary>
        [UnityTest, Explicit]
        public IEnumerator HomeAtConceptSize()
        {
            var friends = new HomeFriendsViewModel(new Fakes.Social { Online = 4 });
            var progress = new ProgressViewModel(new Fakes.Progress());
            yield return Snap("home-concept", TableSkin.Basant, Catalog.Home, r =>
            {
                new HomeView(r, new HomeViewModel(new Fakes.Session(), new Fakes.Gateway()) { LastName = "Lahori Lion 42" }, null, (_, _) => { }, (_, _, _) => { }, (_, _, _) => { }, () => { }, (_, _) => { }, (_, _) => { }, friends, () => { }, "How to play", null, progress, null, null, null, null, (_, _) => { });
                _ = friends.RefreshAsync(default);
                _ = progress.RefreshAsync(0, default);
                var daily = new DailyRewardViewModel(new Fakes.Daily());
                new DailyRewardCard(r.Q<VisualElement>("daily"), daily, () => { });
                _ = daily.RefreshAsync(0, default);
            }, true, 1080, 1936, null);
        }

        /// <summary>A phone, a 4:3 tablet in portrait and in landscape, with the brief's largest insets for each.</summary>
        public static IEnumerable<(int Width, int Height, Insets Insets)> Sizes => new[]
        {
            (1080, 1920, new Insets(150, 0, 100, 0)),
            (1440, 1920, new Insets(70, 0, 60, 0)),
            (1920, 1440, new Insets(70, 130, 60, 0)),
        };

        [UnityTest, Explicit]
        public IEnumerator AtEachSize()
        {
            foreach (var (width, height, insets) in Sizes)
            {
                var suffix = "-" + width + "x" + height;
                yield return Snap("size-home" + suffix, TableSkin.Basant, Catalog.Home, r =>
                {
                    new HomeView(r, new HomeViewModel(new Fakes.Session(), new Fakes.Gateway()) { LastName = "Khizer" }, null, (_, _) => { }, (_, _, _) => { }, (_, _, _) => { }, () => { }, (_, _) => { }, (_, _) => { }, new HomeFriendsViewModel(new Fakes.Social()), () => { }, "How to play");
                }, true, width, height, insets);

                var gateway = new Fakes.Gateway();
                var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
                yield return Snap("size-table" + suffix, TableSkin.Basant, Catalog.Table, r =>
                {
                    new ThullaTableView(r, client, new Fakes.Chat(), () => 5000, () => { });
                    var state = Fakes.InRound(5);
                    state.Round!.Seats[0].Hand = new List<string> { "AS", "KS", "9S", "QH", "8H", "2H", "JD", "9D", "5C", "3C", "TC" };
                    state.Round.Seats[0].HandCount = 11;
                    gateway.Deliver(MessageTypes.TableState, 5, state);
                    gateway.Deliver(MessageTypes.TurnStart, 5, new TurnStart { RoundId = "r", Seat = 0, Legal = new List<string> { "QH", "8H", "2H" }, DeadlineTs = 15000 });
                }, false, width, height, insets);
            }
        }

        /// <summary>The lobby at the Basant concept's size (1080 x 1936), six seats, three taken, the host crowned.</summary>
        [UnityTest, Explicit]
        public IEnumerator LobbyAtConceptSize()
        {
            var gateway = new Fakes.Gateway();
            var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
            yield return Snap("lobby-concept", TableSkin.Basant, Catalog.Lobby, r =>
            {
                new LobbyView(r, client, () => 0, () => { }, _ => true, _ => Fakes.Done(Domain.Result<bool>.Ok(true)), () => "Standard · 20 s turns · last card wins by draw", () => { }, () => { }, () => { });
                var state = Fakes.InRound(3, 6);
                state.Status = TableStatus.Open;
                state.Round = null;
                state.HostSeat = 2;
                state.Seats[0].Ready = false;
                state.Seats[3] = new Seat { SeatSeat = 3 };
                state.Seats[5] = new Seat { SeatSeat = 5 };
                gateway.Deliver(MessageTypes.TableState, 3, state);
            }, false, 1080, 1936, null);
        }

        [UnityTest, Explicit]
        public IEnumerator LoadingAtConceptSize()
        {
            yield return Snap("loading-concept", TableSkin.Basant, Catalog.Loading, r => new Presentation.Screens.Loading.LoadingView(r).Set(3, 4), false, 1080, 1936, null);
        }

        [UnityTest, Explicit]
        public IEnumerator QuickPlayAtConceptSize()
        {
            var model = new QuickPlayViewModel(new Fakes.Matchmaker());
            yield return Snap("quickplay-concept", TableSkin.Basant, Catalog.QuickPlay, r =>
            {
                new Presentation.Screens.QuickPlay.QuickPlayView(r, model, () => { });
                _ = model.StartAsync(4, default);
                model.Tick(12f);
            }, false, 1080, 1936, null);
        }

        [UnityTest, Explicit]
        public IEnumerator Lobby([ValueSource(nameof(Skins))] TableSkin skin)
        {
            var gateway = new Fakes.Gateway();
            var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
            yield return Snap("lobby", skin, Catalog.Lobby, r =>
            {
                new LobbyView(r, client, () => 0, () => { }, _ => true, null, () => "Standard · 20 s turns · loser: Bhabhi", () => { });
                var state = Fakes.InRound(3);
                state.Status = TableStatus.Open;
                state.Round = null;
                state.Seats[3] = new Seat { SeatSeat = 3, Connected = false };
                state.Seats[1].Ready = true;
                gateway.Deliver(MessageTypes.TableState, 3, state);
            });
        }

        [UnityTest, Explicit]
        public IEnumerator TableAtTheThulla([ValueSource(nameof(Skins))] TableSkin skin)
        {
            var gateway = new Fakes.Gateway();
            var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
            yield return Snap("table", skin, Catalog.Table, r =>
            {
                var view = new ThullaTableView(r, client, new Fakes.Chat(), () => 5000, () => { });
                var state = Fakes.InRound(5);
                state.Round!.Seats[0].Hand = new List<string> { "AS", "KS", "9S", "QH", "8H", "2H", "JD", "9D", "5C", "3C", "TC" };
                state.Round.Seats[0].HandCount = 11;
                state.Round.Trick.Plays = new List<Play> { new Play { Seat = 2, Card = "KH" }, new Play { Seat = 3, Card = "6H" } };
                state.Round.TurnSeat = 1;
                gateway.Deliver(MessageTypes.TableState, 5, state);
                gateway.Deliver(MessageTypes.TurnStart, 5, new TurnStart { RoundId = "r", Seat = 0, Legal = new List<string> { "QH", "8H", "2H" }, DeadlineTs = 12000 });
                var thulla = new ServerMessage(MessageTypes.MoveApplied, 6, new MoveApplied { RoundId = "r", Seat = 1, Move = new Move { Type = TypeEnum.PlayCard, Card = "7C" }, TrickIndex = 2, Thulla = true });
                gateway.Deliver(MessageTypes.MoveApplied, 6, thulla.Payload);
                view.Present(thulla);
                view.Tick(0.3f);
            });
        }

        /// <summary>A first-rounds tip at the start of a round: on my turn with cards I cannot play (GDD 17.4).</summary>
        [UnityTest, Explicit]
        public IEnumerator TableWithTip()
        {
            var gateway = new Fakes.Gateway();
            var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
            yield return Snap("table-tip", TableSkin.Basant, Catalog.Table, r =>
            {
                var view = new ThullaTableView(r, client, new Fakes.Chat(), () => 5000, () => { });
                view.UseHints(new ThullaHints(new Store()));
                var state = Fakes.InRound(5);
                state.Round!.Seats[0].Hand = new List<string> { "AS", "KS", "9S", "QH", "8H", "2H", "JD", "9D", "5C", "3C", "TC" };
                state.Round.Seats[0].HandCount = 11;
                state.Round.Trick.Plays = new List<Play> { new Play { Seat = 2, Card = "KH" }, new Play { Seat = 3, Card = "6H" } };
                gateway.Deliver(MessageTypes.TableState, 5, state);
                gateway.Deliver(MessageTypes.TurnStart, 5, new TurnStart { RoundId = "r", Seat = 0, Legal = new List<string> { "QH", "8H", "2H" }, DeadlineTs = 15000 });
            });
        }

        /// <summary>The shop's items at the table: your table, back and Desi court cards, and the giver's celebration behind the stamp.</summary>
        [UnityTest, Explicit]
        public IEnumerator TableWithCosmetics()
        {
            var gateway = new Fakes.Gateway();
            var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
            yield return Snap("table-cosmetics", TableSkin.Basant, Catalog.Table, r =>
            {
                var view = new ThullaTableView(r, client, new Fakes.Chat(), () => 5000, () => { });
                var state = Fakes.InRound(5);
                state.Seats[0].Cosmetics = new Cosmetics { Table = "table_basant_night", CardBack = "back_kites", CardFace = "face_desi_court" };
                state.Seats[1].Cosmetics = new Cosmetics { CardBack = "back_truck_art", Celebration = "celebration_dhol" };
                state.Round!.Seats[0].Hand = new List<string> { "AS", "KS", "QS", "QH", "8H", "2H", "JD", "9D", "KC", "3C", "TC" };
                state.Round.Seats[0].HandCount = 11;
                state.Round.Trick.Plays = new List<Play> { new Play { Seat = 2, Card = "KH" }, new Play { Seat = 3, Card = "6H" } };
                state.Round.TurnSeat = 1;
                state.Round.DiscardCount = 9;
                gateway.Deliver(MessageTypes.TableState, 5, state);
                var thulla = new ServerMessage(MessageTypes.MoveApplied, 6, new MoveApplied { RoundId = "r", Seat = 1, Move = new Move { Type = TypeEnum.PlayCard, Card = "7C" }, TrickIndex = 2, Thulla = true });
                gateway.Deliver(MessageTypes.MoveApplied, 6, thulla.Payload);
                view.Present(thulla);
                view.Tick(0.3f);
            });
        }

        [UnityTest, Explicit]
        public IEnumerator TableOnMyTurn([ValueSource(nameof(Skins))] TableSkin skin)
        {
            var gateway = new Fakes.Gateway();
            var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
            yield return Snap("table-turn", skin, Catalog.Table, r =>
            {
                new ThullaTableView(r, client, new Fakes.Chat(), () => 5000, () => { });
                var state = Fakes.InRound(5);
                state.Round!.Seats[0].Hand = new List<string> { "AS", "KS", "9S", "QH", "8H", "2H", "JD", "9D", "5C", "3C", "TC" };
                state.Round.Seats[0].HandCount = 11;
                state.Round.Trick.Plays = new List<Play> { new Play { Seat = 2, Card = "KH" }, new Play { Seat = 3, Card = "6H" } };
                gateway.Deliver(MessageTypes.TableState, 5, state);
                gateway.Deliver(MessageTypes.TurnStart, 5, new TurnStart { RoundId = "r", Seat = 0, Legal = new List<string> { "QH", "8H", "2H" }, DeadlineTs = 15000 });
            });
        }

        /// <summary>
        /// The lobby and the table with photo avatars (OQ-074): every seat but one has a photo, which takes the
        /// preset's place in the same rim; the seat without one keeps its face or initial.
        /// </summary>
        [UnityTest, Explicit]
        public IEnumerator WithPhotos()
        {
            var cache = new Hulla.Application.Social.AvatarPhotoCache(new Fakes.Photos());
            var previous = Presentation.TableKit.AvatarArt.Photos;
            Presentation.TableKit.AvatarArt.Photos = cache;
            var ids = new[] { "me", "u1", "u2", "u3", "u4" };
            for (var n = 0; n < ids.Length; n++)
            {
                var id = ids[n];
                var copy = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                copy.LoadImage(File.ReadAllBytes("Assets/_Project/Presentation/Art/Avatars/a0" + (8 - n) + ".png"));
                var pixels = copy.GetPixels32();
                for (var p = 0; p < pixels.Length; p++)
                {
                    // A tinted copy reads as a different picture from the preset faces.
                    pixels[p] = new Color32((byte)(pixels[p].r * 0.8f), pixels[p].g, (byte)System.Math.Min(255, pixels[p].b + 40), 255);
                }

                copy.SetPixels32(pixels);
                cache.Put(id, "v1", copy.EncodeToJPG());
            }

            var gateway = new Fakes.Gateway();
            var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
            yield return Snap("photos-table", TableSkin.Basant, Catalog.Table, r =>
            {
                new ThullaTableView(r, client, new Fakes.Chat(), () => 5000, () => { });
                var state = Fakes.InRound(5, 5);
                state.Mode = TableMode.Private;
                foreach (var seat in state.Seats)
                {
                    seat.Photo = seat.PlayerId == "u3" ? null : "v1";
                }

                state.Round!.Seats[0].Hand = new List<string> { "AS", "KS", "9S", "QH", "8H", "2H", "JD" };
                state.Round.Seats[0].HandCount = 7;
                state.Round.TurnSeat = 2;
                gateway.Deliver(MessageTypes.TableState, 5, state);
            });

            var lobbyGateway = new Fakes.Gateway();
            var lobbyClient = new TableClient(lobbyGateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
            yield return Snap("photos-lobby", TableSkin.Basant, Catalog.Lobby, r =>
            {
                new LobbyView(r, lobbyClient, () => 0, () => { }, _ => true, null, () => "", () => { });
                var state = Fakes.InRound(3, 4);
                state.Status = TableStatus.Open;
                state.Round = null;
                state.Mode = TableMode.Private;
                foreach (var seat in state.Seats)
                {
                    seat.Photo = seat.PlayerId == "u2" ? null : "v1";
                }

                lobbyGateway.Deliver(MessageTypes.TableState, 3, state);
            });
            Presentation.TableKit.AvatarArt.Photos = previous;
        }

        /// <summary>The Thulla table at 3 to 6 seats, on my turn and waiting: the seat pods at every count.</summary>
        [UnityTest, Explicit]
        public IEnumerator TableAtEachCount()
        {
            foreach (var count in new[] { 3, 4, 5, 6 })
            {
                foreach (var mine in new[] { true, false })
                {
                    var gateway = new Fakes.Gateway();
                    var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
                    yield return Snap("table-" + count + (mine ? "-mine" : "-wait"), TableSkin.Basant, Catalog.Table, r =>
                    {
                        new ThullaTableView(r, client, new Fakes.Chat(), () => 5000, () => { });
                        var state = Fakes.InRound(5, count);
                        state.Round!.Seats[0].Hand = new List<string> { "AS", "KS", "9S", "QH", "8H", "2H", "JD", "9D", "5C", "3C", "TC" };
                        state.Round.Seats[0].HandCount = 11;
                        state.Round.Trick.Plays = new List<Play> { new Play { Seat = 1, Card = "6H" } };
                        state.Round.TurnSeat = mine ? 0 : 2;
                        gateway.Deliver(MessageTypes.TableState, 5, state);
                        gateway.Deliver(MessageTypes.TurnStart, 5, new TurnStart { RoundId = "r", Seat = mine ? 0 : 2, Legal = mine ? new List<string> { "QH", "8H", "2H" } : new List<string>(), DeadlineTs = 15000 });
                    });
                }
            }
        }

        [UnityTest, Explicit]
        public IEnumerator TableOfSix([ValueSource(nameof(Skins))] TableSkin skin)
        {
            var gateway = new Fakes.Gateway();
            var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
            yield return Snap("table-six", skin, Catalog.Table, r =>
            {
                new ThullaTableView(r, client, new Fakes.Chat(), () => 5000, () => { });
                var state = Fakes.InRound(5, 6);
                state.Round!.Seats[0].Hand = new List<string> { "AS", "9S", "QH", "8H", "JD", "5C", "TC" };
                state.Round.Seats[0].HandCount = 7;
                state.Round.Trick.Plays = new List<Play> { new Play { Seat = 3, Card = "KH" }, new Play { Seat = 4, Card = "6H" }, new Play { Seat = 5, Card = "AH" } };
                state.Round.TurnSeat = 0;
                gateway.Deliver(MessageTypes.TableState, 5, state);
            });
        }

        [UnityTest, Explicit]
        public IEnumerator SettingsWithThemes([ValueSource(nameof(Skins))] TableSkin skin)
        {
            yield return Snap("settings", skin, Catalog.Settings, r =>
            {
                var settings = new SettingsModel(new Store());
                new Presentation.Screens.Settings.SettingsView(r, settings, () => { });
            });
        }

        private sealed class Store : ISettingsStore
        {
            private readonly Dictionary<string, int> _values = new Dictionary<string, int>();

            public int GetInt(string key, int fallback) => _values.TryGetValue(key, out var v) ? v : fallback;

            public void SetInt(string key, int value) => _values[key] = value;

            public void Save()
            {
            }
        }

        [UnityTest, Explicit]
        public IEnumerator Results([ValueSource(nameof(Skins))] TableSkin skin)
        {
            var gateway = new Fakes.Gateway();
            var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
            yield return Snap("results", skin, Catalog.Table, r =>
            {
                var view = new ThullaTableView(r, client, new Fakes.Chat(), () => 1000, () => { });
                view.UseShare(() => { });
                view.UseFairness(_ => { });
                view.UseChangeRules(() => { });
                view.UseSwitchGame(Presentation.Text.Strings.Format(Presentation.Text.UiText.SwitchToGame, Presentation.Text.UiText.GameRung), () => { });
                view.SetFriendActions(_ => true, _ => { });
                // The still frame: the entrance would catch the podium mid-flight.
                view.ApplySettings(false, true, false, false, null);
                gateway.Deliver(MessageTypes.TableState, 5, Fakes.InRound(5));
                var stats = new List<SeatStats>();
                for (var i = 0; i < 4; i++)
                {
                    stats.Add(new SeatStats { CardsPickedUp = i == 2 ? 14 : 3, ThullasGiven = i == 1 ? 4 : 1 });
                }

                gateway.Deliver(MessageTypes.RoundEnd, 6, new RoundEnd { RoundId = "r", BhabhiSeat = 2, EscapeOrder = new List<long> { 3, 0, 1 }, Points = new List<long>(), Stats = stats, Fairness = new Fairness { Seed = "s", Commitment = "c", DeckOrder = new List<string>() } });
                view.ShowReward("+120 XP · +40 coins");
                view.OfferBigThulla("r");
            });
        }

        [UnityTest, Explicit]
        public IEnumerator RungResult([ValueSource(nameof(Skins))] TableSkin skin)
        {
            var (gateway, client) = RungScreens.NewClient();
            yield return Snap("rung-result", skin, Catalog.Table, r =>
            {
                var view = new Hulla.Games.Rung.RungTableView(r, client, new Fakes.Chat(), () => 1000, () => { }, null, true);
                view.UseShare(() => { });
                view.UseFairness((_, _) => { });
                view.UseChangeRules(() => { });
                RungScreens.DeliverResult(gateway);
                view.ShowReward("+80 XP · +30 coins");
                view.ShowLevel(4, 0.6f);
            });
        }

        [UnityTest, Explicit]
        public IEnumerator Dialog([ValueSource(nameof(Skins))] TableSkin skin)
        {
            yield return Snap("dialog", skin, Catalog.Home, r => r.Add(ShellView.Dialog(
                "Ayesha wants to add you as a friend after your game together on Hulla. Add them?",
                Presentation.Text.UiText.AddFriend,
                Presentation.Text.UiText.NotNow,
                () => { },
                () => { })));
        }

        /// <summary>First launch's name card as AppFlow.AskName builds it: the mark, the field and its two pills.</summary>
        [UnityTest, Explicit]
        public IEnumerator NameCard()
        {
            yield return Snap("name-card", TableSkin.Basant, Catalog.Loading, r =>
            {
                var overlay = new VisualElement();
                overlay.AddToClassList("overlay");
                overlay.AddToClassList("gate");
                overlay.AddToClassList("gate--name");
                overlay.AddToClassList(Backdrop.CalmClass);
                var mark = new VisualElement();
                mark.AddToClassList("gate__mark");
                overlay.Add(mark);
                var plate = new VisualElement();
                plate.AddToClassList("gate__plate");
                var title = new Label(Presentation.Text.UiText.YourName);
                title.AddToClassList("gate__title");
                plate.Add(title);
                var line = new Label(Presentation.Text.UiText.ChangeAnyTime);
                line.AddToClassList("gate__line");
                plate.Add(line);
                var field = new TextField { value = "Pindi Peacock 32", isReadOnly = true };
                field.AddToClassList("gate__name");
                plate.Add(field);
                var row = new VisualElement();
                row.AddToClassList("gate__row");
                foreach (var (text, kind) in new[] { (Presentation.Text.UiText.AnotherName, ChunkyIconKind.Refresh), (Presentation.Text.UiText.TypeMyOwn, ChunkyIconKind.Pencil) })
                {
                    var button = new Button { text = text };
                    button.AddToClassList("gate__small");
                    var icon = new ChunkyIcon(kind);
                    icon.AddToClassList("gate__icon");
                    button.Add(icon);
                    row.Add(button);
                }

                plate.Add(row);
                var go = new Button { text = Presentation.Text.UiText.Continue };
                go.AddToClassList("gate__go");
                plate.Add(go);
                overlay.Add(plate);
                r.Add(overlay);
            });
        }
    }
}
#endif

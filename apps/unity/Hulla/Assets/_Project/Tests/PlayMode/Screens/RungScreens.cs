#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Hulla.Application.Services;
using Hulla.Application.Table;
using Hulla.Games.Rung;
using Hulla.Presentation.Navigation;
using Hulla.Presentation.Screens.Lobby;
using Hulla.Presentation.Share;
using Hulla.Presentation.Text;
using Hulla.Protocol;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Hulla.Screens.Tests
{
    /// <summary>
    /// The Rung table and the lobby's game switch on the real screen assets, driven by server messages.
    /// The Render tests are explicit and draw PNGs for eyeballing: <c>-testFilter Hulla.Screens.Tests.RungScreens</c>,
    /// folder in HULLA_SNAPSHOT_OUT.
    /// </summary>
    public sealed class RungScreens
    {
        private static readonly string[] Names = { "Karachi Tiger 81", "Ali", "Sara", "Noor" };

        private static ScreenCatalog Catalog => AssetDatabase.LoadAssetAtPath<ScreenCatalog>("Assets/Settings/UI/ScreenCatalog.asset");

        private static List<Seat> Seats(int bots = 0, int empty = 0)
        {
            var seats = new List<Seat>();
            for (var i = 0; i < 4; i++)
            {
                var free = i >= 4 - empty;
                var bot = !free && i >= 4 - empty - bots;
                seats.Add(new Seat { SeatSeat = i, PlayerId = free ? null : i == 0 ? "me" : bot ? "bot_" + i : "u" + i, DisplayName = free ? null : Names[i], Connected = !free, Ready = !free, Bot = bot ? true : (bool?)null, Avatar = free ? null : "a0" + (i + 2) });
            }

            return seats;
        }

        private static TableState Table(GameId game, RungView? view, long seq, int bots = 0, int empty = 0, SeriesState? series = null) => new TableState
        {
            GameId = game,
            Code = "K7Q2MX",
            Mode = TableMode.Private,
            Status = view == null ? TableStatus.Open : TableStatus.InRound,
            HostSeat = 0,
            LastSeq = seq,
            Seats = Seats(bots, empty),
            Spectators = new List<Spectator>(),
            Rules = new RulesSelection { GameId = game, Preset = game == GameId.Rung ? Preset.Rung : (Preset?)null },
            RungRound = view,
            Series = series ?? new SeriesState { Points = new List<long>(), LoserTally = new List<long>() },
        };

        private static RungView View(RungPhase phase, IList<string> hand, long caller, Suit? trump, long turn, IList<RungPlay>? plays = null, long pile = 0, long? lastWinner = null, long us = 0, long them = 0, Collect collect = Collect.Double) => new RungView
        {
            Phase = phase,
            DealerSeat = (caller + 3) % 4,
            CallerSeat = caller,
            Trump = trump,
            TurnSeat = turn,
            Counts = new List<long> { us, them },
            Pile = pile,
            LastWinner = lastWinner,
            HandCounts = new List<long> { hand.Count, hand.Count, hand.Count, hand.Count },
            Hand = new List<string>(hand),
            Rules = new RungRules { Collect = collect },
            Commitment = "abc",
            Trick = new RungTrick { LeaderSeat = caller, Plays = new List<RungPlay>(plays ?? new RungPlay[0]) },
            Stats = new List<RungSeatStats>(),
        };

        private static readonly string[] Five = { "AS", "KS", "9H", "4C", "JD" };

        private static readonly string[] Thirteen = { "AS", "KS", "9S", "4S", "QH", "8H", "2H", "JD", "9D", "5D", "5C", "3C", "2C" };

        internal static (Fakes.Gateway Gateway, TableClient Client) NewClient()
        {
            var gateway = new Fakes.Gateway();
            return (gateway, new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1));
        }

        private static void DeliverCall(Fakes.Gateway gateway, bool mine, bool canRedeal)
        {
            gateway.Deliver(MessageTypes.TableState, 5, Table(GameId.Rung, View(RungPhase.Call, Five, mine ? 0 : 1, null, mine ? 0 : 1), 5));
            if (mine)
            {
                gateway.Deliver(MessageTypes.TurnStart, 5, new TurnStart { RoundId = "r_1", Seat = 0, Legal = new List<string>(), DeadlineTs = 20000, Phase = "call", Suits = new List<Suit> { Suit.S, Suit.H, Suit.C, Suit.D }, CanRedeal = canRedeal });
            }
        }

        private static void DeliverPlay(Fakes.Gateway gateway)
        {
            var plays = new List<RungPlay> { new RungPlay { Seat = 2, Card = "KH" }, new RungPlay { Seat = 3, Card = "6H" } };
            gateway.Deliver(MessageTypes.TableState, 5, Table(GameId.Rung, View(RungPhase.Play, Thirteen, 2, Suit.S, 0, plays, pile: 2, lastWinner: 2, us: 3, them: 2), 5,
                series: new SeriesState { RoundsPlayed = 2, Points = new List<long>(), LoserTally = new List<long>(), Teams = new RungTeams { Points = new List<long> { 2, 1 }, Courts = new List<long> { 0, 0 }, DealsWon = new List<long> { 1, 1 } } }));
            gateway.Deliver(MessageTypes.TurnStart, 5, new TurnStart { RoundId = "r_1", Seat = 0, Legal = new List<string> { "QH", "8H", "2H" }, DeadlineTs = 20000, Phase = "play" });
        }

        /// <summary>My pair has seven tricks and I choose: stop here or play on for a court (RG20).</summary>
        private static void DeliverCourtChoice(Fakes.Gateway gateway)
        {
            DeliverPlay(gateway);
            gateway.Deliver(MessageTypes.RungCourtChoiceOpened, 6, new RungCourtChoiceOpened { RoundId = "r_1", Seat = 0, Team = 0 });
            gateway.Deliver(MessageTypes.TurnStart, 6, new TurnStart { RoundId = "r_1", Seat = 0, Legal = new List<string>(), DeadlineTs = 20000, Phase = "courtChoice" });
        }

        internal static void DeliverResult(Fakes.Gateway gateway) => DeliverResult(gateway, RungOutcomeKind.Win);

        /// <summary>A deal won at seven tricks to four, with the cards a player still holds when it stops there.</summary>
        internal static void DeliverResultAtSeven(Fakes.Gateway gateway)
        {
            gateway.Deliver(MessageTypes.TableState, 5, Table(GameId.Rung, View(RungPhase.Play, new[] { "9S", "QH" }, 2, Suit.S, 0, null, us: 6, them: 4), 5));
            DeliverEnd(gateway, RungOutcomeKind.Win);
        }

        private static void DeliverResult(Fakes.Gateway gateway, RungOutcomeKind kind)
        {
            DeliverPlay(gateway);
            DeliverEnd(gateway, kind);
        }

        private static void DeliverEnd(Fakes.Gateway gateway, RungOutcomeKind kind)
        {
            gateway.Deliver(MessageTypes.RungRoundEnd, 6, new RungRoundEnd
            {
                RoundId = "r_1", WinnerTeam = 0, Kind = kind, ByCaller = true, Counts = new List<long> { 7, kind == RungOutcomeKind.Win ? 4 : 0 }, DealPoints = 1,
                Points = new List<long> { 1, 0, 1, 0 }, Stats = new List<RungSeatStats>(), Trump = Suit.S,
                Fairness = new RungFairness { Commitment = "abc", Seed = "00", DeckOrder = new List<string>() },
                Series = new SeriesState { RoundsPlayed = 3, Points = new List<long>(), LoserTally = new List<long>(), Teams = new RungTeams { Points = new List<long> { 3, 1 }, Courts = new List<long> { 0, 0 }, DealsWon = new List<long> { 2, 1 } } },
            });
        }

        private static RungTableView NewTable(TableClient client, out VisualElement screen, Hulla.Presentation.Audio.SoundPlayer? sounds = null)
        {
            screen = Catalog.Table!.Instantiate();
            return new RungTableView(screen, client, new Fakes.Chat(), () => 0, () => { }, sounds);
        }

        [Test]
        public void TheRungTableAsksForItsOwnSoundsOnACallAKaatAPileAndTheDealsEnd()
        {
            // The SFX setting at 0: the table still asks, and nothing is played or built.
            var sounds = new Hulla.Presentation.Audio.SoundPlayer { Volume = 0f };
            var asked = new List<Hulla.Presentation.Audio.Sound>();
            sounds.Asked += asked.Add;
            var (gateway, client) = NewClient();
            var view = NewTable(client, out _, sounds);
            DeliverPlay(gateway);
            var seq = 5L;
            List<Hulla.Presentation.Audio.Sound> After(string type, object payload)
            {
                asked.Clear();
                seq++;
                gateway.Deliver(type, seq, payload);
                view.Present(new ServerMessage(type, seq, payload));
                return asked;
            }

            RungRoundEnd End(RungOutcomeKind kind, long winner, bool byCaller) => new RungRoundEnd
            {
                RoundId = "r_1", WinnerTeam = winner, Kind = kind, ByCaller = byCaller, Counts = new List<long> { 7, 4 }, DealPoints = 1,
                Points = new List<long> { 1, 0, 1, 0 }, Stats = new List<RungSeatStats>(), Trump = Suit.S,
                Fairness = new RungFairness { Commitment = "abc", Seed = "00", DeckOrder = new List<string>() },
            };

            CollectionAssert.AreEqual(new[] { Hulla.Presentation.Audio.Sound.RungCall }, After(MessageTypes.RungTrumpCalled, new RungTrumpCalled { RoundId = "r_1", Seat = 2, Suit = Suit.S }));
            CollectionAssert.AreEqual(new[] { Hulla.Presentation.Audio.Sound.RungKaat }, After(MessageTypes.RungCardPlayed, new RungCardPlayed { RoundId = "r_1", Seat = 0, Card = "9S", Cut = true }));
            CollectionAssert.AreEqual(new[] { Hulla.Presentation.Audio.Sound.CardTap }, After(MessageTypes.RungCardPlayed, new RungCardPlayed { RoundId = "r_1", Seat = 1, Card = "3H" }));
            CollectionAssert.AreEqual(new[] { Hulla.Presentation.Audio.Sound.RungOneMore }, After(MessageTypes.RungTrickWon, new RungTrickWon { RoundId = "r_1", Winner = 0, Pile = 3, Counts = new List<long> { 3, 2 }, Cards = new List<string>() }));
            CollectionAssert.AreEqual(new[] { Hulla.Presentation.Audio.Sound.RungPile }, After(MessageTypes.RungPileTaken, new RungPileTaken { RoundId = "r_1", Seat = 0, Team = 0, Tricks = 4, Counts = new List<long> { 7, 2 } }));
            CollectionAssert.IsEmpty(After(MessageTypes.RungTrickWon, new RungTrickWon { RoundId = "r_1", Winner = 1, Pile = 0, Counts = new List<long> { 7, 3 }, Cards = new List<string>() }));
            CollectionAssert.AreEqual(new[] { Hulla.Presentation.Audio.Sound.RungDealWon }, After(MessageTypes.RungRoundEnd, End(RungOutcomeKind.Win, 0, true)));
            CollectionAssert.AreEqual(new[] { Hulla.Presentation.Audio.Sound.RungDealLost }, After(MessageTypes.RungRoundEnd, End(RungOutcomeKind.Win, 1, true)));
            CollectionAssert.AreEqual(new[] { Hulla.Presentation.Audio.Sound.RungCourt }, After(MessageTypes.RungRoundEnd, End(RungOutcomeKind.Court, 0, true)));
            CollectionAssert.AreEqual(new[] { Hulla.Presentation.Audio.Sound.RungGoonCourt }, After(MessageTypes.RungRoundEnd, End(RungOutcomeKind.Court, 1, false)));
            CollectionAssert.AreEqual(new[] { Hulla.Presentation.Audio.Sound.RungGoonCourt }, After(MessageTypes.RungRoundEnd, End(RungOutcomeKind.Court52, 0, true)));
            view.Dispose();
            sounds.Dispose();
        }

        [Test]
        public void TheTutorialCoachSpeaksOverTheRungTable()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out var screen);
            DeliverPlay(gateway);
            Assert.AreEqual("", view.CoachText, "no bubble at a real table");
            view.UseTutorial(() => "How to play · 2 of 6");
            Assert.IsTrue(screen.ClassListContains("table--tutorial"));
            Assert.AreEqual("How to play · 2 of 6", screen.Q<Label>("info").text);
            var refused = "";
            view.CardRefused += card => refused = card;
            var taps = 0;
            view.ShowCoach("Follow the suit that was led.", "Next", () => taps++);
            Assert.AreEqual("Follow the suit that was led.", view.CoachText);
            Assert.AreEqual(DisplayStyle.Flex, screen.Q<Button>("coach-next").style.display.value);
            view.ShowCoach("Only your hearts are lit.");
            Assert.AreEqual(DisplayStyle.None, screen.Q<Button>("coach-next").style.display.value, "a plain line has no button");
            view.HideCoach();
            Assert.AreEqual("", view.CoachText);
            Assert.AreEqual(0, taps);
            Assert.AreEqual("", refused);
            view.Dispose();
            client.Dispose();
        }

        [Test]
        public void TheCallerSeesFourSuitsAndTheRedealWhenOffered()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out var screen);
            DeliverCall(gateway, mine: true, canRedeal: true);
            Assert.AreEqual(RungText.Choose, view.AskTitle);
            Assert.AreEqual(4, screen.Query<Button>(className: "rung-ask__suit").ToList().Count);
            Assert.IsNotNull(screen.Q<Button>("call-redeal"));
            Assert.AreEqual(RungText.TurnCall, view.StatusText, "the turn line says what the turn asks for");
            view.Dispose();
        }

        [Test]
        public void EveryoneElseSeesWhoIsChoosing()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out var screen);
            DeliverCall(gateway, mine: false, canRedeal: false);
            // The top notice says it for as long as Ali chooses; nothing sits on the felt (owner, 2 Dec).
            StringAssert.Contains("Ali", Hulla.Presentation.Navigation.Toasts.Held);
            Assert.AreEqual("", view.AskTitle);
            Assert.AreEqual(0, screen.Query<Button>(className: "rung-ask__suit").ToList().Count);
            view.Dispose();
        }

        [Test]
        public void InPlayThePanelIsGoneAndTheBarShowsTheTricksFromMySide()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out var screen);
            DeliverPlay(gateway);
            Assert.AreEqual("", view.AskTitle);
            StringAssert.Contains("3", view.ScoreText);
            StringAssert.StartsWith(RungText.Us, view.ScoreText);
            Assert.AreEqual(DisplayStyle.Flex, screen.Q<Label>("rung-pile").style.display.value);
            Assert.AreEqual(DisplayStyle.Flex, screen.Q<Label>("rung-trump").style.display.value);
            // Thulla's own controls are not on a Rung table.
            Assert.AreEqual(DisplayStyle.None, screen.Q<Button>("take-hand").style.display.value);
            view.Dispose();
        }

        [Test]
        public void TheRungMedallionIsDrawnOverBothScorePlates()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out var screen);
            DeliverResult(gateway);
            var row = screen.Q(className: "rung-result__score");
            var medal = row.Q(className: "rung-result__medallion");
            Assert.AreEqual(row.childCount - 1, row.IndexOf(medal), "the medallion is the row's last child, so it paints over the orange plate");
            Assert.Less(row.IndexOf(row.Q(className: "rung-bar__team--them")), row.IndexOf(medal));
            view.Dispose();
        }

        [Test]
        public void TheDealResultOffersLobbyAndTheNextDealOnly()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out var screen);
            DeliverResult(gateway);
            Assert.AreEqual(RungText.DealWon, view.ResultTitle);
            // Owner, 10 Dec: Lobby and Next deal, Share and a small Leave; rules and switching live in the lobby.
            Assert.AreEqual(DisplayStyle.Flex, screen.Q<Button>("rung-lobby").style.display.value);
            Assert.AreEqual(UiText.BackToLobby, screen.Q<Button>("rung-lobby").text);
            foreach (var gone in new[] { "rung-switch", "rung-fair", "rung-change-rules" })
            {
                Assert.IsNull(screen.Q<Button>(gone), gone);
            }

            var main = screen.Q("go-main");
            Assert.AreEqual(new[] { "rung-lobby", "rung-again", "rung-share" }, main.Children().Select(c => c.name).ToArray());
            using (var click = NavigationSubmitEvent.GetPooled())
            {
                click.target = screen.Q<Button>("rung-again");
                screen.Q<Button>("rung-again").SendEvent(click);
            }

            view.Dispose();
        }

        [Test]
        public void TheDealResultShowsWhatTheDealPaidAndWhoToAdd()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out var screen);
            DeliverResult(gateway);
            Assert.AreEqual("", view.RewardText, "nothing until the server has paid the deal");
            view.ShowReward(Strings.Format(UiText.RewardLine, 12, 18));
            view.ShowLevel(4, 0.5f);
            view.OfferDouble(UiText.DoubleForAd, () => { });
            view.SetFriendActions(id => id == "u1", _ => { });
            StringAssert.Contains("18", screen.Q<Label>("rung-result-reward").text);
            Assert.AreEqual(DisplayStyle.Flex, screen.Q<VisualElement>("rung-result-level").style.display.value);
            Assert.AreEqual(DisplayStyle.Flex, screen.Q<Button>("rung-result-double").style.display.value);
            Assert.AreEqual(1, screen.Q<VisualElement>("rung-result-friends").Query<Button>(className: "chip").ToList().Count, "one co-player is not a friend yet");
            // The next deal's result starts empty again.
            gateway.Deliver(MessageTypes.RungRoundEnd, 7, new RungRoundEnd
            {
                RoundId = "r_2", WinnerTeam = 1, Kind = RungOutcomeKind.Win, ByCaller = true, Counts = new List<long> { 3, 7 }, DealPoints = 1,
                Points = new List<long> { 0, 1, 0, 1 }, Stats = new List<RungSeatStats>(), Trump = Suit.S,
                Fairness = new RungFairness { Commitment = "abc", Seed = "00", DeckOrder = new List<string>() },
                Series = new SeriesState { RoundsPlayed = 4, Points = new List<long>(), LoserTally = new List<long>(), Teams = new RungTeams { Points = new List<long> { 3, 2 }, Courts = new List<long> { 0, 0 }, DealsWon = new List<long> { 2, 2 } } },
            });
            Assert.AreEqual("", view.RewardText);
            Assert.AreEqual(DisplayStyle.None, screen.Q<Button>("rung-result-double").style.display.value);
            view.Dispose();
        }

        [Test]
        public void TheRungRulebookHasItsSectionsAndTheTablesRuleSet()
        {
            var away = RungRulebook.Build(null);
            Assert.AreEqual(9, away.Count);
            Assert.AreEqual("words", away[1].Id, "the words come right after the goal");
            StringAssert.StartsWith("Bazi", away[1].Lines[5]);
            foreach (var section in away)
            {
                Assert.IsFalse(section.Title.StartsWith("rulebook."), section.Id + " has a title");
                foreach (var line in section.Lines)
                {
                    Assert.IsFalse(line.StartsWith("rulebook."), section.Id + " has every line");
                }
            }

            var (gateway, client) = NewClient();
            gateway.Deliver(MessageTypes.TableState, 3, Table(GameId.Rung, null, 3));
            var atTable = RungRulebook.Build(client.Model);
            Assert.AreEqual(10, atTable.Count);
            StringAssert.Contains("Double Sar", atTable[9].Lines[0]);
        }

        [Test]
        public void TheRulebookOffersTheOtherGamesBook()
        {
            var screen = Catalog.Rulebook!.Instantiate();
            var opened = false;
            _ = new Hulla.Presentation.Screens.Rulebook.RulebookView(screen, Hulla.Games.Thulla.RulebookText.TitleRung, RungRulebook.Build(null), () => { }, null, (Hulla.Games.Thulla.RulebookText.TitleThulla, () => opened = true));
            var chip = screen.Q<Button>("other-game");
            Assert.IsNotNull(chip);
            Assert.AreEqual(Hulla.Games.Thulla.RulebookText.TitleThulla, chip.text);
            Assert.AreEqual(10, screen.Q<VisualElement>("contents").childCount, "the other game, then a chip a section");
            Assert.IsFalse(opened);
        }

        [Test]
        public void TheLobbyOffersTheSwitchToTheHostAndBotsInBothGames()
        {
            var (gateway, client) = NewClient();
            var screen = Catalog.Lobby!.Instantiate();
            var lobby = new LobbyView(screen, client, () => 0, () => { }) { RungOffered = true };
            gateway.Deliver(MessageTypes.TableState, 3, Table(GameId.Thulla, null, 3, empty: 2));
            Assert.IsTrue(lobby.ShowsSwitchGame);
            StringAssert.Contains("Rung", lobby.SwitchGameText);
            Assert.IsTrue(lobby.ShowsAddBot);
            gateway.Deliver(MessageTypes.GameChanged, 4, new GameChanged { GameId = GameId.Rung, ChangedBy = 0, Rules = new RulesSelection { GameId = GameId.Rung, Preset = Preset.Rung } });
            gateway.Deliver(MessageTypes.TableState, 4, Table(GameId.Rung, null, 4, empty: 2));
            Assert.IsTrue(lobby.ShowsAddBot);
            StringAssert.Contains("Thulla", lobby.SwitchGameText);
            lobby.Dispose();
        }

        [Test]
        public void TheRungLobbyShowsTwoPairsAndTheHostSwapsPartners()
        {
            var (gateway, client) = NewClient();
            var screen = Catalog.Lobby!.Instantiate();
            var lobby = new LobbyView(screen, client, () => 0, () => { }) { RungOffered = true };
            gateway.Deliver(MessageTypes.TableState, 3, Table(GameId.Rung, null, 3));
            Assert.AreEqual(UiText.RoomRung, screen.Q<Label>("title").text);
            Assert.AreEqual(2, screen.Query(className: "lobby__seat--us").ToList().Count, "my pair");
            Assert.AreEqual(2, screen.Query(className: "lobby__seat--them").ToList().Count, "the other pair");
            Assert.IsTrue(lobby.ShowsSwapPartners);
            lobby.SwapPartners();
            lobby.SwapPartners();
            var swaps = gateway.Sent.FindAll(m => m.Type == MessageTypes.SwapSeats);
            Assert.AreEqual(2, swaps.Count);
            Assert.AreEqual((1L, 2L), (((SwapSeats)swaps[0].Payload).A, ((SwapSeats)swaps[0].Payload).B), "the seat beside me trades with my partner");
            Assert.AreEqual((2L, 3L), (((SwapSeats)swaps[1].Payload).A, ((SwapSeats)swaps[1].Payload).B), "then the other side, so every partner comes round");
            gateway.Deliver(MessageTypes.TableState, 4, Table(GameId.Thulla, null, 4));
            Assert.AreEqual(UiText.RoomThulla, screen.Q<Label>("title").text);
            Assert.AreEqual(0, screen.Query(className: "lobby__seat--us").ToList().Count, "Thulla has no pairs");
            Assert.IsFalse(lobby.ShowsSwapPartners);
            lobby.Dispose();
        }

        /// <summary>A private Thulla room of six seats: me as host, then <paramref name="bots"/> bots, the rest empty.</summary>
        private static TableState ThullaRoom(long seq, int bots, bool host = true) => new TableState
        {
            GameId = GameId.Thulla,
            Code = "K7Q2MX",
            Mode = TableMode.Private,
            Status = TableStatus.Open,
            HostSeat = host ? 0 : 1,
            LastSeq = seq,
            Seats = ThullaSeats(bots, host),
            Spectators = new List<Spectator>(),
            Rules = new RulesSelection { GameId = GameId.Thulla },
            Series = new SeriesState { Points = new List<long>(), LoserTally = new List<long>() },
        };

        private static List<Seat> ThullaSeats(int bots, bool host)
        {
            var seats = new List<Seat>();
            var people = host ? 1 : 2;
            for (var i = 0; i < 6; i++)
            {
                var bot = i >= people && i < people + bots;
                var free = i >= people + bots;
                seats.Add(new Seat { SeatSeat = i, PlayerId = free ? null : i == 0 ? "me" : bot ? "bot_" + i : "u" + i, DisplayName = free ? null : "Seat " + i, Connected = !free, Ready = bot, Bot = bot ? true : (bool?)null, Avatar = free ? null : "a0" + (i + 2) });
            }

            return seats;
        }

        [UnityTest]
        public IEnumerator AThullaHostAloneAddsBotsUpToThree()
        {
            var (gateway, client) = NewClient();
            var host = new GameObject("lobby");
            var document = host.AddComponent<UIDocument>();
            document.panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/Settings/UI/PanelSettings.asset");
            yield return null;
            var screen = Catalog.Lobby!.Instantiate();
            screen.style.flexGrow = 1;
            document.rootVisualElement.Add(screen);
            var lobby = new LobbyView(screen, client, () => 0, () => { });
            gateway.Deliver(MessageTypes.TableState, 3, ThullaRoom(3, bots: 0));
            yield return null;
            Assert.AreEqual(UiText.RoomThulla, screen.Q<Label>("title").text);
            Assert.IsTrue(lobby.ShowsAddBot, "a host alone may fill a seat");
            var chip = screen.Q<Button>("add-bot");
            Assert.AreEqual(UiText.AddBot, chip.text);
            Assert.AreNotEqual(DisplayStyle.None, chip.resolvedStyle.display);
            using (var click = NavigationSubmitEvent.GetPooled())
            {
                click.target = chip;
                chip.SendEvent(click);
            }

            yield return null;
            Assert.IsNotNull(gateway.Sent.Find(m => m.Type == MessageTypes.AddBot), "the chip asks the server for a bot");
            gateway.Deliver(MessageTypes.TableState, 4, ThullaRoom(4, bots: 2));
            Assert.IsTrue(lobby.ShowsAddBot, "two bots, room for a third");
            gateway.Deliver(MessageTypes.TableState, 5, ThullaRoom(5, bots: 3));
            Assert.IsFalse(lobby.ShowsAddBot, "three bots is the most a room holds");
            lobby.Dispose();

            var (guestGateway, guestClient) = NewClient();
            var guest = new LobbyView(Catalog.Lobby!.Instantiate(), guestClient, () => 0, () => { });
            guestGateway.Deliver(MessageTypes.TableState, 3, ThullaRoom(3, bots: 0, host: false));
            Assert.IsFalse(guest.ShowsAddBot, "only the host adds bots");
            guest.Dispose();
            Object.Destroy(host);
        }

        [Test]
        public void WithoutTheFlagAThullaRoomShowsNoSwitch()
        {
            var (gateway, client) = NewClient();
            var lobby = new LobbyView(Catalog.Lobby!.Instantiate(), client, () => 0, () => { });
            gateway.Deliver(MessageTypes.TableState, 3, Table(GameId.Thulla, null, 3, empty: 2));
            Assert.IsFalse(lobby.ShowsSwitchGame);
            lobby.Dispose();
        }

        [Test]
        public void TheRungTableHasChatAndTheMenuLikeThulla()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out var screen);
            DeliverPlay(gateway);
            Assert.AreNotEqual(DisplayStyle.None, screen.Q<Button>("chat").style.display.value);
            Assert.AreNotEqual(DisplayStyle.None, screen.Q<Button>("more").style.display.value);
            // A phrase from a seat shows on that seat; mine shows by my hand.
            gateway.Deliver(MessageTypes.QuickChatSent, 6, new QuickChatSent { Seat = 0, PhraseId = new Fakes.Chat().Phrases[0].Id });
            Assert.AreEqual(DisplayStyle.Flex, screen.Q<Label>("my-say").style.display.value);
            view.Dispose();
        }

        [Test]
        public void AKaatStampsTheFeltForAMoment()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out _);
            DeliverPlay(gateway);
            var played = new RungCardPlayed { RoundId = "r_1", Seat = 0, Card = "9S", Cut = true };
            gateway.Deliver(MessageTypes.RungCardPlayed, 6, played);
            view.Present(new ServerMessage(MessageTypes.RungCardPlayed, 6, played));
            Assert.AreEqual(RungText.Kaat, view.StampText);
            view.Tick(RungTableView.StampSeconds + 0.1f);
            Assert.AreEqual("", view.StampText);
            view.Dispose();
        }

        [Test]
        public void TheStripFollowsTheRungTablesMoments()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out _);
            DeliverPlay(gateway);
            var seq = 5L;
            void Deliver(string type, object payload)
            {
                seq++;
                gateway.Deliver(type, seq, payload);
                view.Present(new ServerMessage(type, seq, payload));
            }

            // The other pair cuts my partner's trick; the trick's end leaves the kaat on the strip.
            Deliver(MessageTypes.RungCardPlayed, new RungCardPlayed { RoundId = "r_1", Seat = 1, Card = "9S", Cut = true });
            Assert.AreEqual(RungChatContext.KaatTaken, view.StripContext);
            Deliver(MessageTypes.RungTrickWon, new RungTrickWon { RoundId = "r_1", Winner = 1, Pile = 3, Counts = new List<long> { 3, 2 }, Cards = new List<string>() });
            Assert.AreEqual(RungChatContext.KaatTaken, view.StripContext);
            // Seat 1 leads with its run alive, then takes the pile from us.
            Deliver(MessageTypes.RungCardPlayed, new RungCardPlayed { RoundId = "r_1", Seat = 1, Card = "AD" });
            Assert.AreEqual(RungChatContext.OneMore, view.StripContext);
            Deliver(MessageTypes.RungPileTaken, new RungPileTaken { RoundId = "r_1", Seat = 1, Team = 1, Tricks = 4, Counts = new List<long> { 3, 6 } });
            Assert.AreEqual(RungChatContext.PileLost, view.StripContext);
            Deliver(MessageTypes.RungRoundEnd, new RungRoundEnd
            {
                RoundId = "r_1", WinnerTeam = 0, Kind = RungOutcomeKind.Court, ByCaller = true, Counts = new List<long> { 7, 0 }, DealPoints = 2,
                Points = new List<long> { 2, 0, 2, 0 }, Stats = new List<RungSeatStats>(), Trump = Suit.S,
                Fairness = new RungFairness { Commitment = "abc", Seed = "00", DeckOrder = new List<string>() },
            });
            Assert.AreEqual(RungChatContext.Court, view.StripContext);
            view.Dispose();
        }

        [Test]
        public void TheRulesEditorBuildsARungSelectionAndTheLobbyLineNamesIt()
        {
            var (gateway, client) = NewClient();
            gateway.Deliver(MessageTypes.TableState, 3, Table(GameId.Rung, null, 3));
            RulesSelection? saved = null;
            var closed = false;
            var editor = new RungRulesEditor(Catalog.Settings!.Instantiate(), client.Model, s => saved = s, () => closed = true);
            Assert.AreEqual(Preset.Rung, editor.Build().Preset);
            Assert.IsNull(editor.Build().Overrides, "seven points is the rule set's own");
            editor.ChoosePreset(Preset.Hokm);
            editor.ChooseTarget(10);
            editor.ChooseTimer(30);
            var built = editor.Build();
            Assert.AreEqual(GameId.Rung, built.GameId);
            Assert.AreEqual(Preset.Hokm, built.Preset);
            Assert.AreEqual(10L, built.Overrides![RungRulesEditor.TargetKey]);
            Assert.AreEqual(30, built.Settings!.TurnTimerSeconds);
            gateway.Deliver(MessageTypes.RulesChanged, 4, new RulesChanged { Rules = built, ChangedBy = 0, ChangedKeys = new List<string>() });
            StringAssert.Contains("Hokm", RungRulesEditor.Summary(client.Model));
            StringAssert.Contains("10", RungRulesEditor.Summary(client.Model));
            Assert.IsNull(saved);
            Assert.IsFalse(closed);
        }

        [UnityTest]
        public IEnumerator AThirteenCardHandFitsTheScreenAndShowsEveryIndexInTheMirroredLocale()
        {
            foreach (var locale in new[] { Strings.Fallback, "ar-XB" })
            {
                Assert.IsTrue(Strings.Use(locale));
                var host = new GameObject("rung-hand-" + locale);
                var texture = new RenderTexture(1080, 1920, 24, RenderTextureFormat.ARGB32);
                var settings = Object.Instantiate(AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/Settings/UI/PanelSettings.asset"));
                settings.targetTexture = texture;
                settings.scaleMode = PanelScaleMode.ConstantPixelSize;
                settings.scale = 1;
                var document = host.AddComponent<UIDocument>();
                document.panelSettings = settings;
                yield return null;
                var root = document.rootVisualElement;
                root.style.width = 1080;
                root.style.height = 1920;
                root.EnableInClassList("rtl", Strings.RightToLeft);
                ScreenCases.Skin(root, Hulla.Application.Settings.TableSkin.Basant);
                var (gateway, client) = NewClient();
                var screen = Catalog.Table!.Instantiate();
                screen.style.flexGrow = 1;
                root.Add(screen);
                var view = new RungTableView(screen, client, new Fakes.Chat(), () => 0, () => { });
                DeliverPlay(gateway);
                for (var frame = 0; frame < 6; frame++)
                {
                    yield return null;
                }

                var bounds = root.worldBound;
                var hand = screen.Q(className: "hand");
                Assert.IsNotNull(hand, "the table has a hand");
                foreach (var row in hand.Query<VisualElement>(className: "hand__row").ToList())
                {
                    // Playable cards are drawn in front (out of hierarchy order); read the fan by position.
                    var cards = row.Query<VisualElement>(className: "card").ToList();
                    cards.Sort((a, b) => a.layout.x.CompareTo(b.layout.x));
                    for (var i = 0; i < cards.Count; i++)
                    {
                        var box = cards[i].layout;
                        var left = row.worldBound.x + box.x;
                        Assert.GreaterOrEqual(left, bounds.xMin - 1f, locale + ": card " + i + " starts on the screen");
                        Assert.LessOrEqual(left + box.width, bounds.xMax + 1f, locale + ": card " + i + " ends on the screen");
                        if (i > 0)
                        {
                            // The next card lies to the right and leaves the strip with the index showing.
                            Assert.GreaterOrEqual(box.x - cards[i - 1].layout.x, Hulla.Presentation.TableKit.HandFan.MinStrip - 0.5f, locale + ": the index of card " + (i - 1) + " shows");
                        }
                    }
                }

                Assert.AreEqual(13, hand.Query<VisualElement>(className: "card").ToList().Count, locale + ": the whole hand is laid out");
                view.Dispose();
                Object.Destroy(host);
                Object.Destroy(settings);
                texture.Release();
                Object.Destroy(texture);
            }

            Strings.Use(Strings.Fallback);
        }

        [UnityTest]
        public IEnumerator TheTutorialsNextButtonCanBeTappedAfterTheCall()
        {
            // Phone check, 2 Dec: the Rung tutorial stopped on "Spades are the rung" because Next took no taps.
            // 1080 x 2348 is an iPhone 17 Pro's panel at the 1080 x 1920 reference with Expand.
            var host = new GameObject("rung-tutorial-next");
            var texture = new RenderTexture(1080, 2348, 24, RenderTextureFormat.ARGB32);
            var settings = Object.Instantiate(AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/Settings/UI/PanelSettings.asset"));
            settings.targetTexture = texture;
            settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            settings.scale = 1;
            var document = host.AddComponent<UIDocument>();
            document.panelSettings = settings;
            yield return null;
            var root = document.rootVisualElement;
            root.style.width = 1080;
            root.style.height = 2348;
            ScreenCases.Skin(root, Hulla.Application.Settings.TableSkin.Basant);
            var gateway = new Hulla.Application.Tutorial.ScriptedRungGateway(RungTutorial.Steps(), () => 0, "How to play");
            var client = new TableClient(gateway, new TableTicket("tutorial", "", ""), "me", 1);
            var screen = Catalog.Table!.Instantiate();
            screen.style.flexGrow = 1;
            root.Add(screen);
            var view = new RungTableView(screen, client, new Fakes.Chat(), () => 0, () => { });
            view.UseTutorial(() => "How to play · 1 of 6");
            gateway.CoachSaid += text => view.ShowCoach(text);
            var nexts = 0;
            gateway.StepFinished += (_, _, _) => view.ShowCoach(gateway.DoneText, "Next", () => nexts++);
            gateway.BeginNextStep();
            for (var i = 0; i < 20 && !gateway.StepDone; i++)
            {
                gateway.Tick(1f);
                gateway.WrongTap();
                gateway.WrongTap();
                yield return null;
            }

            Assert.IsTrue(gateway.StepDone, "the call ends the first step");
            for (var frame = 0; frame < 6; frame++)
            {
                yield return null;
            }

            var next = screen.Q<Button>("coach-next");
            Assert.AreEqual(DisplayStyle.Flex, next.resolvedStyle.display);
            var picked = root.panel.Pick(next.worldBound.center);
            var path = "";
            for (var e = picked; e != null; e = e.parent)
            {
                path = (e.name ?? e.GetType().Name) + "." + string.Join(".", e.GetClasses()) + " < " + path;
            }

            Assert.IsTrue(picked == next || next.Contains(picked), "Next is on top where it is tapped; found " + path);
            view.Dispose();
            client.Dispose();
            Object.Destroy(host);
            Object.Destroy(settings);
            texture.Release();
            Object.Destroy(texture);
        }

        [UnityTest]
        public IEnumerator ATappedChatTabKeepsItsLitFill()
        {
            // Owner, 2 Dec: after a tap on Phrases or Emotes the lit tab lost its fill, because a generic
            // rule clears the background of a focused button.
            var host = new GameObject("chat-tabs");
            var document = host.AddComponent<UIDocument>();
            document.panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/Settings/UI/PanelSettings.asset");
            yield return null;
            var root = document.rootVisualElement;
            ScreenCases.Skin(root, Hulla.Application.Settings.TableSkin.Basant);
            var (gateway, client) = NewClient();
            var screen = Catalog.Table!.Instantiate();
            screen.style.flexGrow = 1;
            root.Add(screen);
            var view = new RungTableView(screen, client, new Fakes.Chat(), () => 0, () => { });
            DeliverPlay(gateway);
            yield return null;
            var chat = screen.Q<Button>("chat");
            Assert.IsNotNull(chat, "the chat button");
            Tap(chat);
            var phrases = screen.Q<Button>("chat-tab-phrases");
            Assert.IsNotNull(phrases, "the Phrases tab");
            Tap(phrases);
            phrases.Focus();
            for (var frame = 0; frame < 3; frame++)
            {
                yield return null;
            }

            Assert.IsTrue(phrases.ClassListContains("segment__item--on"));
            var fill = phrases.resolvedStyle.backgroundColor;
            Assert.Greater(fill.a, 0.9f, "the lit tab keeps its fill when focused");
            Assert.AreEqual(252f / 255f, fill.r, 0.02f);
            Assert.AreEqual(196f / 255f, fill.g, 0.02f);
            view.Dispose();
            client.Dispose();
            Object.Destroy(host);
        }

        /// <summary>Puts a screen on a live panel, so taps reach its buttons; destroy the host after.</summary>
        private static GameObject OnPanel(VisualElement screen)
        {
            var host = new GameObject("rung-panel");
            var document = host.AddComponent<UIDocument>();
            document.panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/Settings/UI/PanelSettings.asset");
            screen.style.flexGrow = 1;
            document.rootVisualElement.Add(screen);
            return host;
        }

        private static void Tap(Button button)
        {
            using var click = NavigationSubmitEvent.GetPooled();
            click.target = button;
            button.SendEvent(click);
        }

        private static void Click(VisualElement screen, string name)
        {
            var button = screen.Q<Button>(name);
            Assert.IsNotNull(button, name);
            using var click = NavigationSubmitEvent.GetPooled();
            click.target = button;
            button.SendEvent(click);
        }

        /// <summary>A trick of Single Sar won by Ali (seat 1), then a lead by me: the Last trick case.</summary>
        private static void DeliverSingleSarTrick(Fakes.Gateway gateway)
        {
            gateway.Deliver(MessageTypes.TableState, 5, Table(GameId.Rung, View(RungPhase.Play, Thirteen, 0, Suit.S, 0, null, us: 2, them: 3, collect: Collect.Single), 5));
            var seq = 5L;
            foreach (var (seat, card) in new[] { (0L, "4C"), (1L, "KC"), (2L, "9C"), (3L, "2C") })
            {
                gateway.Deliver(MessageTypes.RungCardPlayed, ++seq, new RungCardPlayed { RoundId = "r_1", Seat = seat, Card = card });
            }

            gateway.Deliver(MessageTypes.RungTrickWon, ++seq, new RungTrickWon { RoundId = "r_1", Winner = 1, Pile = 0, Counts = new List<long> { 2, 4 }, Cards = new List<string>() });
            gateway.Deliver(MessageTypes.TurnStart, ++seq, new TurnStart { RoundId = "r_1", Seat = 1, Legal = new List<string>(), DeadlineTs = 20000, Phase = "play" });
        }

        [UnityTest]
        public IEnumerator SingleSarOffersTheLastTrickWithItsWinnerAndDoubleSarDoesNot()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out var screen);
            var host = OnPanel(screen);
            yield return null;
            DeliverSingleSarTrick(gateway);
            Assert.AreEqual(DisplayStyle.Flex, screen.Q<Button>("last-trick").style.display.value, "Single Sar: the last trick can be seen");
            Click(screen, "last-trick");
            yield return null;
            screen = screen.panel.visualTree;
            Assert.AreEqual(4, screen.Query(className: "last-trick__cell").ToList().Count, "every card with its player");
            Assert.AreEqual(1, screen.Query(className: "last-trick__card--thulla").ToList().Count, "the winning card is marked");
            var lines = screen.Query<Label>(className: "last-trick__line").ToList();
            Assert.AreEqual(Strings.Format(RungText.WonTrick, "Ali"), lines[0].text);
            view.Dispose();
            Object.Destroy(host);

            var (doubleGateway, doubleClient) = NewClient();
            var doubleView = NewTable(doubleClient, out var doubleScreen);
            DeliverPlay(doubleGateway);
            Assert.AreEqual(DisplayStyle.None, doubleScreen.Q<Button>("last-trick").style.display.value, "Double Sar: won tricks lie face down");
            doubleView.Dispose();
        }

        [Test]
        public void EverySeatWearsItsPairsColour()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out var screen);
            DeliverPlay(gateway);
            var us = screen.Query(className: "seat--team-us").ToList();
            var them = screen.Query(className: "seat--team-them").ToList();
            Assert.AreEqual(2, us.Count, "my partner and me");
            Assert.AreEqual(2, them.Count, "the other pair");
            Assert.IsTrue(screen.Q(className: "seat--partner").ClassListContains("seat--team-us"));
            view.Dispose();
        }

        [Test]
        public void OneMoreSitsUnderThePileNotOnTheTrick()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out var screen);
            DeliverPlay(gateway);
            var note = screen.Q<Label>("rung-one-more");
            Assert.AreEqual(RungText.OneMore, note.text);
            Assert.AreEqual(DisplayStyle.Flex, note.style.display.value);
            Assert.IsTrue(note.parent == screen.Q("rung-pile-spot"), "a message pill over the pile in the felt, not on the trick");
            Assert.AreEqual("", screen.Q<Label>("pile-note").text, "nothing printed over the trick");
            view.Dispose();
        }

        [Test]
        public void NewCardsIsAButtonThatSaysWhyItIsGreyed()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out var screen);
            DeliverCall(gateway, mine: true, canRedeal: false);
            var redeal = screen.Q<Button>("call-redeal");
            Assert.IsNotNull(redeal, "the button shows even when this hand can't ask");
            Assert.AreEqual(RungText.Redeal, redeal.text);
            Assert.IsFalse(redeal.enabledSelf);
            Assert.AreEqual(RungText.RedealWhy, screen.Q<Label>("call-redeal-why").text);
            view.Dispose();

            var (okGateway, okClient) = NewClient();
            var okView = NewTable(okClient, out var okScreen);
            DeliverCall(okGateway, mine: true, canRedeal: true);
            Assert.IsTrue(okScreen.Q<Button>("call-redeal").enabledSelf);
            Assert.IsNull(okScreen.Q<Label>("call-redeal-why"));
            Click(okScreen, "call-redeal");
            Assert.IsNotNull(okGateway.Sent.Find(m => m.Type == MessageTypes.Redeal), "a tap asks for new cards");
            okView.Dispose();
        }

        [Test]
        public void TheTurnLineSaysWhatToDo()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out _);
            DeliverPlay(gateway);
            Assert.AreEqual(Strings.Format(UiText.TurnFollow, Hulla.Presentation.TableKit.CardElement.SuitGlyph('H')), view.StatusText);
            view.Dispose();
        }

        [UnityTest]
        public IEnumerator TheDealResultSharesAndTheInfoPlateExplainsTheFairDeal()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out var screen);
            var host = OnPanel(screen);
            yield return null;
            var shared = 0;
            string? seed = null;
            view.UseShare(() => shared++);
            view.UseFairness((commitment, revealed) => seed = revealed);
            DeliverResult(gateway);
            Assert.AreEqual(DisplayStyle.Flex, screen.Q<Button>("rung-share").style.display.value);
            Click(screen, "rung-share");
            yield return null;
            Assert.AreEqual(1, shared);
            // The ✓ plate after the deal explains the revealed seed.
            using (var tap = ClickEvent.GetPooled())
            {
                tap.target = screen.Q("info-plate");
                screen.Q("info-plate").SendEvent(tap);
            }

            Assert.AreEqual("00", seed);
            Assert.AreEqual(UiText.FairDealCheck, screen.Q("info-plate").tooltip);
            view.Dispose();
            Object.Destroy(host);
        }

        [UnityTest]
        public IEnumerator TheMenuInvitesFriendsAndExplainsTheFairDeal()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out var screen);
            var host = OnPanel(screen);
            yield return null;
            var invited = 0;
            view.InviteFromTable = () => invited++;
            DeliverPlay(gateway);
            Click(screen, "more");
            yield return null;
            var items = screen.panel.visualTree.Query<Button>(className: "menu-sheet__item").ToList();
            var invite = items.Find(b => b.text == UiText.InviteFriends);
            Assert.IsNotNull(invite, "Invite friends in a private room's menu");
            Assert.IsNotNull(items.Find(b => b.text == UiText.FairDealShort), "and what the ✓ means");
            Tap(invite!);
            yield return null;
            Assert.AreEqual(1, invited);
            view.Dispose();
            Object.Destroy(host);
        }

        [UnityTest]
        public IEnumerator TheScoreSheetCountsCourtsPerPair()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out var screen);
            var host = OnPanel(screen);
            yield return null;
            DeliverPlay(gateway);
            Click(screen, "more");
            yield return null;
            var root = screen.panel.visualTree;
            var score = root.Query<Button>(className: "menu-sheet__item").ToList().Find(b => b.text == UiText.Score);
            Assert.IsNotNull(score, "Score in the menu");
            Tap(score!);
            yield return null;
            var texts = root.Query<Label>().ToList().ConvertAll(l => l.text);
            CollectionAssert.Contains(texts, Strings.Format(RungText.CourtsLine, 0, 0));
            view.Dispose();
            Object.Destroy(host);
        }

        [UnityTest]
        public IEnumerator ThullasResultsOfferLobbyPlayAgainAndShare()
        {
            var gateway = new Fakes.Gateway();
            var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
            var screen = Catalog.Table!.Instantiate();
            var view = new Hulla.Games.Thulla.ThullaTableView(screen, client, new Fakes.Chat(), () => 1000, () => { });
            var host = OnPanel(screen);
            yield return null;
            view.UseShare(() => { });
            gateway.Deliver(MessageTypes.TableState, 5, Fakes.InRound(5));
            gateway.Deliver(MessageTypes.RoundEnd, 6, new RoundEnd { RoundId = "r", BhabhiSeat = 2, EscapeOrder = new List<long> { 3, 0, 1 }, Points = new List<long>(), Stats = new List<SeatStats>(), Fairness = new Fairness { Seed = "s", Commitment = "c", DeckOrder = new List<string>() } });
            // Owner, 10 Dec: Lobby and Play again with Share beside them, then a small Leave; nothing else.
            Assert.AreEqual(new[] { "result-lobby", "play-again", "result-share" }, screen.Q("go-main").Children().Select(c => c.name).ToArray());
            foreach (var gone in new[] { "result-switch", "result-fair", "change-rules" })
            {
                Assert.IsNull(screen.Q<Button>(gone), gone);
            }

            Assert.AreEqual(DisplayStyle.Flex, screen.Q<Button>("result-lobby").style.display.value);
            Click(screen, "result-lobby");
            yield return null;
            Assert.AreEqual(MessageTypes.BackToLobby, gateway.Sent[gateway.Sent.Count - 1].Type);
            view.Dispose();
            Object.Destroy(host);
        }

        [UnityTest]
        public IEnumerator TheRulesRecapsDontShowAgainTurnsItOffAndGotItOnlyClosesIt()
        {
            var gateway = new Fakes.Gateway();
            var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
            var screen = Catalog.Table!.Instantiate();
            var view = new Hulla.Games.Thulla.ThullaTableView(screen, client, new Fakes.Chat(), () => 1000, () => { });
            var host = OnPanel(screen);
            yield return null;
            var turnedOff = 0;
            view.ApplySettings(false, true, false, false, () => turnedOff++);
            var recap = screen.Q("recap");
            foreach (var (button, off) in new[] { ("recap-ok", 0), ("recap-hide", 1) })
            {
                recap.style.display = DisplayStyle.Flex;
                Click(screen, button);
                yield return null;
                Assert.AreEqual(DisplayStyle.None, recap.style.display.value, button + " closes the recap");
                Assert.AreEqual(off, turnedOff, button);
            }

            view.Dispose();
            Object.Destroy(host);
        }

        [Test]
        public void TheRungCourtChoiceIsTheAppsSheet()
        {
            var (gateway, client) = NewClient();
            var view = NewTable(client, out var screen);
            DeliverCourtChoice(gateway);
            var root = screen.panel == null ? screen : screen.panel.visualTree;
            var sheet = screen.Q("court-sheet") ?? root.Q("court-sheet");
            Assert.IsNotNull(sheet, "the court choice opens the bottom sheet");
            Assert.IsTrue(sheet.ClassListContains("sheet"));
            Assert.AreEqual(2, sheet.Query<Button>(className: "sheet__answer").ToList().Count);
            view.Dispose();
        }

        [Test]
        public void TheTutorialsPartnerStepShowsThePartnersWinningCard()
        {
            var gateway = new Hulla.Application.Tutorial.ScriptedRungGateway(new[] { RungTutorial.Steps()[3] }, () => 0);
            var client = new TableClient(gateway, new TableTicket("tutorial", "", ""), "me", 1);
            var screen = Catalog.Table!.Instantiate();
            var view = new RungTableView(screen, client, new Fakes.Chat(), () => 0, () => { });
            view.UseTutorial(() => "How to play · 4 of 6");
            gateway.CoachSaid += text => view.ShowCoach(text);
            gateway.BeginNextStep();
            for (var beat = 0; beat < 8; beat++)
            {
                gateway.Tick(1f);
            }

            Assert.AreEqual(Hulla.Games.Rung.RungTutorialText.Step4, view.CoachText);
            CollectionAssert.Contains(new List<TrickPlay>(client.Model.Rung.Trick).ConvertAll(p => p.Card), "AC", "the partner's Ace is on the table when the coach says it is winning");
            Assert.AreEqual(DisplayStyle.None, screen.Q<Button>("last-trick").style.display.value, "no Last trick in the tutorial");
            view.Dispose();
            client.Dispose();
        }

        [UnityTest, Explicit]
        public IEnumerator Render()
        {
            SnapSize.UseFaces();
            var settings = AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/Settings/UI/PanelSettings.asset");
            var folder = System.Environment.GetEnvironmentVariable("HULLA_SNAPSHOT_OUT") ?? "Temp";
            var shots = new (string Name, System.Action<Fakes.Gateway> Deliver)[]
            {
                ("rung-call", g => DeliverCall(g, mine: true, canRedeal: true)),
                ("rung-calling", g => DeliverCall(g, mine: false, canRedeal: false)),
                ("rung-play", DeliverPlay),
                ("rung-result", DeliverResult),
                ("rung-court", g => DeliverResult(g, RungOutcomeKind.Court)),
                ("rung-call-no-redeal", g => DeliverCall(g, mine: true, canRedeal: false)),
                ("rung-single-sar", DeliverSingleSarTrick),
                ("rung-court-ask", DeliverCourtChoice),
            };
            foreach (var shot in shots)
            {
                var (gateway, client) = NewClient();
                var task = CardRenderer.RenderAsync(settings, 1080, SnapSize.Height(2400), root =>
                {
                    // The one look the app ships (Basant), with its scene behind the screen.
                    ScreenCases.Skin(root, Hulla.Application.Settings.TableSkin.Basant);
                    var screen = Catalog.Table!.Instantiate();
                    screen.style.flexGrow = 1;
                    root.Add(screen);
                    if (screen.Q(className: "screen") is { } face)
                    {
                        Hulla.Presentation.Theme.AmbientLayer.Decorate(face, Hulla.Application.Settings.TableSkin.Basant, false);
                    }

                    var table = new RungTableView(screen, client, new Fakes.Chat(), () => 0, () => { }, null, true);
                    table.UseShare(() => { });
                    table.UseFairness((_, _) => { });
                    shot.Deliver(gateway);
                });
                var awaiter = task.GetAwaiter();
                while (!awaiter.IsCompleted) yield return null;
                File.WriteAllBytes(Path.Combine(folder, shot.Name + ".png"), awaiter.GetResult());
            }

            // The tutorial's table through its own script: the coach over the call, then over the partner's trick.
            foreach (var call in new[] { true, false })
            {
                var step = call ? 0 : 3;
                var gateway = new Hulla.Application.Tutorial.ScriptedRungGateway(new[] { RungTutorial.Steps()[step] }, () => 0);
                var client = new TableClient(gateway, new TableTicket("tutorial", "", ""), "me", 1);
                var task = CardRenderer.RenderAsync(settings, 1080, SnapSize.Height(2400), root =>
                {
                    ScreenCases.Skin(root, Hulla.Application.Settings.TableSkin.Basant);
                    var screen = Catalog.Table!.Instantiate();
                    screen.style.flexGrow = 1;
                    root.Add(screen);
                    var view = new RungTableView(screen, client, new Fakes.Chat(), () => 0, () => { }, null, true);
                    view.UseTutorial(() => Strings.Format(UiText.HowToPlayStep, step + 1, 6));
                    gateway.CoachSaid += text => view.ShowCoach(text);
                    gateway.BeginNextStep();
                    for (var beat = 0; beat < 8; beat++)
                    {
                        gateway.Tick(1f);
                    }
                });
                var awaiter = task.GetAwaiter();
                while (!awaiter.IsCompleted) yield return null;
                File.WriteAllBytes(Path.Combine(folder, call ? "rung-tutorial-call.png" : "rung-tutorial-play.png"), awaiter.GetResult());
            }

            foreach (var (file, empty) in new[] { ("rung-lobby.png", 1), ("rung-lobby-full.png", 0) })
            {
                var (gateway, client) = NewClient();
                var task = CardRenderer.RenderAsync(settings, 1080, SnapSize.Height(2400), root =>
                {
                    ScreenCases.Skin(root, Hulla.Application.Settings.TableSkin.Basant);
                    var screen = Catalog.Lobby!.Instantiate();
                    screen.style.flexGrow = 1;
                    root.Add(screen);
                    if (screen.Q(className: "screen") is { } face)
                    {
                        Hulla.Presentation.Theme.AmbientLayer.Decorate(face, Hulla.Application.Settings.TableSkin.Basant, false);
                    }

                    _ = new LobbyView(screen, client, () => 0, () => { }, _ => true, _ => Fakes.Done(Hulla.Domain.Result<bool>.Ok(true)), () => RungText.Summary(Preset.Rung), () => { }) { RungOffered = true, Rules = () => RungRulesEditor.LobbyRules(client.Model) };
                    gateway.Deliver(MessageTypes.TableState, 3, Table(GameId.Rung, null, 3, bots: 1, empty: empty));
                });
                var awaiter = task.GetAwaiter();
                while (!awaiter.IsCompleted) yield return null;
                File.WriteAllBytes(Path.Combine(folder, file), awaiter.GetResult());
            }

            Assert.Pass(folder);
        }
    }
}
#endif

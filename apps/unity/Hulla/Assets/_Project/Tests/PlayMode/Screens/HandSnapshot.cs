#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Hulla.Application.Services;
using Hulla.Application.Table;
using Hulla.Games.Rung;
using Hulla.Games.Thulla;
using Hulla.Presentation.Navigation;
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
    /// Draws the table with hands of several sizes, on several screens and settings, to PNGs for
    /// eyeballing the hand; explicit: <c>-testFilter Hulla.Screens.Tests.HandSnapshot</c>, folder in
    /// HULLA_SNAPSHOT_DIR.
    /// </summary>
    public sealed class HandSnapshot
    {
        private sealed class Shot
        {
            public string Name = "";
            public int Cards = 13;
            public int Width = 1080;
            public int Height = 2400;
            public bool Rung;
            public bool Rtl;
            public bool Large;
            public bool LargeIndex;
            public bool Left;
            public bool FourColour;
            public bool NotMyTurn;

            /// <summary>A card the finger is holding down.</summary>
            public string? Hold;
        }

        private static readonly Shot[] Shots =
        {
            new Shot { Name = "thulla-07", Cards = 7 },
            new Shot { Name = "thulla-13", Cards = 13 },
            new Shot { Name = "thulla-20", Cards = 20 },
            new Shot { Name = "thulla-28", Cards = 28 },
            new Shot { Name = "rung-13", Rung = true },
            new Shot { Name = "thulla-20-rtl", Cards = 20, Rtl = true },
            new Shot { Name = "thulla-20-large", Cards = 20, Large = true },
            new Shot { Name = "thulla-20-large-index", Cards = 20, LargeIndex = true },
            new Shot { Name = "thulla-20-left-four-colour", Cards = 20, Left = true, FourColour = true },
            new Shot { Name = "thulla-20-waiting", Cards = 20, NotMyTurn = true },
            new Shot { Name = "thulla-20-held", Cards = 20, Hold = "5H" },
            new Shot { Name = "thulla-28-held-front-row", Cards = 28, Hold = "QC" },
            new Shot { Name = "thulla-36", Cards = 36 },
            new Shot { Name = "thulla-28-small-phone", Cards = 28, Height = 1920 },
            new Shot { Name = "thulla-28-large-small-phone", Cards = 28, Height = 1920, Large = true },
            new Shot { Name = "thulla-28-tablet-portrait", Cards = 28, Width = 1440, Height = 1920 },
            new Shot { Name = "thulla-28-tablet-landscape", Cards = 28, Width = 1920, Height = 1440 },
            new Shot { Name = "thulla-28-phone-landscape", Cards = 28, Width = 2340, Height = 1080 },
        };

        /// <summary>The first cards of a deck in a fixed shuffled order; the model sorts them as the setting says.</summary>
        internal static List<string> Deal(int count)
        {
            var deck = new List<string>();
            foreach (var suit in "SHDC")
            {
                foreach (var rank in "AKQJT98765432")
                {
                    deck.Add(rank.ToString() + suit);
                }
            }

            var state = 12345u;
            for (var i = deck.Count - 1; i > 0; i--)
            {
                state = state * 1664525u + 1013904223u;
                var j = (int)((state >> 8) % (uint)(i + 1));
                (deck[i], deck[j]) = (deck[j], deck[i]);
            }

            deck.Remove("KH");
            deck.Remove("6H");
            deck.Remove("TH");
            return deck.GetRange(0, count);
        }

        [UnityTest, Explicit]
        public IEnumerator Render()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<ScreenCatalog>("Assets/Settings/UI/ScreenCatalog.asset");
            var settings = AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/Settings/UI/PanelSettings.asset");
            var dir = System.Environment.GetEnvironmentVariable("HULLA_SNAPSHOT_DIR") ?? "Temp";
            Directory.CreateDirectory(dir);
            foreach (var shot in Shots)
            {
                Assert.IsTrue(Strings.Use(shot.Rtl ? "ar-XB" : Strings.Fallback));
                var gateway = new Fakes.Gateway();
                var client = new TableClient(gateway, new TableTicket("m", "K7Q2MX", "t_K7Q2MX"), "me", 1);
                var task = CardRenderer.RenderAsync(settings, shot.Width, shot.Height, root =>
                {
                    ScreenCases.Skin(root, Hulla.Application.Settings.TableSkin.Basant);
                    ScreenLayout.Apply(root, ScreenLayout.ClassOf(shot.Width), new Insets(shot.Width > shot.Height ? 0 : 90, 0, shot.Width > shot.Height ? 40 : 60, 0));
                    root.EnableInClassList("rtl", shot.Rtl);
                    root.EnableInClassList("cards--large", shot.Large);
                    root.EnableInClassList("hand--left", shot.Left);
                    root.EnableInClassList("deck--four", shot.FourColour);
                    root.EnableInClassList(Hulla.Presentation.Theme.CosmeticArt.LargeIndexClass, shot.LargeIndex);
                    var screen = catalog.Table!.Instantiate();
                    screen.style.flexGrow = 1;
                    root.Add(screen);
                    if (screen.Q(className: "screen") is { } face)
                    {
                        Hulla.Presentation.Theme.AmbientLayer.Decorate(face, Hulla.Application.Settings.TableSkin.Basant, false);
                    }

                    if (shot.Rung)
                    {
                        var rung = new RungTableView(screen, client, new Fakes.Chat(), () => 0, () => { });
                        rung.ApplySettings(false, true, shot.Large);
                        RungScreens.DeliverPlay(gateway);
                        return;
                    }

                    if (shot.Hold != null)
                    {
                        // The press lands once the hand is laid out; reduce motion, so the lift is not caught half way.
                        root.AddToClassList(Hulla.Presentation.Theme.ThemeClasses.ReducedMotion);
                        var pressed = false;
                        var hand = screen.Q("hand");
                        hand.RegisterCallback<GeometryChangedEvent>(_ => hand.schedule.Execute(() =>
                        {
                            var card = hand.Query<Hulla.Presentation.TableKit.CardElement>().ToList().Find(c => c.Card == shot.Hold);
                            if (pressed || card == null || card.worldBound.width <= 0f)
                            {
                                return;
                            }

                            pressed = true;
                            var system = new Event { type = EventType.MouseDown, mousePosition = card.worldBound.position + new Vector2(24f, 60f), button = 0 };
                            using (var down = PointerDownEvent.GetPooled(system))
                            {
                                down.target = hand;
                                hand.SendEvent(down);
                            }
                        }));
                    }

                    var view = new ThullaTableView(screen, client, new Fakes.Chat(), () => 0, () => { });
                    view.ApplySettings(false, true, shot.Large, false, null);
                    var state = Fakes.InRound(5, 5);
                    state.Round!.Seats[0].Hand = Deal(shot.Cards);
                    state.Round.Seats[0].HandCount = shot.Cards;
                    state.Round.DiscardCount = 11;
                    state.Round.LeaderSeat = 2;
                    state.Round.TurnSeat = shot.NotMyTurn ? 1 : 0;
                    state.Round.Trick = new Trick { Plays = new List<Play> { new Play { Seat = 2, Card = "KH" }, new Play { Seat = 3, Card = "6H" }, new Play { Seat = 4, Card = "TH" } } };
                    gateway.Deliver(MessageTypes.TableState, 5, state);
                    if (!shot.NotMyTurn)
                    {
                        var legal = state.Round.Seats[0].Hand.FindAll(card => card[1] == 'H');
                        gateway.Deliver(MessageTypes.TurnStart, 5, new TurnStart { RoundId = "r", Seat = 0, Legal = legal.Count > 0 ? legal : state.Round.Seats[0].Hand, DeadlineTs = 20000 });
                    }
                });
                var awaiter = task.GetAwaiter();
                while (!awaiter.IsCompleted) yield return null;
                File.WriteAllBytes(Path.Combine(dir, shot.Name + ".png"), awaiter.GetResult());
            }

            Strings.Use(Strings.Fallback);
            Assert.Pass(dir);
        }
    }
}
#endif

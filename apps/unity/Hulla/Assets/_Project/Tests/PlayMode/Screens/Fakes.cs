using System;
using System.Collections.Generic;
using System.Threading;
using Hulla.Application.Services;
using Hulla.Application.Social;
using Hulla.Domain;
using Hulla.Protocol;
using UnityEngine;

namespace Hulla.Screens.Tests
{
    /// <summary>Stand-ins for the services the screens read, so each screen opens without a server.</summary>
    internal static class Fakes
    {
        /// <summary>A connected store that prices every product in rupees.</summary>
        public sealed class AppStore : Hulla.Application.Economy.IAppStore
        {
            public bool Supported => true;

            public event Action<Hulla.Application.Economy.StoreReceipt>? Pending
            {
                add { }
                remove { }
            }

            public event Action<string, string>? Failed
            {
                add { }
                remove { }
            }

            public Awaitable<bool> ConnectAsync(IReadOnlyList<(string Id, bool Consumable)> products, CancellationToken cancellation) => Done(true);

            public Hulla.Application.Economy.StoreProduct? Product(string id) => new Hulla.Application.Economy.StoreProduct(id, id switch
            {
                "gems_120" => "Rs 280",
                "gems_650" => "Rs 1,400",
                "gems_1400" => "Rs 2,800",
                "gems_3000" => "Rs 5,600",
                "gems_8000" => "Rs 14,000",
                "remove_ads" => "Rs 850",
                "starter_bundle" => "Rs 560",
                "pass_premium" => "Rs 1,400",
                _ => "Rs 2,800",
            });

            public void Buy(string productId)
            {
            }

            public void Finish(Hulla.Application.Economy.StoreReceipt receipt)
            {
            }

            public void Restore()
            {
            }
        }

        public sealed class Purchases : Hulla.Application.Economy.IPurchaseService
        {
            private static readonly IReadOnlyList<Hulla.Application.Economy.ProductInfo> Products = new List<Hulla.Application.Economy.ProductInfo>
            {
                new Hulla.Application.Economy.ProductInfo("remove_ads", false, 0, null, true, new List<string>()),
                new Hulla.Application.Economy.ProductInfo("gems_120", true, 120, null, false, new List<string>()),
                new Hulla.Application.Economy.ProductInfo("gems_650", true, 650, null, false, new List<string>()),
                new Hulla.Application.Economy.ProductInfo("gems_1400", true, 1400, null, false, new List<string>()),
                new Hulla.Application.Economy.ProductInfo("gems_3000", true, 3000, null, false, new List<string>()),
                new Hulla.Application.Economy.ProductInfo("gems_8000", true, 8000, null, false, new List<string>()),
                new Hulla.Application.Economy.ProductInfo("pass_premium", true, 0, "premium", false, new List<string>()),
                new Hulla.Application.Economy.ProductInfo("pass_premium_plus", true, 0, "plus", false, new List<string>()),
                new Hulla.Application.Economy.ProductInfo("starter_bundle", false, 200, null, false, new List<string> { "back_ajrak" }),
            };

            public Awaitable<Result<(IReadOnlyList<Hulla.Application.Economy.ProductInfo> Products, Hulla.Application.Economy.Entitlements Entitlements)>> ProductsAsync(CancellationToken cancellation) =>
                Done(Result<(IReadOnlyList<Hulla.Application.Economy.ProductInfo>, Hulla.Application.Economy.Entitlements)>.Ok((Products, Hulla.Application.Economy.Entitlements.None)));

            public Awaitable<Result<Hulla.Application.Economy.PurchaseOutcome>> VerifyAsync(string store, string receipt, CancellationToken cancellation) =>
                Done(Result<Hulla.Application.Economy.PurchaseOutcome>.Fail("economy.store_unavailable"));

            public Awaitable<Result<Hulla.Application.Economy.PurchaseOutcome>> RestoreAsync(CancellationToken cancellation) =>
                Done(Result<Hulla.Application.Economy.PurchaseOutcome>.Fail("economy.store_unavailable"));
        }

        /// <summary>Store purchases ready to buy, for the Gems tab and the premium sheet.</summary>
        public static Hulla.Application.ViewModels.PurchasesViewModel ReadyPurchases()
        {
            var model = new Hulla.Application.ViewModels.PurchasesViewModel(new AppStore(), new Purchases());
            _ = model.StartAsync(default);
            return model;
        }

        public sealed class Suggestions : IFriendSuggestions
        {
            public Awaitable<Result<IReadOnlyList<FriendSuggestion>>> FindAsync(IReadOnlyList<string> phones, IReadOnlyList<string> facebookIds, CancellationToken cancellation)
            {
                IReadOnlyList<FriendSuggestion> found = new[]
                {
                    new FriendSuggestion("s1", "Ayesha Khan", null, SuggestionSource.Contacts),
                    new FriendSuggestion("s2", "Bilal", null, SuggestionSource.Facebook),
                    new FriendSuggestion("s3", "Sana Mirza", null, SuggestionSource.Contacts),
                };
                return Done(Result<IReadOnlyList<FriendSuggestion>>.Ok(found));
            }
        }

        public sealed class Contacts : IContactsSource
        {
            public bool Supported => true;

            public Awaitable<Result<IReadOnlyList<string>>> PhoneNumbersAsync(CancellationToken cancellation) =>
                Done(Result<IReadOnlyList<string>>.Ok(new[] { "+923001234567" }));
        }

        public sealed class SignIn : ISocialSignIn
        {
            public bool Supports(SocialProvider provider) => true;

            public Awaitable<Result<string>> TokenAsync(SocialProvider provider, CancellationToken cancellation) => Done(Result<string>.Ok("token"));

            public Awaitable<Result<IReadOnlyList<string>>> FacebookFriendIdsAsync(CancellationToken cancellation) =>
                Done(Result<IReadOnlyList<string>>.Ok(new string[0]));
        }

        public static Awaitable<T> Done<T>(T value)
        {
            var source = new AwaitableCompletionSource<T>();
            source.SetResult(value);
            return source.Awaitable;
        }

        public sealed class Gateway : ITableGateway
        {
            public readonly List<(string Type, object Payload)> Sent = new List<(string Type, object Payload)>();

            public event Action<ServerMessage>? MessageReceived;

            public event Action? Disconnected
            {
                add { }
                remove { }
            }

            public void Deliver(string type, long seq, object payload) => MessageReceived?.Invoke(new ServerMessage(type, seq, payload));

            public Awaitable<Result<TableTicket>> CreateTableAsync(CancellationToken cancellation) => Done(Result<TableTicket>.Fail("fake"));

            public Awaitable<Result<TableTicket>> JoinByCodeAsync(string code, CancellationToken cancellation) => Done(Result<TableTicket>.Fail("fake"));

            public Awaitable<Result<TableTicket?>> FindMineAsync(CancellationToken cancellation) => Done(Result<TableTicket?>.Ok(null));

            public Awaitable<Result<bool>> EnterAsync(TableTicket ticket, CancellationToken cancellation) => Done(Result<bool>.Ok(true));

            public void Send(string type, object payload) => Sent.Add((type, payload));

            public Awaitable LeaveAsync()
            {
                var source = new AwaitableCompletionSource();
                source.SetResult();
                return source.Awaitable;
            }
        }

        public sealed class Session : ISessionService
        {
            public PlayerSession? Current => null;

            public bool IsConnected => false;

            public event Action<string, string>? Notified
            {
                add { }
                remove { }
            }

            public Awaitable<Result<PlayerSession>> SignInAsync(string displayName, CancellationToken cancellation) => Done(Result<PlayerSession>.Fail("fake"));

            public Awaitable<Result<bool>> ReconnectAsync(CancellationToken cancellation) => Done(Result<bool>.Fail("fake"));
        }

        /// <summary>The photo RPCs: every save is accepted, nobody else has a photo.</summary>
        public sealed class Photos : IAvatarPhotos
        {
            public Awaitable<Result<string>> SetAsync(byte[] jpeg, PhotoSource source, CancellationToken cancellation) => Done(Result<string>.Ok("abcdef012345"));

            public Awaitable<Result<bool>> ClearAsync(CancellationToken cancellation) => Done(Result<bool>.Ok(true));

            public Awaitable<Result<IReadOnlyList<AvatarPhoto>>> GetAsync(IReadOnlyList<string> userIds, CancellationToken cancellation) =>
                Done(Result<IReadOnlyList<AvatarPhoto>>.Ok(new AvatarPhoto[0]));
        }

        public sealed class Social : ISocialService
        {
            /// <summary>The server cannot be reached: these calls fail as the real service does.</summary>
            public bool Down;

            /// <summary>No friends, requests or recent players yet.</summary>
            public bool NoFriends;

            public Awaitable<Result<Profile>> MyProfileAsync(CancellationToken c) => Down ? Done(Result<Profile>.Fail("social.unavailable")) : Done(Result<Profile>.Ok(new Profile { UserId = "me", DisplayName = "Khizer", Handle = "khizer_k", Bio = "", FriendCode = "K7Q2MXRP", Stats = new ProfileStats { Rounds = 3 } }));

            public Awaitable<Result<Profile>> UpdateProfileAsync(ProfileUpdate u, CancellationToken c) => MyProfileAsync(c);

            public Awaitable<Result<Profile>> ProfileAsync(string userId, CancellationToken c) => MyProfileAsync(c);

            /// <summary>Adds an offline friend, for the Invite that goes as a notification.</summary>
            public bool WithOffline;

            public Awaitable<Result<IReadOnlyList<FriendEntry>>> FriendsAsync(CancellationToken c) => Down ? Done(Result<IReadOnlyList<FriendEntry>>.Fail("social.unavailable")) : NoFriends ? Done(Result<IReadOnlyList<FriendEntry>>.Ok(new List<FriendEntry>())) : Done(Result<IReadOnlyList<FriendEntry>>.Ok(WithOffline
                ? new List<FriendEntry>
                {
                    new FriendEntry("1", "Ayesha", "ayesha", true, FriendState.Friend, true),
                    new FriendEntry("2", "Sana", "sana", false, FriendState.Received, false),
                    new FriendEntry("3", "Bilal", "bilal", false, FriendState.Friend, false),
                }
                : new List<FriendEntry>
                {
                    new FriendEntry("1", "Ayesha", "ayesha", true, FriendState.Friend, true),
                    new FriendEntry("2", "Sana", "sana", false, FriendState.Received, false),
                }));

            public Awaitable<Result<IReadOnlyList<FriendEntry>>> RecentAsync(CancellationToken c) => Down ? Done(Result<IReadOnlyList<FriendEntry>>.Fail("social.unavailable")) : NoFriends ? Done(Result<IReadOnlyList<FriendEntry>>.Ok(new List<FriendEntry>())) : Done(Result<IReadOnlyList<FriendEntry>>.Ok(new List<FriendEntry> { new FriendEntry("5", "Noor", "noor", false, null, false, 3) }));

            public Awaitable<Result<bool>> AddByCodeAsync(string f, CancellationToken c) => Done(Result<bool>.Ok(true));

            public Awaitable<Result<bool>> AddAsync(string u, CancellationToken c) => Done(Result<bool>.Ok(true));

            public Awaitable<Result<bool>> RemoveAsync(string u, CancellationToken c) => Done(Result<bool>.Ok(true));

            public Awaitable<Result<bool>> BlockAsync(string u, CancellationToken c, bool blocked = true) => Done(Result<bool>.Ok(true));

            public Awaitable<Result<bool>> ReportAsync(string u, string r, string? t, string? round, CancellationToken c) => Done(Result<bool>.Ok(true));

            public Awaitable<Result<bool>> SetFavouriteAsync(string u, bool p, CancellationToken c) => Done(Result<bool>.Ok(true));

            /// <summary>How many friends are online; the first has a table with two seats open.</summary>
            public int Online = 1;

            public Awaitable<Result<IReadOnlyList<FriendPresence>>> PresenceAsync(CancellationToken c)
            {
                var all = new List<FriendPresence>
                {
                    new FriendPresence("1", "Ayesha", PresenceState.Lobby, true, "K7Q2MX", 2, true),
                    new FriendPresence("3", "Sara", PresenceState.Online, true, null, 0, false),
                    new FriendPresence("4", "Zain", PresenceState.Online, true, null, 0, false),
                    new FriendPresence("6", "Noor", PresenceState.Online, true, null, 0, false),
                };
                return Done(Result<IReadOnlyList<FriendPresence>>.Ok(all.GetRange(0, System.Math.Min(Online, all.Count))));
            }

            public Awaitable<Result<bool>> SetAwayAsync(bool a, CancellationToken c) => Done(Result<bool>.Ok(true));

            public Awaitable<Result<IReadOnlyList<string>>> MutesAsync(CancellationToken c) => Done(Result<IReadOnlyList<string>>.Ok(new List<string>()));

            public Awaitable<Result<IReadOnlyList<string>>> SetMuteAsync(string u, bool m, CancellationToken c) => Done(Result<IReadOnlyList<string>>.Ok(new List<string>()));
        }

        public sealed class Matchmaker : IMatchmaker
        {
            public event Action<TableTicket>? Matched
            {
                add { }
                remove { }
            }

            public Awaitable<Result<bool>> SearchAsync(int seats, bool anySize, CancellationToken cancellation) => Done(Result<bool>.Ok(true));

            public Awaitable<Result<bool>> SearchRankedAsync(int band, CancellationToken cancellation) => Done(Result<bool>.Ok(true));

            public Awaitable<Result<TableTicket>> BotTableAsync(int seats, CancellationToken cancellation) => Done(Result<TableTicket>.Ok(new TableTicket("bots.1", "BOTS42", "t_BOTS42")));

            public Awaitable CancelAsync()
            {
                var source = new AwaitableCompletionSource();
                source.SetResult();
                return source.Awaitable;
            }
        }

        public sealed class Daily : Hulla.Application.Progress.IDailyRewardService
        {
            public Awaitable<Result<Hulla.Application.Progress.DailyRewardStatus>> StatusAsync(int tz, CancellationToken c) =>
                Done(Result<Hulla.Application.Progress.DailyRewardStatus>.Ok(new Hulla.Application.Progress.DailyRewardStatus(true, new Hulla.Application.Progress.DailyRewardDay(4, 80, 2), new Hulla.Application.Progress.DailyRewardDay(5, 90, 0))));

            public Awaitable<Result<Hulla.Application.Progress.DailyRewardStatus>> ClaimAsync(CancellationToken c) =>
                Done(Result<Hulla.Application.Progress.DailyRewardStatus>.Ok(new Hulla.Application.Progress.DailyRewardStatus(false, new Hulla.Application.Progress.DailyRewardDay(4, 80, 2), new Hulla.Application.Progress.DailyRewardDay(5, 90, 0))));
        }

        public sealed class Boards : Hulla.Application.Progress.ILeaderboardService
        {
            /// <summary>The server cannot be reached: these calls fail as the real service does.</summary>
            public bool Down;

            /// <summary>Nobody has points yet.</summary>
            public bool Empty;

            public Awaitable<Result<Hulla.Application.Progress.LeaderboardPage>> BoardAsync(Hulla.Application.Progress.LeaderboardPeriod period, bool friends, CancellationToken c) =>
                Down ? Done(Result<Hulla.Application.Progress.LeaderboardPage>.Fail("economy.unavailable")) :
                Empty ? Done(Result<Hulla.Application.Progress.LeaderboardPage>.Ok(new Hulla.Application.Progress.LeaderboardPage(new List<Hulla.Application.Progress.LeaderboardRow>(), null, 1_000_000_000_000 + 3L * 86_400_000))) : Done(Result<Hulla.Application.Progress.LeaderboardPage>.Ok(new Hulla.Application.Progress.LeaderboardPage(
                    new List<Hulla.Application.Progress.LeaderboardRow>
                    {
                        new Hulla.Application.Progress.LeaderboardRow(1, "u1", "Ayesha", 120, 9),
                        new Hulla.Application.Progress.LeaderboardRow(2, "u2", "Bilal", 90, 7),
                    },
                    new Hulla.Application.Progress.LeaderboardRow(57, "me", "Khizer", 12, 2),
                    1_000_000_000_000 + 3L * 86_400_000)));
        }

        public sealed class Ranked : Hulla.Application.Progress.IRankedService
        {
            /// <summary>The server cannot be reached: these calls fail as the real service does.</summary>
            public bool Down;

            public bool Placed = true;

            public Awaitable<Result<Hulla.Application.Progress.RankedCard>> CardAsync(CancellationToken c) =>
                Down ? Done(Result<Hulla.Application.Progress.RankedCard>.Fail("table.unavailable")) : Done(Result<Hulla.Application.Progress.RankedCard>.Ok(new Hulla.Application.Progress.RankedCard(
                    2,
                    1_000_000_000_000 + 9L * 86_400_000,
                    Placed ? 1287 : 1210,
                    Placed ? "gold" : null,
                    Placed ? 14 : (long?)null,
                    Placed ? 10 : 3,
                    10,
                    Placed ? 2 : 0,
                    new List<Hulla.Application.Progress.RankedLeague>
                    {
                        new Hulla.Application.Progress.RankedLeague("bronze", 0, false, "ranked_bronze", 200, false, false),
                        new Hulla.Application.Progress.RankedLeague("gold", 1250, false, "ranked_gold", 600, true, false),
                        new Hulla.Application.Progress.RankedLeague("ustad", 1550, true, "ranked_ustad", 1500, true, true),
                    },
                    150,
                    150,
                    600,
                    new Hulla.Application.Progress.RankedSeasonResult("s1", "silver", null),
                    true)));

            public Awaitable<Result<IReadOnlyList<Hulla.Application.Progress.RankedRow>>> BoardAsync(CancellationToken c) =>
                Down ? Done(Result<IReadOnlyList<Hulla.Application.Progress.RankedRow>>.Fail("table.unavailable")) : Done(Result<IReadOnlyList<Hulla.Application.Progress.RankedRow>>.Ok(new List<Hulla.Application.Progress.RankedRow>
                {
                    new Hulla.Application.Progress.RankedRow(1, "u1", "Ayesha", 1702, "ustad"),
                    new Hulla.Application.Progress.RankedRow(14, "me", "Khizer", 1287, "gold"),
                }));
        }

        public sealed class Progress : Hulla.Application.Progress.IProgressService
        {
            public Awaitable<Result<Hulla.Application.Progress.ProgressInfo>> ProgressAsync(int tzOffsetMinutes, CancellationToken c) =>
                Done(Result<Hulla.Application.Progress.ProgressInfo>.Ok(new Hulla.Application.Progress.ProgressInfo(7, 1240, 140, 275, 120, 3, new List<string>(), null)));

            public Awaitable<Result<(long Coins, long Gems)>> BalancesAsync(CancellationToken c) =>
                Done(Result<(long Coins, long Gems)>.Ok((12480L, 35L)));
        }

        public sealed class Phone : IPhoneService
        {
            public bool Linked;

            public Awaitable<Result<bool>> StatusAsync(CancellationToken c) => Done(Result<bool>.Ok(Linked));

            public Awaitable<Result<PhoneCodeSent>> StartAsync(string phone, string? channel, CancellationToken c) =>
                Done(Result<PhoneCodeSent>.Ok(WhatsApp
                    ? new PhoneCodeSent("+92 ••• 67", 1, 1, channel ?? PhoneChannels.WhatsApp, new[] { PhoneChannels.WhatsApp, PhoneChannels.Sms })
                    : new PhoneCodeSent("+92 ••• 67", 1, 1)));

            /// <summary>Codes go on WhatsApp first, with SMS offered instead.</summary>
            public bool WhatsApp;

            public Awaitable<Result<PhoneVerified>> VerifyAsync(string phone, string code, CancellationToken c) =>
                Done(Result<PhoneVerified>.Ok(new PhoneVerified(false, "+92 ••• 67", "otp:t")));

            public Awaitable<Result<bool>> RemoveAsync(CancellationToken c) => Done(Result<bool>.Ok(true));

            public Awaitable<Result<PlayerSession>> SwitchAsync(string token, CancellationToken c) =>
                Done(Result<PlayerSession>.Ok(new PlayerSession("owner", "Ayesha")));
        }

        public sealed class Achievements : Hulla.Application.Progress.IAchievementsService
        {
            /// <summary>The server cannot be reached: these calls fail as the real service does.</summary>
            public bool Down;

            public Awaitable<Result<(IReadOnlyList<Hulla.Application.Progress.AchievementInfo> Achievements, IReadOnlyList<string> UnlockedNow)>> AchievementsAsync(CancellationToken c) =>
                Down ? Done(Result<(IReadOnlyList<Hulla.Application.Progress.AchievementInfo> Achievements, IReadOnlyList<string> UnlockedNow)>.Fail("economy.unavailable")) : Done(Result<(IReadOnlyList<Hulla.Application.Progress.AchievementInfo> Achievements, IReadOnlyList<string> UnlockedNow)>.Ok((new List<Hulla.Application.Progress.AchievementInfo>
                {
                    new Hulla.Application.Progress.AchievementInfo("first_thulla", "play", "thullas_given", 1, 1, 1_000, 5, null),
                    new Hulla.Application.Progress.AchievementInfo("thullas_1000", "play", "thullas_given", 1000, 37, null, 60, "thulla_baaz"),
                    new Hulla.Application.Progress.AchievementInfo("first_friend", "social", "friends", 1, 0, null, 5, null),
                }, new List<string>())));
        }

        public sealed class Shop : Hulla.Application.Economy.IShopService
        {
            /// <summary>The server cannot be reached: these calls fail as the real service does.</summary>
            public bool Down;

            public Awaitable<Result<Hulla.Application.Economy.ShopCatalog>> CatalogAsync(CancellationToken c) =>
                Down ? Done(Result<Hulla.Application.Economy.ShopCatalog>.Fail("economy.unavailable")) : Done(Result<Hulla.Application.Economy.ShopCatalog>.Ok(new Hulla.Application.Economy.ShopCatalog(new List<Hulla.Application.Economy.ShopItem>
                {
                    new Hulla.Application.Economy.ShopItem("back_classic_blue", "cardBack", "common", 0, 0, true, true, null),
                    new Hulla.Application.Economy.ShopItem("back_truck_art", "cardBack", "rare", 1000, 0, false, false, null),
                    new Hulla.Application.Economy.ShopItem("back_mughal", "cardBack", "epic", 0, 400, true, false, null),
                    new Hulla.Application.Economy.ShopItem("table_marble", "table", "rare", 4000, 0, false, false, null),
                }, new List<string> { "table_marble" })));

            public Awaitable<Result<(long Coins, long Gems)>> PurchaseAsync(string itemId, CancellationToken c) => Done(Result<(long Coins, long Gems)>.Ok((0L, 0L)));

            public Awaitable<Result<bool>> EquipAsync(string itemId, CancellationToken c) => Done(Result<bool>.Ok(true));
        }

        public sealed class Pass : Hulla.Application.Progress.IPassService
        {
            /// <summary>The server cannot be reached.</summary>
            public bool Down;

            public Awaitable<Result<Hulla.Application.Progress.PassInfo?>> PassAsync(CancellationToken c)
            {
                if (Down)
                {
                    return Done(Result<Hulla.Application.Progress.PassInfo?>.Fail("economy.unavailable"));
                }

                var tiers = new List<Hulla.Application.Progress.PassTier>();
                for (var t = 1; t <= 4; t++)
                {
                    tiers.Add(new Hulla.Application.Progress.PassTier(t, t <= 2,
                        new Hulla.Application.Progress.PassReward(40 + (10 * t), 0, new List<string>(), null, t == 1),
                        new Hulla.Application.Progress.PassReward(0, t == 3 ? 0 : 5, t == 3 ? new List<string> { "back_kites" } : new List<string>(), null, false)));
                }

                return Done(Result<Hulla.Application.Progress.PassInfo?>.Ok(new Hulla.Application.Progress.PassInfo("season.basant_2026", 1_000_000_000_000 + (20L * 86_400_000), 1000, 2300, 2, 300, false, false, tiers)));
            }

            public Awaitable<Result<bool>> ClaimAsync(long tier, bool premium, CancellationToken c) => Done(Result<bool>.Ok(true));
        }

        public sealed class Notifications : Hulla.Application.Social.INotificationsService
        {
            public Awaitable<Result<Hulla.Application.Social.InviteResult>> InviteAsync(IReadOnlyList<string> userIds, CancellationToken c) =>
                Done(Result<Hulla.Application.Social.InviteResult>.Ok(new Hulla.Application.Social.InviteResult(userIds, new Dictionary<string, string>(), 19)));

            public Awaitable<Result<Hulla.Application.Social.NotificationSettings>> SettingsAsync(CancellationToken c) =>
                Done(Result<Hulla.Application.Social.NotificationSettings>.Ok(new Hulla.Application.Social.NotificationSettings { FriendOnline = false }));

            public Awaitable<Result<Hulla.Application.Social.NotificationSettings>> SaveAsync(Hulla.Application.Social.NotificationSettings settings, CancellationToken c) =>
                Done(Result<Hulla.Application.Social.NotificationSettings>.Ok(settings));
        }

        public sealed class Missions : Hulla.Application.Progress.IMissionsService
        {
            /// <summary>The server cannot be reached: these calls fail as the real service does.</summary>
            public bool Down;

            /// <summary>No missions drawn yet.</summary>
            public bool Empty;

            /// <summary>Today's free swap is used, as after a re-roll.</summary>
            public bool Swapped;

            public Awaitable<Result<(IReadOnlyList<Hulla.Application.Progress.MissionInfo> Missions, bool RerollAvailable)>> MissionsAsync(int tz, CancellationToken c) =>
                Down ? Done(Result<(IReadOnlyList<Hulla.Application.Progress.MissionInfo> Missions, bool RerollAvailable)>.Fail("missions.unavailable")) :
                Empty ? Done(Result<(IReadOnlyList<Hulla.Application.Progress.MissionInfo> Missions, bool RerollAvailable)>.Ok((new List<Hulla.Application.Progress.MissionInfo>(), false))) : Done(Result<(IReadOnlyList<Hulla.Application.Progress.MissionInfo> Missions, bool RerollAvailable)>.Ok((new List<Hulla.Application.Progress.MissionInfo>
                {
                    new Hulla.Application.Progress.MissionInfo("d1", "thullas_given", 3, 3, false, true, 60, 0, true),
                    new Hulla.Application.Progress.MissionInfo("d2", "escapes", 2, 0, false, false, 60, 0, true),
                    new Hulla.Application.Progress.MissionInfo("w1", "rounds_played", 20, 4, false, false, 300, 5, false),
                }, !Swapped)));

            public Awaitable<Result<bool>> ClaimAsync(string id, CancellationToken c) => Done(Result<bool>.Ok(true));

            public Awaitable<Result<bool>> RerollAsync(string id, CancellationToken c) => Done(Result<bool>.Ok(true));
        }

        public sealed class Chat : IChatCatalog
        {
            public IReadOnlyList<ChatPhrase> Phrases { get; } = new[] { new ChatPhrase("T01", "THULLA!", "Thulla!", "thulla") };

            public IReadOnlyList<string> Emotes { get; } = new[] { "chai" };

            public string? TextFor(string phraseId) => phraseId == "T01" ? "THULLA!" : null;

            public string? EmotePack(string emoteId) => emoteId == "wicket" ? "emotes_cricket" : "emotes_launch";

            public Awaitable LoadAsync(CancellationToken cancellation)
            {
                var source = new AwaitableCompletionSource();
                source.SetResult();
                return source.Awaitable;
            }
        }

        /// <summary>Voice that joins at once, sends nothing, and lets a test say who is speaking.</summary>
        public sealed class Voice : Hulla.Application.Voice.IVoiceService
        {
            public bool Supported => true;

            public event System.Action<string, bool>? Speaking;

            public event System.Action? Dropped { add { } remove { } }

            public event System.Action? TokenExpiring { add { } remove { } }

            public event System.Action? MicrophoneFailed { add { } remove { } }

            public Awaitable<bool> AskMicrophoneAsync() => Done(true);

            public Awaitable<Hulla.Domain.Result<bool>> JoinAsync(Hulla.Application.Voice.VoiceTicket ticket, bool publish, CancellationToken cancellation) =>
                Done(Hulla.Domain.Result<bool>.Ok(true));

            public Awaitable LeaveAsync()
            {
                var source = new AwaitableCompletionSource();
                source.SetResult();
                return source.Awaitable;
            }

            public void RenewToken(string token)
            {
            }

            public void SetTransmit(bool on)
            {
            }

            public void SetPeerMuted(string account, bool muted)
            {
            }

            public void SetPeerVolume(string account, float volume)
            {
            }

            public void SetOutputVolume(float volume)
            {
            }

            public void SetListening(bool on)
            {
            }

            public void Speak(string account, bool speaking) => Speaking?.Invoke(account, speaking);
        }

        public sealed class VoiceTokens : Hulla.Application.Voice.IVoiceTokens
        {
            public Awaitable<Hulla.Domain.Result<Hulla.Application.Voice.VoiceTicket>> TokenAsync(string matchId, CancellationToken cancellation) =>
                Done(Hulla.Domain.Result<Hulla.Application.Voice.VoiceTicket>.Ok(new Hulla.Application.Voice.VoiceTicket("app", "t_K7Q2MX", "me", "token", 0)));
        }

        /// <summary>A four-seat table in round with the player at seat 0 holding a few cards.</summary>
        public static TableState InRound(long seq, int count = 4)
        {
            var names = new[] { "Khizer", "Ayesha", "Bilal", "Sana", "Hamza", "Noor" };
            var seats = new List<Seat>();
            var views = new List<SeatView>();
            for (var i = 0; i < count; i++)
            {
                seats.Add(new Seat { SeatSeat = i, PlayerId = i == 0 ? "me" : "u" + i, DisplayName = names[i], Connected = true, Ready = true, Avatar = "a0" + (i + 1) });
                views.Add(new SeatView { HandCount = 4, Hand = i == 0 ? new List<string> { "AS", "KS", "2H", "9D" } : null });
            }

            return new TableState
            {
                GameId = GameId.Thulla,
                Code = "K7Q2MX",
                Mode = TableMode.Private,
                Status = TableStatus.InRound,
                HostSeat = 0,
                LastSeq = seq,
                Seats = seats,
                Spectators = new List<Spectator>(),
                Rules = new RulesSelection { GameId = GameId.Thulla },
                Round = new View { Phase = Phase.Play, SeatCount = count, Seats = views, EscapeOrder = new List<long>(), Trick = new Trick { Plays = new List<Play> { new Play { Seat = 3, Card = "7S" } } }, TurnSeat = 0 },
            };
        }
    }
}

using System;
using System.Threading;
using Hulla.Application.Services;
using Hulla.Application.Social;
using Hulla.Application.ViewModels;
using Hulla.Infrastructure.Content;
using Hulla.Infrastructure.Nakama;
using Hulla.Infrastructure.Settings;
using Hulla.Application.Settings;

namespace Hulla.Composition
{
    /// <summary>
    /// Lives for the whole run: configuration, the server connection, sign-in, the table gateway and
    /// the home screen's view model (ARCHITECTURE 9.2). Builds the session scope once signed in.
    /// </summary>
    public sealed class AppScope : IDisposable
    {
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private readonly NakamaConnection _connection;
        private readonly NakamaSessionService _sessionService;
        private readonly NakamaTableGateway _tables;
        private readonly NakamaMatchmaker _matchmaker;
        private readonly NakamaTableChat _tableChat;
        private SessionScope? _session;
        private PushPrompt? _pushPrompt;
        private WelcomePrompts? _welcomePrompts;

        public AppScope(AppConfig config)
        {
            Config = config;
            Settings = new SettingsModel(Store);
            _connection = NakamaConnection.Create(config.Scheme, config.Host, config.Port, config.ServerKey);
            _sessionService = new NakamaSessionService(_connection);
            _tables = new NakamaTableGateway(_connection);
            Home = new HomeViewModel(_sessionService, _tables);
            _matchmaker = new NakamaMatchmaker(_connection);
            _tableChat = new NakamaTableChat(_connection);
            var social = new NakamaSocialService(_connection);
            Social = social;
            HomeFriends = new HomeFriendsViewModel(social);
            Mutes = new Hulla.Application.Social.MuteList(social);
            Account = new NakamaAccountService(_connection);
            Progress = new ProgressViewModel(new NakamaProgressService(_connection));
            DailyReward = new DailyRewardViewModel(new NakamaDailyRewardService(_connection));
            Leaderboard = new LeaderboardViewModel(new NakamaLeaderboardService(_connection));
            Ranked = new RankedViewModel(new NakamaRankedService(_connection));
            RemoteConfig = new RemoteConfigModel(new NakamaRemoteConfigService(_connection));
            Content = new ContentStore(
                new StreamingBundledContent(),
                new NakamaContentApi(_connection),
                System.IO.Path.Combine(UnityEngine.Application.persistentDataPath, "content"),
                ManifestSignature.ParsePublicKey(ContentKey.Pem),
                UnityEngine.Debug.isDebugBuild);
            Packs = new AddressablePacks();
            Hulla.Presentation.TableKit.AvatarArt.Packs = Packs;
            Chat = new ContentChatCatalog(Content);
            Presets = new ContentPresetCatalog(Content);
            Welcome = new NakamaWelcomeService(_connection);
            Age = new NakamaAgeService(_connection);
            Phone = new PhoneViewModel(new NakamaPhoneService(_connection, _sessionService));
            var signIn = new Hulla.Infrastructure.Social.NativeSocialSignIn(Hulla.Infrastructure.Social.SocialConfig.Load());
            SocialAccounts = new NakamaSocialAccounts(_connection, _sessionService, signIn);
            FriendSuggestions = new FriendSuggestionsViewModel(
                new NakamaFriendSuggestions(_connection),
                new Hulla.Infrastructure.Social.NativeContacts(),
                signIn,
                Store,
                Hulla.Application.Social.PhoneNumbers.CallingCode(System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName));
            Achievements = new AchievementsViewModel(new NakamaAchievementsService(_connection));
            Shop = new ShopViewModel(new NakamaShopService(_connection));
            Purchases = new PurchasesViewModel(CreateStore(), new NakamaPurchaseService(_connection));
            Ads = new AdsViewModel(
                CreateAds(),
                new NakamaAdsService(_connection),
                () => UnityEngine.Time.realtimeSinceStartupAsDouble,
                cancellation => UnityEngine.Awaitable.WaitForSecondsAsync(1f, cancellation));
            var notifications = new NakamaNotificationsService(_connection);
            NotificationsService = notifications;
            NotificationSettings = new NotificationSettingsViewModel(notifications);
            var firebaseSink = new Hulla.Infrastructure.Analytics.FirebaseAnalyticsSink(Firebase, new Hulla.Infrastructure.Analytics.LogAnalyticsSink());
            // Amplitude only in a build that was given a project key (docs/runbooks/amplitude-setup.md).
            Analytics = AppConfig.Amplitude() is (string amplitudeKey, bool amplitudeEu)
                ? new Hulla.Application.Analytics.AnalyticsClient(firebaseSink, new Hulla.Infrastructure.Analytics.AmplitudeSink(amplitudeKey, amplitudeEu))
                : new Hulla.Application.Analytics.AnalyticsClient(firebaseSink);
            var platform = Hulla.Infrastructure.Platform.PushDevices.Platform;
            if (platform != null)
            {
                var push = new PushRegistration(
                    notifications, Hulla.Infrastructure.Platform.PushDevices.InstallId(), platform, () => Hulla.Presentation.Text.Strings.Locale);
                Firebase.TokenReceived += token => push.TokenReceived(token, _lifetime.Token);
                PushRegistration = push;
            }

            PushDevice = Hulla.Infrastructure.Platform.PushDevices.Create(Hulla.Presentation.Text.PushText.ChannelName, Firebase);
            Firebase.Start();
            Pass = new PassViewModel(new NakamaPassService(_connection));
            Missions = new MissionsViewModel(new NakamaMissionsService(_connection));
            Friends = new FriendsViewModel(social);
            // Photo avatars (OQ-074): fetched in batches of a frame's requests, shown where the server allows.
            var photos = new NakamaAvatarPhotos(_connection);
            Photos = new AvatarPhotoCache(photos, null, cancellation => UnityEngine.Awaitable.NextFrameAsync(cancellation)) { Lifetime = _lifetime.Token };
            Hulla.Presentation.TableKit.AvatarArt.Photos = Photos;
            PhotoPicker = new Hulla.Infrastructure.Photos.GalleryPhotoPicker();
            SocialPictures = new Hulla.Infrastructure.Photos.SocialPictures(signIn);
            Profile = new ProfileViewModel(social, photos, Photos);
            QuickPlay = new QuickPlayViewModel(_matchmaker);
            VoiceTokens = new NakamaVoiceTokens(_connection);
            Voice = CreateVoice();
        }

        /// <summary>
        /// LiveKit on players (ADR-0024); the fake in the editor and with -hulla-fake-voice, so screens and tests
        /// run without a voice server. -hulla-live-voice uses LiveKit in the editor too.
        /// </summary>
        private static Hulla.Application.Voice.IVoiceService CreateVoice()
        {
            var args = Environment.GetCommandLineArgs();
            var fake = Array.IndexOf(args, "-hulla-fake-voice") >= 0
                || (UnityEngine.Application.isEditor && Array.IndexOf(args, "-hulla-live-voice") < 0);
#if UNITY_WEBGL
            return fake ? new Hulla.Infrastructure.Voice.FakeVoiceService() : new Hulla.Infrastructure.Voice.NoVoiceService();
#else
            return fake ? new Hulla.Infrastructure.Voice.FakeVoiceService() : new Hulla.Infrastructure.Voice.LiveKitVoiceService();
#endif
        }

        /// <summary>Apple or Google on phones; no store in the editor and on desktop, so purchases stay hidden there.</summary>
        private static Hulla.Application.Economy.IAppStore CreateStore()
        {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            return new Hulla.Infrastructure.Purchasing.UnityIapStore();
#else
            return new Hulla.Application.Economy.NoAppStore();
#endif
        }

        /// <summary>AppLovin MAX on phones once the build carries ad unit ids; none in the editor and on desktop.</summary>
        private static Hulla.Application.Ads.IAdNetwork CreateAds()
        {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            var config = Hulla.Infrastructure.Ads.AdsConfig.Load();
            return config.Any ? new Hulla.Infrastructure.Ads.MaxAdNetwork(config) : new Hulla.Application.Ads.NoAdNetwork();
#else
            return new Hulla.Application.Ads.NoAdNetwork();
#endif
        }

        /// <summary>The voice provider for every table this run (GDD 11.4).</summary>
        public Hulla.Application.Voice.IVoiceService Voice { get; }

        public Hulla.Application.Voice.IVoiceTokens VoiceTokens { get; }

        public AppConfig Config { get; private set; }

        /// <summary>Invite links from a cold or warm start (GDD 10.5).</summary>
        public DeepLinkRouter Links { get; } = new DeepLinkRouter();

        public CancellationToken Lifetime => _lifetime.Token;

        public ISessionService Sessions => _sessionService;

        public ITableGateway Tables => _tables;

        public HomeViewModel Home { get; }

        /// <summary>Signed content pinned for this launch (ADR-0011).</summary>
        public IContentStore Content { get; }

        /// <summary>Art and audio packs: in the binary, or streamed from the content CDN (ADR-0011).</summary>
        public IAssetPacks Packs { get; }

        public IChatCatalog Chat { get; }

        public IPresetCatalog Presets { get; }

        public QuickPlayViewModel QuickPlay { get; }

        public ITableChat TableChat => _tableChat;

        public FriendsViewModel Friends { get; }

        public Hulla.Application.Social.ISocialService Social { get; }

        public HomeFriendsViewModel HomeFriends { get; }

        public Hulla.Application.Social.MuteList Mutes { get; }

        public IAccountService Account { get; }

        public ProgressViewModel Progress { get; }

        public DailyRewardViewModel DailyReward { get; }

        public LeaderboardViewModel Leaderboard { get; }

        public RankedViewModel Ranked { get; }

        /// <summary>The server's live switches and the minimum version (GDD 22.5, 20.15).</summary>
        public RemoteConfigModel RemoteConfig { get; }

        public PhoneViewModel Phone { get; }

        /// <summary>Apple, Google and Facebook on the account (GDD 10.2, #38).</summary>
        public ISocialAccounts SocialAccounts { get; }

        /// <summary>People you may know: players in the phone's contacts and Facebook friends who play.</summary>
        public FriendSuggestionsViewModel FriendSuggestions { get; }

        public AchievementsViewModel Achievements { get; }

        public ShopViewModel Shop { get; }

        /// <summary>Store purchases, validated and granted by the server (GDD 13.4, #58).</summary>
        public PurchasesViewModel Purchases { get; }

        /// <summary>Rewarded ads and interstitials, paid by the server (GDD 13.6, #60).</summary>
        public AdsViewModel Ads { get; }

        public INotificationsService NotificationsService { get; }

        public NotificationSettingsViewModel NotificationSettings { get; }

        public PassViewModel Pass { get; }

        public MissionsViewModel Missions { get; }

        /// <summary>Analytics, Crashlytics and the push token; off until the player agrees (#71, #72).</summary>
        public Hulla.Infrastructure.Platform.FirebaseServices Firebase { get; } = new Hulla.Infrastructure.Platform.FirebaseServices();

        public Hulla.Application.Analytics.AnalyticsClient Analytics { get; }

        /// <summary>Sends this phone's push token after sign-in; null where the app has no token yet.</summary>
        public PushRegistration? PushRegistration { get; }

        public ProfileViewModel Profile { get; }

        /// <summary>Players' photos where the server allows them (OQ-074).</summary>
        public AvatarPhotoCache Photos { get; }

        public IPhotoPicker PhotoPicker { get; }

        public ISocialPicture SocialPictures { get; }

        public IShareSheet ShareSheet { get; } = new Hulla.Infrastructure.Platform.NativeShareSheet();

        public IPushDevice PushDevice { get; }

        public PushPrompt PushPrompt => _pushPrompt ??= new PushPrompt(Store);

        /// <summary>The soft prompts after the first live round (GDD 17.2).</summary>
        public WelcomePrompts WelcomePrompts => _welcomePrompts ??= new WelcomePrompts(Store);

        public IWelcomeService Welcome { get; }

        public IAgeService Age { get; }

        public SettingsModel Settings { get; }

        /// <summary>Small saved flags (hints seen, rounds played) alongside the settings.</summary>
        public ISettingsStore Store { get; } = new PlayerPrefsSettingsStore();

        public SessionScope? Session => _session;

        /// <summary>
        /// The account changed (a phone or social switch): everything the app keeps about the player is
        /// emptied, so the screens load the new account's and never show the old one's.
        /// </summary>
        public void ResetAccountData()
        {
            Progress.Reset();
            Shop.Reset();
            Profile.Reset();
            Photos.Clear();
            Friends.Reset();
            HomeFriends.Reset();
            Missions.Reset();
            Pass.Reset();
            Achievements.Reset();
            Ranked.Reset();
            DailyReward.Reset();
            Leaderboard.Reset();
        }

        public void UseServer(AppConfig config)
        {
            if (config.Address == Config.Address && config.ServerKey == Config.ServerKey)
            {
                return;
            }

            EndSession();
            Config = config;
            _connection.Retarget(config.Scheme, config.Host, config.Port, config.ServerKey);
            _sessionService.Forget();
        }

        public SessionScope BeginSession(PlayerSession player)
        {
            if (_session != null && _session.Player.UserId == player.UserId)
            {
                return _session;
            }

            _session?.Dispose();
            _session = new SessionScope(this, player);
            return _session;
        }

        public void EndSession()
        {
            _session?.Dispose();
            _session = null;
        }

        public void Dispose()
        {
            EndSession();
            QuickPlay.Dispose();
            _matchmaker.Dispose();
            _tableChat.Dispose();
            (Voice as IDisposable)?.Dispose();
            _tables.Dispose();
            _lifetime.Cancel();
            _lifetime.Dispose();
        }
    }
}

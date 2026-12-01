using System;

namespace Hulla.Application.Settings
{
    /// <summary>
    /// The player's settings (GDD 14.12, 27) that exist so far. Every setter saves and raises
    /// <see cref="Changed"/> so screens apply it live. Audio levels, notifications, privacy and
    /// account controls join with their features (#73, #46, #48, #39).
    /// </summary>
    public sealed class SettingsModel
    {
        private const string Prefix = "hulla.settings.";
        private readonly ISettingsStore _store;

        public SettingsModel(ISettingsStore store)
        {
            _store = store;
        }

        public event Action? Changed;

        public bool OneTapPlay
        {
            get => Get("one_tap", 0) == 1;
            set => Set("one_tap", value ? 1 : 0);
        }

        public bool ReduceMotion
        {
            get => Get("reduce_motion", 0) == 1;
            set => Set("reduce_motion", value ? 1 : 0);
        }

        public bool Haptics
        {
            get => Get("haptics", 1) == 1;
            set => Set("haptics", value ? 1 : 0);
        }

        /// <summary>Two taps when my turn starts (playtest, 30 Nov); needs <see cref="Haptics"/> on too.</summary>
        public bool TurnBuzz
        {
            get => Get("turn_buzz", 1) == 1;
            set => Set("turn_buzz", value ? 1 : 0);
        }

        public bool FourColourDeck
        {
            get => Get("four_colour", 0) == 1;
            set => Set("four_colour", value ? 1 : 0);
        }

        public bool HighContrast
        {
            get => Get("high_contrast", 0) == 1;
            set => Set("high_contrast", value ? 1 : 0);
        }

        public bool LargeCards
        {
            get => Get("large_cards", 0) == 1;
            set => Set("large_cards", value ? 1 : 0);
        }

        public bool LeftHanded
        {
            get => Get("left_handed", 0) == 1;
            set => Set("left_handed", value ? 1 : 0);
        }

        public bool ShowRulesRecap
        {
            get => Get("rules_recap", 1) == 1;
            set => Set("rules_recap", value ? 1 : 0);
        }

        /// <summary>Sound effects level, 0 to 100 (GDD 16.5); 0 is off.</summary>
        public int SfxVolume
        {
            get => Math.Clamp(Get("sfx", 70), 0, 100);
            set => Set("sfx", Math.Clamp(value, 0, 100));
        }

        /// <summary>Voice chat at tables (GDD 11.4); off never joins a voice room and hides the mic.</summary>
        public bool VoiceChat
        {
            get => Get("voice", 1) == 1;
            set => Set("voice", value ? 1 : 0);
        }

        /// <summary>The level of every voice, 0 to 100.</summary>
        public int VoiceVolume
        {
            get => Math.Clamp(Get("voice_volume", 100), 0, 100);
            set => Set("voice_volume", Math.Clamp(value, 0, 100));
        }

        /// <summary>One player's voice level on this device, 0 to 100 (GDD 11.4); 100 until changed.</summary>
        public int PeerVoiceVolume(string playerId) => Math.Clamp(Get("voice_peer." + playerId, 100), 0, 100);

        public void SetPeerVoiceVolume(string playerId, int volume) => Set("voice_peer." + playerId, Math.Clamp(volume, 0, 100));

        /// <summary>Null until the player has been asked (GDD 23.6).</summary>
        /// <summary>The birth year from the first-launch question (GDD 24.6); null until it is answered.</summary>
        public int? BirthYear
        {
            get => Get("birth_year", 0) is var year && year > 0 ? year : (int?)null;
            set => Set("birth_year", value ?? 0);
        }

        /// <summary>The age from the first-launch question (GDD 24.6, OQ-076); null until it is answered (older installs kept a birth year).</summary>
        public int? AgeGiven
        {
            get => Get("age_given", 0) is var age && age > 0 ? age : (int?)null;
            set => Set("age_given", value ?? 0);
        }

        /// <summary>When the age was given, in whole UTC days since 1970, so it grows by a year on each anniversary.</summary>
        public int AgeGivenDay
        {
            get => Get("age_given_day", 0);
            set => Set("age_given_day", value);
        }

        /// <summary>The server has the age or birth year (age_set answered, or it already had one).</summary>
        public bool BirthYearSent
        {
            get => Get("birth_year_sent", 0) == 1;
            set => Set("birth_year_sent", value ? 1 : 0);
        }

        /// <summary>The player said they are under 13; the app stays closed on this phone (GDD 24.6).</summary>
        public bool AgeBlocked
        {
            get => Get("age_blocked", 0) == 1;
            set => Set("age_blocked", value ? 1 : 0);
        }

        public bool? AnalyticsConsent
        {
            get => Get("analytics", 0) switch
            {
                1 => true,
                2 => false,
                _ => (bool?)null,
            };
            set => Set("analytics", value == null ? 0 : value.Value ? 1 : 2);
        }

        public TextScale TextScale
        {
            get => Get("text_scale", (int)TextScale.Normal) switch
            {
                125 => TextScale.Large,
                150 => TextScale.Larger,
                200 => TextScale.Largest,
                _ => TextScale.Normal,
            };
            set => Set("text_scale", (int)value);
        }

        /// <summary>The look of the app: Basant daytime is the only one (docs/design/basant-home.md).</summary>
        public TableSkin Skin => TableSkin.Basant;

        public HandSort HandSort
        {
            get => Get("hand_sort", 0) == 1 ? HandSort.RankThenSuit : HandSort.SuitThenRank;
            set => Set("hand_sort", (int)value);
        }

        private int Get(string key, int fallback) => _store.GetInt(Prefix + key, fallback);

        private void Set(string key, int value)
        {
            if (Get(key, int.MinValue) == value)
            {
                return;
            }

            _store.SetInt(Prefix + key, value);
            _store.Save();
            Changed?.Invoke();
        }
    }
}

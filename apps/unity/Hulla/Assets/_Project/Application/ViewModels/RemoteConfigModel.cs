using System;
using System.Threading;
using Hulla.Application.Services;
using UnityEngine;

namespace Hulla.Application.ViewModels
{
    /// <summary>
    /// The live switches from the server (GDD 22.5, 20.15). Until the first answer, and whenever the
    /// server cannot be reached, the client runs on its built-in defaults: everything on, nothing
    /// to update.
    /// </summary>
    public sealed class RemoteConfigModel
    {
        private readonly IRemoteConfigService _service;

        public RemoteConfigModel(IRemoteConfigService service)
        {
            _service = service;
        }

        public event Action? Changed;

        public RemoteConfigSnapshot Current { get; private set; } = RemoteConfigSnapshot.Defaults;

        /// <summary>Whether the server has answered at least once this launch.</summary>
        public bool Loaded { get; private set; }

        /// <summary>The server is down for maintenance: no new searches or tables (GDD 20.15).</summary>
        public bool Maintenance => Current.Bool("maintenance", false);

        /// <summary>When maintenance ends, Unix milliseconds; 0 when the owner gave no time.</summary>
        public long MaintenanceUntilMs => (long)Current.Number("maintenance_until", 0);

        public bool QuickPlay => Current.Bool("quick_play", true) && !Maintenance;

        public bool Voice => Current.Bool("voice", true);

        /// <summary>The Shop tab and store purchases (GDD 22.5); off hides them.</summary>
        public bool Shop => Current.Bool("shop", true);

        /// <summary>Rung on the Home shelf and in the room's game switch; off until the server says so.</summary>
        public bool Rung => Current.Bool("rung", false);

        public bool UpdateRequired => Current.UpdateRequired;

        /// <summary>The season pass (GDD 13.4); off until the owner opens a season, so a tap on Pass says so.</summary>
        public bool SeasonPass => Current.Bool("season_pass", false);

        /// <summary>What this build should do about updating: nothing, a suggestion it may skip, or an update it must take.</summary>
        public UpdateNeed UpdateFor(string appVersion) =>
            UpdateRequired ? UpdateNeed.Required
            : AppVersion.Older(appVersion, Current.Text("suggested_client_version", "")) ? UpdateNeed.Suggested
            : UpdateNeed.None;

        /// <returns>False when the server could not be reached; the last switches stay.</returns>
        public async Awaitable<bool> RefreshAsync(string clientVersion, string cohort, CancellationToken cancellation)
        {
            var fetched = await _service.FetchAsync(clientVersion, cohort, cancellation);
            if (!fetched.IsOk)
            {
                return false;
            }

            Current = fetched.Value;
            Loaded = true;
            Changed?.Invoke();
            return true;
        }
    }

    /// <summary>A required update locks the app until the player updates; a suggested one can wait.</summary>
    public enum UpdateNeed
    {
        None,
        Suggested,
        Required,
    }

    /// <summary>Versions like 0.1.7 or 0.1.7-dev, compared by their three numbers, as the server compares them.</summary>
    public static class AppVersion
    {
        /// <summary>True when <paramref name="mine"/> is older than <paramref name="other"/>; an unreadable version is never older.</summary>
        public static bool Older(string mine, string other)
        {
            var a = Parse(mine);
            var b = Parse(other);
            if (a == null || b == null)
            {
                return false;
            }

            for (var i = 0; i < 3; i++)
            {
                if (a[i] != b[i])
                {
                    return a[i] < b[i];
                }
            }

            return false;
        }

        private static int[]? Parse(string value)
        {
            var core = (value ?? "").Trim().Split('-')[0].Split('.');
            if (core.Length != 3)
            {
                return null;
            }

            var parts = new int[3];
            for (var i = 0; i < 3; i++)
            {
                if (!int.TryParse(core[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out parts[i]))
                {
                    return null;
                }
            }

            return parts;
        }
    }
}

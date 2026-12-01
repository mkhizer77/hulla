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
}

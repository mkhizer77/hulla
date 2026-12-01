using System;
using System.Threading;
using Hulla.Application.Services;
using UnityEngine;

namespace Hulla.Application.ViewModels
{
    /// <summary>
    /// The Quick Play search (GDD 7.2, 9.6): strict on table size for 10 s, then any size; the server's
    /// matchmaker intervals accept a group of three at the 20 s mark. A Ranked search (GDD 7.5) is
    /// four seats only and widens its rating band every 10 s up to the cap. A Quick Play search that finds
    /// nobody in 30 s opens a table with up to three bots instead (owner decision, 29 Oct; never Ranked).
    /// A Ranked search stops after 90 s and asks whether to keep searching. A search that lost its socket
    /// asks again once the socket is back, since the server drops a ticket with its socket.
    /// Time comes in through
    /// <see cref="Tick"/>, so the schedule is testable without a clock.
    /// </summary>
    public sealed class QuickPlayViewModel : IDisposable
    {
        public const float WidenAtSeconds = 10f;
        public const float WideAtSeconds = 15f;
        public const float StartAtSeconds = 20f;
        public const float BotsAtSeconds = 30f;

        /// <summary>A Ranked search has no bots to fall back on: after this long it stops and asks.</summary>
        public const float RankedTimeoutSeconds = 90f;

        /// <summary>Rung waits half as long before bots take the other seats (Rung design 6.5).</summary>
        public const float RungBotsAtSeconds = 15f;

        /// <summary>The game being searched for: "thulla" or "rung".</summary>
        public string Game { get; private set; } = "thulla";

        private readonly IMatchmaker _matchmaker;
        private CancellationToken _cancellation;

        public QuickPlayViewModel(IMatchmaker matchmaker)
        {
            _matchmaker = matchmaker;
            _matchmaker.Matched += OnMatched;
        }

        public enum Stage
        {
            Idle,
            Strict,
            Widened,
            Starting,
            /// <summary>Nobody came: asking the server for a table with bots.</summary>
            Bots,
            Found,
            Failed,
            /// <summary>A Ranked search found nobody in time: the ticket is dropped, the player keeps searching or cancels.</summary>
            TimedOut,
        }

        public event Action? Changed;

        public event Action<TableTicket>? Found;

        public Stage Current { get; private set; } = Stage.Idle;

        public int Seats { get; private set; } = 4;

        public float Elapsed { get; private set; }

        public string? ErrorCode { get; private set; }

        /// <summary>The search is a Ranked one; <see cref="Band"/> is how far it looks either side of the rating.</summary>
        public bool Ranked { get; private set; }

        public int Band { get; private set; }

        private int _widenBy;
        private int _maxBand;

        public bool Searching => Current == Stage.Strict || Current == Stage.Widened || Current == Stage.Starting || Current == Stage.Bots;

        /// <summary>The search stopped without a table and waits for the player: Retry, Keep searching or Cancel.</summary>
        public bool Stopped => Current == Stage.Failed || Current == Stage.TimedOut;

        /// <summary>The table found is the one with bots (for the search's analytics outcome).</summary>
        public bool WithBots { get; private set; }

        /// <summary>The Rung rule set searched for ("rung", "courtPiece" or "hokm").</summary>
        public string RungPreset { get; private set; } = "rung";

        /// <summary>A Rung search: four seats only, then a table with bots after 15 s.</summary>
        public Awaitable StartRungAsync(CancellationToken cancellation) => StartRungAsync(RungPreset, cancellation);

        /// <summary>A Rung search for the rule set picked on Rung's page; the bots' table plays it too.</summary>
        public async Awaitable StartRungAsync(string preset, CancellationToken cancellation)
        {
            RungPreset = preset;
            Game = "rung";
            Ranked = false;
            WithBots = false;
            Seats = 4;
            Elapsed = 0f;
            ErrorCode = null;
            _cancellation = cancellation;
            Current = Stage.Strict;
            Changed?.Invoke();
            var started = await _matchmaker.SearchRungAsync(preset, cancellation);
            if (!started.IsOk && Current == Stage.Strict)
            {
                Fail(started.Error.Code);
            }
        }

        public async Awaitable StartAsync(int seats, CancellationToken cancellation)
        {
            Game = "thulla";
            Ranked = false;
            WithBots = false;
            Seats = Math.Clamp(seats, 3, 6);
            Elapsed = 0f;
            ErrorCode = null;
            _cancellation = cancellation;
            Current = Stage.Strict;
            Changed?.Invoke();
            var started = await _matchmaker.SearchAsync(Seats, false, cancellation);
            if (!started.IsOk && Current == Stage.Strict)
            {
                Fail(started.Error.Code);
            }
        }

        public async Awaitable StartRankedAsync(int band, int widenBy, int maxBand, CancellationToken cancellation)
        {
            Game = "thulla";
            Ranked = true;
            Seats = 4;
            Band = band;
            _widenBy = Math.Max(0, widenBy);
            _maxBand = Math.Max(band, maxBand);
            Elapsed = 0f;
            ErrorCode = null;
            _cancellation = cancellation;
            Current = Stage.Strict;
            Changed?.Invoke();
            var started = await _matchmaker.SearchRankedAsync(Band, cancellation);
            if (!started.IsOk && Current == Stage.Strict)
            {
                Fail(started.Error.Code);
            }
        }

        public void Tick(float deltaSeconds)
        {
            if (!Searching)
            {
                return;
            }

            var before = Elapsed;
            Elapsed += deltaSeconds;
            if (Ranked)
            {
                if (Elapsed >= RankedTimeoutSeconds)
                {
                    TimeOut();
                    return;
                }

                // Every 10 s the band grows until it reaches the cap; no smaller tables in Ranked.
                var steps = (int)(Elapsed / WidenAtSeconds) - (int)(before / WidenAtSeconds);
                if (steps > 0 && Band < _maxBand)
                {
                    Band = Math.Min(_maxBand, Band + steps * _widenBy);
                    Current = Stage.Widened;
                    WidenRanked();
                }

                Changed?.Invoke();
                return;
            }

            if (Game == "rung")
            {
                // Four or nothing: no smaller table to widen to, so bots come sooner.
                if (before < RungBotsAtSeconds && Elapsed >= RungBotsAtSeconds)
                {
                    FillWithBots();
                }

                Changed?.Invoke();
                return;
            }

            if (before < WidenAtSeconds && Elapsed >= WidenAtSeconds)
            {
                Current = Stage.Widened;
                Widen();
            }

            if (before < StartAtSeconds && Elapsed >= StartAtSeconds)
            {
                Current = Stage.Starting;
            }

            if (before < BotsAtSeconds && Elapsed >= BotsAtSeconds)
            {
                FillWithBots();
            }

            Changed?.Invoke();
        }

        /// <summary>The same search again, from a failed or timed-out one; Ranked keeps the band it had widened to.</summary>
        public Awaitable RetryAsync(CancellationToken cancellation) =>
            Ranked ? StartRankedAsync(Band, _widenBy, _maxBand, cancellation)
            : Game == "rung" ? StartRungAsync(cancellation)
            : StartAsync(Seats, cancellation);

        /// <summary>
        /// The socket came back during a search: the server dropped the ticket with the old socket, so the
        /// search asks again as it stands. The bot table is a call, not a ticket, and fails by itself.
        /// </summary>
        public async Awaitable ResumeAsync(CancellationToken cancellation)
        {
            if (!Searching || Current == Stage.Bots)
            {
                return;
            }

            var again = Ranked ? await _matchmaker.SearchRankedAsync(Band, cancellation)
                : Game == "rung" ? await _matchmaker.SearchRungAsync(RungPreset, cancellation)
                : await _matchmaker.SearchAsync(Seats, Current != Stage.Strict, cancellation);
            if (!again.IsOk && Searching)
            {
                Fail(again.Error.Code);
            }
        }

        /// <summary>The socket dropped and did not come back: the search has no ticket, so it says so.</summary>
        public void ConnectionLost(string code)
        {
            if (Searching)
            {
                Fail(code);
            }
        }

        public async Awaitable CancelAsync()
        {
            if (Stopped)
            {
                Current = Stage.Idle;
                Changed?.Invoke();
                return;
            }

            if (!Searching)
            {
                return;
            }

            Current = Stage.Idle;
            Changed?.Invoke();
            await _matchmaker.CancelAsync();
        }

        public void Dispose() => _matchmaker.Matched -= OnMatched;

        private async void Widen()
        {
            var widened = await _matchmaker.SearchAsync(Seats, true, _cancellation);
            if (!widened.IsOk && Searching)
            {
                Fail(widened.Error.Code);
            }
        }

        private async void WidenRanked()
        {
            var widened = await _matchmaker.SearchRankedAsync(Band, _cancellation);
            if (!widened.IsOk && Searching)
            {
                Fail(widened.Error.Code);
            }
        }

        private async void TimeOut()
        {
            Current = Stage.TimedOut;
            Changed?.Invoke();
            await _matchmaker.CancelAsync();
        }

        private void Fail(string code)
        {
            ErrorCode = code;
            Current = Stage.Failed;
            Changed?.Invoke();
        }

        /// <summary>Drops the matchmaker ticket and asks for a table with bots; a cancel in between wins.</summary>
        private async void FillWithBots()
        {
            Current = Stage.Bots;
            Changed?.Invoke();
            await _matchmaker.CancelAsync();
            var table = Game == "rung"
                ? await _matchmaker.BotTableAsync(Seats, Game, RungPreset, _cancellation)
                : await _matchmaker.BotTableAsync(Seats, Game, _cancellation);
            if (Current != Stage.Bots)
            {
                return;
            }

            if (!table.IsOk)
            {
                Fail(table.Error.Code);
                return;
            }

            WithBots = true;
            Current = Stage.Found;
            Changed?.Invoke();
            Found?.Invoke(table.Value);
        }

        private void OnMatched(TableTicket ticket)
        {
            if (!Searching || Current == Stage.Bots)
            {
                return;
            }

            Current = Stage.Found;
            Changed?.Invoke();
            Found?.Invoke(ticket);
        }
    }
}

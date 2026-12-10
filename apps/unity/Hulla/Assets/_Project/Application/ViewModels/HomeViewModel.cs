using System;
using System.Threading;
using Hulla.Application.Services;
using Hulla.Domain;
using UnityEngine;

namespace Hulla.Application.ViewModels
{
    /// <summary>The first screen: sign in with a name, then create a private table or join one by code.</summary>
    public sealed class HomeViewModel
    {
        private readonly ISessionService _session;
        private readonly ITableGateway _tables;

        public HomeViewModel(ISessionService session, ITableGateway tables)
        {
            _session = session;
            _tables = tables;
        }

        public event Action? Changed;

        /// <summary>A new session was opened: the first sign-in of a launch, or again under a new name.</summary>
        public event Action? SignedIn;

        public bool Busy { get; private set; }

        public string? ErrorCode { get; private set; }

        public string LastName { get; set; } = "";

        /// <summary>Shows a refusal that happened after Home handed over (a join the table refused).</summary>
        public void ShowError(string code)
        {
            ErrorCode = code;
            Changed?.Invoke();
        }

        /// <summary>The refusal was shown somewhere else (a pill over another screen): Home forgets it.</summary>
        public void ClearError()
        {
            if (ErrorCode == null)
            {
                return;
            }

            ErrorCode = null;
            Changed?.Invoke();
        }

        public Awaitable<Result<TableTicket>> CreateAsync(string name, CancellationToken cancellation) =>
            RunAsync(name, null, cancellation);

        /// <summary>A Thulla room with the seat count picked on the game's page (UI audit, 9 Dec).</summary>
        public Awaitable<Result<TableTicket>> CreateAsync(string name, int? seats, CancellationToken cancellation) =>
            RunAsync(name, null, cancellation, "thulla", seats);

        /// <summary>A private room for the chosen game ("thulla" or "rung").</summary>
        public Awaitable<Result<TableTicket>> CreateAsync(string name, string gameId, CancellationToken cancellation) =>
            RunAsync(name, null, cancellation, gameId);

        public Awaitable<Result<TableTicket>> JoinAsync(string name, string code, CancellationToken cancellation) =>
            RunAsync(name, code, cancellation);

        /// <summary>Signs in (again only when the name changed) without creating or joining a table.</summary>
        private bool _signingIn;

        public async Awaitable<Result<PlayerSession>> SignInAsync(string name, CancellationToken cancellation)
        {
            // A first launch signs in quietly behind the welcome questions; a Play tapped meanwhile waits
            // for that sign-in instead of starting a second one.
            while (_signingIn)
            {
                await Awaitable.NextFrameAsync(cancellation);
            }

            if (_session.Current != null && name == LastName)
            {
                // A socket dropped in the background is reopened before matchmaking needs it.
                if (!_session.IsConnected)
                {
                    var reconnected = await _session.ReconnectAsync(cancellation);
                    if (!reconnected.IsOk)
                    {
                        ErrorCode = reconnected.Error.Code;
                        Changed?.Invoke();
                        return Result<PlayerSession>.Fail(reconnected.Error);
                    }
                }

                return Result<PlayerSession>.Ok(_session.Current);
            }

            Result<PlayerSession> signedIn;
            _signingIn = true;
            try
            {
                signedIn = await _session.SignInAsync(name, cancellation);
            }
            finally
            {
                _signingIn = false;
            }

            if (signedIn.IsOk)
            {
                LastName = name;
                SignedIn?.Invoke();
            }
            else
            {
                ErrorCode = signedIn.Error.Code;
                Changed?.Invoke();
            }

            return signedIn;
        }

        /// <summary>The table this player still holds a seat at, for Rejoin (GDD 9.8); null when signed out or seatless.</summary>
        public async Awaitable<TableTicket?> FindMineAsync(CancellationToken cancellation)
        {
            if (_session.Current == null)
            {
                return null;
            }

            var mine = await _tables.FindMineAsync(cancellation);
            return mine.IsOk ? mine.Value : null;
        }

        private async Awaitable<Result<TableTicket>> RunAsync(string name, string? code, CancellationToken cancellation, string gameId = "thulla", int? seats = null)
        {
            if (Busy)
            {
                return Result<TableTicket>.Fail("home.busy");
            }

            Busy = true;
            ErrorCode = null;
            Changed?.Invoke();
            try
            {
                if (_session.Current == null || name != LastName)
                {
                    var signedIn = await _session.SignInAsync(name, cancellation);
                    if (!signedIn.IsOk)
                    {
                        return Fail(signedIn.Error);
                    }

                    LastName = name;
                    SignedIn?.Invoke();
                }

                var ticket = code == null
                    ? await _tables.CreateTableAsync(gameId, seats, cancellation)
                    : await _tables.JoinByCodeAsync(code, cancellation);
                return ticket.IsOk ? ticket : Fail(ticket.Error);
            }
            finally
            {
                Busy = false;
                Changed?.Invoke();
            }
        }

        private Result<TableTicket> Fail(RuleErrorCode error)
        {
            ErrorCode = error.Code;
            return Result<TableTicket>.Fail(error);
        }
    }
}

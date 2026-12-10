using System;
using System.Threading;
using Hulla.Domain;
using UnityEngine;

namespace Hulla.Application.Services
{
    /// <summary>
    /// The table RPCs and the match socket. Messages arrive on the main thread, already decoded into
    /// generated DTOs; the gateway never interprets them.
    /// </summary>
    public interface ITableGateway
    {
        event Action<ServerMessage>? MessageReceived;

        event Action? Disconnected;

        Awaitable<Result<TableTicket>> CreateTableAsync(CancellationToken cancellation);

        /// <summary>A private room that plays the named game ("thulla" or "rung") from the start.</summary>
        Awaitable<Result<TableTicket>> CreateTableAsync(string gameId, CancellationToken cancellation) => CreateTableAsync(cancellation);

        /// <summary>A private room with the seat count picked on the game's page (null: the game's most).</summary>
        Awaitable<Result<TableTicket>> CreateTableAsync(string gameId, int? seats, CancellationToken cancellation) => CreateTableAsync(gameId, cancellation);

        Awaitable<Result<TableTicket>> JoinByCodeAsync(string code, CancellationToken cancellation);

        /// <summary>The table the player still holds a seat at (table_mine), connected or not; null when none.</summary>
        Awaitable<Result<TableTicket?>> FindMineAsync(CancellationToken cancellation);

        Awaitable<Result<bool>> EnterAsync(TableTicket ticket, CancellationToken cancellation);

        void Send(string type, object payload);

        Awaitable LeaveAsync();
    }
}

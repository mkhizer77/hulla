#if DEVELOPMENT_BUILD && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using Hulla.Application.Services;
using Hulla.Application.Table;
using Hulla.Infrastructure.Nakama;
using Hulla.Infrastructure.Voice;
using UnityEngine;

namespace Hulla.Composition
{
    /// <summary>
    /// Development builds only: replays the voice crash of OQ-073 on a phone. Started by launching the app
    /// with HULLA_VOICE_PROBE=host[:port] in its environment (xcrun devicectl ... --environment-variables).
    /// Two players sign in, take seats and join voice with their mics published; the first one talks and
    /// leaves the table without hanging up, so the server ends its voice session with the mic on. The log
    /// says "voice probe: survived" when the app lives through it.
    /// </summary>
    internal static class DevVoiceProbe
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Start()
        {
            var target = Environment.GetEnvironmentVariable("HULLA_VOICE_PROBE");
            if (!string.IsNullOrEmpty(target))
            {
                _ = RunAsync(target!);
            }
        }

        private static async Awaitable RunAsync(string target)
        {
            var parts = target.Split(':');
            var host = parts[0];
            var port = parts.Length > 1 && int.TryParse(parts[1], out var p) ? p : 7350;
            Debug.Log("voice probe: start against " + host + ":" + port);
            try
            {
                await Awaitable.WaitForSecondsAsync(3f);
                var stamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
                var gateways = new List<NakamaTableGateway>();
                var tokens = new List<NakamaVoiceTokens>();
                var accounts = new List<string>();
                foreach (var name in new[] { "probea", "probeb" })
                {
                    var connection = NakamaConnection.Create("http", host, port, "local-only-server-key");
                    var session = new NakamaSessionService(connection, "hulla-probe-" + name + "-" + stamp);
                    var signedIn = await session.SignInAsync(name, default);
                    if (!signedIn.IsOk)
                    {
                        Debug.Log("voice probe: sign-in failed " + signedIn.Error);
                        return;
                    }

                    gateways.Add(new NakamaTableGateway(connection));
                    tokens.Add(new NakamaVoiceTokens(connection));
                    accounts.Add(session.Current!.UserId);
                }

                var created = await gateways[0].CreateTableAsync(default);
                var joined = await gateways[1].JoinByCodeAsync(created.Value.Code, default);
                var tickets = new List<TableTicket> { created.Value, joined.Value };
                for (var i = 0; i < 2; i++)
                {
                    _ = new TableClient(gateways[i], tickets[i], accounts[i], DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                    await gateways[i].EnterAsync(tickets[i], default);
                }

                await Awaitable.WaitForSecondsAsync(2f);
                var voices = new List<LiveKitVoiceService>();
                for (var i = 0; i < 2; i++)
                {
                    var ticket = await tokens[i].TokenAsync(created.Value.MatchId, default);
                    var voice = new LiveKitVoiceService();
                    voices.Add(voice);
                    var inRoom = await voice.JoinAsync(ticket.Value, true, default);
                    Debug.Log("voice probe: player " + i + " in the room " + inRoom.IsOk);
                }

                voices[0].SetTransmit(true);
                await Awaitable.WaitForSecondsAsync(2f);
                var dropped = false;
                voices[0].Dropped += () => dropped = true;
                var network = Environment.GetEnvironmentVariable("HULLA_VOICE_PROBE_MODE") == "network";
                if (network)
                {
                    // The Mac stops the voice server now: the phone sees the signal go, then the session end.
                    Debug.Log("voice probe: cut the voice server now");
                }
                else
                {
                    Debug.Log("voice probe: leaving the table with the mic on");
                    await gateways[0].LeaveAsync();
                }

                var deadline = Time.realtimeSinceStartup + (network ? 120f : 25f);
                while (!dropped && Time.realtimeSinceStartup < deadline)
                {
                    await Awaitable.NextFrameAsync();
                }

                Debug.Log("voice probe: server ended the session " + dropped);
                await Awaitable.WaitForSecondsAsync(5f);
                Debug.Log("voice probe: survived");
            }
            catch (Exception error)
            {
                Debug.Log("voice probe: error " + error.Message);
            }
        }
    }
}
#endif

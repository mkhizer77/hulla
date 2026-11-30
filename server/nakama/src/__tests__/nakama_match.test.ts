import { OPCODES } from "@hulla/protocol/generated";
import { describe, expect, it, vi } from "vitest";

import {
  labelFor,
  ROUND_LOG_COLLECTION,
  onlyGame,
  tableMatchHandler,
  turnSecondsFrom,
} from "../match/nakama_match";

import { fakeDispatcher, fakeMatchNk, matchMessage, nkPresence } from "./fake-match";
import { fakeLogger } from "./fake-nk";
import { toyHost, toyModule, type ToyState } from "./toy-game";

import type { AnyGameHost } from "../match/types";

const ctx = {} as nkruntime.Context;

function booted() {
  const handler = tableMatchHandler(onlyGame(toyHost()), { config: { autoPlayDelayMs: 0 } });
  const { nk, writes } = fakeMatchNk();
  const logger = fakeLogger();
  const d = fakeDispatcher();
  const init = handler.matchInit(ctx, logger, nk, {
    code: "ABCDEF",
    gameId: "thulla",
    mode: "public",
  });
  let state = init.state;
  // Nakama exports the state to Go after every callback and rebuilds it as plain data, so
  // the state must survive a JSON round trip: no Maps, no class instances, no functions.
  const rebuilt = <T>(value: T): T => JSON.parse(JSON.stringify(value)) as T;
  const presences = [0, 1, 2].map(nkPresence);
  for (const p of presences) {
    const attempt = handler.matchJoinAttempt(ctx, logger, nk, d.dispatcher, 1, state, p, {});
    expect(attempt?.accept).toBe(true);
    state = rebuilt(attempt?.state ?? state);
  }
  state = rebuilt(
    handler.matchJoin(ctx, logger, nk, d.dispatcher, 1, state, presences)?.state ?? state,
  );
  const envelope = (type: string, payload: object) => ({
    v: 1,
    type,
    tableId: state.tableId,
    seq: 1,
    ts: 0,
    payload,
  });
  const loop = (messages: nkruntime.MatchMessage[]) => {
    const result = handler.matchLoop(ctx, logger, nk, d.dispatcher, 2, state, messages);
    if (result !== null) state = rebuilt(result.state);
    return result;
  };
  return {
    handler,
    nk,
    writes,
    logger,
    d,
    init,
    presences,
    envelope,
    loop,
    get state() {
      return state;
    },
  };
}

describe("the Nakama binding", () => {
  it("removes a player who leaves the table from its LiveKit room, and logs a refusal (ADR-0024)", () => {
    const b = booted();
    const [p0, p1, p2] = b.presences;
    if (p0 === undefined || p1 === undefined || p2 === undefined) throw new Error("presences");
    const requests: { url: string; body: string }[] = [];
    let code = 200;
    Object.assign(b.nk, {
      httpRequest: (url: string, _method: string, _headers: unknown, body: string) => {
        requests.push({ url, body });
        return { code, body: "{}", headers: {} };
      },
    });
    const voiceCtx = {
      matchId: "m-1",
      env: {
        LIVEKIT_URL: "ws://127.0.0.1:7880",
        LIVEKIT_API_URL: "http://livekit:7880",
        LIVEKIT_API_KEY: "hulla-local",
        LIVEKIT_API_SECRET: "local-only-livekit-secret-0123456789",
      },
    } as unknown as nkruntime.Context;
    let clock = Date.now();
    const now = vi.spyOn(Date, "now").mockImplementation(() => clock);
    const later = (tick: number, context: nkruntime.Context): void => {
      clock += 5_000;
      b.handler.matchLoop(context, b.logger, b.nk, b.d.dispatcher, tick, b.state, []);
    };
    const leave = matchMessage(p2, OPCODES.leave_table.opcode, b.envelope("leave_table", {}));
    b.handler.matchLoop(voiceCtx, b.logger, b.nk, b.d.dispatcher, 2, b.state, [leave]);
    // The phone hangs up first; the server follows a few seconds later (OQ-073).
    expect(requests).toEqual([]);
    later(3, voiceCtx);
    expect(requests).toEqual([
      {
        url: "http://livekit:7880/twirp/livekit.RoomService/RemoveParticipant",
        body: JSON.stringify({ room: "m-1", identity: p2.userId }),
      },
    ]);
    code = 500;
    b.handler.matchLeave(voiceCtx, b.logger, b.nk, b.d.dispatcher, 4, b.state, [p1]);
    later(5, voiceCtx);
    expect(requests).toHaveLength(2);
    // Without LiveKit settings nothing is called.
    b.handler.matchLeave(ctx, b.logger, b.nk, b.d.dispatcher, 6, b.state, [p0]);
    later(7, ctx);
    expect(requests).toHaveLength(2);
    now.mockRestore();
  });

  it("creates the table with the tick rate and a queryable label", () => {
    const b = booted();
    expect(b.init.tickRate).toBe(5);
    expect(JSON.parse(b.init.label)).toEqual({
      code: "ABCDEF",
      gameId: "thulla",
      mode: "public",
      preset: b.state.rules.preset ?? null,
      status: "open",
      seated: 0,
      open: 4,
      watching: 0,
      watchable: true,
    });
    expect(JSON.parse(labelFor(b.state))).toMatchObject({ seated: 3, open: 1 });
    expect(b.d.labels.at(-1)).toBe(labelFor(b.state));
  });

  it("names a watcher's seated friend from Nakama's friend list, and the host removes them (OQ-050)", () => {
    const b = booted();
    const [p0] = b.presences;
    if (p0 === undefined) throw new Error("presences");
    Object.assign(b.nk, {
      friendsList: (userId: string) => ({
        friends: userId === "u9" ? [{ user: { userId: "u1" }, state: 0 }] : [],
      }),
    });
    const rebuilt = <T>(value: T): T => JSON.parse(JSON.stringify(value)) as T;
    const meta = { asSpectator: "true" };
    const p9 = nkPresence(9);
    const stranger = nkPresence(8);
    expect(
      b.handler.matchJoinAttempt(ctx, b.logger, b.nk, b.d.dispatcher, 2, b.state, stranger, meta)
        ?.accept,
    ).toBe(false);
    const attempt = b.handler.matchJoinAttempt(
      ctx,
      b.logger,
      b.nk,
      b.d.dispatcher,
      2,
      b.state,
      p9,
      meta,
    );
    expect(attempt?.accept).toBe(true);
    let state = rebuilt(attempt?.state ?? b.state);
    state = rebuilt(
      b.handler.matchJoin(ctx, b.logger, b.nk, b.d.dispatcher, 2, state, [p9])?.state ?? state,
    );
    const watching = b.d.broadcasts.filter((x) => x.envelope.type === "table_state").at(-1);
    expect(watching?.envelope.payload).toMatchObject({
      spectators: [{ userId: "u9", friendOfSeat: 1 }],
    });
    const remove = matchMessage(
      p0,
      OPCODES.remove_spectator.opcode,
      b.envelope("remove_spectator", { userId: "u9" }),
    );
    state = rebuilt(
      b.handler.matchLoop(ctx, b.logger, b.nk, b.d.dispatcher, 3, state, [remove])?.state ?? state,
    );
    expect(b.d.kicks.at(-1)).toEqual(["s9"]);
    expect(
      b.d.broadcasts.find(
        (x) => x.to === null && (x.envelope.payload as { status?: string }).status === "removed",
      )?.opcode,
    ).toBe(OPCODES.presence.opcode);
    expect(
      b.handler.matchJoinAttempt(ctx, b.logger, b.nk, b.d.dispatcher, 4, state, p9, meta),
    ).toMatchObject({ accept: false });
  });

  it("sends table_state to the joiner only and presence to everyone, using the registered opcodes", () => {
    const b = booted();
    const first = b.d.broadcasts.slice(0, 2);
    expect(first[0]).toMatchObject({ opcode: OPCODES.table_state.opcode, to: ["s0"] });
    expect(first[1]).toMatchObject({ opcode: OPCODES.presence.opcode, to: null });
  });

  it("decodes string and binary message data, routes by opcode and answers the sender only", () => {
    const b = booted();
    b.d.broadcasts.length = 0;
    const [p0, p1] = b.presences;
    if (p0 === undefined || p1 === undefined) throw new Error("presences");
    b.loop([
      matchMessage(p0, OPCODES.ping.opcode, b.envelope("ping", { sentTs: 5 })),
      matchMessage(p1, OPCODES.ping.opcode, b.envelope("ping", { sentTs: 6 }), true),
      matchMessage(p1, OPCODES.ready.opcode, b.envelope("ping", { sentTs: 7 })),
    ]);
    expect(b.d.broadcasts.map((x) => [x.opcode, x.to])).toEqual([
      [OPCODES.pong.opcode, ["s0"]],
      [OPCODES.pong.opcode, ["s1"]],
      [OPCODES.error.opcode, ["s1"]],
    ]);
    expect(b.d.broadcasts[2]?.envelope.payload).toMatchObject({ detail: { reason: "opcode" } });
  });

  it("runs the lobby and a round through the loop, kicks on leave_table and writes the round record", () => {
    const b = booted();
    const [p0, p1, p2] = b.presences;
    if (p0 === undefined || p1 === undefined || p2 === undefined) throw new Error("presences");
    b.loop(
      [p0, p1, p2].map((p) =>
        matchMessage(p, OPCODES.ready.opcode, b.envelope("ready", { ready: true })),
      ),
    );
    b.loop([matchMessage(p0, OPCODES.start_round.opcode, b.envelope("start_round", {}))]);
    expect(b.state.phase).toBe("inRound");
    expect(b.d.labels.at(-1)).toContain('"status":"inRound"');
    b.loop([matchMessage(p2, OPCODES.leave_table.opcode, b.envelope("leave_table", {}))]);
    expect(b.d.kicks).toEqual([["s2"]]);
    expect(
      b.handler.matchLeave(ctx, b.logger, b.nk, b.d.dispatcher, 3, b.state, [p2])?.state.seats[2]
        ?.left,
    ).toBe(true);
    const roundId = b.state.round?.roundId ?? "";
    let seq = 1;
    for (let guard = 0; guard < 40 && b.state.phase === "inRound"; guard += 1) {
      const toy = b.state.round?.state as ToyState | undefined;
      const opening = toy?.phase === "opening";
      const messages = [p0, p1]
        .filter((_p, i) => opening || toy?.turnSeat === i)
        .map((p) =>
          matchMessage(
            p,
            OPCODES.play_card.opcode,
            b.envelope("play_card", { roundId, clientSeq: seq, card: opening ? 1 : 2 }),
          ),
        );
      seq += 1;
      b.loop(messages);
    }
    expect(b.state.phase).toBe("roundEnded");
    expect(b.writes[0]).toMatchObject({
      collection: ROUND_LOG_COLLECTION,
      key: `${b.state.tableId}:${roundId}`,
      permissionRead: 0,
    });
  });

  it("ends the match when the table closes and answers inspect signals", () => {
    const b = booted();
    const inspect = b.handler.matchSignal(
      ctx,
      b.logger,
      b.nk,
      b.d.dispatcher,
      4,
      b.state,
      JSON.stringify({ kind: "inspect" }),
    );
    expect(JSON.parse(inspect?.data ?? "{}")).toMatchObject({
      ok: true,
      phase: "lobby",
      seated: 3,
    });
    const mine = b.handler.matchSignal(
      ctx,
      b.logger,
      b.nk,
      b.d.dispatcher,
      4,
      b.state,
      JSON.stringify({ kind: "has_user", userId: "u1" }),
    );
    expect(JSON.parse(mine?.data ?? "{}")).toMatchObject({
      ok: true,
      present: true,
      seated: true,
      code: "ABCDEF",
      mode: "public",
      status: "open",
    });
    const stranger = b.handler.matchSignal(
      ctx,
      b.logger,
      b.nk,
      b.d.dispatcher,
      4,
      b.state,
      JSON.stringify({ kind: "has_user", userId: "u9" }),
    );
    expect(JSON.parse(stranger?.data ?? "{}")).toMatchObject({ present: false, seated: false });
    const garbage = b.handler.matchSignal(ctx, b.logger, b.nk, b.d.dispatcher, 4, b.state, "{");
    expect(JSON.parse(garbage?.data ?? "{}")).toEqual({ ok: false });
    b.handler.matchSignal(
      ctx,
      b.logger,
      b.nk,
      b.d.dispatcher,
      4,
      b.state,
      JSON.stringify({ kind: "close" }),
    );
    expect(b.state.phase).toBe("closing");
    expect(b.d.broadcasts.at(-1)).toMatchObject({ opcode: OPCODES.table_closed.opcode, to: null });
    expect(b.loop([])).toBeNull();
  });

  it("drops a message that makes the core throw and keeps the table alive", () => {
    const b = booted();
    const [p0] = b.presences;
    if (p0 === undefined) throw new Error("presences");
    const result = b.loop([
      { ...matchMessage(p0, OPCODES.ping.opcode, {}), data: 42 as unknown as ArrayBuffer },
    ]);
    expect(result).not.toBeNull();
    const terminated = b.handler.matchTerminate(ctx, b.logger, b.nk, b.d.dispatcher, 5, b.state, 0);
    expect(terminated?.state.closeReason).toBe("server");
  });
});

describe("turnSecondsFrom", () => {
  it("replaces the default turn timer for every mode when set (R43)", () => {
    expect(turnSecondsFrom({ HULLA_TURN_SECONDS: "40" })).toEqual({
      defaultTurnSeconds: { private: 40, public: 40, ranked: 40 },
    });
  });

  it("keeps the defaults when empty, missing or out of range", () => {
    for (const value of ["", "abc", "4", "121", "12.5"]) {
      expect(turnSecondsFrom({ HULLA_TURN_SECONDS: value })).toEqual({});
    }
    expect(turnSecondsFrom({})).toEqual({});
  });
  it("switches the room's game inside one loop and carries on under the new game", () => {
    const three = { ...toyHost(), module: { ...toyModule, id: "rung", seats: { min: 3, max: 3 } } };
    const games: Record<string, AnyGameHost> = {
      thulla: toyHost(),
      rung: three as unknown as AnyGameHost,
    };
    const handler = tableMatchHandler((gameId) => games[gameId] ?? null);
    const { nk } = fakeMatchNk();
    const logger = fakeLogger();
    const d = fakeDispatcher();
    let state = handler.matchInit(ctx, logger, nk, {
      code: "ABCDEF",
      gameId: "thulla",
      mode: "private",
    }).state;
    const presences = [0, 1, 2].map(nkPresence);
    for (const p of presences) {
      state =
        handler.matchJoinAttempt(ctx, logger, nk, d.dispatcher, 1, state, p, {})?.state ?? state;
    }
    state = handler.matchJoin(ctx, logger, nk, d.dispatcher, 1, state, presences)?.state ?? state;
    const [p0, p1] = presences;
    if (p0 === undefined || p1 === undefined) throw new Error("presences");
    const message = (p: nkruntime.Presence, type: keyof typeof OPCODES, payload: object) =>
      matchMessage(p, OPCODES[type].opcode, {
        v: 1,
        type,
        tableId: state.tableId,
        seq: 1,
        ts: 0,
        payload,
      });
    const result = handler.matchLoop(ctx, logger, nk, d.dispatcher, 2, state, [
      message(p0, "change_game", { gameId: "rung" }),
      message(p1, "ready", { ready: true }),
    ]);
    const after = JSON.parse(JSON.stringify(result?.state)) as typeof state;
    expect(after.gameId).toBe("rung");
    expect(after.seats).toHaveLength(3);
    expect(after.seats[1]?.ready).toBe(true);
    expect(JSON.parse(labelFor(after))).toMatchObject({ gameId: "rung" });
    expect(d.labels.at(-1)).toBe(labelFor(after));
    expect(() =>
      handler.matchInit(ctx, logger, nk, { code: "ABCDEF", gameId: "ludo", mode: "private" }),
    ).toThrow("no game registered as ludo");
  });
});

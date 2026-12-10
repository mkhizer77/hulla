import {
  ErrorCodes,
  ruleError,
  sha256,
  stateFromSeed,
  utf8Encode,
  Xoshiro128StarStar,
} from "@hulla/shared-ts";

import { botRng, botThinkMs, renumberBots } from "./bots";
import { maybeSnapshot, type Emitter } from "./log";
import { seriesForPlayers } from "./series";
import { activeSeats, emptySeries } from "./view";

import type {
  Deadline,
  EncodeContext,
  GameHost,
  HandAnswerReason,
  HandAsk,
  Persistence,
  RoundRecord,
  RoundRuntime,
  TableConfig,
  TableState,
} from "./types";
import type { RoundResult } from "@hulla/rules-engine";
import type { Result, RuleError, SeatIndex } from "@hulla/shared-ts";

export interface RoundDeps<S, M, V, E, R> {
  readonly host: GameHost<S, M, V, E, R>;
  readonly config: TableConfig;
  readonly persist: Persistence;
}

/** Seconds a connected seat has per turn, or null when the timer is off (R43; off only in private). */
export function turnSeconds<S, M>(state: TableState<S, M>, config: TableConfig): number | null {
  const chosen = state.rules.settings?.turnTimerSeconds;
  if (chosen === undefined) return config.defaultTurnSeconds[state.mode];
  if (chosen === null)
    return state.mode === "private" ? null : config.defaultTurnSeconds[state.mode];
  return chosen;
}

/**
 * Seconds for the phase the round is in: the turn seconds, or the game's own clock for that phase
 * (Rung RG41). Null when the timer is off.
 */
export function phaseSeconds<S, M, V, E, R>(
  host: GameHost<S, M, V, E, R>,
  state: TableState<S, M>,
  config: TableConfig,
  phase: string,
): number | null {
  const seconds = turnSeconds(state, config);
  if (seconds === null) return null;
  return host.phaseSeconds?.(phase, seconds) ?? seconds;
}

/** A 256-bit round seed from four runtime UUIDs (ARCHITECTURE 8.7). */
export function roundSeed(uuids: readonly string[]): Uint8Array {
  return sha256(utf8Encode(uuids.join("")));
}

/**
 * Compact the active seats into engine order 0..n-1 (GDD R3, R4): the lobby may have gaps after
 * players left. Returns the new seat list order as old indices.
 */
export function compactSeats<S, M>(state: TableState<S, M>): SeatIndex[] {
  const order = activeSeats(state.seats);
  const kept = order.map((index) => state.seats[index]).filter((s) => s !== undefined);
  const empty = state.seats.length - kept.length;
  state.seats = [
    ...kept,
    ...Array.from({ length: empty }, () => ({
      playerId: null,
      displayName: null,
      sessionId: null,
      ready: false,
      connected: false,
      autoPlay: false,
      left: false,
      resumeToken: null,
      joinedTs: 0,
      disconnectedTs: null,
      absentMs: 0,
      awaySinceTs: null,
      timeouts: 0,
      rematch: null,
      quickChatTs: 0,
      emoteTs: 0,
      mic: false,
      party: null,
      cosmetics: null,
      emotePacks: null,
      bot: false,
      avatar: null,
    })),
  ];
  for (const presence of Object.values(state.presences)) {
    presence.seat = presence.seat === null ? null : order.indexOf(presence.seat);
    if (presence.seat === -1) presence.seat = null;
  }
  state.hostSeat = state.hostSeat === null ? null : order.indexOf(state.hostSeat);
  if (state.hostSeat === -1) state.hostSeat = kept.length > 0 ? 0 : null;
  renumberBots(state.seats);
  return order;
}

/** Deal a new round for the active seats; the caller checked who may start and when. */
export function startRound<S, M, V, E, R>(
  deps: RoundDeps<S, M, V, E, R>,
  state: TableState<S, M>,
  uuids: readonly string[],
  now: number,
): Result<RoundRuntime<S, M>, RuleError> {
  const rules = deps.host.resolveRules(state.rules, state.mode);
  if (!rules.ok) return rules;
  const active = activeSeats(state.seats);
  const seatCount = active.length;
  const players = active.map((seat) => state.seats[seat]?.playerId ?? null);
  const seed = roundSeed(uuids);
  // A new score for a new set of seats, and after a series a game called finished. Its first
  // dealer is the game's draw from the round seed (Rung RG4, RG38), else the host's seat.
  if (state.series?.points.length !== seatCount || state.series.finished) {
    state.series = emptySeries(
      seatCount,
      deps.host.firstDealer?.(seed, seatCount) ?? state.hostSeat ?? 0,
    );
  } else if (deps.host.module.seats.teams === undefined) {
    // A player's score is theirs: it follows them when seats changed since the last round. A
    // team's score stays with its seats, whoever sits in for a partner (Rung RGE11).
    state.series = seriesForPlayers(state.series, state.seriesPlayers ?? null, players);
  }
  state.seriesPlayers = players;
  const rng = Xoshiro128StarStar.fromState(stateFromSeed(seed));
  const created = deps.host.module.createRound(
    { rules: rules.value, seatCount, dealerSeat: state.series.nextDealerSeat, seed },
    rng,
  );
  if (!created.ok) return created;
  state.roundsStarted += 1;
  const round: RoundRuntime<S, M> = {
    roundId: `r_${String(state.roundsStarted)}`,
    index: state.roundsStarted,
    seedHex: Array.from(seed, (b) => b.toString(16).padStart(2, "0")).join(""),
    dealerSeat: state.series.nextDealerSeat,
    rngState: rng.state(),
    seatCount,
    state: created.value,
    phase: deps.host.module.currentPhase(created.value),
    moves: [],
    acks: {},
    snapshots: [],
    sinceSnapshot: 0,
    deadline: null,
    handAsk: null,
    askClosedAtMove: null,
    // Kept for a table with bots, and for a game whose bot may take over a seat part way through.
    botMemory:
      deps.host.module.bot !== undefined &&
      (deps.host.coverAbsent !== undefined || state.seats.some((s) => s.bot))
        ? deps.host.module.bot.start(created.value)
        : null,
    startedTs: now,
    result: null,
  };
  return { ok: true, value: round };
}

export interface MoveOutcome {
  readonly ok: boolean;
  readonly error: RuleError | null;
}

/** Seats that may act now: every seat with a legal move (one for a turn, several in a window). */
function actingSeats<S, M, V, E, R>(
  host: GameHost<S, M, V, E, R>,
  state: S,
  seatCount: number,
): SeatIndex[] {
  const seats: SeatIndex[] = [];
  for (let seat = 0; seat < seatCount; seat += 1) {
    if (host.module.legalMoves(state, seat).length > 0) seats.push(seat);
  }
  return seats;
}

/** Arm the next deadline from the phase policy and tell the acting seats (ARCHITECTURE 8.4 step 8). */
export function armDeadline<S, M, V, E, R>(
  deps: RoundDeps<S, M, V, E, R>,
  state: TableState<S, M>,
  emit: Emitter,
  now: number,
  delayMs: number,
): void {
  const round = state.round;
  if (round === null) return;
  if (round.result !== null) return;
  const seats = actingSeats(deps.host, round.state, round.seatCount);
  if (seats.length === 0) {
    round.deadline = null;
    return;
  }
  const phase = deps.host.module.phases.find((p) => p.id === round.phase);
  const kind =
    phase?.deadline.kind === "simultaneousWindow" ? "simultaneousWindow" : "perSeatTimer";
  const seconds = phaseSeconds(deps.host, state, deps.config, round.phase);
  const windowMs =
    seconds === null
      ? null
      : (kind === "simultaneousWindow" ? deps.config.openingSeconds : seconds) * 1000;
  const previous = round.deadline;
  const sameWindow =
    previous !== null && previous.kind === "simultaneousWindow" && kind === "simultaneousWindow";
  const notBeforeTs = sameWindow ? previous.notBeforeTs : now + delayMs;
  const deadline: Deadline = sameWindow
    ? { ...previous, seats }
    : {
        kind,
        seats,
        notBeforeTs,
        humanTs: windowMs === null ? null : notBeforeTs + windowMs,
        autoTs: notBeforeTs + deps.config.autoPlayDelayMs,
      };
  round.deadline = deadline;
  for (const seat of seats) {
    if (sameWindow && previous.seats.includes(seat)) continue;
    const slot = state.seats[seat];
    const deadlineTs = slot?.autoPlay === true ? deadline.autoTs : (deadline.humanTs ?? 0);
    emit.seat(
      seat,
      "turn_start",
      deps.host.turnStart(
        { roundId: round.roundId, state: round.state },
        seat,
        deadlineTs,
        kind === "simultaneousWindow",
      ),
    );
  }
}

function encodeAndLog<S, M, V, E, R>(
  deps: RoundDeps<S, M, V, E, R>,
  state: TableState<S, M>,
  emit: Emitter,
  ctx: EncodeContext<S>,
  events: readonly E[],
): { readonly ack: { type: string; payload: object } | null; readonly phaseChanged: boolean } {
  const round = state.round;
  if (round === null) return { ack: null, phaseChanged: false };
  const messages = deps.host.encodeEvents(ctx, events);
  let ack: { type: string; payload: object } | null = null;
  for (const message of messages) {
    if (message.seat === null) {
      emit.public(message.type, message.payload);
      ack ??= { type: message.type, payload: message.payload };
    } else {
      emit.seat(message.seat, message.type, message.payload);
    }
  }
  const phase = deps.host.module.currentPhase(round.state);
  const phaseChanged = phase !== round.phase;
  round.phase = phase;
  maybeSnapshot(state, (s) => deps.host.stateHash(s), deps.config.snapshotEvery, phaseChanged);
  return { ack, phaseChanged };
}

/** Publish the opening events of a freshly dealt round. */
export function announceRound<S, M, V, E, R>(
  deps: RoundDeps<S, M, V, E, R>,
  state: TableState<S, M>,
  emit: Emitter,
  now: number,
): void {
  const round = state.round;
  if (round === null) return;
  const events = deps.host.roundStartEvents(round.state);
  encodeAndLog(deps, state, emit, roundContext(round, null, null, null), events);
  maybeSnapshot(state, (s) => deps.host.stateHash(s), deps.config.snapshotEvery, true);
  armDeadline(deps, state, emit, now, deps.host.presentationDelayMs(events));
}

function roundContext<S, M>(
  round: RoundRuntime<S, M>,
  move: EncodeContext<S>["move"],
  result: RoundResult | null,
  series: EncodeContext<S>["series"],
): EncodeContext<S> {
  return {
    roundId: round.roundId,
    seedHex: round.seedHex,
    state: round.state,
    series,
    result,
    move,
  };
}

/**
 * Apply one move through the engine, log and broadcast its events, settle the round when it is
 * over and arm the next deadline. `clientSeq` is null for the auto-play policy.
 */
export function applyRoundMove<S, M, V, E, R>(
  deps: RoundDeps<S, M, V, E, R>,
  state: TableState<S, M>,
  emit: Emitter,
  seat: SeatIndex,
  move: M,
  clientSeq: number | null,
  now: number,
): MoveOutcome {
  const round = state.round;
  if (round === null) return { ok: false, error: ruleError(ErrorCodes.table.notInRound) };
  const rng = Xoshiro128StarStar.fromState(round.rngState);
  const applied = deps.host.module.applyMove(round.state, seat, move, rng);
  round.rngState = rng.state();
  if (!applied.ok) {
    if (clientSeq !== null) {
      const ack = {
        type: "move_rejected",
        payload: { roundId: round.roundId, clientSeq, error: applied.error },
      };
      round.acks[`${String(seat)}:${String(clientSeq)}`] = ack;
      emit.seat(seat, ack.type, ack.payload);
    }
    return { ok: false, error: applied.error };
  }
  if (round.handAsk !== null) {
    // Any move applied while a request waits closes its window (R35, E11); the take itself was
    // cleared by the accept path before it got here.
    resolveHandAsk(state, emit, false, "lead");
  }
  round.state = applied.state;
  const bot = deps.host.module.bot;
  if (bot !== undefined && round.botMemory !== undefined && round.botMemory !== null) {
    round.botMemory = bot.observe(round.botMemory, applied.events);
  }
  round.moves.push({ seat, move, auto: clientSeq === null, clientSeq, seq: state.seq + 1 });
  const over = deps.host.module.isRoundOver(round.state);
  let result: RoundResult | null = null;
  if (over) {
    result = deps.host.module.results(round.state);
    round.result = result;
    state.series = deps.host.module.seriesUpdate(
      state.series ?? emptySeries(round.seatCount, 0),
      result,
    );
  }
  const ctx = roundContext(
    round,
    { seat, clientSeq, auto: clientSeq === null },
    result,
    over ? state.series : null,
  );
  const { ack } = encodeAndLog(deps, state, emit, ctx, applied.events);
  if (clientSeq !== null && ack !== null) {
    round.acks[`${String(seat)}:${String(clientSeq)}`] = ack;
  }
  if (over) {
    maybeSnapshot(state, (s) => deps.host.stateHash(s), deps.config.snapshotEvery, true);
    round.deadline = null;
    deps.persist.roundRecord(roundRecord(deps, state, round, now, true));
  } else {
    armDeadline(deps, state, emit, now, deps.host.presentationDelayMs(applied.events));
  }
  return { ok: true, error: null };
}

/**
 * Close the open hand request (R33, R34): the table hears how it ended, and a request that was not
 * accepted answers the asker's clientSeq with move_rejected and shuts the window until the next move.
 */
export function resolveHandAsk<S, M>(
  state: TableState<S, M>,
  emit: Emitter,
  accepted: boolean,
  reason: HandAnswerReason,
): HandAsk | null {
  const round = state.round;
  const ask = round?.handAsk ?? null;
  if (round === null || ask === null) return null;
  round.handAsk = null;
  emit.public("hand_answered", {
    roundId: round.roundId,
    asker: ask.asker,
    target: ask.target,
    accepted,
    reason,
  });
  if (!accepted) {
    const rejection = {
      type: "move_rejected",
      payload: {
        roundId: round.roundId,
        clientSeq: ask.clientSeq,
        error: ruleError(ErrorCodes.rules.handTakeDeclined, { reason }),
      },
    };
    round.acks[`${String(ask.asker)}:${String(ask.clientSeq)}`] = rejection;
    emit.seat(ask.asker, rejection.type, rejection.payload);
    round.askClosedAtMove = round.moves.length;
  }
  return ask;
}

export function roundRecord<S, M, V, E, R>(
  deps: RoundDeps<S, M, V, E, R>,
  state: TableState<S, M>,
  round: RoundRuntime<S, M>,
  now: number,
  completed: boolean,
): RoundRecord {
  return {
    tableId: state.tableId,
    roundId: round.roundId,
    gameId: state.gameId,
    rulesVersion: deps.host.module.version,
    rules: state.rules,
    mode: state.mode,
    dealerSeat: round.dealerSeat,
    seedHex: round.seedHex,
    // Bots are not players for stats, rewards or recent players: they count as empty seats.
    players: state.seats.slice(0, round.seatCount).map((s) => (s.bot ? null : s.playerId)),
    bots: state.seats.slice(0, round.seatCount).filter((s) => s.bot).length,
    moves: round.moves.map((m) => ({ seat: m.seat, move: m.move, auto: m.auto })),
    result: round.result,
    series: state.series,
    finalStateHash: deps.host.stateHash(round.state),
    highlights:
      deps.host.highlights?.(state.log, round.seatCount) ??
      Array.from({ length: round.seatCount }, () => ({})),
    startedTs: round.startedTs,
    endedTs: now,
    completed,
    absentMs: state.seats
      .slice(0, round.seatCount)
      .map((s) => s.absentMs + (s.awaySinceTs === null ? 0 : Math.max(0, now - s.awaySinceTs))),
    presentAtEnd: state.seats.slice(0, round.seatCount).map((s) => s.connected && !s.left),
  };
}

/**
 * Fire deadlines whose time has come (ARCHITECTURE 8.3 matchLoop). Seats under auto-play act after
 * the auto-play delay; connected seats time out at the human deadline and, after three in a row
 * (or the game's own count, `GameHost.coverAbsent`), fall under auto-play (R45, RG43). Returns the
 * seats whose timeouts escalated to auto-play.
 */
export function fireDeadlines<S, M, V, E, R>(
  deps: RoundDeps<S, M, V, E, R>,
  state: TableState<S, M>,
  emit: Emitter,
  now: number,
): SeatIndex[] {
  const escalated: SeatIndex[] = [];
  const ask = state.round?.handAsk ?? null;
  if (ask !== null && state.round !== null) {
    const asker = state.seats[ask.asker];
    const target = state.seats[ask.target];
    if (asker?.left === true || target?.left === true) {
      resolveHandAsk(state, emit, false, "left");
    } else if (now >= ask.deadlineTs) {
      resolveHandAsk(state, emit, false, "timeout");
    } else if (
      target?.bot === true &&
      now >= (ask.askedTs ?? 0) + botThinkMs(deps.config.botPlayDelayMs, "ask", 2)
    ) {
      // Giving up your hand means escaping, so a bot says yes, as nearly everyone would.
      acceptHandAsk(deps, state, emit, now);
    }
  }
  for (let guard = 0; guard < state.seats.length * 2; guard += 1) {
    const round = state.round;
    if (round === null) break;
    if (round.result !== null || round.deadline === null) break;
    const deadline = round.deadline;
    if (now < deadline.notBeforeTs) break;
    const due = deadline.seats.find((seat) => {
      const slot = state.seats[seat];
      if (slot?.bot === true) return now >= deadline.notBeforeTs + botDelay(deps, round, seat);
      if (slot?.autoPlay === true) return now >= deadline.autoTs;
      return deadline.humanTs !== null && now >= deadline.humanTs;
    });
    if (due === undefined) break;
    const slot = state.seats[due];
    const cover = deps.host.coverAbsent;
    // A seat that dropped and ran out its own timer, in any game: the timeout rule makes this one
    // move at once (RGE1, RG9 for the call) and the bot has the seat from the next one without a
    // second timeout (owner, 10 Dec).
    const droppedOut = slot?.autoPlay === false && !slot.connected;
    if (slot !== undefined && !slot.autoPlay) {
      slot.timeouts += 1;
      if (droppedOut || slot.timeouts >= (cover?.afterTimeouts ?? 3)) {
        slot.autoPlay = true;
        escalated.push(due);
      }
    }
    // A bot seat plays the bot; so does an absent seat in a game that covers it (RG43).
    const move =
      slot?.bot === true || (cover !== undefined && slot?.autoPlay === true && !droppedOut)
        ? botChoice(deps, round, due)
        : deps.host.module.onDeadline(round.state, due);
    if (move === null) {
      round.deadline = { ...deadline, seats: deadline.seats.filter((s) => s !== due) };
      if (round.deadline.seats.length === 0) round.deadline = null;
      continue;
    }
    applyRoundMove(deps, state, emit, due, move, null, now);
  }
  return escalated;
}

/** A bot's pause before this decision (match/bots.ts), the same on every tick that asks. */
function botDelay<S, M, V, E, R>(
  deps: RoundDeps<S, M, V, E, R>,
  round: RoundRuntime<S, M>,
  seat: SeatIndex,
): number {
  const choices = deps.host.module.legalMoves(round.state, seat).length;
  const key = `${round.roundId}:${String(round.moves.length)}:${String(seat)}`;
  return botThinkMs(deps.config.botPlayDelayMs, key, choices);
}

/** The game's bot plays from the round's memory; a game without bots falls back to R44. */
function botChoice<S, M, V, E, R>(
  deps: RoundDeps<S, M, V, E, R>,
  round: RoundRuntime<S, M>,
  seat: SeatIndex,
): M | null {
  const bot = deps.host.module.bot;
  if (bot === undefined) return deps.host.module.onDeadline(round.state, seat);
  const memory = round.botMemory ?? bot.start(round.state);
  const rng = botRng(round.seedHex, round.moves.length, seat);
  return (
    bot.choose(round.state, seat, memory, rng) ?? deps.host.module.onDeadline(round.state, seat)
  );
}

/** The target said yes (R33): the asker takes the hand, if the table still allows it. */
export function acceptHandAsk<S, M, V, E, R>(
  deps: RoundDeps<S, M, V, E, R>,
  state: TableState<S, M>,
  emit: Emitter,
  now: number,
): void {
  const current = state.round;
  const ask = current?.handAsk ?? null;
  if (current === null || ask === null) return;
  const asked = deps.host.askHand?.(current.state, ask.asker);
  if (!asked?.ok) {
    // The table moved on between the ask and the answer; the asker hears why.
    resolveHandAsk(state, emit, false, "lead");
    return;
  }
  const accepted = resolveHandAsk(state, emit, true, "accepted");
  if (accepted === null) return;
  applyRoundMove(deps, state, emit, accepted.asker, asked.value.move, accepted.clientSeq, now);
}

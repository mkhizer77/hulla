import type { GameHost, PresenceRecord, SeatSlot, TableState } from "./types";
import type {
  Seat as SeatPayload,
  SeriesState as SeriesPayload,
  TableState as TableStatePayload,
} from "@hulla/protocol/generated";
import type { SeriesState, Viewer } from "@hulla/rules-engine";
import type { SeatIndex } from "@hulla/shared-ts";

export type TableStateFor<V> = Omit<TableStatePayload, "round" | "rungRound"> & {
  readonly round: V | null;
  /** A game that names its own view field (`GameHost.viewField`) puts the view there. */
  [field: string]: unknown;
};

export function occupiedSeats(seats: readonly SeatSlot[]): SeatIndex[] {
  return seats.flatMap((slot, index) => (slot.playerId === null ? [] : [index]));
}

/** Seats with a player who is present and has not left (what a round can be dealt to). */
export function activeSeats(seats: readonly SeatSlot[]): SeatIndex[] {
  return seats.flatMap((slot, index) =>
    slot.playerId !== null && slot.connected && !slot.left ? [index] : [],
  );
}

export function freeSeat(seats: readonly SeatSlot[]): SeatIndex | null {
  const index = seats.findIndex((slot) => slot.playerId === null);
  return index === -1 ? null : index;
}

export function spectatorCount(presences: Readonly<Record<string, PresenceRecord>>): number {
  return Object.values(presences).filter((p) => p.seat === null).length;
}

/** The lowest seat held by one of the watcher's friends; a player who left mid-round no longer counts. */
export function friendOfSeat(
  seats: readonly SeatSlot[],
  friendIds: readonly string[],
): SeatIndex | null {
  const index = seats.findIndex(
    (slot) => slot.playerId !== null && !slot.left && friendIds.includes(slot.playerId),
  );
  return index === -1 ? null : index;
}

export function tableStatus<S, M>(state: TableState<S, M>): TableStatePayload["status"] {
  if (state.phase === "closing") return "closed";
  if (state.phase === "inRound") return "inRound";
  if (state.lockedByHost || freeSeat(state.seats) === null) return "locked";
  return "open";
}

export function emptySeries(seatCount: number, firstDealer: SeatIndex): SeriesState {
  return {
    roundsPlayed: 0,
    points: Array.from({ length: seatCount }, () => 0),
    loserTally: Array.from({ length: seatCount }, () => 0),
    nextDealerSeat: firstDealer,
    finished: false,
  };
}

export function seriesPayload(series: SeriesState): SeriesPayload {
  return {
    roundsPlayed: series.roundsPlayed,
    points: [...series.points],
    loserTally: [...series.loserTally],
    nextDealerSeat: series.nextDealerSeat,
    finished: series.finished,
    ...teamsPayload(series),
  };
}

/** A team game's score rides on the series as plain extra fields (Rung's bazi); none for Thulla. */
function teamsPayload(series: SeriesState): Pick<SeriesPayload, "teams"> {
  const s = series as SeriesState & {
    readonly teamPoints?: readonly [number, number];
    readonly courts?: readonly [number, number];
    readonly dealsWon?: readonly [number, number];
    readonly streakTeam?: 0 | 1 | null;
    readonly streakDeals?: number;
    readonly winnerTeam?: 0 | 1 | null;
  };
  if (s.teamPoints === undefined || s.courts === undefined || s.dealsWon === undefined) return {};
  return {
    teams: {
      points: [...s.teamPoints],
      courts: [...s.courts],
      dealsWon: [...s.dealsWon],
      streakTeam: s.streakTeam ?? null,
      streakDeals: s.streakDeals ?? 0,
      winnerTeam: s.winnerTeam ?? null,
    },
  };
}

export function viewerFor(seat: SeatIndex | null): Viewer {
  return seat === null ? { kind: "spectator" } : { kind: "seat", seat };
}

function seatPayload(slot: SeatSlot, index: number): SeatPayload {
  return {
    seat: index,
    playerId: slot.playerId,
    displayName: slot.displayName,
    ready: slot.ready,
    connected: slot.connected,
    autoPlay: slot.autoPlay,
    mic: slot.mic,
    party: slot.party,
    avatar: slot.avatar,
    ...(typeof slot.photo === "string" && !slot.bot ? { photo: slot.photo } : {}),
    cosmetics: slot.cosmetics,
    ...(slot.bot ? { bot: true } : {}),
  };
}

/** The `table_state` message as one presence may see it (ARCHITECTURE 8.6). */
export function tableStateFor<S, M, V, E, R>(
  state: TableState<S, M>,
  host: GameHost<S, M, V, E, R>,
  presence: PresenceRecord,
): TableStateFor<V> {
  const seat = presence.seat;
  const slot = seat === null ? null : (state.seats[seat] ?? null);
  const view = state.round === null ? null : host.module.redact(state.round.state, viewerFor(seat));
  const round = host.viewField === undefined ? view : null;
  const base: TableStateFor<V> = {
    code: state.code,
    gameId: state.gameId,
    mode: state.mode,
    status: tableStatus(state),
    hostSeat: state.hostSeat,
    rules: state.rules,
    seats: state.seats.map(seatPayload),
    spectatorCount: spectatorCount(state.presences),
    spectators: Object.values(state.presences)
      .filter((p) => p.seat === null)
      .map((p) => ({
        userId: p.userId,
        displayName: p.displayName ?? displayNameOf(p.username),
        seatNext: p.seatNext === true,
        friendOfSeat: friendOfSeat(state.seats, p.friendOf ?? []),
        ...(p.mic === true ? { mic: true } : {}),
      })),
    series: seriesPayload(state.series ?? emptySeries(state.seats.length, state.hostSeat ?? 0)),
    round,
    lastSeq: state.seq,
    resumeToken: slot?.resumeToken ?? null,
  };
  if (host.viewField !== undefined && view !== null) base[host.viewField] = view;
  const ask = state.round?.handAsk ?? null;
  if (ask !== null) {
    base.handAsk = {
      asker: ask.asker,
      target: ask.target,
      cardCount: ask.cardCount,
      deadlineTs: ask.deadlineTs,
    };
  }
  const queued = state.queuedGame ?? null;
  if (queued !== null) base.queuedGame = { gameId: queued.gameId, rules: queued.rules };
  const starting = state.autoStart?.startsAtTs ?? null;
  const withStart = starting === null ? base : { ...base, autoStart: { startsAtTs: starting } };
  if (state.phase !== "roundEnded" || state.rematchDeadlineTs === null) return withStart;
  return {
    ...withStart,
    rematch: {
      deadlineTs: state.rematchDeadlineTs,
      votes: state.seats.flatMap((s, index) => (s.rematch === true ? [index] : [])),
    },
  };
}

/** The display name a presence shows at the table: 2 to 20 characters or nothing. */
export function displayNameOf(username: string): string | null {
  const trimmed = username.trim().slice(0, 20);
  return trimmed.length < 2 ? null : trimmed;
}

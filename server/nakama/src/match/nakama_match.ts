import { OPCODES } from "@hulla/protocol/generated";
import { ErrorCodes } from "@hulla/shared-ts";

import { log } from "../infra/log";
import { METRICS, metrics } from "../infra/metrics";
import { ROUND_RESULTS_COLLECTION } from "../services/account_deletion";
import {
  countRound,
  nkAchievementStore,
  settleUnlocks,
  withCounter,
  withSeasonRound,
} from "../services/achievements";
import { emitAnalyticsSafely } from "../services/analytics";
import { nkPhotoStore, shownVersion } from "../services/avatar_photos";
import { equippedFor, nkCatalogStore, ownedEmotePacks } from "../services/catalog";
import { clientTooOld, nkConfigStore } from "../services/config";
import { postCoinsEarned, postRoundPoints } from "../services/leaderboards";
import { credit, nkLedgerPorts } from "../services/ledger";
import { removeFromRoom } from "../services/livekit_admin";
import { liveKitConfigFrom } from "../services/livekit_token";
import { metricsFromRound, recordMissionMetrics } from "../services/missions";
import {
  nkFriendIds,
  nkPresenceStore,
  seatReleased,
  seatTaken,
  type PresenceStore,
} from "../services/presence";
import { applyRoundToStats, nkAreFriends, nkProfileStore } from "../services/profiles";
import {
  applyReward,
  botHeavy,
  forDay,
  nkProgressStore,
  roundReward,
} from "../services/progression";
import { applyRankedRound } from "../services/ranked";
import { isBanned, readModeration } from "../services/sanctions";
import { BUNDLED_SEASONS, currentSeason, earnPassXp } from "../services/season_pass";
import { nkSocialStore, recordRecentPlayers } from "../services/social";
import { payWelcome } from "../services/welcome";

import { analyticsFromBatch, type TableEvent } from "./analytics";
import {
  fillSeatAvatars,
  fillSeatPhotos,
  needsSeatAvatars,
  pickSeatAvatar,
  seatPhoto,
} from "./avatars";
import { tableCore, type PresenceInfo, type TableCore } from "./table_core";
import { DEFAULT_TABLE_CONFIG } from "./types";
import { freeSeat, occupiedSeats, spectatorCount, tableStatus } from "./view";

import type {
  AnyGameHost,
  Batch,
  CreateTableParams,
  GameHost,
  Persistence,
  PresenceRecord,
  RoundRecord,
  TableConfig,
  TableState,
} from "./types";
import type { Catalog } from "../content/catalog";
import type { RulesSelection } from "@hulla/protocol/generated";

/** Nakama's system user owns records no player may read or write directly. */
const SYSTEM_USER_ID = "00000000-0000-0000-0000-000000000000";

export const ROUND_LOG_COLLECTION = "round_logs";

const opcodeByType: Record<string, number> = {};
const typeByOpcode: Record<number, string> = {};
for (const [type, entry] of Object.entries(OPCODES)) {
  opcodeByType[type] = entry.opcode;
  typeByOpcode[entry.opcode] = type;
}

export function storagePersistence(nk: nkruntime.Nakama, logger: nkruntime.Logger): Persistence {
  return {
    roundRecord(record: RoundRecord): void {
      try {
        nk.storageWrite([
          {
            collection: ROUND_LOG_COLLECTION,
            key: `${record.tableId}:${record.roundId}`,
            userId: SYSTEM_USER_ID,
            value: record,
            permissionRead: 0,
            permissionWrite: 0,
          },
        ]);
      } catch (error: unknown) {
        log.error(logger, "round record not written", {
          tableId: record.tableId,
          roundId: record.roundId,
          error: String(error),
        });
      }
      if (!record.completed) return;
      if (record.mode === "ranked") {
        try {
          applyRankedRound(nk, logger, record);
        } catch (error: unknown) {
          log.warn(logger, "ranked round not rated", { error: String(error) });
        }
      }
      try {
        recordRecentPlayers(
          nkSocialStore(nk),
          record.players.filter((p): p is string => p !== null),
          record.endedTs,
        );
      } catch (error: unknown) {
        log.warn(logger, "recent players not recorded", { error: String(error) });
      }
      const store = nkProfileStore(nk, logger);
      const humans = record.players.filter((p): p is string => p !== null);
      record.players.forEach((playerId, seat) => {
        if (playerId === null) return;
        try {
          const profile = store.read(playerId);
          // The first live round ever pays the one-time welcome reward (GDD 17.2).
          const firstRound =
            profile !== null &&
            profile.stats.rounds === 0 &&
            (profile.stats.rung?.deals ?? 0) === 0;
          // Each service knows the game: a Thulla round and a Rung deal count in their own
          // stats, rewards, missions, achievements and boards (Rung design 10).
          if (profile !== null) {
            store.write(playerId, {
              ...profile,
              stats: applyRoundToStats(profile.stats, seat, record),
            });
          }
          rewardPlayer(nk, logger, record, playerId, seat, humans, firstRound);
          nk.storageWrite([
            {
              collection: ROUND_RESULTS_COLLECTION,
              key: `${record.tableId}:${record.roundId}`,
              userId: playerId,
              value: {
                tableId: record.tableId,
                roundId: record.roundId,
                gameId: record.gameId,
                seat,
                finish: record.result?.finishOrder.indexOf(seat) ?? null,
                loser: record.result?.loserSeat === seat,
                points: record.result?.points[seat] ?? 0,
                endedTs: record.endedTs,
              },
              permissionRead: 1,
              permissionWrite: 0,
            },
          ]);
        } catch (error: unknown) {
          log.warn(logger, "round result not recorded for a player", {
            seat,
            error: String(error),
          });
        }
      });
    },
  };
}

/**
 * XP, level-ups and coins for one seat of a completed round (GDD 12.2, 12.3), credited through
 * the ledger with ids derived from the round so a retry pays nothing twice.
 */
function rewardPlayer(
  nk: nkruntime.Nakama,
  logger: nkruntime.Logger,
  record: RoundRecord,
  playerId: string,
  seat: number,
  humans: readonly string[],
  firstRound = false,
): void {
  try {
    const progressStore = nkProgressStore(nk);
    const before = progressStore.read(playerId);
    const current = forDay(before, record.endedTs);
    const withFriend = humans.some(
      (other) => other !== playerId && nkAreFriends(nk, playerId, other),
    );
    const reward = roundReward(record, seat, {
      withFriend,
      coinsToday: current.coinsToday,
      loginStreak: current.loginStreak,
      botRoundsToday: current.botRoundsToday ?? 0,
    });
    if (reward === null) return;
    const applied = applyReward(current, reward, record, record.endedTs, botHeavy(record));
    // Coins and level grants go first: both are keyed by their cause, so nothing after them can
    // lose them, and a level's grant is only known at the moment the level is crossed.
    const ledger = nkLedgerPorts(nk);
    credit(ledger, {
      userId: playerId,
      sourceId: `${record.tableId}:${record.roundId}:round`,
      reason: "round",
      coins: reward.coins,
    });
    for (const grant of applied.grants) {
      credit(ledger, {
        userId: playerId,
        sourceId: `level:${String(grant.level)}`,
        reason: "level_up",
        coins: grant.coins,
        gems: grant.gems,
        metadata: { level: grant.level },
      });
    }
    const welcome = firstRound ? payWelcome(ledger, playerId, "firstRound") : 0;
    progressStore.write(
      playerId,
      welcome > 0 && applied.progress.lastReward !== null
        ? {
            ...applied.progress,
            lastReward: { ...applied.progress.lastReward, welcomeCoins: welcome },
          }
        : applied.progress,
    );
    // The rest each stand alone: one failing must not stop the others.
    const step = (label: string, run: () => void): void => {
      try {
        run();
      } catch (error: unknown) {
        log.warn(logger, "round follow-up not applied", {
          step: label,
          seat,
          error: String(error),
        });
      }
    };
    step("missions", () => {
      recordMissionMetrics(
        nk,
        playerId,
        metricsFromRound(record, seat, withFriend),
        record.endedTs,
      );
    });
    step("points", () => {
      postRoundPoints(nk, logger, record, playerId, seat);
    });
    step("coins_board", () => {
      postCoinsEarned(nk, logger, record, playerId, reward.coins);
    });
    step("pass", () => {
      earnPassXp(nk, playerId, "round", record.endedTs);
    });
    step("achievements", () => {
      const friendsAtTable = humans.filter(
        (other) => other !== playerId && nkAreFriends(nk, playerId, other),
      ).length;
      const achievements = nkAchievementStore(nk);
      const season = currentSeason(BUNDLED_SEASONS, record.endedTs);
      const counted = withCounter(
        withSeasonRound(
          countRound(achievements.read(playerId), record, seat, {
            friendsAtTable,
            playerIds: humans,
          }),
          season?.id ?? null,
          record.endedTs,
        ),
        "cosmetics_owned",
        Object.keys(nkCatalogStore(nk).inventory(playerId).owned).length,
        record.endedTs,
      );
      settleUnlocks(
        nk,
        ledger,
        achievements,
        playerId,
        counted,
        achievements.list(),
        record.endedTs,
        record.gameId,
      );
    });
  } catch (error: unknown) {
    log.warn(logger, "round reward not applied", { seat, error: String(error) });
  }
}

/** The match label other services query: code, game, mode, status and seat counts. */
export function labelFor<S, M>(
  state: TableState<S, M>,
  maxSpectators: number = DEFAULT_TABLE_CONFIG.maxSpectators,
): string {
  const watching = spectatorCount(state.presences);
  const status = tableStatus(state);
  return JSON.stringify({
    code: state.code,
    gameId: state.gameId,
    mode: state.mode,
    preset: state.rules.preset ?? null,
    status,
    seated: occupiedSeats(state.seats).length,
    open:
      freeSeat(state.seats) === null ? 0 : state.seats.filter((s) => s.playerId === null).length,
    watching,
    watchable:
      status !== "closed" && state.rules.settings?.spectators !== false && watching < maxSpectators,
  });
}

/**
 * HULLA_TURN_SECONDS (5 to 120) replaces the default turn timer for every mode, for play-testing on a
 * development box; empty or invalid keeps the GDD's defaults (R43). A host's own choice still wins.
 */
export function turnSecondsFrom(
  // Unit tests build contexts without an env.
  env: Readonly<Record<string, string>> | undefined,
): Partial<TableConfig> {
  const raw = env?.["HULLA_TURN_SECONDS"] ?? "";
  const seconds = raw === "" ? NaN : Number(raw);
  if (!Number.isInteger(seconds) || seconds < 5 || seconds > 120) return {};
  return { defaultTurnSeconds: { private: seconds, public: seconds, ranked: seconds } };
}

function info(presence: nkruntime.Presence): PresenceInfo {
  return {
    sessionId: presence.sessionId,
    userId: presence.userId,
    username: presence.username,
    node: presence.node,
  };
}

function presenceFor<S, M>(
  state: TableState<S, M>,
  sessionId: string,
  known: readonly nkruntime.Presence[],
): nkruntime.Presence | null {
  const match = known.find((p) => p.sessionId === sessionId);
  if (match !== undefined) return match;
  const record = state.presences[sessionId];
  return record === undefined ? null : asNkPresence(record);
}

function asNkPresence(record: PresenceRecord): nkruntime.Presence {
  return {
    sessionId: record.sessionId,
    userId: record.userId,
    username: record.username,
    node: record.node,
  };
}

/** The same events feed the Prometheus counters and timers (GDD 20.13). */
function recordMetric(nk: nkruntime.Nakama, gameId: string, event: TableEvent): void {
  const tags = { game: gameId };
  const p = event.params as Record<string, unknown>;
  switch (event.name) {
    case "round_start":
      metrics.count(nk, METRICS.rounds, { ...tags, mode: String(p["mode"]) });
      break;
    case "move_played":
      metrics.count(nk, METRICS.moves, { ...tags, auto: p["auto"] === true ? "true" : "false" });
      if (p["timeout"] === true) metrics.count(nk, METRICS.timeouts, tags);
      break;
    case "thulla":
      metrics.count(nk, METRICS.thullas, tags);
      break;
    case "disconnect":
      metrics.count(nk, METRICS.disconnects, { ...tags, outcome: String(p["outcome"]) });
      break;
    case "reconnect":
      metrics.count(nk, METRICS.reconnects, tags);
      break;
    case "round_end":
      metrics.count(nk, METRICS.roundsEnded, tags);
      metrics.time(nk, METRICS.roundDuration, tags, Math.round(Number(p["duration"]) * 1000));
      break;
    default:
      break;
  }
}

/** Every public game message that the taxonomy names becomes one analytics log line. */
function logAnalytics<S, M>(
  logger: nkruntime.Logger,
  nk: nkruntime.Nakama,
  state: TableState<S, M>,
  batch: Batch,
  now: number,
): TableEvent[] {
  const events = analyticsFromBatch(state, batch, now);
  for (const event of events) {
    recordMetric(nk, state.gameId, event);
    emitAnalyticsSafely(logger, event.name, event.params, {
      gameId: state.gameId,
      tableId: state.tableId,
      mode: state.mode,
      ...(state.round === null ? {} : { roundId: state.round.roundId }),
      ...(event.seat === null ? {} : { seat: event.seat }),
    });
  }
  return events;
}

/**
 * The server's share of a move's round trip (GDD 20.13): from Nakama receiving the message to the
 * broadcast that answers it, so the wait for the next tick counts. Auto-play is not a player's move.
 */
function recordMoveLatency(
  nk: nkruntime.Nakama,
  gameId: string,
  message: nkruntime.MatchMessage,
  events: readonly TableEvent[],
): void {
  if (!(message.receiveTimeMs > 0)) return;
  const played = events.some(
    (e) => e.name === "move_played" && (e.params as { auto?: unknown }).auto !== true,
  );
  if (!played) return;
  metrics.time(nk, METRICS.moveLatency, { game: gameId }, Date.now() - message.receiveTimeMs);
}

function send<S, M>(
  dispatcher: nkruntime.MatchDispatcher,
  state: TableState<S, M>,
  batch: Batch,
  known: readonly nkruntime.Presence[],
): void {
  for (const out of batch.outbound) {
    const opcode = opcodeByType[out.envelope.type];
    if (opcode === undefined) continue;
    const data = JSON.stringify(out.envelope);
    if (out.to.kind === "all") {
      dispatcher.broadcastMessage(opcode, data, null, null, true);
      continue;
    }
    const presence = presenceFor(state, out.to.sessionId, known);
    if (presence !== null) dispatcher.broadcastMessage(opcode, data, [presence], null, true);
  }
  const kicks = batch.kicks
    .map((sessionId) => presenceFor(state, sessionId, known))
    .filter((p): p is nkruntime.Presence => p !== null);
  if (kicks.length > 0) dispatcher.matchKick(kicks);
}

/** Players who left or were kicked lose the table's voice room too (ADR-0024); play never waits on it. */
function leaveVoice(
  ctx: nkruntime.Context,
  logger: nkruntime.Logger,
  nk: nkruntime.Nakama,
  batch: Batch,
  now: number,
): void {
  const matchId = ctx.matchId ?? "";
  if (batch.voiceRemovals.length === 0 || matchId === "") return;
  const config = liveKitConfigFrom(ctx.env);
  if (config === null) return;
  try {
    const done = removeFromRoom(
      {
        httpRequest: (url, method, headers, body, timeout) =>
          nk.httpRequest(url, method, headers, body, timeout),
      },
      config,
      matchId,
      batch.voiceRemovals,
      Math.floor(now / 1000),
    );
    if (!done) log.warn(logger, "voice removal refused", { matchId });
  } catch (error: unknown) {
    log.warn(logger, "voice removal failed", { matchId, error: String(error) });
  }
}

function decodeData(nk: nkruntime.Nakama, data: ArrayBuffer): string {
  const raw: unknown = data;
  return typeof raw === "string" ? raw : nk.binaryToString(data);
}

function parseParams(params: Record<string, unknown>): CreateTableParams {
  const rules = params["rules"];
  const code = params["code"];
  const base = {
    code: typeof code === "string" ? code : "",
    gameId: params["gameId"] as CreateTableParams["gameId"],
    mode: (params["mode"] as CreateTableParams["mode"] | undefined) ?? "private",
  };
  const autoStart = params["autoStart"];
  const parties = params["parties"];
  const bots = Number(params["bots"] ?? 0);
  const extras: Pick<CreateTableParams, "autoStart" | "parties" | "bots"> = {};
  if (Number.isInteger(bots) && bots > 0) Object.assign(extras, { bots });
  if (typeof autoStart === "object" && autoStart !== null) {
    const expected = Number((autoStart as { expected?: unknown }).expected ?? 0);
    Object.assign(extras, { autoStart: { expected } });
  }
  if (Array.isArray(parties)) {
    Object.assign(extras, { parties: parties as CreateTableParams["parties"] });
  }
  if (typeof rules === "string") {
    return { ...base, ...extras, rules: JSON.parse(rules) as RulesSelection };
  }
  if (typeof rules === "object" && rules !== null) {
    return { ...base, ...extras, rules: rules as RulesSelection };
  }
  return { ...base, ...extras };
}

function parseSignal(data: string): { readonly kind?: string } | null {
  try {
    return JSON.parse(data) as { readonly kind?: string };
  } catch {
    return null;
  }
}

/** A resolver for a server that runs one game only (tests). */
export function onlyGame<S, M, V, E, R>(
  host: GameHost<S, M, V, E, R>,
): (gameId: string) => AnyGameHost | null {
  // Hosts differ only in types the binding never looks inside.
  return () => host;
}

/** A table whose game the binding does not know; the core reads it through the game's host. */
export type AnyTableState = TableState<unknown, unknown>;

export interface MatchHandlerOptions {
  readonly config?: Partial<TableConfig>;
}

/**
 * Nakama match callbacks for every game. A room outlives the game it plays, so each callback
 * looks the host up from the table's `gameId`. Nakama finds callbacks by their global names, so
 * `games/table_match.ts` wraps these in named top-level functions and `main.ts` registers those.
 */
export function tableMatchHandler(
  hostFor: (gameId: string) => AnyGameHost | null,
  options: MatchHandlerOptions = {},
): nkruntime.MatchHandler<AnyTableState> {
  type S = unknown;
  type M = unknown;
  const coreFor = (
    ctx: nkruntime.Context,
    nk: nkruntime.Nakama,
    logger: nkruntime.Logger,
    gameId: string,
  ): TableCore<S, M> => {
    const host = hostFor(gameId);
    if (host === null) throw new Error(`no game registered as ${gameId}`);
    return tableCore(host, {
      games: hostFor,
      ids: { uuid: () => nk.uuidv4() },
      persist: storagePersistence(nk, logger),
      social: {
        friendsAmong: (userId, playerIds) => {
          const friends = nkFriendIds(nk, userId);
          return playerIds.filter((id) => friends.includes(id));
        },
      },
      ownAvatar: (userId) => ownAvatar(nk, logger, userId),
      names: {
        // The profile's name, else the account's display name; the random device username only
        // when the player never chose one.
        displayNameOf: (userId) => {
          try {
            const profile = nkProfileStore(nk, logger).read(userId);
            if (profile !== null && profile.displayName !== "") return profile.displayName;
            const account = nk.usersGetId([userId])[0]?.displayName ?? "";
            return account === "" ? null : account;
          } catch {
            return null;
          }
        },
      },
      config: { ...turnSecondsFrom(ctx.env), ...options.config },
    });
  };

  const relabel = (
    dispatcher: nkruntime.MatchDispatcher,
    before: string,
    state: TableState<S, M>,
  ): void => {
    const after = labelFor(state);
    if (after !== before) dispatcher.matchLabelUpdate(after);
  };

  /** Presence (GDD 10.4): who sits at this table, kept in step with the seats. */
  const presenceSync = (
    ctx: nkruntime.Context,
    logger: nkruntime.Logger,
    nk: nkruntime.Nakama,
    state: TableState<S, M>,
    userIds: readonly string[],
    now: number,
  ): void => {
    const matchId = ctx.matchId;
    if (matchId === undefined || matchId === "") return;
    let store: PresenceStore | null = null;
    // A bot holds a seat but has no account, so there is no presence to keep for it.
    const bots = new Set(
      state.seats.flatMap((s) => (s.bot && s.playerId !== null ? [s.playerId] : [])),
    );
    for (const userId of new Set(userIds)) {
      if (bots.has(userId) || userId.startsWith("bot_")) continue;
      try {
        store ??= nkPresenceStore(nk);
        const seated = state.phase !== "closing" && state.seats.some((s) => s.playerId === userId);
        if (seated) seatTaken(store, userId, matchId, now);
        else seatReleased(store, userId, matchId, now);
      } catch (error: unknown) {
        log.warn(logger, "presence not updated", { userId, error: String(error) });
      }
    }
  };
  /** Equipped cosmetics for the seated players, from their inventories (GDD 12.11). */
  const refreshCosmetics = (
    nk: nkruntime.Nakama,
    logger: nkruntime.Logger,
    state: TableState<S, M>,
    userIds: readonly string[] | null,
  ): void => {
    const store = nkCatalogStore(nk);
    let catalog: Catalog | null = null;
    for (const slot of state.seats) {
      if (slot.playerId === null) continue;
      if (userIds !== null && !userIds.includes(slot.playerId)) continue;
      try {
        catalog ??= store.catalog();
        const inventory = store.inventory(slot.playerId);
        slot.cosmetics = equippedFor(inventory, catalog, state.gameId, Date.now());
        slot.emotePacks = ownedEmotePacks(inventory, catalog, Date.now());
      } catch (error: unknown) {
        log.warn(logger, "cosmetics not read", { error: String(error) });
      }
    }
  };

  /** Shown photo versions for these players (OQ-074); empty when they cannot be read. */
  const shownPhotos = (
    nk: nkruntime.Nakama,
    logger: nkruntime.Logger,
    userIds: readonly string[],
  ): ReadonlyMap<string, string> => {
    const out = new Map<string, string>();
    try {
      for (const [id, photo] of nkPhotoStore(nk).readMany(userIds)) {
        const version = shownVersion(photo);
        if (version !== null) out.set(id, version);
      }
    } catch (error: unknown) {
      log.warn(logger, "photos not read", { error: String(error) });
    }
    return out;
  };

  /** The avatar a player chose on their profile, or null when it cannot be read. */
  const ownAvatar = (
    nk: nkruntime.Nakama,
    logger: nkruntime.Logger,
    userId: string,
  ): string | null => {
    try {
      return nkProfileStore(nk, logger).read(userId)?.avatar ?? null;
    } catch (error: unknown) {
      log.warn(logger, "avatar not read", { error: String(error) });
      return null;
    }
  };

  const seatedUserIds = (state: TableState<S, M>): string[] =>
    state.seats.map((s) => s.playerId).filter((id): id is string => id !== null);

  return {
    matchInit(ctx, logger, nk, params) {
      const parsed = parseParams(params);
      const core = coreFor(ctx, nk, logger, parsed.gameId);
      const state = core.create(parsed, Date.now());
      log.info(logger, "table created", {
        tableId: state.tableId,
        gameId: state.gameId,
        mode: state.mode,
      });
      return { state, tickRate: core.config.tickRate, label: labelFor(state) };
    },

    matchJoinAttempt(ctx, logger, nk, _dispatcher, _tick, state, presence, metadata) {
      const now = Date.now();
      try {
        if (isBanned(readModeration(nk, presence.userId), now)) {
          return { state, accept: false, rejectMessage: ErrorCodes.auth.banned };
        }
      } catch (error: unknown) {
        log.warn(logger, "ban state not read", { error: String(error) });
      }
      // An old client is told to update and cannot join a table (GDD 20.15).
      try {
        if (clientTooOld(metadata["clientVersion"], nkConfigStore(nk).read())) {
          return { state, accept: false, rejectMessage: ErrorCodes.auth.updateRequired };
        }
      } catch (error: unknown) {
        log.warn(logger, "remote config not read", { error: String(error) });
      }
      const decision = coreFor(ctx, nk, logger, state.gameId).joinAttempt(
        state,
        info(presence),
        metadata,
        now,
      );
      return decision.accept
        ? { state, accept: true }
        : { state, accept: false, rejectMessage: decision.code };
    },

    matchJoin(ctx, logger, nk, dispatcher, _tick, state, presences) {
      const before = labelFor(state);
      const now = Date.now();
      // Seats reserved for these presences carry their cosmetics before the first table_state.
      for (const presence of presences) {
        const admission = state.admissions[presence.sessionId];
        if (admission?.kind !== "seat") continue;
        const slot = state.seats[admission.seat];
        if (slot === undefined) continue;
        try {
          const store = nkCatalogStore(nk);
          const inventory = store.inventory(presence.userId);
          const catalog = store.catalog();
          slot.cosmetics = equippedFor(inventory, catalog, state.gameId, Date.now());
          slot.emotePacks = ownedEmotePacks(inventory, catalog, Date.now());
        } catch (error: unknown) {
          log.warn(logger, "cosmetics not read", { error: String(error) });
        }
        if (slot.avatar === null || !admission.reattach) {
          slot.avatar = pickSeatAvatar(
            state.seats,
            admission.seat,
            ownAvatar(nk, logger, presence.userId),
          );
        }
        const photo =
          state.mode === "private"
            ? (shownPhotos(nk, logger, [presence.userId]).get(presence.userId) ?? null)
            : null;
        slot.photo = seatPhoto(state.mode, { ...slot, playerId: presence.userId }, photo);
      }
      const batch = coreFor(ctx, nk, logger, state.gameId).join(state, presences.map(info), now);
      presenceSync(
        ctx,
        logger,
        nk,
        state,
        presences.map((p) => p.userId),
        now,
      );
      relabel(dispatcher, before, state);
      send(dispatcher, state, batch, presences);
      logAnalytics(logger, nk, state, batch, now);
      return { state };
    },

    matchLeave(ctx, logger, nk, dispatcher, _tick, state, presences) {
      const before = labelFor(state);
      const now = Date.now();
      const batch = coreFor(ctx, nk, logger, state.gameId).leave(state, presences.map(info), now);
      presenceSync(
        ctx,
        logger,
        nk,
        state,
        presences.map((p) => p.userId),
        now,
      );
      relabel(dispatcher, before, state);
      send(dispatcher, state, batch, presences);
      leaveVoice(ctx, logger, nk, batch, now);
      logAnalytics(logger, nk, state, batch, now);
      return { state };
    },

    matchLoop(ctx, logger, nk, dispatcher, _tick, state, messages) {
      const seatedBefore = seatedUserIds(state);
      let core = coreFor(ctx, nk, logger, state.gameId);
      let coreGame = state.gameId;
      const before = labelFor(state);
      const now = Date.now();
      const senders = messages.map((m) => m.sender);
      // A spectator seated by the host or at a round end gets an avatar before the next broadcast.
      if (needsSeatAvatars(state)) {
        fillSeatAvatars(state, (userId) => ownAvatar(nk, logger, userId));
        fillSeatPhotos(state, (ids) => shownPhotos(nk, logger, ids));
      }
      let end = false;
      for (const message of messages) {
        if (typeByOpcode[message.opCode] === "start_round") {
          refreshCosmetics(nk, logger, state, null);
          // A photo set or hidden since the last round shows from this one.
          fillSeatPhotos(state, (ids) => shownPhotos(nk, logger, ids));
        }
        try {
          // A kicked player or removed watcher leaves the state in the same callback; their
          // socket must still be found to drop it.
          const present = Object.values(state.presences).map(asNkPresence);
          const batch = core.inbound(
            state,
            message.sender.sessionId,
            decodeData(nk, message.data),
            now,
            typeByOpcode[message.opCode],
          );
          send(dispatcher, state, batch, [...senders, ...present]);
          leaveVoice(ctx, logger, nk, batch, now);
          recordMoveLatency(nk, state.gameId, message, logAnalytics(logger, nk, state, batch, now));
          end = end || batch.end;
          // The host switched the room's game: the rest of this loop runs the new one.
          if (state.gameId !== coreGame) {
            core = coreFor(ctx, nk, logger, state.gameId);
            coreGame = state.gameId;
          }
        } catch (error: unknown) {
          metrics.count(nk, METRICS.messagesDropped, { game: state.gameId });
          log.error(logger, "message dropped", { tableId: state.tableId, error: String(error) });
        }
      }
      const batch = core.tick(state, now);
      send(dispatcher, state, batch, senders);
      leaveVoice(ctx, logger, nk, batch, now);
      logAnalytics(logger, nk, state, batch, now);
      relabel(dispatcher, before, state);
      const closing = end || batch.end || state.phase === "closing";
      if (closing) presenceSync(ctx, logger, nk, { ...state, phase: "closing" }, seatedBefore, now);
      return closing ? null : { state };
    },

    matchTerminate(ctx, logger, nk, dispatcher, _tick, state) {
      const now = Date.now();
      const seated = seatedUserIds(state);
      const batch = coreFor(ctx, nk, logger, state.gameId).close(state, "server", now);
      send(dispatcher, state, batch, []);
      leaveVoice(ctx, logger, nk, batch, now);
      presenceSync(ctx, logger, nk, { ...state, phase: "closing" }, seated, now);
      return { state };
    },

    matchSignal(ctx, logger, nk, dispatcher, _tick, state, data) {
      const signal = parseSignal(data);
      if (signal === null) return { state, data: JSON.stringify({ ok: false }) };
      if (signal.kind === "has_user") {
        const userId = (signal as { userId?: unknown }).userId;
        const record = Object.values(state.presences).find((p) => p.userId === userId);
        return {
          state,
          data: JSON.stringify({
            ok: true,
            tableId: state.tableId,
            present: record !== undefined,
            seat: record?.seat ?? null,
            // The bench of a private room keeps the microphone (Rung design 8.3).
            bench: record?.seat === null && record.seatNext === true,
            // Whether the user still owns a seat, connected or not: Home offers Rejoin while it does.
            seated: state.phase !== "closing" && state.seats.some((s) => s.playerId === userId),
            code: state.code,
            mode: state.mode,
            status: tableStatus(state),
          }),
        };
      }
      if (signal.kind === "close") {
        const batch = coreFor(ctx, nk, logger, state.gameId).close(
          state,
          "host_closed",
          Date.now(),
        );
        send(dispatcher, state, batch, []);
        return { state, data: JSON.stringify({ ok: true }) };
      }
      return {
        state,
        data: JSON.stringify({
          ok: true,
          tableId: state.tableId,
          phase: state.phase,
          seq: state.seq,
          seated: occupiedSeats(state.seats).length,
          roundId: state.round?.roundId ?? null,
          deadline: state.round?.deadline ?? null,
          seats: state.seats.map((s) => ({
            playerId: s.playerId,
            connected: s.connected,
            autoPlay: s.autoPlay,
            left: s.left,
            hasSession: s.sessionId !== null,
          })),
        }),
      };
    },
  };
}

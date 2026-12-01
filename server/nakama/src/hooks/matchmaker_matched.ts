import {
  generateRoomCode,
  sha256,
  stateFromSeed,
  utf8Encode,
  Xoshiro128StarStar,
} from "@hulla/shared-ts";

import { rungQuickPreset } from "../content/presets";
import { log } from "../infra/log";
import { runtimeFrom, type ServerRuntime } from "../infra/nk";
import { gameEntry } from "../match/registry";

import type { CreateTableParams } from "../match/types";

/** One matched ticket as the hook sees it. */
export interface MatchedEntry {
  readonly userId: string;
  readonly partyId: string | null;
  readonly properties: Readonly<Record<string, string>>;
}

export interface MatchmakerDeps {
  readonly runtime: ServerRuntime;
  matchCreate(module: string, params: CreateTableParams): string;
}

/**
 * The matchmaker found a group (GDD 7.2, 9.6): open a public table for exactly them, with the
 * standard preset locked, that deals itself once they are seated. Parties keep their id so the
 * table shows who queued together. Nakama's interval settings decide when a group below the
 * requested size is accepted (ARCHITECTURE 8.1, OQ-006); the client widens the query over time.
 */
export function tableForMatch(deps: MatchmakerDeps, entries: readonly MatchedEntry[]): string {
  // The ticket names its game; anything the server does not know plays Thulla.
  const requested = entries[0]?.properties["game"] ?? "thulla";
  const gameId: CreateTableParams["gameId"] = requested === "rung" ? "rung" : "thulla";
  const entry = gameEntry(gameId);
  if (entry === null) throw new Error("no game is registered");
  const byParty = new Map<string, string[]>();
  for (const e of entries) {
    if (e.partyId === null || e.partyId === "") continue;
    byParty.set(e.partyId, [...(byParty.get(e.partyId) ?? []), e.userId]);
  }
  const parties = [...byParty.entries()]
    .filter(([, members]) => members.length > 1)
    .map(([id, members]) => ({ id, members }));
  const seed = sha256(utf8Encode(deps.runtime.uuidv4() + deps.runtime.uuidv4()));
  const code = generateRoomCode(Xoshiro128StarStar.fromState(stateFromSeed(seed)));
  if (gameId === "thulla" && entries[0]?.properties["mode"] === "ranked") {
    // Ranked (GDD 7.5, 6.13): standard rules with hand-taking off from the mode, a 12 s timer,
    // no card-memory assist, no watchers, push-to-talk; nobody queued as a party.
    return deps.matchCreate(entry.matchName, {
      code,
      gameId,
      mode: "ranked",
      rules: {
        gameId,
        preset: "standard",
        settings: { cardMemoryAssist: false, spectators: false, voiceDefault: "pushToTalk" },
      },
      autoStart: { expected: entries.length },
      parties: [],
    });
  }
  return deps.matchCreate(entry.matchName, {
    code,
    gameId,
    mode: "public",
    // Rung's Quick Play plays the rule set picked on Rung's page, the Rung rule set by default (Rung
    // design 4); a party of two sits as partners (the table core seats party members opposite each other).
    rules: {
      gameId,
      preset:
        gameId === "rung"
          ? rungQuickPreset(entries.map((e) => e.properties["preset"]))
          : "standard",
    },
    autoStart: { expected: entries.length },
    parties,
  });
}

/** Registered with `registerMatchmakerMatched`; a named top-level function for Nakama. */
export function matchmakerMatched(
  _ctx: nkruntime.Context,
  logger: nkruntime.Logger,
  nk: nkruntime.Nakama,
  matches: nkruntime.MatchmakerResult[],
): string {
  const entries: MatchedEntry[] = matches.map((m) => ({
    userId: m.presence.userId,
    partyId: m.partyId ?? null,
    properties: m.properties,
  }));
  const matchId = tableForMatch(
    {
      runtime: runtimeFrom(nk, logger),
      matchCreate: (module, params) => nk.matchCreate(module, params),
    },
    entries,
  );
  log.info(logger, "matchmade table", { matchId, players: entries.length });
  return matchId;
}

import { utf8Encode, Xoshiro128StarStar, type Rng } from "@hulla/shared-ts";

import { pickSeatAvatar } from "./avatars";
import { emptySlot } from "./lobby";

import type { SeatSlot } from "./types";

/**
 * Bots for a lone Quick Play player (owner decision, 29 Oct; GDD D7, 12.x): after 30 s without other
 * players the client asks for a table with up to three bots. A bot seat is ready, present and never
 * away, its name marked as a bot on every client. It plays the game's bot policy (GDD 8) from what
 * the table has seen, or the R44 policy for a game without one. Bots earn nothing and are left out
 * of stats, rewards and recent players (the round record lists them as empty).
 */
export const MAX_BOTS = 3;

/**
 * Regional first names for bots, by the face the bot shows (GDD bot roster): a grandfather is never
 * "Zara" (UI audit, 9 Dec). The client tags them as bots, so none passes as human.
 */
export const BOT_NAMES_BY_AVATAR: Readonly<Record<string, readonly string[]>> = {
  a01: ["Bilal", "Rafiq", "Kabir"],
  a02: ["Zara", "Noor", "Ayesha"],
  a03: ["Harjeet", "Sunny", "Gurpreet"],
  a04: ["Priyanka", "Meera", "Anjali"],
  a05: ["Tanvir", "Chacha", "Mamu"],
  a06: ["Mehak", "Rani", "Sana"],
  a07: ["Dada", "Bauji", "Nana"],
  a08: ["Mithu", "Pinky", "Gudiya"],
};

/** Every bot name, for a face without its own list. */
export const BOT_NAMES: readonly string[] = Object.values(BOT_NAMES_BY_AVATAR).flat();

/** How many bots fill a table of `seats` for one player: everyone else, at most three. */
export function botsFor(seats: number): number {
  return Math.max(0, Math.min(MAX_BOTS, Math.floor(seats) - 1));
}

/**
 * A bot's seat at `index`: ready, present and always under auto-play, with a face nobody else shows
 * and a name that fits it. `seed` turns the face's list so tables differ.
 */
export function botSlot(
  seats: readonly SeatSlot[],
  index: number,
  seed: number,
  now: number,
): SeatSlot {
  const slot = emptySlot();
  slot.playerId = `bot_${index}`;
  slot.bot = true;
  slot.ready = true;
  slot.connected = true;
  slot.autoPlay = true;
  slot.rematch = true;
  slot.joinedTs = now;
  slot.avatar = pickSeatAvatar([...seats.slice(0, index), slot], index, null);
  slot.displayName = botName(slot.avatar, seats, seed);
  return slot;
}

/** A name for a bot showing `avatar` that nobody at the table shows, from that face's list first. */
export function botName(avatar: string | null, seats: readonly SeatSlot[], seed: number): string {
  const taken = new Set(seats.map((s) => s.displayName?.toLowerCase() ?? ""));
  const own = BOT_NAMES_BY_AVATAR[avatar ?? ""] ?? [];
  const start = Math.abs(Math.floor(seed)) % Math.max(1, own.length);
  const turned = [...own.slice(start), ...own.slice(0, start)];
  return [...turned, ...BOT_NAMES].find((n) => !taken.has(n.toLowerCase())) ?? "Bot";
}

/** A bot never shares a seated person's name: on a clash it takes another name for its face. */
export function renameClashingBots(seats: readonly SeatSlot[], name: string | null): void {
  const key = name?.trim().toLowerCase();
  if (key === undefined || key === "") return;
  for (const slot of seats) {
    if (!slot.bot || slot.displayName?.toLowerCase() !== key) continue;
    slot.displayName = botName(slot.avatar, seats, 0);
  }
}

/**
 * How long a bot thinks before it plays (GDD 8.3): around the configured delay, quicker for a lone
 * legal card, a little longer the more it can choose from. `key` names the decision, so the pause
 * stays the same on every tick that checks it.
 */
export function botThinkMs(baseMs: number, key: string, choices: number): number {
  if (choices <= 1) return Math.round(baseMs * 0.5);
  const spread = 0.6 + 0.6 * unit(key);
  return Math.round(baseMs * spread + 40 * Math.min(choices, 8));
}

/** The bot's own randomness for one decision, apart from the round's deal and draws (ADR-0009). */
export function botRng(seedHex: string, moveCount: number, seat: number): Rng {
  return Xoshiro128StarStar.fromSeed(
    utf8Encode(`bot:${seedHex}:${String(moveCount)}:${String(seat)}`),
  );
}

/** A number in [0, 1) from `key` (FNV-1a). */
function unit(key: string): number {
  let hash = 0x811c9dc5;
  for (let i = 0; i < key.length; i += 1) {
    hash ^= key.charCodeAt(i);
    hash = Math.imul(hash, 0x01000193) >>> 0;
  }
  return hash / 0x100000000;
}

/**
 * A bot's id names its seat. Seats move when a round compacts them or a game with fewer seats
 * takes over, so the ids are set again afterwards and two bots never share one.
 */
export function renumberBots(seats: readonly SeatSlot[]): void {
  seats.forEach((slot, index) => {
    if (slot.bot) slot.playerId = `bot_${String(index)}`;
  });
}

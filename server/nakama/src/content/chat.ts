import emotes from "../../../../content/emotes/v1.json";
import pack from "../../../../content/quick-chat/v1.en.json";

import { BUNDLED_CATALOG } from "./catalog";

/** What a table may say: phrase ids per quick-chat pack and the emote ids (bundled from content). */
export interface ChatContent {
  readonly defaultPack: string;
  /** Whether a table playing `gameId` may send the phrase: one for every game, or one of its own. */
  isPhrase(packId: string, phraseId: string, gameId: string): boolean;
  isEmote(emoteId: string): boolean;
  /** The catalog emote pack an emote belongs to; only its owners may send it (GDD 11.3). */
  emotePack(emoteId: string): string | null;
  /** The packs everyone may send from when a seat's inventory could not be read: the starter packs. */
  readonly freeEmotePacks: readonly string[];
}

/** A phrase's only game, or null when every game's tables may send it. */
const phraseGames = new Map<string, string | null>(
  pack.phrases.map((p) => [p.id, (p as { game?: string }).game ?? null]),
);

function phraseFits(phraseId: string, gameId: string): boolean {
  const game = phraseGames.get(phraseId);
  return game !== undefined && (game === null || game === gameId);
}
const emotePacks = new Map(emotes.emotes.map((e) => [e.id, e.pack]));

export const BUNDLED_CHAT: ChatContent = {
  defaultPack: pack.id,
  isPhrase: (packId, phraseId, gameId) => packId === pack.id && phraseFits(phraseId, gameId),
  isEmote: (emoteId) => emotePacks.has(emoteId),
  emotePack: (emoteId) => emotePacks.get(emoteId) ?? null,
  freeEmotePacks: BUNDLED_CATALOG.items
    .filter((i) => i.category === "emotePack" && i.starter === true)
    .map((i) => i.id),
};

export const QUICK_CHAT_PHRASES = pack.phrases;
export const EMOTES = emotes.emotes;

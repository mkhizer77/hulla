import courtPiece from "../../../../content/presets/rung/courtPiece.json";
import hokm from "../../../../content/presets/rung/hokm.json";
import rung from "../../../../content/presets/rung/rung.json";
import classicPagat from "../../../../content/presets/thulla/classicPagat.json";
import family from "../../../../content/presets/thulla/family.json";
import hardcore from "../../../../content/presets/thulla/hardcore.json";
import relaxed from "../../../../content/presets/thulla/relaxed.json";
import standard from "../../../../content/presets/thulla/standard.json";

import type { RulesSelection } from "@hulla/protocol/generated";

/** A preset as `presets_get` serves it: the content file without its schema pointer. */
export interface Preset {
  readonly id: NonNullable<RulesSelection["preset"]>;
  readonly gameId: RulesSelection["gameId"];
  readonly name: string;
  readonly description: string;
  readonly order: number;
  readonly overrides: Record<string, unknown>;
  readonly settings: NonNullable<RulesSelection["settings"]>;
}

const files = [standard, family, hardcore, classicPagat, relaxed, rung, courtPiece, hokm] as const;

/** Bundled from `content/presets` at build time; `pnpm content:validate` keeps them honest. */
export const PRESETS: readonly Preset[] = [...files]
  .map((file) => ({
    id: file.id as Preset["id"],
    gameId: file.gameId as Preset["gameId"],
    name: file.name,
    description: file.description,
    order: file.order,
    overrides: file.overrides,
    settings: file.settings as Preset["settings"],
  }))
  .sort((a, b) => a.order - b.order);

export function presetsFor(gameId: string): readonly Preset[] {
  return PRESETS.filter((p) => p.gameId === gameId);
}

/**
 * The preset's table settings from content sit under the selection's own (explicit wins).
 * `fallback` is the game's own default preset, for a selection that names none.
 */
export function withPresetSettings(
  selection: RulesSelection,
  fallback: Preset["id"] = "standard",
): RulesSelection {
  const preset = presetsFor(selection.gameId).find((p) => p.id === (selection.preset ?? fallback));
  const merged = { ...(preset?.settings ?? {}), ...(selection.settings ?? {}) };
  return Object.keys(merged).length === 0 ? selection : { ...selection, settings: merged };
}

/**
 * The rule set a Rung Quick Play ticket asked for (Rung design 4): one of Rung's presets, else the
 * Rung rule set. Tickets name it as the `preset` property and search for it, so a group agrees; a
 * group that does not (an older client without the property) plays the Rung rule set.
 */
export function rungQuickPreset(asked: readonly (string | undefined)[]): Preset["id"] {
  const ids = new Set<string>(presetsFor("rung").map((p) => p.id));
  const first = asked[0];
  return first !== undefined && ids.has(first) && asked.every((p) => p === first)
    ? (first as Preset["id"])
    : "rung";
}

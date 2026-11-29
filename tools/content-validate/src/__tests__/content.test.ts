import { cpSync, mkdtempSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

import { describe, expect, it } from "vitest";

import { cardWordsIn, validateContentTree } from "../content";

const contentDir = join(import.meta.dirname, "..", "..", "..", "..", "content");
const schemaPath = join(
  import.meta.dirname,
  "..",
  "..",
  "..",
  "content-schemas",
  "preset.schema.json",
);

function tree(files: Record<string, unknown>): string {
  const dir = mkdtempSync(join(tmpdir(), "hulla-content-"));
  for (const [name, doc] of Object.entries(files)) {
    mkdirSync(join(dir, "presets", "thulla"), { recursive: true });
    writeFileSync(
      join(dir, "presets", "thulla", name),
      typeof doc === "string" ? doc : JSON.stringify(doc),
    );
  }
  return dir;
}

describe("content validation", () => {
  it("accepts the repository's content", () => {
    expect(validateContentTree(contentDir)).toEqual([]);
  });

  it("reports a preset outside the rules schema, one that drifts from the engine, bad JSON and a missing schema", () => {
    const base = {
      schema: schemaPath,
      id: "family",
      version: 1,
      gameId: "thulla",
      name: "preset.family.name",
      description: "preset.family.description",
      order: 1,
      settings: {},
    };
    const problems = validateContentTree(
      tree({
        "outside.json": { ...base, overrides: { handTaking: "leaderOnly", deckCount: 9 } },
        "drift.json": { ...base, overrides: {} },
        "broken.json": "{",
        "noschema.json": { id: "standard" },
        "badsettings.json": {
          ...base,
          overrides: { handTaking: "leaderOnly" },
          settings: { turnTimerSeconds: 7 },
        },
      }),
    );
    expect(problems.some((p) => p.includes("outside.json") && p.includes("rules schema"))).toBe(
      true,
    );
    expect(
      problems.some((p) => p.includes("drift.json") && p.includes("THULLA_PRESETS.family")),
    ).toBe(true);
    expect(problems.some((p) => p.includes("broken.json") && p.includes("not JSON"))).toBe(true);
    expect(problems.some((p) => p.includes("noschema.json") && p.includes('"schema"'))).toBe(true);
    expect(problems.some((p) => p.includes("badsettings.json"))).toBe(true);
  });

  it("requires an id and an integer version on every file", () => {
    const dir = tree({
      "noversion.json": {
        schema: schemaPath,
        id: "standard",
        gameId: "thulla",
        name: "preset.standard.name",
        description: "preset.standard.description",
        order: 0,
        overrides: {},
        settings: {},
      },
    });
    const problems = validateContentTree(dir);
    expect(problems.some((p) => p.includes('no integer "version" field'))).toBe(true);
  });
  it("the quick-chat pack has Rung lines for every Rung moment and keeps shared courtesy lines", () => {
    const pack = JSON.parse(readFileSync(join(contentDir, "quick-chat", "v1.en.json"), "utf8")) as {
      phrases: { id: string; context: string; game?: string }[];
    };
    const rung = pack.phrases.filter((p) => p.game === "rung");
    expect(rung.length).toBeGreaterThanOrEqual(16);
    for (const context of [
      "called",
      "kaat_made",
      "kaat_taken",
      "pile_taken",
      "pile_lost",
      "one_more",
      "court",
      "deal_won",
      "deal_lost",
    ]) {
      expect(rung.filter((p) => p.context === context).length).toBeGreaterThanOrEqual(2);
    }
    const shared = pack.phrases.filter((p) => p.game === undefined);
    expect(shared.filter((p) => p.context === "any").length).toBeGreaterThanOrEqual(3);
    expect(shared.some((p) => p.context === "round_end")).toBe(true);
    expect(shared.some((p) => p.context === "opponent_slow")).toBe(true);
  });

  it("no phrase a Rung table may send names a suit, a rank or a card", () => {
    const pack = JSON.parse(readFileSync(join(contentDir, "quick-chat", "v1.en.json"), "utf8")) as {
      phrases: { id: string; roman: string; translation: string; game?: string }[];
    };
    for (const phrase of pack.phrases.filter((p) => p.game !== "thulla")) {
      expect([phrase.id, cardWordsIn(phrase.roman)]).toEqual([phrase.id, []]);
      expect([phrase.id, cardWordsIn(phrase.translation)]).toEqual([phrase.id, []]);
    }
    expect(cardWordsIn("Hukum chalao")).toEqual(["hukum"]);
    expect(cardWordsIn("Play the King of hearts, or a 10")).toEqual(["king", "hearts", "10"]);
    expect(cardWordsIn("I'm taking it, thinking, clubbing")).toEqual([]);
  });

  it("reports a Rung or shared phrase that names a card, and a phrase id used twice", () => {
    const dir = mkdtempSync(join(tmpdir(), "hulla-chat-"));
    mkdirSync(join(dir, "quick-chat"));
    const phrase = { tab: "rung", context: "any" };
    writeFileSync(
      join(dir, "quick-chat", "v1.en.json"),
      JSON.stringify({
        schema: join(contentDir, "..", "tools", "content-schemas", "quick-chat.schema.json"),
        id: "v1",
        version: 1,
        locale: "en",
        phrases: [
          { ...phrase, id: "R01", roman: "Paan chalao", translation: "Go on", game: "rung" },
          { ...phrase, id: "R02", roman: "Chalo", translation: "Play the ace" },
          { ...phrase, id: "T01", roman: "Hukum chalao", translation: "Spades", game: "thulla" },
          { ...phrase, id: "T01", roman: "Chalo", translation: "Go on" },
        ],
      }),
    );
    const problems = validateContentTree(dir);
    expect(problems).toHaveLength(3);
    expect(problems.some((p) => p.includes("R01") && p.includes("paan"))).toBe(true);
    expect(problems.some((p) => p.includes("R02") && p.includes("ace"))).toBe(true);
    expect(problems.some((p) => p.includes("T01 appears twice"))).toBe(true);
  });

  it("reports ranked leagues that fall back and rewards that are not earn-only", () => {
    const dir = mkdtempSync(join(tmpdir(), "hulla-ranked-"));
    for (const folder of ["ranked", "catalog", "avatars"]) {
      cpSync(join(contentDir, folder), join(dir, folder), { recursive: true });
    }
    const path = join(dir, "ranked", "v1.json");
    const ranked = JSON.parse(readFileSync(path, "utf8")) as {
      schema: string;
      leagues: { minRating: number; reward: { items?: string[]; frame?: string } }[];
    };
    ranked.schema = join(contentDir, "..", "tools", "content-schemas", "ranked.schema.json");
    const [first, second] = ranked.leagues;
    if (first === undefined || second === undefined) throw new Error("no leagues");
    first.minRating = 5000;
    second.reward.items = ["back_classic_red"];
    second.reward.frame = "f01";
    writeFileSync(path, JSON.stringify(ranked));
    const problems = validateContentTree(dir).filter((p) => p.startsWith("ranked"));
    expect(problems).toHaveLength(3);
    expect(problems.some((p) => p.includes("starts below"))).toBe(true);
    expect(problems.some((p) => p.includes("back_classic_red"))).toBe(true);
    expect(problems.some((p) => p.includes("f01"))).toBe(true);
  });
});

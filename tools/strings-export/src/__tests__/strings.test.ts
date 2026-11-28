import { readFileSync } from "node:fs";
import { join } from "node:path";

import { describe, expect, it } from "vitest";

import { problemsOf, unityTable, type StringsFile } from "../export";
import { format } from "../format";
import { argumentsOf, IcuError, parse } from "../icu";
import { toSmart } from "../smart";

const english = JSON.parse(
  readFileSync(
    join(import.meta.dirname, "..", "..", "..", "..", "content", "strings", "en.json"),
    "utf8",
  ),
) as StringsFile;

const cards = "{0, plural, one {# card} other {# cards}}";

describe("the ICU subset", () => {
  it("parses text, arguments, numbers, plurals and selects", () => {
    expect(argumentsOf(parse("Join {0}'s table ({1} open)"))).toEqual(["0", "1"]);
    expect(argumentsOf(parse(`{g, select, a {A} other {B}} and ${cards}`))).toEqual(["g", "0"]);
    expect(parse("{0, number, integer} coins")[0]).toEqual({
      type: "number",
      name: "0",
      style: "integer",
    });
    expect(parse("It''s '{literal}'")).toEqual([{ type: "text", value: "It's {literal}" }]);
  });

  it("refuses what the tables do not allow", () => {
    for (const bad of [
      "{0, plural, one {x}}",
      "{0, plural, =0 {none} other {x}}",
      "{0, date}",
      "{0, number, percent}",
      "{bad name}",
      "unclosed {0",
      "stray }",
      "{0, select, a {x} a {y} other {z}}",
    ]) {
      expect(() => parse(bad), bad).toThrow(IcuError);
    }
  });

  it("formats English as the client shows it", () => {
    expect(format(parse(cards), { 0: 1 })).toBe("1 card");
    expect(format(parse(cards), { 0: 3 })).toBe("3 cards");
    expect(format(parse("{0, number, integer} coins"), { 0: 12500 })).toBe("12,500 coins");
    expect(format(parse("{g, select, a {Ay} other {Oh}}"), { g: "a" })).toBe("Ay");
  });
});

describe("Smart Strings for the Unity tables", () => {
  it("turns plurals, selects and numbers into Smart Strings", () => {
    expect(toSmart(parse(cards), "en")).toEqual({
      text: "{0:plural:{} card|{} cards}",
      smart: true,
    });
    expect(toSmart(parse("{0, number, integer} coins"), "en").text).toBe("{0:N0} coins");
    expect(toSmart(parse("{g, select, a {A|1} b {B} other {C}}"), "en").text).toBe(
      "{g:choose(a|b):A\\|1|B|C}",
    );
    expect(toSmart(parse("Plain text"), "en")).toEqual({ text: "Plain text", smart: false });
    expect(toSmart(parse("'{x}' {0}"), "en").text).toBe("\\{x\\} {0}");
  });

  it("uses each locale's plural categories in CLDR order", () => {
    const message = parse("{0, plural, one {one} few {few} other {other}}");
    expect(toSmart(message, "ur").text).toBe("{0:plural:one|other}");
    expect(toSmart(message, "ar").text).toBe("{0:plural:other|one|other|few|other|other}");
  });
});

describe("content/strings", () => {
  it("English parses, and every key is well formed", () => {
    expect(problemsOf(english, null)).toEqual([]);
    expect(unityTable(english).entries.length).toBe(Object.keys(english.strings).length);
  });

  it("a translation must keep the English arguments and keys", () => {
    const ur: StringsFile = {
      locale: "ur",
      strings: { "ui.back": "واپس", "ui.join_friend_table": "{0} کی میز", "ui.nope": "x" },
    };
    const problems = problemsOf(ur, english);
    expect(problems.some((p) => p.includes("ui.join_friend_table"))).toBe(true);
    expect(problems.some((p) => p.includes("ui.nope is not an English key"))).toBe(true);
    expect(problems.some((p) => p.includes("ui.back"))).toBe(false);
  });
});

describe("content keys", () => {
  it("every name, description and title in content has English", async () => {
    const { contentKeyProblems } = await import("../check");
    expect(
      contentKeyProblems(join(import.meta.dirname, "..", "..", "..", "..", "content"), english),
    ).toEqual([]);
    const partial: StringsFile = { locale: "en", strings: { "ui.back": "Back" } };
    expect(
      contentKeyProblems(join(import.meta.dirname, "..", "..", "..", "..", "content"), partial)
        .length,
    ).toBeGreaterThan(50);
  });
});

describe("the hard-coded text lint", () => {
  it("tells text from ids, keys, classes and formats", async () => {
    const { isUserText, literalsOf } = await import("../lint");
    for (const ok of [
      "ui.back",
      "chip--on",
      "nav-home",
      "N0",
      "7S",
      "handTaking",
      "SDK_INT",
      "android.os.Build$VERSION",
      "hulla://r/x",
      " · ",
      "",
    ]) {
      expect(isUserText(ok), ok).toBe(false);
    }
    for (const bad of ["Back", "Play again", "d h", "Resets in 3d"])
      expect(isUserText(bad), bad).toBe(true);
    expect(literalsOf('label.text = "Hello" + x; // "not this"')).toEqual(["Hello"]);
    expect(literalsOf('var s = $"{n}d {h}h";')).toEqual(["d h"]);
    expect(literalsOf('var q = @"a ""b""";')).toEqual(['a "b"']);
  });

  it("the Unity client has no hard-coded text and spells only known keys", async () => {
    const { hardcodedText, unknownKeys } = await import("../lint");
    const unity = join(import.meta.dirname, "..", "..", "..", "..", "apps", "unity", "Hulla");
    expect(hardcodedText(unity)).toEqual([]);
    expect(unknownKeys(unity, new Set(Object.keys(english.strings)))).toEqual([]);
  });
});

describe("pseudo-locales and mirroring", () => {
  it("en-XA accents, grows by 30% and brackets; ar-XB is right-to-left", async () => {
    const { pseudoTables } = await import("../export");
    const [accented, mirrored] = pseudoTables({
      locale: "en",
      strings: { "ui.back": "Back", "ui.n": cards },
    });
    expect(accented?.entries.find((e) => e.key === "ui.back")?.text).toBe("[Båçk ·]");
    expect(accented?.entries.find((e) => e.key === "ui.n")?.text).toContain(
      "{0:plural:{} çård|{} çårds}",
    );
    expect(accented?.rtl).toBe(false);
    expect(mirrored?.rtl).toBe(true);
    expect(mirrored?.entries.find((e) => e.key === "ui.back")?.text).toBe("Back");
  });

  it("every row and side-aligned rule gets an .rtl twin", async () => {
    const { rtlStyles } = await import("../rtl");
    const css = rtlStyles({
      "a.uss":
        ".row, .b { flex-direction: row; } .col { flex-direction: column; } .t { -unity-text-align: middle-left; } .c { -unity-text-align: middle-center; }",
    });
    expect(css).toContain(".rtl .row,\n.rtl .b {\n    flex-direction: row-reverse;\n}");
    expect(css).not.toContain(".rtl .col");
    expect(css).toContain(".rtl .t {\n    -unity-text-align: middle-right;\n}");
    expect(css).toContain(".rtl .c {\n    -unity-text-align: middle-center;\n}");
    expect(css.indexOf(".rtl .unity-label")).toBeLessThan(css.indexOf(".rtl .c"));
  });

  it("text size: every Basant font size gets a larger twin per step, small text by the full factor", async () => {
    const { scaledSize, textSizeStyles } = await import("../textsize");
    expect(scaledSize(30, 2)).toBe(60);
    expect(scaledSize(30, 1.25)).toBe(38);
    expect(scaledSize(96, 2)).toBe(128);
    expect(scaledSize(46, 1.5)).toBe(60);
    const css = textSizeStyles(
      ".skin--basant .a, .skin--basant .b:hover { font-size: 30px; color: red; } .skin--basant .hidden { font-size: 1px; } .skin--basant .hand .card__rank { font-size: 52px; } .skin--basant .segment__item { font-size: 44px; } .other { font-size: 30px; }",
    );
    expect(css).toContain(
      ".text--200.skin--basant .a,\n.text--200.skin--basant .b:hover {\n    font-size: 60px;\n}",
    );
    expect(css).toContain(".text--125.skin--basant .a");
    // Hidden text, card faces and words on plates keep their size, with a twin so they still win.
    expect(css).toContain(".text--200.skin--basant .hidden {\n    font-size: 1px;\n}");
    expect(css).toContain(".text--200.skin--basant .hand .card__rank {\n    font-size: 52px;\n}");
    expect(css).toContain(".text--150.skin--basant .segment__item {\n    font-size: 44px;\n}");
    expect(css).not.toContain(".other");
  });
});

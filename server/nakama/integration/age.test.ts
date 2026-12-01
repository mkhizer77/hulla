import { afterAll, describe, expect, it } from "vitest";

import { NAKAMA_HOST, rpc, scriptedClient, type ScriptedClient } from "./nakama-client";

describe.skipIf(NAKAMA_HOST === undefined)("age_set against Nakama (GDD 24.6, OQ-076)", () => {
  const clients: ScriptedClient[] = [];
  afterAll(() => {
    for (const c of clients) c.close();
  });

  it("applies the limits to the age given, refuses under 13 and still takes a birth year", async () => {
    const suffix = `${String(Date.now())}age`;
    const [teen, seventeen, kid, old] = await Promise.all(
      ["a15", "a17", "a12", "ayear"].map((n) => scriptedClient(n, suffix)),
    );
    if (teen === undefined || seventeen === undefined || kid === undefined || old === undefined) {
      throw new Error("clients");
    }
    clients.push(teen, seventeen, kid, old);
    expect(await rpc(teen, "age_set", { age: 15 })).toMatchObject({
      ok: true,
      strangersLocked: true,
      personalisedAds: false,
    });
    expect(await rpc(seventeen, "age_set", { age: 17 })).toMatchObject({
      ok: true,
      strangersLocked: false,
      personalisedAds: false,
    });
    expect(await rpc(seventeen, "age_set", { age: 18 })).toMatchObject({
      ok: false,
      error: { code: "profile.age_locked" },
    });
    expect(await rpc(kid, "age_set", { age: 12 })).toMatchObject({
      ok: false,
      error: { code: "profile.too_young" },
    });
    expect(await rpc(kid, "age_get", {})).toMatchObject({ ok: true, known: false });
    expect(await rpc(old, "age_set", { birthYear: 1990 })).toMatchObject({
      ok: true,
      personalisedAds: true,
    });
  }, 60_000);
});

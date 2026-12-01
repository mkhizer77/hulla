import { describe, expect, it } from "vitest";

import { tableMatchInit, tableMatchJoin, tableMatchJoinAttempt } from "../games/table_match";
import { rpcAvatarPhotoClear, rpcAvatarPhotoGet, rpcAvatarPhotoSet } from "../rpc/avatar_photos";
import { rpcReportCreate } from "../rpc/moderation";
import { rpcTableListFriends } from "../rpc/presence";
import { rpcProfileGet } from "../rpc/profile";
import {
  jpegSize,
  nkPhotoStore,
  PHOTO_HIDES_TO_LOCK,
  PHOTO_MAX_BYTES,
  validatePhoto,
} from "../services/avatar_photos";
import { nkBlockStore } from "../services/blocks";
import { base64 } from "../services/bytes";
import { nkPresenceStore, seatTaken } from "../services/presence";
import { bootstrapProfile, nkProfileStore } from "../services/profiles";

import { fakeDispatcher, nkPresence } from "./fake-match";
import { fakeLogger, memoryNk, type MemoryNk } from "./fake-nk";

type Json = Record<string, unknown>;
const parse = (s: string): Json => JSON.parse(s) as Json;
const log = fakeLogger();
const T0 = Date.UTC(2026, 11, 1, 12);
const rng = { nextUint32: () => 7, nextInt: (n: number) => 7 % n };
const ctxFor = (userId: string): nkruntime.Context =>
  ({ userId, username: `user_${userId}`, env: {} }) as unknown as nkruntime.Context;

/** A JPEG header with a frame of the given size and some filler, enough for the server's checks. */
function fakeJpeg(width: number, height: number, filler = 64, seed = 1): Uint8Array {
  const app0 = [0xff, 0xe0, 0x00, 0x10, 0x4a, 0x46, 0x49, 0x46, 0, 1, 1, 0, 0, 1, 0, 1, 0, 0];
  const sof = [0xff, 0xc0, 0x00, 0x11, 8, height >> 8, height & 255, width >> 8, width & 255, 3];
  const components = [1, 0x22, 0, 2, 0x11, 1, 3, 0x11, 1];
  const body = Array.from({ length: filler }, (_, i) => (i * seed + 13) & 0x7f);
  return new Uint8Array([0xff, 0xd8, ...app0, ...sof, ...components, ...body, 0xff, 0xd9]);
}

const photoPayload = (seed = 1, source = "upload"): string =>
  JSON.stringify({ jpeg: base64(fakeJpeg(256, 256, 64, seed)), source });

function world(): MemoryNk {
  const m = memoryNk();
  const store = nkProfileStore(m.nk, log);
  for (const userId of ["owner", "friend", "stranger", "mate", "other"]) {
    bootstrapProfile(store, rng, userId, `user_${userId}`, T0);
  }
  m.nk.friendsAdd("owner", "user_owner", ["friend"], [], {});
  m.nk.friendsAdd("friend", "user_friend", ["owner"], [], {});
  expect(parse(rpcAvatarPhotoSet(ctxFor("owner"), log, m.nk, photoPayload()))).toMatchObject({
    ok: true,
  });
  return m;
}

function seen(m: MemoryNk, viewer: string, owner = "owner"): boolean {
  const out = parse(
    rpcAvatarPhotoGet(ctxFor(viewer), log, m.nk, JSON.stringify({ userIds: [owner] })),
  ) as { ok: boolean; photos: { userId: string }[] };
  expect(out.ok).toBe(true);
  return out.photos.some((p) => p.userId === owner);
}

function seatBoth(m: MemoryNk, mode: "private" | "public", a: string, b: string): string {
  const matchId = m.nk.matchCreate("hulla_table", { code: "PHOTO2", gameId: "thulla", mode });
  const presence = nkPresenceStore(m.nk);
  seatTaken(presence, a, matchId, T0);
  seatTaken(presence, b, matchId, T0);
  return matchId;
}

describe("photo avatars: the image (OQ-074)", () => {
  it("reads the frame size and accepts only square JPEGs of 64 to 512 px under the cap", () => {
    expect(jpegSize(fakeJpeg(256, 256))).toEqual({ width: 256, height: 256 });
    expect(jpegSize(new Uint8Array([0x89, 0x50, 0x4e, 0x47]))).toBeNull();
    const encode = (bytes: Uint8Array): string => base64(bytes);
    expect(validatePhoto(encode(fakeJpeg(256, 256))).ok).toBe(true);
    expect(validatePhoto(encode(fakeJpeg(256, 200))).ok).toBe(false);
    expect(validatePhoto(encode(fakeJpeg(32, 32))).ok).toBe(false);
    expect(validatePhoto(encode(fakeJpeg(1024, 1024))).ok).toBe(false);
    expect(validatePhoto(encode(fakeJpeg(256, 256, PHOTO_MAX_BYTES))).ok).toBe(false);
    expect(validatePhoto(encode(new Uint8Array([0x89, 0x50, 0x4e, 0x47, 1, 2, 3, 4]))).ok).toBe(
      false,
    );
  });

  it("names the photo by its hash, so a new one gets a new version and clearing removes it", () => {
    const m = world();
    const first = nkPhotoStore(m.nk).read("owner")?.version;
    expect(first).toMatch(/^[a-f0-9]{12}$/);
    rpcAvatarPhotoSet(ctxFor("owner"), log, m.nk, photoPayload(2, "google"));
    const second = nkPhotoStore(m.nk).read("owner");
    expect(second?.version).not.toBe(first);
    expect(second?.source).toBe("google");
    expect(parse(rpcAvatarPhotoClear(ctxFor("owner"), log, m.nk))).toEqual({ ok: true });
    expect(seen(m, "owner")).toBe(false);
  });

  it("refuses anything the schema does not allow", () => {
    const m = world();
    const bad = parse(
      rpcAvatarPhotoSet(ctxFor("owner"), log, m.nk, JSON.stringify({ jpeg: "abc", source: "x" })),
    );
    expect(bad).toMatchObject({ ok: false, error: { code: "table.invalid_payload" } });
    const tall = JSON.stringify({ jpeg: base64(fakeJpeg(256, 300)), source: "upload" });
    expect(parse(rpcAvatarPhotoSet(ctxFor("owner"), log, m.nk, tall))).toMatchObject({
      ok: false,
      error: { code: "profile.photo_invalid" },
    });
  });
});

describe("photo avatars: who may see a photo (OQ-074)", () => {
  it("shows the photo to the owner and to friends", () => {
    const m = world();
    expect(seen(m, "owner")).toBe(true);
    expect(seen(m, "friend")).toBe(true);
  });

  it("hides the photo from strangers", () => {
    const m = world();
    expect(seen(m, "stranger")).toBe(false);
  });

  it("shows the photo to a player seated in the same private room", () => {
    const m = world();
    seatBoth(m, "private", "owner", "mate");
    expect(seen(m, "mate")).toBe(true);
    expect(seen(m, "stranger")).toBe(false);
  });

  it("hides the photo at a public table, even from the player in the next seat", () => {
    const m = world();
    seatBoth(m, "public", "owner", "mate");
    expect(seen(m, "mate")).toBe(false);
  });

  it("hides the photo once the room is gone or the two sit at different rooms", () => {
    const m = world();
    seatBoth(m, "private", "owner", "other");
    const elsewhere = m.nk.matchCreate("hulla_table", { code: "PHOTO3", mode: "private" });
    seatTaken(nkPresenceStore(m.nk), "mate", elsewhere, T0);
    expect(seen(m, "mate")).toBe(false);
  });

  it("never crosses a block, even between friends", () => {
    const m = world();
    nkBlockStore(m.nk).write("owner", { blocked: ["friend"], blockedBy: [] });
    expect(seen(m, "friend")).toBe(false);
  });

  it("puts the photo on the profile card for friends only", () => {
    const m = world();
    const asFriend = parse(
      rpcProfileGet(ctxFor("friend"), log, m.nk, JSON.stringify({ userId: "owner" })),
    );
    const asStranger = parse(
      rpcProfileGet(ctxFor("stranger"), log, m.nk, JSON.stringify({ userId: "owner" })),
    );
    expect((asFriend["profile"] as Json)["photo"]).toMatch(/^[a-f0-9]{12}$/);
    expect(asStranger["profile"] as Json).not.toHaveProperty("photo");
  });

  it("puts the photo on the friends list", () => {
    const m = world();
    const out = parse(rpcTableListFriends(ctxFor("friend"), log, m.nk)) as {
      friends: { userId: string; photo: string | null }[];
    };
    expect(out.friends.find((f) => f.userId === "owner")?.photo).toMatch(/^[a-f0-9]{12}$/);
  });
});

describe("photo avatars: at the table (OQ-074)", () => {
  function seatsAt(mode: "private" | "public"): { photo?: string }[] {
    const m = world();
    const ctx = { matchId: "m1.n1", env: {} } as unknown as nkruntime.Context;
    const d = fakeDispatcher();
    let state = tableMatchInit(ctx, log, m.nk, { code: "ABCDEF", gameId: "thulla", mode }).state;
    for (const [i, userId] of ["owner", "stranger"].entries()) {
      const presence = { ...nkPresence(i), userId };
      state =
        tableMatchJoinAttempt(ctx, log, m.nk, d.dispatcher, 1, state, presence, {})?.state ?? state;
      state = tableMatchJoin(ctx, log, m.nk, d.dispatcher, 1, state, [presence])?.state ?? state;
    }
    const sent = d.broadcasts.filter((b) => b.envelope.type === "table_state");
    const last = sent[sent.length - 1]?.envelope.payload as { seats: { photo?: string }[] };
    return last.seats;
  }

  it("carries the photo on the seat in a private room", () => {
    expect(seatsAt("private")[0]?.photo).toMatch(/^[a-f0-9]{12}$/);
  });

  it("leaves it off at a public table, where the preset face shows", () => {
    expect(seatsAt("public")[0]).not.toHaveProperty("photo");
  });
});

describe("photo avatars: reports (OQ-074)", () => {
  it("hides the photo for everyone on a profile report, and the owner is told", () => {
    const m = world();
    rpcReportCreate(
      ctxFor("friend"),
      log,
      m.nk,
      JSON.stringify({ userId: "owner", reason: "inappropriate_profile" }),
    );
    expect(seen(m, "friend")).toBe(false);
    expect(seen(m, "owner")).toBe(true);
    const own = parse(rpcProfileGet(ctxFor("owner"), log, m.nk, ""));
    expect(own["profile"]).toMatchObject({ photoHidden: true });
  });

  it("does not hide it for a report about something else", () => {
    const m = world();
    rpcReportCreate(
      ctxFor("friend"),
      log,
      m.nk,
      JSON.stringify({ userId: "owner", reason: "spam" }),
    );
    expect(seen(m, "friend")).toBe(true);
  });

  it("shows a new photo again, and locks photos after repeated hides", () => {
    const m = world();
    for (let i = 0; i < PHOTO_HIDES_TO_LOCK; i += 1) {
      rpcReportCreate(
        ctxFor("friend"),
        log,
        m.nk,
        JSON.stringify({ userId: "owner", reason: "inappropriate_profile" }),
      );
      const again = parse(rpcAvatarPhotoSet(ctxFor("owner"), log, m.nk, photoPayload(i + 5)));
      if (i < PHOTO_HIDES_TO_LOCK - 1) {
        expect(again).toMatchObject({ ok: true });
        expect(seen(m, "friend")).toBe(true);
      } else {
        expect(again).toMatchObject({ ok: false, error: { code: "profile.photo_locked" } });
      }
    }
  });
});

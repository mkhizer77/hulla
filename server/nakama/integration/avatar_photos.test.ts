import { Client } from "@heroiclabs/nakama-js";
import { afterAll, describe, expect, it } from "vitest";

import {
  NAKAMA_HOST,
  NAKAMA_PORT,
  rpc,
  SERVER_KEY,
  scriptedClient,
  type ScriptedClient,
} from "./nakama-client";

import type { Profile } from "@hulla/protocol/generated";

interface PhotosResponse {
  readonly ok: boolean;
  readonly photos?: { userId: string; version: string; jpeg: string }[];
}

/** A JPEG header with a 256 px square frame: what the server checks before it stores a photo. */
function jpegBase64(seed: number): string {
  const head = [
    0xff, 0xd8, 0xff, 0xe0, 0x00, 0x10, 0x4a, 0x46, 0x49, 0x46, 0, 1, 1, 0, 0, 1, 0, 1, 0, 0,
  ];
  const sof = [0xff, 0xc0, 0x00, 0x11, 8, 1, 0, 1, 0, 3, 1, 0x22, 0, 2, 0x11, 1, 3, 0x11, 1];
  const body = Array.from({ length: 200 }, (_, i) => (i * seed + 3) & 0x7f);
  return Buffer.from([...head, ...sof, ...body, 0xff, 0xd9]).toString("base64");
}

describe.skipIf(NAKAMA_HOST === undefined)("photo avatars against Nakama (OQ-074)", () => {
  const clients: ScriptedClient[] = [];
  afterAll(() => {
    for (const c of clients) c.close();
  });

  it("stores a photo and shows it to the owner and friends, never to a stranger", async () => {
    const suffix = String(Date.now());
    const ali = await scriptedClient("pa", suffix);
    const sara = await scriptedClient("ps", suffix);
    const zain = await scriptedClient("pz", suffix);
    clients.push(ali, sara, zain);
    const aliId = ali.session.user_id ?? "";
    const saraId = sara.session.user_id ?? "";

    const set = await rpc<{ ok: boolean; photo?: string }>(ali, "avatar_photo_set", {
      jpeg: jpegBase64(1),
      source: "upload",
    });
    expect(set.ok, JSON.stringify(set)).toBe(true);
    expect(set.photo).toMatch(/^[a-f0-9]{12}$/);
    const own = await rpc<PhotosResponse>(ali, "avatar_photo_get", { userIds: [aliId] });
    expect(own.photos?.[0]?.jpeg).toBe(jpegBase64(1));

    const asStranger = await rpc<PhotosResponse>(zain, "avatar_photo_get", { userIds: [aliId] });
    expect(asStranger).toEqual({ ok: true, photos: [] });

    const api = new Client(SERVER_KEY, NAKAMA_HOST ?? "", NAKAMA_PORT, false);
    await api.addFriends(ali.session, [saraId]);
    await api.addFriends(sara.session, [aliId]);
    const asFriend = await rpc<PhotosResponse>(sara, "avatar_photo_get", { userIds: [aliId] });
    expect(asFriend.photos?.map((p) => p.version)).toEqual([set.photo]);
    const card = await rpc<{ ok: boolean; profile?: Profile }>(sara, "profile_get", {
      userId: aliId,
    });
    expect(card.profile?.photo).toBe(set.photo);

    const reported = await rpc<{ ok: boolean }>(sara, "report_create", {
      userId: aliId,
      reason: "inappropriate_profile",
    });
    expect(reported.ok).toBe(true);
    expect(await rpc<PhotosResponse>(sara, "avatar_photo_get", { userIds: [aliId] })).toEqual({
      ok: true,
      photos: [],
    });
    const mine = await rpc<{ ok: boolean; profile?: Profile }>(ali, "profile_get", {});
    expect(mine.profile).toMatchObject({ photo: set.photo, photoHidden: true });

    expect(await rpc<{ ok: boolean }>(ali, "avatar_photo_clear", {})).toEqual({ ok: true });
    expect(await rpc<PhotosResponse>(ali, "avatar_photo_get", { userIds: [aliId] })).toEqual({
      ok: true,
      photos: [],
    });
  });

  it("refuses a picture that is not a small square JPEG", async () => {
    const pic = await scriptedClient("pb", String(Date.now()));
    clients.push(pic);
    const png = Buffer.from([
      0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0, 0, 0, 0, 0, 0, 0, 0,
    ]);
    const refused = await rpc<{ ok: boolean; error?: { code: string } }>(pic, "avatar_photo_set", {
      jpeg: png.toString("base64"),
      source: "google",
    });
    expect(refused).toMatchObject({ ok: false, error: { code: "profile.photo_invalid" } });
  });
});

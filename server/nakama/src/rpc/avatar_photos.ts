import { createChecks } from "@hulla/protocol/generated";
import { ErrorCodes, ruleError } from "@hulla/shared-ts";

import { log } from "../infra/log";
import {
  clearPhoto,
  getPhotos,
  nkPhotoStore,
  setPhoto,
  type PhotoAccess,
  type PhotoSource,
} from "../services/avatar_photos";
import { isBlockedEitherWay, nkBlockStore } from "../services/blocks";
import { nkPresenceStore, parseLabel } from "../services/presence";
import { nkAreFriends } from "../services/profiles";

function parse(payload: string): Record<string, unknown> | null {
  try {
    const parsed: unknown = payload === "" ? {} : JSON.parse(payload);
    return typeof parsed === "object" && parsed !== null && !Array.isArray(parsed)
      ? (parsed as Record<string, unknown>)
      : null;
  } catch {
    return null;
  }
}

const invalid = (): string =>
  JSON.stringify({
    ok: false,
    error: ruleError(ErrorCodes.table.invalidPayload, { reason: "schema" }),
  });

/** Friends, blocks and seats as Nakama holds them. */
export function nkPhotoAccess(nk: nkruntime.Nakama, logger: nkruntime.Logger): PhotoAccess {
  const blocks = nkBlockStore(nk);
  const presence = nkPresenceStore(nk);
  return {
    isFriend: (viewerId, ownerId) => nkAreFriends(nk, viewerId, ownerId),
    // Each side's record, so a block counts even where only one side was written.
    isBlockedEitherWay: (viewerId, ownerId) =>
      isBlockedEitherWay(blocks, viewerId, ownerId) ||
      isBlockedEitherWay(blocks, ownerId, viewerId),
    samePrivateRoom(viewerId, ownerId) {
      const records = presence.readMany([viewerId, ownerId]);
      const mine = records.get(viewerId)?.table?.matchId ?? null;
      if (mine === null || records.get(ownerId)?.table?.matchId !== mine) return false;
      try {
        const match = nk.matchGet(mine);
        const label = match === null ? null : parseLabel(match.label);
        return label !== null && label.mode === "private" && label.status !== "closed";
      } catch (error: unknown) {
        log.warn(logger, "photo room not read", { error: String(error) });
        return false;
      }
    },
  };
}

/** `{ jpeg, source }`: the caller's photo, a square JPEG of 64 to 512 px and at most 48 KB. */
export function rpcAvatarPhotoSet(
  ctx: nkruntime.Context,
  logger: nkruntime.Logger,
  nk: nkruntime.Nakama,
  payload: string,
): string {
  const input = parse(payload);
  if (input === null || !createChecks().avatarPhotoSet(input)) return invalid();
  const response = setPhoto(
    nkPhotoStore(nk),
    ctx.userId ?? null,
    input["jpeg"] as string,
    input["source"] as PhotoSource,
    Date.now(),
  );
  if (response.ok) log.info(logger, "photo set", { source: String(input["source"]) });
  return JSON.stringify(response);
}

/** Back to the preset face. */
export function rpcAvatarPhotoClear(
  ctx: nkruntime.Context,
  _logger: nkruntime.Logger,
  nk: nkruntime.Nakama,
): string {
  return JSON.stringify(clearPhoto(nkPhotoStore(nk), ctx.userId ?? null, Date.now()));
}

/** `{ userIds }`: the photos among them the caller may see (OQ-074). */
export function rpcAvatarPhotoGet(
  ctx: nkruntime.Context,
  logger: nkruntime.Logger,
  nk: nkruntime.Nakama,
  payload: string,
): string {
  const input = parse(payload);
  if (input === null || !createChecks().avatarPhotoGet(input)) return invalid();
  return JSON.stringify(
    getPhotos(
      nkPhotoStore(nk),
      nkPhotoAccess(nk, logger),
      ctx.userId ?? null,
      input["userIds"] as string[],
    ),
  );
}

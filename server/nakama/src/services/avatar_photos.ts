import { bytesToHex, ErrorCodes, err, ok, ruleError, sha256 } from "@hulla/shared-ts";

import { base64, fromBase64 } from "./bytes";

import type { Result, RuleError } from "@hulla/shared-ts";

/**
 * Photo avatars (OQ-074): one small square JPEG per account, from the phone's gallery or the
 * player's Facebook or Google picture. Players can be 13, so a photo shows only to the owner, their
 * friends and the people seated in the same private room; everyone else, and every public or
 * ranked table, sees the preset face. A report for the profile hides the photo for everyone.
 */
export const PHOTOS_COLLECTION = "avatar_photos";
export const PHOTO_KEY = "photo";
/** The app sends about 256 px at JPEG quality 80, 10 to 25 KB; the cap leaves room for detail. */
export const PHOTO_MAX_BYTES = 48 * 1024;
export const PHOTO_MAX_SIDE = 512;
export const PHOTO_MIN_SIDE = 64;
/** After this many hidden photos the account cannot set another (reviewers can lift it). */
export const PHOTO_HIDES_TO_LOCK = 3;
export const PHOTO_VERSION_LENGTH = 12;

export type PhotoSource = "upload" | "facebook" | "google";

export interface StoredPhoto {
  /** The start of the JPEG's SHA-256: the wire name of this photo. */
  readonly version: string;
  /** Standard base64 of the JPEG; null once cleared (the hide count stays). */
  readonly jpeg: string | null;
  readonly source: PhotoSource;
  readonly updatedTs: number;
  /** Hidden by a report: nobody but the owner is told it exists, the owner sees it is hidden. */
  readonly hidden: boolean;
  readonly hides: number;
}

export interface PhotoStore {
  read(userId: string): StoredPhoto | null;
  readMany(userIds: readonly string[]): ReadonlyMap<string, StoredPhoto>;
  write(userId: string, photo: StoredPhoto): void;
}

/** What the visibility rule needs to know about two players. */
export interface PhotoAccess {
  isFriend(viewerId: string, ownerId: string): boolean;
  isBlockedEitherWay(viewerId: string, ownerId: string): boolean;
  /** Both are seated at the same live table, and that table is a private room. */
  samePrivateRoom(viewerId: string, ownerId: string): boolean;
}

export interface PhotoOut {
  readonly userId: string;
  readonly version: string;
  readonly jpeg: string;
}

export type PhotoSetResponse =
  { readonly ok: true; readonly photo: string } | { readonly ok: false; readonly error: RuleError };

export type PhotoClearResponse =
  { readonly ok: true } | { readonly ok: false; readonly error: RuleError };

export type PhotoGetResponse =
  | { readonly ok: true; readonly photos: readonly PhotoOut[] }
  | { readonly ok: false; readonly error: RuleError };

/** The version a client may be told about: none while the photo is hidden or cleared. */
export function shownVersion(photo: StoredPhoto | null): string | null {
  return photo === null || photo.hidden || photo.jpeg === null ? null : photo.version;
}

/** The rule of OQ-074: the owner, a friend, or a seat in the same private room; never across a block. */
export function canSeePhoto(access: PhotoAccess, viewerId: string, ownerId: string): boolean {
  if (viewerId === ownerId) return true;
  if (access.isBlockedEitherWay(viewerId, ownerId)) return false;
  return access.isFriend(viewerId, ownerId) || access.samePrivateRoom(viewerId, ownerId);
}

/** Width and height from a baseline or progressive JPEG's frame header; null when it is not a JPEG. */
export function jpegSize(bytes: Uint8Array): { width: number; height: number } | null {
  if (bytes.length < 4 || bytes[0] !== 0xff || bytes[1] !== 0xd8) return null;
  let i = 2;
  while (i + 9 < bytes.length) {
    if (bytes[i] !== 0xff) return null;
    const marker = bytes[i + 1] ?? 0;
    if (marker === 0xff) {
      i += 1;
      continue;
    }
    if (marker === 0xd9 || marker === 0xda) return null;
    const length = ((bytes[i + 2] ?? 0) << 8) | (bytes[i + 3] ?? 0);
    // SOF0 to SOF15, leaving out DHT (C4), JPG (C8) and DAC (CC).
    if (marker >= 0xc0 && marker <= 0xcf && marker !== 0xc4 && marker !== 0xc8 && marker !== 0xcc) {
      const height = ((bytes[i + 5] ?? 0) << 8) | (bytes[i + 6] ?? 0);
      const width = ((bytes[i + 7] ?? 0) << 8) | (bytes[i + 8] ?? 0);
      return { width, height };
    }
    if (length < 2) return null;
    i += 2 + length;
  }
  return null;
}

/** Checks the image and names it; the photo must be a square JPEG between 64 and 512 px. */
export function validatePhoto(
  jpeg: string,
): Result<{ bytes: Uint8Array; version: string }, RuleError> {
  const bytes = fromBase64(jpeg);
  if (bytes === null || bytes.length > PHOTO_MAX_BYTES) {
    return err(ruleError(ErrorCodes.profile.photoInvalid, { reason: "size" }));
  }
  const size = jpegSize(bytes);
  if (size === null) return err(ruleError(ErrorCodes.profile.photoInvalid, { reason: "format" }));
  if (size.width !== size.height || size.width < PHOTO_MIN_SIDE || size.width > PHOTO_MAX_SIDE) {
    return err(ruleError(ErrorCodes.profile.photoInvalid, { reason: "dimensions" }));
  }
  const version = bytesToHex(sha256(bytes)).slice(0, PHOTO_VERSION_LENGTH);
  return ok({ bytes, version });
}

export function setPhoto(
  store: PhotoStore,
  userId: string | null,
  jpeg: string,
  source: PhotoSource,
  now: number,
): PhotoSetResponse {
  if (userId === null) return { ok: false, error: ruleError(ErrorCodes.table.notAuthorised) };
  const current = store.read(userId);
  const hides = current?.hides ?? 0;
  if (hides >= PHOTO_HIDES_TO_LOCK) {
    return { ok: false, error: ruleError(ErrorCodes.profile.photoLocked) };
  }
  const checked = validatePhoto(jpeg);
  if (!checked.ok) return checked;
  store.write(userId, {
    version: checked.value.version,
    // Stored re-encoded, so the copy matches the bytes that were checked.
    jpeg: base64(checked.value.bytes),
    source,
    updatedTs: now,
    hidden: false,
    hides,
  });
  return { ok: true, photo: checked.value.version };
}

export function clearPhoto(
  store: PhotoStore,
  userId: string | null,
  now: number,
): PhotoClearResponse {
  if (userId === null) return { ok: false, error: ruleError(ErrorCodes.table.notAuthorised) };
  const current = store.read(userId);
  if (current?.jpeg == null) return { ok: true };
  store.write(userId, { ...current, jpeg: null, hidden: false, updatedTs: now });
  return { ok: true };
}

/** The photos among `userIds` the viewer may see; the rest fall back to their preset face. */
export function getPhotos(
  store: PhotoStore,
  access: PhotoAccess,
  viewerId: string | null,
  userIds: readonly string[],
): PhotoGetResponse {
  if (viewerId === null) return { ok: false, error: ruleError(ErrorCodes.table.notAuthorised) };
  const stored = store.readMany(userIds);
  const photos: PhotoOut[] = [];
  for (const userId of userIds) {
    const photo = stored.get(userId) ?? null;
    if (photo?.jpeg == null) continue;
    // The owner still sees a hidden photo, with a note that others do not.
    if (userId !== viewerId && shownVersion(photo) === null) continue;
    if (!canSeePhoto(access, viewerId, userId)) continue;
    photos.push({ userId, version: photo.version, jpeg: photo.jpeg });
  }
  return { ok: true, photos };
}

/** A report on the player's profile hides the photo for everyone until they set a new one. */
export function hidePhotoForReport(store: PhotoStore, userId: string, now: number): boolean {
  const current = store.read(userId);
  if (current?.jpeg == null || current.hidden) return false;
  store.write(userId, { ...current, hidden: true, hides: current.hides + 1, updatedTs: now });
  return true;
}

/** Report reasons that hide a photo: the profile itself, or anything a picture could carry. */
export const PHOTO_HIDING_REASONS: readonly string[] = ["inappropriate_profile", "underage"];

function isStoredPhoto(value: unknown): value is StoredPhoto {
  if (typeof value !== "object" || value === null) return false;
  const v = value as Record<string, unknown>;
  return (
    typeof v["version"] === "string" &&
    (typeof v["jpeg"] === "string" || v["jpeg"] === null) &&
    typeof v["hidden"] === "boolean" &&
    typeof v["hides"] === "number"
  );
}

export function nkPhotoStore(nk: nkruntime.Nakama): PhotoStore {
  const readMany = (userIds: readonly string[]): Map<string, StoredPhoto> => {
    const out = new Map<string, StoredPhoto>();
    if (userIds.length === 0) return out;
    const objects = nk.storageRead(
      userIds.map((userId) => ({ collection: PHOTOS_COLLECTION, key: PHOTO_KEY, userId })),
    );
    for (const object of objects) {
      if (isStoredPhoto(object.value)) {
        out.set(object.userId, object.value);
      }
    }
    return out;
  };
  return {
    read: (userId) => readMany([userId]).get(userId) ?? null,
    readMany,
    write(userId, photo) {
      // Owned by the player, so account export and deletion take it along; only the server reads it.
      nk.storageWrite([
        {
          collection: PHOTOS_COLLECTION,
          key: PHOTO_KEY,
          userId,
          value: photo,
          permissionRead: 0,
          permissionWrite: 0,
        },
      ]);
    },
  };
}

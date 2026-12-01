import { ErrorCodes, ruleError } from "@hulla/shared-ts";

import {
  ageLimitsOf,
  ageNow,
  checkAge,
  checkBirthYear,
  limitsFor,
  nkAgeStore,
  type AgeStore,
} from "../services/age";

/**
 * `age_set { age }` (the first-launch question, GDD 24.6, #87) or `{ birthYear }` (older clients)
 * stores the answer once. With an age the limits apply to exactly that age now, never an older one
 * (OQ-076). A different answer later is refused, so a player can't answer again to lift a limit
 * (support can). `age_get` says what the caller's age allows. Both answer
 * `{ ok, known, strangersLocked, personalisedAds }`.
 */
export function setAge(store: AgeStore, userId: string, payload: string, nowMs: number): string {
  let input: unknown;
  try {
    input = payload === "" ? {} : JSON.parse(payload);
  } catch {
    return JSON.stringify({
      ok: false,
      error: ruleError(ErrorCodes.table.invalidPayload, { reason: "json" }),
    });
  }
  const body =
    typeof input === "object" && input !== null ? (input as Record<string, unknown>) : {};
  const existing = store.read(userId);
  if ("age" in body) {
    const check = checkAge(body["age"]);
    if (!check.ok) {
      return JSON.stringify({
        ok: false,
        error:
          check.reason === "too_young"
            ? ruleError(ErrorCodes.profile.tooYoung)
            : ruleError(ErrorCodes.table.invalidPayload, { reason: "age" }),
      });
    }
    if (existing !== null && ageNow(existing, nowMs) !== check.age) {
      return JSON.stringify({ ok: false, error: ruleError(ErrorCodes.profile.ageLocked) });
    }
    const record = existing ?? {
      birthYear: new Date(nowMs).getUTCFullYear() - check.age,
      setTs: nowMs,
      age: check.age,
    };
    if (existing === null) store.write(userId, record);
    return JSON.stringify({ ok: true, ...limitsFor(record, nowMs) });
  }
  const check = checkBirthYear(body["birthYear"], nowMs);
  if (!check.ok) {
    return JSON.stringify({
      ok: false,
      error:
        check.reason === "too_young"
          ? ruleError(ErrorCodes.profile.tooYoung)
          : ruleError(ErrorCodes.table.invalidPayload, { reason: "birth_year" }),
    });
  }
  if (existing !== null && existing.birthYear !== check.birthYear) {
    return JSON.stringify({ ok: false, error: ruleError(ErrorCodes.profile.ageLocked) });
  }
  const record = existing ?? { birthYear: check.birthYear, setTs: nowMs };
  if (existing === null) store.write(userId, record);
  return JSON.stringify({ ok: true, ...limitsFor(record, nowMs) });
}

export function rpcAgeSet(
  ctx: nkruntime.Context,
  _logger: nkruntime.Logger,
  nk: nkruntime.Nakama,
  payload: string,
): string {
  const userId = ctx.userId ?? "";
  if (userId === "")
    return JSON.stringify({ ok: false, error: ruleError(ErrorCodes.table.notAuthorised) });
  return setAge(nkAgeStore(nk), userId, payload, Date.now());
}

export function rpcAgeGet(
  ctx: nkruntime.Context,
  _logger: nkruntime.Logger,
  nk: nkruntime.Nakama,
): string {
  const userId = ctx.userId ?? "";
  if (userId === "")
    return JSON.stringify({ ok: false, error: ruleError(ErrorCodes.table.notAuthorised) });
  return JSON.stringify({ ok: true, ...ageLimitsOf(nk, userId, Date.now()) });
}

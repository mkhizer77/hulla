import { ErrorCodes, ruleError } from "@hulla/shared-ts";

import { nkLedgerPorts } from "../services/ledger";
import { payWelcome } from "../services/welcome";

function gameOf(payload: string | undefined): string {
  try {
    const value: unknown = payload === undefined || payload === "" ? {} : JSON.parse(payload);
    const game =
      typeof value === "object" && value !== null
        ? (value as Record<string, unknown>)["game"]
        : null;
    return typeof game === "string" ? game : "thulla";
  } catch {
    return "thulla";
  }
}

/**
 * `{ game? }`: the client finished a game's tutorial (GDD 17.2). Each game's tutorial pays its
 * one-time reward once per account; without a game it is Thulla's, as older clients send `{}`.
 */
export function rpcTutorialComplete(
  ctx: nkruntime.Context,
  _logger: nkruntime.Logger,
  nk: nkruntime.Nakama,
  payload?: string,
): string {
  const userId = ctx.userId ?? "";
  if (userId === "") {
    return JSON.stringify({ ok: false, error: ruleError(ErrorCodes.table.notAuthorised) });
  }
  const step = gameOf(payload) === "rung" ? "tutorialRung" : "tutorial";
  const coins = payWelcome(nkLedgerPorts(nk), userId, step);
  return JSON.stringify({ ok: true, applied: coins > 0, coins });
}

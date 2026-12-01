import { describe, expect, it } from "vitest";

import { TABLE_MATCH } from "../match/registry";

import { fakeInitializer, fakeLogger, fakeNk, type LogLine } from "./fake-nk";

// main.ts defines InitModule as a script-level global for Nakama; the test loads it the same way.
async function loadInitModule(): Promise<nkruntime.InitModule> {
  await import("../main");
  const init = (globalThis as unknown as { InitModule?: nkruntime.InitModule }).InitModule;
  if (init === undefined) throw new Error("InitModule is not on the global object");
  return init;
}

describe("InitModule", () => {
  it("registers the hello RPC and the RPC answers JSON", async () => {
    const init = await loadInitModule();
    const { rpcs, matches, hooks, initializer } = fakeInitializer();
    const lines: LogLine[] = [];
    init(
      { env: { HULLA_ENV: "test" } } as unknown as nkruntime.Context,
      fakeLogger(lines),
      fakeNk(),
      initializer,
    );
    expect([...rpcs.keys()]).toEqual([
      "hello",
      "table_create",
      "quick_play_bots",
      "table_join_by_code",
      "presets_get",
      "voice_token",
      "ranked_get",
      "ranked_board",
      "phone_start",
      "phone_verify",
      "phone_status",
      "tutorial_complete",
      "profile_get",
      "profile_update",
      "avatar_photo_set",
      "avatar_photo_clear",
      "avatar_photo_get",
      "account_delete",
      "account_delete_cancel",
      "account_export",
      "admin_purge_deleted",
      "account_merge_prepare",
      "account_merge",
      "friend_add_by_code",
      "favourite_set",
      "social_overview",
      "friend_suggestions",
      "table_list_friends",
      "table_mine",
      "presence_set",
      "mute_set",
      "mutes_get",
      "chat_filters_get",
      "chat_filters_set",
      "block_set",
      "blocks_get",
      "report_create",
      "reports_list",
      "admin_chat_logs_purge",
      "admin_retention_purge",
      "admin_table_inspect",
      "admin_round_replay",
      "admin_sanction",
      "admin_audit_list",
      "sanctions_get",
      "wallet_get",
      "progress_get",
      "missions_get",
      "missions_claim",
      "missions_reroll",
      "missions_set",
      "daily_reward_get",
      "daily_reward_claim",
      "leaderboard_get",
      "achievements_get",
      "achievements_set",
      "content_manifest",
      "content_get",
      "config_get",
      "config_set",
      "economy_catalog",
      "economy_purchase",
      "inventory_equip",
      "catalog_set",
      "admin_grant",
      "pass_get",
      "pass_claim",
      "pass_premium_grant",
      "admin_drain",
      "admin_bot_bench",
      "push_register",
      "push_unregister",
      "push_settings_get",
      "push_settings_set",
      "table_invite",
      "admin_push_sweep",
      "admin_push_test",
      "economy_products",
      "iap_verify",
      "iap_restore",
      "ad_reward",
      "ads_get",
      "look_feedback",
      "admin_look_feedback",
      "age_set",
      "age_get",
    ]);
    expect([...matches.keys()]).toEqual([TABLE_MATCH]);
    expect(hooks.get("rtBefore:ChannelMessageSend")?.name).toBe("beforeChannelMessageSend");
    expect(hooks.get("rtBefore:MatchmakerAdd")?.name).toBe("beforeMatchmakerAdd");
    expect(hooks.get("matchmakerMatched")?.name).toBe("matchmakerMatched");
    expect(hooks.get("afterAuthenticateDevice")?.name).toBe("afterAuthenticateDevice");
    expect(hooks.get("beforeAuthenticateDevice")?.name).toBe("beforeAuthenticateDevice");
    expect(hooks.get("leaderboardReset")?.name).toBe("onLeaderboardReset");
    expect(hooks.get("afterAuthenticateFacebook")?.name).toBe("afterAuthenticateFacebook");
    const handler = matches.get(TABLE_MATCH);
    expect(Object.keys(handler ?? {}).sort()).toEqual([
      "matchInit",
      "matchJoin",
      "matchJoinAttempt",
      "matchLeave",
      "matchLoop",
      "matchSignal",
      "matchTerminate",
    ]);
    if (handler === undefined) throw new Error("thulla is not registered");
    const callbacks = [
      handler.matchInit,
      handler.matchJoinAttempt,
      handler.matchJoin,
      handler.matchLeave,
      handler.matchLoop,
      handler.matchTerminate,
      handler.matchSignal,
    ];
    expect(callbacks.every((fn) => fn.name.startsWith("tableMatch"))).toBe(true);
    const rpc = rpcs.get("hello");
    const body = rpc?.({} as nkruntime.Context, fakeLogger(), fakeNk(), "");
    expect(JSON.parse(String(body))).toMatchObject({
      ok: true,
      protocolMajor: 1,
      minClientVersion: "0.1.0",
    });
    expect(lines[0]).toMatchObject({
      level: "info",
      message: "Hulla runtime loaded",
      fields: { env: "test" },
    });
  });
  it("labels the environment local when HULLA_ENV is unset", async () => {
    const init = await loadInitModule();
    const lines: LogLine[] = [];
    init(
      { env: {} } as unknown as nkruntime.Context,
      fakeLogger(lines),
      fakeNk(),
      fakeInitializer().initializer,
    );
    expect(lines[0]).toMatchObject({ fields: { env: "local" } });
  });
});

# Playtest with friends

One hour, four to six friends, on the tester builds against the phase 0 box. The goal is to see where people get stuck and whether they would play again, not to collect opinions.

## 1. A week before
- Send the tester page: `https://playhulla.pages.dev/test` (install links for both phones and a feedback button).
  - **iPhone:** the page links TestFlight's public link for the external group "friends". A build sent to that group for the first time waits for Beta App Review (usually a day).
  - **Android:** the tester sends their Google email from the page; add it under Internal testing → Testers, then they opt in. Allow a few hours before Play shows them the app.
- Ask everyone to install, open the app and get past the first screens **the day before**. Collect the ones who could not.
- Ask them to say yes to "Share anonymous usage data". Amplitude and Crashlytics send nothing without it.
- Mix the group: iPhone and Android, one player on mobile data, one who has never played Bhabhi (they test the tutorial).

## 2. The day before
- The box runs the server commit the builds were made from (`docs/runbooks/deploy-and-rollback.md`); `hello` answers from outside.
- `admin_push_test` reaches your own iPhone and Android phone.
- The release builds carry the Hulla Amplitude key (`docs/runbooks/amplitude-setup.md`); without it there are no events to read afterwards.
- Make a WhatsApp group for the session. Bugs go there only, as a screenshot plus one line.
- Write down the known gaps to tell players, so they do not report them (see `docs/STATUS.md`, Doing).

## 3. The session (60 minutes)
Everyone on one call (WhatsApp or Discord), so you hear reactions as they happen. Give tasks, not instructions. Do not help unless someone is fully stuck; write down where they hesitated and the words they used.

| Minutes | Task to read out |
|---|---|
| 0–5 | "Open Hulla. Tell me what you think this app is." |
| 5–15 | "One of you, make a room and get everyone into it." (Watch: link, code, notification.) |
| 15–35 | "Play three rounds of Thulla." Try the in-game voice for one round. |
| 35–50 | "Host, switch the room to Rung and play a deal." |
| 50–55 | "Find your profile and your missions. Claim anything you can." |
| 55–60 | Debrief (below). |

Notes to keep, one line each: who, what they tried, what happened, their words. Note the time too, so it can be matched with events and crash reports.

## 4. Debrief on the call (5 minutes)
Ask about what happened, not opinions. Go round the call so everyone answers.
1. What was the most annoying moment?
2. Was there a moment you did not know what to do?
3. Would you open this again with these friends next weekend? Why, or why not?
4. If you could change one thing, what would it be?

## 5. Form the same evening
Send `https://playhulla.pages.dev/feedback` to the WhatsApp group. Under two minutes: play again (0 to 10), best moment, most annoying moment, anything broken, phone, which game, name (optional). It keeps no IP address, account or device id.

Answers are stored in the Cloudflare KV namespace `hulla-feedback` (id `3002f6dd6bf843738a6f06325994a00c`), bound as `FEEDBACK` to the production site only; pull request previews answer 503. Read them with:

```bash
npx wrangler@4 kv key list --namespace-id 3002f6dd6bf843738a6f06325994a00c --remote
npx wrangler@4 kv key get --namespace-id 3002f6dd6bf843738a6f06325994a00c --remote "<key>"
```

Delete them once the session's notes are written.

## 6. A week later
- Read Amplitude: who opened the app again without being asked, and who started a table themselves. This counts for more than the form.
- Check Crashlytics for the session's time window.

## 7. Sorting the results
Put every note in one of three groups:
- **Blockers:** could not join, sign in or finish a round. Fix before the next session.
- **Confusion:** did not understand a screen, rule or button. Usually copy or layout; batch them.
- **Wishes:** features people asked for. Log them; do not chase them yet.

Open one issue per blocker. Add confusion and wishes to the session's notes in `docs/STATUS.md` under Done.

Run two or three sessions, one to two weeks apart, mostly with the same people, so you can see if fixes worked and if they come back.

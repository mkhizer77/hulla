# Invite and referral links

Shared links look like `https://playhulla.pages.dev/j/K7Q2MX` (a table) and `https://playhulla.pages.dev/r/K7Q2MXAB` (add a friend). Messaging apps make them clickable. Where the app is installed the phone opens it straight away; elsewhere the link page shows the code, an Open Hulla button and the stores.

The site is `infra/cloudflare/links`, plain files on Cloudflare Pages (free):

- Every page carries the studio brand, hulla games (Hulla red, white, ink; files from `art-design/brand/hulla-games`): the white lockup, the favicons and the share image `assets/og-hulla-games.png`.

- `open.html` serves `/j/*` and `/r/*` (`_redirects`).
- `.well-known/assetlinks.json` lets Android open the links in the app (App Links). It lists the SHA-256 fingerprint of every key that signs the app.
- `.well-known/apple-app-site-association` does the same for iOS (Universal Links).
- `test/` is the testers' page, `https://playhulla.pages.dev/test`: TestFlight's public link for the external group "friends", and the Play internal testing links (a tester sends their Google email to whoever invited them, the owner adds it to an email list under Internal testing → Testers, then they opt in and install), and a button to the feedback form. The page is kept out of search.
- `feedback/` is the playtest form, `https://playhulla.pages.dev/feedback`; `functions/api/feedback.js` saves each answer to the KV namespace bound as `FEEDBACK` (production only). Reading them: `docs/runbooks/friends-playtest.md`.

## Set up (once)

1. Create a free Cloudflare account.
2. Workers & Pages → Create → Pages → Connect to Git, and allow the Cloudflare Pages app on `mkhizer77/hulla`.
3. Project name `playhulla`, production branch `main`, no framework, no build command, root directory `infra/cloudflare/links`.
4. Every push to `main` that changes the folder redeploys. Pull requests get preview addresses.

Check after a deploy:

```bash
curl -sI https://playhulla.pages.dev/.well-known/assetlinks.json | grep -i content-type
adb shell pm get-app-links gg.hulla.app
```

The second line should say `playhulla.pages.dev: verified` after installing a build.

## Signing keys

`assetlinks.json` holds three fingerprints: this Mac's debug key (development builds), the upload key (`docs/runbooks/play-release.md`) and Google's app signing key from Play Console (Test and release → App integrity → App signing), which signs every install from Play. A new signing or upload key needs its fingerprint added here. List a key with `keytool -list -v -keystore <file>`.

## iOS

Universal Links need the Associated Domains capability, which is on for `gg.hulla.app` in the paid team `B7GXSQMTHV`. `InviteLinkXcode.UniversalLinks` is true, so the build adds `applinks:` for every host in `InviteLink.Hosts` to the entitlements. `apple-app-site-association` must list `B7GXSQMTHV.gg.hulla.app`; iOS reads it through Apple's servers when the app is installed, and Apple caches it for up to a day.

Check after a deploy and an install from TestFlight:

```bash
curl -s https://playhulla.pages.dev/.well-known/apple-app-site-association
curl -s https://app-site-association.cdn-apple.com/a/v1/playhulla.pages.dev
```

Both should show the team id. Then tap a shared link in Messages or Notes: the app opens without the link page. Pasting the link into Safari's address bar never opens the app; that is how iOS works. Where the check has not passed yet, the link page's Open Hulla button still opens the app through `hulla://`.

A build signed by a free personal team cannot carry the capability: set `InviteLinkXcode.UniversalLinks` to false for one.

## Moving to our own domain

Add the domain to the Pages project (Custom domains), add it to `InviteLink.Hosts` and point `InviteLink.Host` at it. Keep `playhulla.pages.dev` in the list so links already shared still open the app. Update the `og:image` address in the HTML.

## Later

Installs that start from a link: the store buttons already pass `link=j/CODE` to Google Play's install referrer. Reading it on first launch waits for the Play listing.

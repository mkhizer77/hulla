// Playtest feedback from /feedback, saved one answer per key in the FEEDBACK KV namespace.
// No IP address, account or device id is kept. Read the answers with
// `wrangler kv key list --namespace-id <id> --remote` (docs/runbooks/friends-playtest.md).

const TEXT_LIMIT = 1200;
const NAME_LIMIT = 60;
const BODY_LIMIT = 8192;
const PHONES = ["iphone", "android"];
const GAMES = ["thulla", "rung", "both"];

function text(value, limit) {
  return typeof value === "string" ? value.trim().slice(0, limit) : "";
}

function pick(value, allowed) {
  return allowed.includes(value) ? value : "";
}

export async function onRequestPost({ request, env }) {
  if (!env.FEEDBACK) return new Response("Not set up", { status: 503 });

  const raw = await request.text();
  if (raw.length > BODY_LIMIT) return new Response("Too long", { status: 413 });

  let body;
  try {
    body = JSON.parse(raw);
  } catch {
    return new Response("Bad request", { status: 400 });
  }
  if (!body || typeof body !== "object") return new Response("Bad request", { status: 400 });

  // Bots fill the hidden field; tell them it worked and keep nothing.
  if (text(body.website, 200)) return new Response(null, { status: 204 });

  const score =
    Number.isInteger(body.again) && body.again >= 0 && body.again <= 10 ? body.again : null;
  const answer = {
    at: new Date().toISOString(),
    name: text(body.name, NAME_LIMIT),
    phone: pick(body.phone, PHONES),
    game: pick(body.game, GAMES),
    again: score,
    best: text(body.best, TEXT_LIMIT),
    worst: text(body.worst, TEXT_LIMIT),
    broken: text(body.broken, TEXT_LIMIT),
  };
  if (answer.again === null && !answer.best && !answer.worst && !answer.broken) {
    return new Response("Empty", { status: 400 });
  }

  const key = `${answer.at}-${crypto.randomUUID().slice(0, 8)}`;
  await env.FEEDBACK.put(key, JSON.stringify(answer));
  return new Response(null, { status: 204 });
}

// top(name) = Σ 1007 on production, as a player sees both (docs/VAN-HANH.md, "Top Tài Xỉu khớp 1007"; the all-virtual Tài
// Xỉu's condition that every number on the top has real bets behind it): the probe's marked test account signs in, reads
// the business day's Tài Xỉu top (fetch-mini-game-ranking), then for every big name on it asks 1007 ("Thống kê") of each
// round that name had a settled big entry in today, and adds up that name's rows the way the client shows them: won (its
// side is the dice's) → matched less ⌊matched × the round's rake_bp ÷ 10,000⌋, lost → −matched. One line a name — the top's
// number, the sum, EQUAL or DIFFERENT — then how many are equal. A name on the top that is no big name is skipped, said so.
//   docker exec -i platform-postgres-1 psql -U platform_owner -d platform -A -t -q \
//     < /opt/platform/deploy/scripts/sum1007-rounds.sql > ~/probe/rounds.json
//   docker run --rm --user "$(id -u):$(id -g)" -v "$HOME/probe:/data:ro" \
//     -v /opt/platform/deploy/scripts/sum1007.mjs:/sum1007.mjs:ro \
//     mcr.microsoft.com/playwright:v1.63.0-noble node /sum1007.mjs
// /data/rounds.json (sum1007-rounds.sql): { "<display name>": [{ "sid": …, "bp": … }, …] }, today's settled big entries.
// /data/account and /data/password: the account and its password (mode 600, on the VPS only).
// - It never bets, and prints no credential: every text it shows of an error or a reply goes through redact().
// - 1007 has a query budget — 5, then one per 250 ms — and a request over it is answered {ended:false}, exactly as a round
//   not ended: requests go 300 ms apart, and a not-ended answer is asked again a second later, three times at most.
// - Signing in ends the account's other sessions: never while probe-taixiu or virtual-seats runs.
import { readFileSync } from "node:fs";

const origin = "https://varder4.online";
const username = readFileSync("/data/account", "utf8").trim();
const password = readFileSync("/data/password", "utf8").trim();
const rounds = JSON.parse(readFileSync("/data/rounds.json", "utf8"));

const redact = (text) => String(text)
  .replace(/token=[^&\s"']+/gi, "token=…")
  .replace(/"(token|wsToken|accessToken|signature|password)"\s*:\s*"[^"]*"/gi, '"$1":"…"');
for (const event of ["uncaughtException", "unhandledRejection"]) {
  process.on(event, (error) => { console.error(`failed: ${redact(error?.message ?? error)}`); process.exit(1); });
}

const login = await (await fetch(`${origin}/id`, {
  method: "POST",
  headers: { "Content-Type": "application/json" },
  body: JSON.stringify({ command: "login", username, password, deviceId: "loadgen-probe", platformId: 4 }),
})).json();
const { accessToken, wsToken, signature } = login.data ?? {};
if (!accessToken || !wsToken || !signature) throw new Error(`sign-in failed: status ${login.status}`);

const ranking = await (await fetch(`${origin}/gw/sa/?${new URLSearchParams({ command: "fetch-mini-game-ranking", gameName: "Tài Xỉu" })}`, {
  headers: { Authorization: accessToken },
})).json();
const assets = ranking?.data?.topAssets;
const top = (Array.isArray(assets) ? assets[0] : assets)?.topUsers ?? [];

// The minigame socket, not watching the game: every frame after the login is an answer.
const socket = new WebSocket(`${origin.replace("https", "wss")}/ws/minigame-json?token=${encodeURIComponent(wsToken)}`);
const waiting = [];
const queued = [];
socket.onmessage = async (event) => {
  const frame = JSON.parse(typeof event.data === "string" ? event.data : await event.data.text());
  const next = waiting.shift();
  if (next) next(frame); else queued.push(frame);
};
const nextFrame = () => new Promise((resolve, reject) => {
  if (queued.length) { resolve(queued.shift()); return; }
  const timer = setTimeout(() => reject(new Error("no answer in 15 s")), 15_000);
  waiting.push((frame) => { clearTimeout(timer); resolve(frame); });
});
await new Promise((resolve, reject) => { socket.onopen = resolve; socket.onerror = () => reject(new Error("socket error")); });
socket.send(JSON.stringify([1, "MiniGame", "", "", { info: "{}", signature }]));
const logged = await nextFrame();
if (JSON.stringify(logged) !== "[1,true]") throw new Error(`login ${redact(JSON.stringify(logged))}`);

// The query budget (5, then one per 250 ms) answers a request over it {ended:false}: one every 300 ms, and a not-ended
// answer asked again after a second, three times at most.
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const detailOf = new Map();
async function detail(sid) {
  if (!detailOf.has(sid)) {
    for (let attempt = 0; ; attempt++) {
      await sleep(attempt === 0 ? 300 : 1_000);
      socket.send(JSON.stringify([6, "MiniGame", "taixiuPlugin", { cmd: 1007, sid, aid: 1 }]));
      let body;
      do { body = (await nextFrame())[1]; } while (!body || body.cmd !== 1007);
      if (body.ended || attempt === 3) { detailOf.set(sid, body); break; }
    }
  }
  return detailOf.get(sid);
}

let equal = 0;
for (const [rank, row] of top.entries()) {
  const name = row.displayName;
  const entries = rounds[name];
  if (!entries) { console.log(`${rank + 1}\t${name}\ttop ${row.total}\tnot a big name: skipped`); continue; }
  let sum = 0;
  let lines = 0;
  for (const { sid, bp } of entries) {
    const d = await detail(sid);
    if (!d.ended) throw new Error(`round #${sid}: 1007 says not ended`);
    const winner = d.d1 + d.d2 + d.d3 > 10 ? 1 : 2;
    for (const bet of d.bs.filter((b) => b.dn === name)) {
      const matched = bet.b - bet.rf;
      sum += bet.eid === winner ? matched - Math.floor((matched * bp) / 10_000) : -matched;
      lines++;
    }
  }
  const same = sum === row.total;
  equal += same ? 1 : 0;
  console.log(`${rank + 1}\t${name}\ttop ${row.total}\tΣ1007 ${sum}\t${lines} row(s) in ${entries.length} round(s)\t${same ? "EQUAL" : "DIFFERENT"}`);
}
console.log(`${equal} of ${top.length} equal`);
socket.close();

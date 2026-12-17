// Who the virtual tables show, as a watcher sees them on production (docs/VAN-HANH.md, "Xem bàn ảo như một người xem"): the
// marked test account of probe-taixiu signs in and reads who Sicbo's table (407) lists, through its REST players list. It
// never bets. One line on stdout: game <TAB> how many are listed <TAB> their uids, comma-separated — the account itself
// among them — for the caller to look up in identity.player; ERROR in place of the count when the table could not be read.
// Runs in the Playwright image (Node with a global fetch), the account's directory mounted read-only on /data:
//   docker run --rm --user "$(id -u):$(id -g)" -v "$HOME/probe:/data:ro" \
//     -v /opt/platform/deploy/scripts/virtual-seats.mjs:/virtual-seats.mjs:ro \
//     mcr.microsoft.com/playwright:v1.63.0-noble node /virtual-seats.mjs
// /data/account holds the account's name, /data/password its password (mode 600, on the VPS only). Signing in ends the
// account's other sessions: never while probe-taixiu runs.
import { readFileSync } from "node:fs";

const origin = "https://varder4.online";
const username = readFileSync("/data/account", "utf8").trim();
const password = readFileSync("/data/password", "utf8").trim();

// Credentials are never printed: a socket's URL carries the session's token (an error can name the URL), and a frame or an
// answer might carry one in a field. Every text this prints of what came back goes through here.
const redact = (text) => String(text)
  .replace(/token=[^&\s"']+/gi, "token=…")
  .replace(/"(token|wsToken|accessToken|signature|password)"\s*:\s*"[^"]*"/gi, '"$1":"…"');

// Nor in a failure nobody caught (the sign-in's, say): its message alone, redacted — never the default dump.
for (const event of ["uncaughtException", "unhandledRejection"]) {
  process.on(event, (error) => {
    console.error(`failed: ${redact(error?.message ?? error)}`);
    process.exit(1);
  });
}

const login = await (await fetch(`${origin}/id`, {
  method: "POST",
  headers: { "Content-Type": "application/json" },
  body: JSON.stringify({ command: "login", username, password, deviceId: "loadgen-probe", platformId: 4 }),
})).json();
const { accessToken } = login.data ?? {};
if (!accessToken) {
  console.error(`sign-in failed: status ${redact(login.status)}`);
  process.exit(1);
}

// Sicbo's players list (docs/HOP-DONG-SICBO.md): the raw access token in Authorization, players as "id:name:avatar:money,".
async function sicbo() {
  const reply = await (await fetch(`${origin}/cc30/action/3979/getTablePlayers`, {
    method: "POST",
    headers: { "Content-Type": "application/json", Authorization: accessToken },
    body: JSON.stringify({ currPage: 1, pageSize: 200 }),
  })).json();
  return String(reply?.data?.players ?? "").split(",").filter((entry) => entry).map((entry) => entry.split(":")[0]);
}

const reads = [["407", sicbo]];
for (const [label, read] of reads) {
  try {
    const uids = await read();
    console.log(`${label}\t${uids.length}\t${uids.join(",")}`);
  } catch (error) {
    console.log(`${label}\tERROR\t${redact(error?.message ?? error)}`);
  }
}

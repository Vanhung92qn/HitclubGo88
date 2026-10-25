// Who the virtual tables show, as a watcher sees them on production (docs/VAN-HANH.md, "Xem bàn ảo như một người xem"): the
// marked test account of probe-taixiu signs in, joins each room — Bầu Cua (16) and the four Xóc Đĩa (14) rooms on the Dual
// socket (1950, then the table's 202), Sicbo (407) through its REST players list — reads who is listed, and leaves. It never
// bets. One line a room on stdout: game <TAB> how many are listed <TAB> their uids, comma-separated — the account itself
// among them — for the caller to look up in identity.player; ERROR in place of the count when a room could not be read.
// Runs in the Playwright image (Node with a global WebSocket), the account's directory mounted read-only on /data:
//   docker run --rm --user "$(id -u):$(id -g)" -v "$HOME/probe:/data:ro" \
//     -v /opt/platform/deploy/scripts/virtual-seats.mjs:/virtual-seats.mjs:ro \
//     mcr.microsoft.com/playwright:v1.63.0-noble node /virtual-seats.mjs
// /data/account holds the account's name, /data/password its password (mode 600, on the VPS only). Signing in ends the
// account's other sessions: never while probe-taixiu runs.
import { readFileSync } from "node:fs";

const origin = "https://varder4.online";
const username = readFileSync("/data/account", "utf8").trim();
const password = readFileSync("/data/password", "utf8").trim();
const rooms = [
  ["BauCuaPlugin", "16"],
  ["SD_HoangKimLongPlugin", "14 long"],
  ["SD_HoaChuTuocPlugin", "14 chu-tuoc"],
  ["SD_HaiHuyenVuPlugin", "14 huyen-vu"],
  ["SD_PhongBachHoPlugin", "14 bach-ho"],
];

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
const { accessToken, wsToken, signature } = login.data ?? {};
if (!accessToken || !wsToken || !signature) {
  console.error(`sign-in failed: status ${redact(login.status)}`);
  process.exit(1);
}

// A room of the Dual socket: logged in, joined (1950), and the uids of its table (202).
function table(plugin) {
  return new Promise((resolve, reject) => {
    const socket = new WebSocket(`${origin.replace("https", "wss")}/ws/dual?token=${encodeURIComponent(wsToken)}`);
    const timer = setTimeout(() => { socket.close(); reject(new Error(`${plugin}: no table in 15 s`)); }, 15_000);
    let logged = false;
    socket.onopen = () => socket.send(JSON.stringify([1, "ShakeDisk", "", "", {
      info: JSON.stringify({ username: "x" }), signature, pid: 4, subi: true, slom: false,
    }]));
    socket.onmessage = async (event) => {
      const text = typeof event.data === "string" ? event.data : await event.data.text();
      const frame = JSON.parse(text);
      if (!logged) {
        if (JSON.stringify(frame) !== "[1,true]") { clearTimeout(timer); socket.close(); reject(new Error(`${plugin}: login ${redact(text)}`)); return; }
        logged = true;
        socket.send(JSON.stringify([6, "ShakeDisk", plugin, { cmd: 1950 }]));
        return;
      }
      const body = Array.isArray(frame) ? frame[1] : null;
      if (body && body.cmd === 202) {
        clearTimeout(timer);
        socket.close();
        resolve((body.ps ?? []).map((row) => String(row.uid)));
      }
    };
    socket.onerror = () => { clearTimeout(timer); reject(new Error(`${plugin}: socket error`)); };
  });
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

const reads = [...rooms.map(([plugin, label]) => [label, () => table(plugin)]), ["407", sicbo]];
for (const [label, read] of reads) {
  try {
    const uids = await read();
    console.log(`${label}\t${uids.length}\t${uids.join(",")}`);
  } catch (error) {
    console.log(`${label}\tERROR\t${redact(error?.message ?? error)}`);
  }
}

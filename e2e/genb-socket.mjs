// A gen B player WITHOUT a browser, as node makes one for an e2e seat (genb-cards-wire.mjs; genb-flow.mjs, phase cards): the REST login of
// the client (profile, captcha, login — HOP-DONG-DANG-NHAP.md §2.4–§2.7) and its card socket (["jwt", token2], LogIn with the token), every
// request with the site's Origin. The captcha's answer is read from the test database by the SHA-256 of its token (identity.captcha, V575).
// Nothing here prints a token, a password or an answer.
import crypto from 'node:crypto';

/** A frame of the card socket's extension (type 5) whose body is command `c`. */
export const cmd = (c) => (f) => Array.isArray(f) && f[0] === 5 && f[1]?.cmd === c;

/**
 * The site as node reaches it: `base` the site's URL as the browser has it (its Origin), `siteAddress` where it listens (genb-local.mjs maps
 * the site's name to it), `query` a psql of the test database.
 */
export function genbSite({ base, siteAddress, query }) {
  const origin = new URL(base).origin;
  const address = new URL(siteAddress ?? base);
  const answerOf = (token) => query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);

  async function call(method, pathAndQuery, { body, json = false } = {}) {
    const headers = { Origin: origin };
    if (json) headers['Content-Type'] = 'application/json';
    const response = await fetch(`${address.origin}${pathAndQuery}`, { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
    let parsed = null;
    try {
      parsed = await response.json();
    } catch {
      parsed = null;
    }
    return { http: response.status, body: parsed };
  }

  // A socket of the site as the web build opens it (WebSocketConnecter: subprotocol ["jwt", token2]), its text frames kept in order.
  function open(pathname, handle) {
    return new Promise((resolve, reject) => {
      const socket = new WebSocket(`wss://${address.host}${pathname}`, { protocols: ['jwt', handle], headers: { Origin: origin } });
      const frames = [];
      const waiters = [];
      socket.addEventListener('message', (e) => {
        frames.push(typeof e.data === 'string' ? JSON.parse(e.data) : { binary: true });
        waiters.splice(0).forEach((w) => w());
      });
      socket.addEventListener('close', (e) => {
        socket.closedWith = e.code;
        waiters.splice(0).forEach((w) => w());
      });
      socket.addEventListener('open', () => resolve({
        socket,
        frames,
        send: (frame) => socket.send(JSON.stringify(frame)),
        // The next frame at or after `from` that passes `test`, or null after the timeout (or once the socket closed).
        async next(test, timeoutMs = 15_000, from = 0) {
          const deadline = Date.now() + timeoutMs;
          for (;;) {
            const found = frames.slice(from).find(test);
            if (found) return found;
            if (Date.now() > deadline || socket.closedWith !== undefined) return null;
            await new Promise((r) => {
              waiters.push(r);
              setTimeout(r, 250);
            });
          }
        },
      }));
      socket.addEventListener('error', () => reject(new Error(`the socket ${pathname} did not open`)));
    });
  }

  let profile = null;
  async function profileOf(profilePath) {
    if (!profile) {
      const answered = await call('GET', `${profilePath}?key=${Date.now()}`);
      if (answered.http !== 200 || typeof answered.body?.server_vg?.card_game?.uri !== 'string') throw new Error(`the profile: ${answered.http}`);
      profile = answered.body;
    }
    return profile;
  }

  // The login as the client makes it: a captcha first (no Content-Type, as GameHTTPManager sends it), then the login with its answer.
  async function logIn(profilePath, username, password) {
    const { user, app_info: app } = await profileOf(profilePath);
    const pathOf = (url) => new URL(url).pathname;
    const auth = await call('POST', pathOf(user.auth_url), { body: { fg_id: crypto.randomBytes(16).toString('hex') } });
    const captchaToken = auth.body?.c?.token;
    const login = await call('POST', pathOf(user.login_url), {
      json: true,
      body: { username, password, app_id: app?.app_id, os: 'Android', device: 'Phone', browser: 'Chrome', fg: crypto.randomBytes(16).toString('hex'), version: '3.26.0', bunleid: '', token: captchaToken, captcha: answerOf(captchaToken) },
    });
    const session = login.body?.data?.[0] ?? {};
    if (login.http !== 200 || login.body?.code !== 200 || !session.token || !session.token2) throw new Error(`the login of a player: ${login.http} ${login.body?.code}`);
    return session;
  }

  // The card socket logged in: [1,true] and cmd 100 read (its body is `info`). Then it pings as the page does, every 5 s, in the page's
  // exact text (WSCardGameHandle.ts:63 CMD_PING_SIMMS; WSHandlerBase.ts:481-489): a table takes "ready" only from a seat whose socket
  // pinged within TablePolicy.AliveWithin (12 s), so a seat that never pings is dropped from its second round on.
  async function cardSocket(profilePath, session) {
    const card = await open(new URL((await profileOf(profilePath)).server_vg.card_game.uri).pathname, session.token2);
    card.send([1, 'Simms', '', '', { agentId: '1', accessToken: session.token, reconnect: false }]);
    const logged = await card.next((f) => Array.isArray(f) && f[0] === 1);
    const info = await card.next(cmd(100));
    if (logged?.[1] !== true || !info) throw new Error(`the card socket's LogIn: ${JSON.stringify(logged)}`);
    let pings = 0;
    const pinger = setInterval(() => {
      if (card.socket.readyState === WebSocket.OPEN) card.socket.send(`["7", "Simms", "1",${++pings}]`);
    }, 5_000);
    pinger.unref();
    card.socket.addEventListener('close', () => clearInterval(pinger));
    return { card, info: info[1] };
  }

  return { origin, call, logIn, cardSocket, profileOf };
}

/**
 * Every account of the test database's ledger: id → its kind's name, its owner, its balance. A round's movement is read as two of these
 * (movedAccounts) — never as the ledger's total, which double entry keeps at 0 whatever happens.
 */
export function ledgerAccounts(query) {
  const rows = query('SELECT a.id, k.name, coalesce(a.owner_id::text, \'\'), a.balance FROM ledger.account a JOIN ledger.account_kind k ON k.code = a.kind');
  return Object.fromEntries(rows.split('\n').filter(Boolean).map((line) => {
    const [id, kind, owner, balance] = line.split('|');
    return [id, { kind, owner, balance: Number(balance) }];
  }));
}

/** The accounts whose balance moved between two reads of ledgerAccounts, each with its delta. */
export function movedAccounts(before, after) {
  return Object.keys({ ...before, ...after })
    .map((id) => ({ id, kind: (after[id] ?? before[id]).kind, owner: (after[id] ?? before[id]).owner, delta: (after[id]?.balance ?? 0) - (before[id]?.balance ?? 0) }))
    .filter((account) => account.delta !== 0);
}

/**
 * A card round's own movement on the ledger: its two transactions, under the keys the server gives them (CardTableStore.HoldKey,
 * SettleKey: tx:card-hold:{round}, tx:card-settle:{round}), netted per account — what is held and given back nets to nothing.
 */
export function roundNet(query, roundId) {
  if (!/^[0-9]+$/.test(String(roundId))) throw new Error('a round id is a number');
  const keys = `('tx:card-hold:${roundId}', 'tx:card-settle:${roundId}')`;
  const rows = query(`SELECT e.account_id, k.name, coalesce(a.owner_id::text, ''), sum(e.amount)
    FROM ledger.entry e JOIN ledger.transaction t ON t.id = e.transaction_id JOIN ledger.account a ON a.id = e.account_id JOIN ledger.account_kind k ON k.code = a.kind
    WHERE t.idempotency_key IN ${keys} GROUP BY 1, 2, 3`);
  return {
    transactions: Number(query(`SELECT count(*) FROM ledger.transaction WHERE idempotency_key IN ${keys}`)),
    net: rows.split('\n').filter(Boolean).map((line) => line.split('|')).map(([id, kind, owner, sum]) => ({ id, kind, owner, delta: Number(sum) }))
      .filter((account) => account.delta !== 0),
  };
}

/**
 * A settled round of two seats, on the ledger: its hold and its settlement moved only the two seats' main accounts and ONE rake account,
 * the rake took, the loser lost what the winner won plus the rake; and nothing else moved the seats' balances while it was played. What
 * moved elsewhere meanwhile (a house top-up of the worker) is the caller's to report, not this round's.
 */
export function roundMoved(round, moved, seatIds) {
  const seats = round.net.filter((a) => a.kind === 'player_main' && seatIds.includes(a.owner));
  const rake = round.net.filter((a) => a.kind === 'house_rake_pending');
  const movedSeats = moved.filter((a) => a.kind === 'player_main' && seatIds.includes(a.owner));
  return round.transactions === 2 && round.net.length === 3 && seats.length === 2 && rake.length === 1 && rake[0].delta > 0
    && seats.some((a) => a.delta > 0) && seats.some((a) => a.delta < 0) && seats[0].delta + seats[1].delta + rake[0].delta === 0
    && movedSeats.length === 2 && movedSeats.every((m) => seats.some((a) => a.id === m.id && a.delta === m.delta));
}

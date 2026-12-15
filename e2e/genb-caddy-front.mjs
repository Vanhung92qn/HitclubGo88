// A gen B portal's site as production fronts it, for a flow that must see what the two Caddy tiers hand the hosts (Bắn Cá B5.2: the
// Host the game host writes 1006's url from, docs/cong/go88/HOP-DONG-BAN-CA.md §1.1, §7). In Docker on this machine, every file READ from
// the checkout, none copied:
//   edge   Sunwin's Caddy, deploy/caddy/Caddyfile verbatim — its staging switch PLATFORM_CADDY_GLOBAL=local_certs, so every site's
//          certificate comes from Caddy's own CA (adapted before it starts: any other issuer stops the run, no ACME ever asked), its sites
//          under PLATFORM_SITE_HOST=test: <portal>.test goes to <portal>-door:8080 as on the VPS;
//   door   the portal's Caddy, deploy/portal/Caddyfile verbatim (its directory mounted as production mounts it), the client release under
//          /srv/client/current read only, and in it /app-config.json replaced by the run's own when one is given;
//   relays two Caddy standing for the stack's aliases the door asks, gamehost and api, each passing every request — its Host as it came —
//          to the host running on this machine (host.docker.internal: a host bound to 127.0.0.1 is reached).
// The edge listens on 127.0.0.1 alone. Containers genb-fish-*, network genb-fish-net: stopFront removes them all and says what is left.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import https from 'node:https';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const repo = path.join(here, '..');
const NETWORK = 'genb-fish-net';
const NAMES = ['genb-fish-edge', 'genb-fish-door', 'genb-fish-gamehost', 'genb-fish-api'];
const IMAGE = 'caddy:2';

function docker(...args) {
  const run = spawnSync('docker', args, { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`docker ${args[0]}: ${(run.stderr || run.stdout || '').trim().slice(0, 600)}`);
  return run.stdout.trim();
}

/** What is left of the front: containers and networks of its names. */
export function leftOfFront() {
  const containers = docker('ps', '-a', '--filter', 'name=genb-fish-', '--format', '{{.Names}}').split('\n').filter(Boolean);
  const networks = docker('network', 'ls', '--filter', `name=${NETWORK}`, '--format', '{{.Name}}').split('\n').filter(Boolean);
  return { containers, networks };
}

export function stopFront() {
  for (const name of NAMES) spawnSync('docker', ['rm', '-f', name], { encoding: 'utf8' });
  spawnSync('docker', ['network', 'rm', NETWORK], { encoding: 'utf8' });
  return leftOfFront();
}

/**
 * Starts the front for <portal>.test on 127.0.0.1:<port>. appConfig: the client's /app-config.json for this run (an object), or null to
 * serve the release's own. Returns the site's origin and name, and the TLS issuers of the edge as adapted.
 */
export async function startFront({ portal, port, clientRoot, appConfig, apiPort, hostPort, artifacts }) {
  stopFront();
  const edgeFile = path.join(repo, 'deploy', 'caddy', 'Caddyfile');
  const doorDir = path.join(repo, 'deploy', 'portal');
  const siteHost = `${portal}.test`;
  const edgeEnv = ['-e', 'PLATFORM_CADDY_GLOBAL=local_certs', '-e', 'PLATFORM_SITE_HOST=test'];

  // The edge's certificates, as it would get them: Caddy's own CA for every policy, or no run.
  const adapted = spawnSync('docker', ['run', '--rm', '--network', 'none', ...edgeEnv, '-v', `${edgeFile}:/etc/caddy/Caddyfile:ro`, IMAGE,
    'caddy', 'adapt', '--config', '/etc/caddy/Caddyfile', '--adapter', 'caddyfile'], { encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
  if (adapted.status !== 0) throw new Error(`caddy adapt of deploy/caddy/Caddyfile: ${adapted.stderr.slice(-600)}`);
  const policies = JSON.parse(adapted.stdout).apps?.tls?.automation?.policies ?? [];
  const issuers = policies.flatMap((p) => (p.issuers ?? [{ module: 'acme (the default)' }]).map((i) => i.module));
  if (policies.length === 0 || issuers.some((m) => m !== 'internal')) {
    throw new Error(`the edge would ask a certificate of an issuer other than its own CA: ${JSON.stringify(issuers)}`);
  }

  // The relays: Host passed as it came (Caddy's default), the door's X-Forwarded-For kept (it is a private address).
  const relayFile = path.join(artifacts, 'relay.Caddyfile');
  fs.writeFileSync(relayFile, '{\n\tadmin off\n\tservers {\n\t\ttrusted_proxies static private_ranges\n\t}\n}\n\n:8080 {\n\treverse_proxy host.docker.internal:{$TARGET_PORT} {\n\t\theader_up X-Forwarded-For {http.request.header.X-Forwarded-For}\n\t\tstream_close_delay 5m\n\t}\n}\n');
  const mounts = ['-v', `${path.resolve(clientRoot)}:/srv/client/current:ro`];
  if (appConfig) {
    const file = path.join(artifacts, 'app-config.json');
    fs.writeFileSync(file, `${JSON.stringify(appConfig, null, 1)}\n`);
    mounts.push('-v', `${file}:/srv/client/current/app-config.json:ro`);
  }
  docker('network', 'create', NETWORK);
  const common = ['run', '-d', '--network', NETWORK, '--memory', '128m'];
  docker(...common, '--name', 'genb-fish-gamehost', '--network-alias', 'gamehost', '-e', `TARGET_PORT=${hostPort}`, '-v', `${relayFile}:/etc/caddy/Caddyfile:ro`, IMAGE);
  docker(...common, '--name', 'genb-fish-api', '--network-alias', 'api', '-e', `TARGET_PORT=${apiPort}`, '-v', `${relayFile}:/etc/caddy/Caddyfile:ro`, IMAGE);
  docker(...common, '--name', 'genb-fish-door', '--network-alias', `${portal}-door`, '-e', `PLATFORM_SITE_HOST=${siteHost}:${port}`,
    '-v', `${doorDir}:/etc/caddy:ro`, ...mounts, IMAGE);
  docker(...common, '--name', 'genb-fish-edge', '-p', `127.0.0.1:${port}:443`, ...edgeEnv, '-v', `${edgeFile}:/etc/caddy/Caddyfile:ro`, IMAGE);

  // Up when the api's public health answers through both tiers.
  const origin = `https://${siteHost}:${port}`;
  for (let i = 0; i < 60; i++) {
    const status = await new Promise((resolve) => {
      const ask = https.get({ host: '127.0.0.1', port, servername: siteHost, path: '/health/live', headers: { host: `${siteHost}:${port}` }, rejectUnauthorized: false, timeout: 3_000 },
        (answer) => { answer.resume(); resolve(answer.statusCode); });
      ask.on('error', () => resolve(0));
      ask.on('timeout', () => { ask.destroy(); resolve(0); });
    });
    if (status === 200) return { origin, siteHost, issuers };
    await new Promise((resolve) => setTimeout(resolve, 1_000));
  }
  for (const name of NAMES) fs.writeFileSync(path.join(artifacts, `${name}.log`), spawnSync('docker', ['logs', name], { encoding: 'utf8' }).stderr ?? '');
  throw new Error(`the front did not answer ${origin}/health/live through its two tiers: see ${artifacts}/genb-fish-*.log`);
}

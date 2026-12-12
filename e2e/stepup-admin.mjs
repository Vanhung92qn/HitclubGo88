#!/usr/bin/env node
// Drives the step-up (B6, docs/THIET-KE-VONG-DOI-DU-LIEU.md §19) through the real admin page on the local stack of
// e2e/stepup-admin-local.mjs. The admin signs in with its password and the TOTP code of its otpauth URI, then saves a bank in its own modal
// ("Cài đặt nạp / rút"): the page asks a fresh code in a dialog above that modal and writes nothing while it waits; given up, the modal says
// nothing was done. Saved again: a code not the authenticator's is refused, the login's own code is refused as used, the next code is taken
// and the same save goes through. Within the five minutes another dangerous write — closing Tài Xỉu — asks nothing; once the step-up has
// ended (moved back in the database) the next one — the operations alerts' quiet hours — asks again, and given up, that page says so. At
// 1280 and 400 px, no page error, no 5xx, no CSP violation.
//
// Environment (set by e2e/stepup-admin-local.mjs):
//   E2E_ADMIN_URL       the admin host's own https origin
//   E2E_ADMIN_USER      the admin the runner bootstrapped, and E2E_ADMIN_PASSWORD its password
//   E2E_ADMIN_OTPAUTH   the otpauth:// URI the bootstrap printed (its secret makes the codes)
//   E2E_PG, E2E_PSQL    the database, as the cluster's admin role
//   E2E_ARTIFACTS_DIR   where the screenshots and steps go
//   E2E_CHROME          the browser (default the machine's Chrome)
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const STEP_MS = 30_000;
const PERIOD_MS = 30_000;
// What a page says when the admin gave up on the code (api.STEP_UP_WORDS).
const GAVE_UP = 'Chưa nhập mã nên chưa làm gì';

const steps = [];
const pageErrors = [];
const httpErrors = [];
function step(name, ok, detail) {
  steps.push({ name, ok: Boolean(ok), detail });
  console.log(`${ok ? 'ok  ' : 'FAIL'} step-up: ${name}${ok || detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 600)}`}`);
  return Boolean(ok);
}

function psql(sql) {
  const run = spawnSync(process.env.E2E_PSQL ?? 'psql', [process.env.E2E_PG, '-v', 'ON_ERROR_STOP=1', '-Atc', sql], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}

function totp(uri, at = Date.now()) {
  const query = new URL(uri).searchParams;
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  let bits = '';
  for (const c of query.get('secret').replace(/=+$/, '').toUpperCase()) bits += alphabet.indexOf(c).toString(2).padStart(5, '0');
  const key = Buffer.from(bits.match(/.{8}/g).map((byte) => parseInt(byte, 2)));
  const period = Number(query.get('period') ?? 30);
  const digits = Number(query.get('digits') ?? 6);
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(at / 1000 / period)));
  const mac = crypto.createHmac((query.get('algorithm') ?? 'SHA1').toLowerCase(), key).update(counter).digest();
  const offset = mac[mac.length - 1] & 15;
  return String((mac.readUInt32BE(offset) & 0x7fffffff) % 10 ** digits).padStart(digits, '0');
}

// Six digits none of the codes the host's window takes now or a step later (one step either side of now).
function notACode(uri) {
  const window = [-1, 0, 1, 2].map((k) => totp(uri, Date.now() + k * PERIOD_MS));
  for (let guess = 0; ; guess++) {
    const code = String(guess).padStart(6, '0');
    if (!window.includes(code)) return code;
  }
}

const shown = (locator, timeout = STEP_MS) => locator.first().waitFor({ timeout }).then(() => true, () => false);
const gone = (locator, timeout = STEP_MS) => locator.first().waitFor({ state: 'detached', timeout }).then(() => true, () => false);

async function poll(read, wanted, timeout = STEP_MS) {
  const until = Date.now() + timeout;
  let last = read();
  while (last !== wanted && Date.now() < until) {
    await new Promise((resolve) => setTimeout(resolve, 250));
    last = read();
  }
  return last;
}

const stepUps = () => psql("SELECT coalesce(string_agg(action || coalesce(':' || (detail->>'reason'), ''), ',' ORDER BY id), '') FROM audit.event WHERE action LIKE 'step_up.%'");
const bank = () => psql("SELECT coalesce((SELECT deposit_open || ' ' || withdraw_open FROM game.money_request_bank WHERE bank_key = 'vietcombank'), 'none')");
const taiXiu = () => psql('SELECT open FROM game.game_switch WHERE game_id = 100');

async function run(page, dir) {
  const uri = process.env.E2E_ADMIN_OTPAUTH;
  await page.addInitScript(() => {
    window.__csp = [];
    document.addEventListener('securitypolicyviolation', (e) => window.__csp.push(`${e.violatedDirective} ${e.blockedURI}`));
  });
  await page.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const loginCode = totp(uri);
  const signedIn = await page.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: loginCode });
  if (!step('the admin signs in with its password and its TOTP code', signedIn === 200, signedIn)) return;
  await page.reload({ waitUntil: 'load' });

  // ---- A bank saved in its own modal: the code is asked in a dialog above it, nothing written while the dialog waits.
  await page.locator('.nav-item', { hasText: 'Cài đặt nạp / rút' }).first().click();
  if (!step('Quản lý › "Cài đặt nạp / rút" opens', await shown(page.locator('h1', { hasText: 'Cài đặt nạp / rút' })))) return;
  const before = bank();
  await page.locator('.mn-bankcard', { hasText: 'Vietcombank' }).first().click();
  const modal = page.locator('.mn-bankmodal');
  if (!step('the bank\'s modal opens', await shown(modal.locator('#mn-bank-title', { hasText: 'Vietcombank' })))) return;
  const deposit = modal.locator('label.mn-toggle:not(.take) input');
  if (await deposit.isChecked()) await deposit.uncheck();
  const withdraw = modal.locator('label.mn-toggle.take input');
  const withdrawWas = await withdraw.isChecked();
  await withdraw.setChecked(!withdrawWas);
  const save = modal.locator('button', { hasText: 'Lưu ngân hàng' });
  await save.click();
  const dialog = page.locator('.su-card');
  const asked = await shown(dialog.locator('#su-title', { hasText: 'Nhập lại mã TOTP' }));
  await page.waitForTimeout(400); // its fade-in (.su-card) done: the picture is the dialog as it stays
  await page.screenshot({ path: path.join(dir, 'stepup-dialog-1280.png') });
  step('"Lưu ngân hàng" asks a fresh TOTP code in a dialog, and nothing is written while it waits',
    asked && bank() === before && stepUps() === '', { before, now: bank() });
  // The dialog above the modal: a click on its own button reaches it (Playwright refuses a click another element would take).
  await dialog.locator('button', { hasText: 'Huỷ' }).click({ timeout: 5_000 });
  step('given up: the dialog goes, the modal says nothing was done, the bank as it was',
    await gone(dialog) && await shown(modal.locator('.mn-error', { hasText: GAVE_UP })) && bank() === before);

  // ---- Again: a code that is none of the authenticator's, the login's own code, then the next one — the same save goes through.
  await save.click();
  if (!step('saved again, the dialog asks again', await shown(dialog))) return;
  const code = dialog.locator('input.otp');
  const confirm = dialog.locator('button[type="submit"]', { hasText: 'Xác nhận' });
  await code.fill(notACode(uri));
  await confirm.click();
  step('a code not the authenticator\'s: "Mã không đúng.", the dialog stays', await shown(dialog.locator('[role="alert"]', { hasText: 'Mã không đúng.' })));
  await code.fill(loginCode);
  await confirm.click();
  step('the login\'s own code: refused as used', await shown(dialog.locator('[role="alert"]', { hasText: 'Mã này vừa dùng' })));
  await code.fill(totp(uri, Date.now() + PERIOD_MS));
  await confirm.click();
  const want = `false ${!withdrawWas}`;
  const saved = await poll(bank, want);
  step('the next code is taken: the dialog goes, the same save is sent again, the modal closes and the bank is saved',
    await gone(dialog) && await gone(modal) && saved === want, { saved, want });
  const audited = stepUps();
  step('every entry is audited: the wrong code, the used one, then the step-up', audited === 'step_up.failure:bad-totp,step_up.failure:totp-replay,step_up.success', audited);

  // ---- Within the five minutes, another dangerous write asks nothing.
  await page.locator('.nav-item', { hasText: 'Đóng/mở game' }).first().click();
  if (!step('Quản lý › "Đóng/mở game" opens', await shown(page.locator('h1', { hasText: 'Đóng / mở game' })))) return;
  const row = page.locator('tr', { hasText: '#100' });
  await row.locator('button', { hasText: 'Đóng' }).first().click();
  await row.locator('.row-confirm button', { hasText: 'Đóng' }).click();
  const closed = await poll(taiXiu, 'f');
  step('closing Tài Xỉu within the five minutes asks no code, and it closes', closed === 'f' && (await dialog.count()) === 0, closed);

  // ---- Its end, moved back in the database: the next dangerous write asks again — the quiet hours of the operations alerts —; given up
  // with Escape, that page says nothing was done. (Tài Xỉu cannot be opened again here: no game host drives it on this stack.)
  psql('UPDATE backoffice.session SET elevated_until = clock_timestamp() - interval \'1 second\' WHERE elevated_until IS NOT NULL');
  await page.locator('.nav-item', { hasText: 'Cảnh báo vận hành' }).first().click();
  if (!step('Hệ thống › "Cảnh báo vận hành" opens', await shown(page.locator('h2', { hasText: 'Cảnh báo vận hành' })))) return;
  const quiet = () => psql("SELECT quiet_from || '-' || quiet_until FROM report.ops_bot");
  const quietBefore = quiet();
  const from = page.locator('#oa-quiet-from');
  await from.selectOption(String((Number(await from.inputValue()) + 1) % 24));
  const saveHours = page.locator('.oa-quiet button[type="submit"]', { hasText: 'Lưu giờ' });
  await saveHours.click();
  step('once the step-up has ended, saving the quiet hours asks a code again, nothing written', await shown(dialog) && quiet() === quietBefore,
    { quietBefore, now: quiet() });
  await page.keyboard.press('Escape');
  step('given up (Escape): the page says nothing was done, the hours as they were',
    await gone(dialog) && await shown(page.locator('.oa-alert[role="alert"]', { hasText: GAVE_UP })) && quiet() === quietBefore);

  // ---- A phone's width: the dialog fits the screen.
  await page.setViewportSize({ width: 400, height: 860 });
  await saveHours.click();
  if (await shown(dialog)) {
    const fits = await page.evaluate(() => {
      const card = document.querySelector('.su-card')?.getBoundingClientRect();
      return !!card && card.left >= 0 && card.right <= window.innerWidth && document.documentElement.scrollWidth <= window.innerWidth;
    });
    await page.waitForTimeout(400);
    await page.screenshot({ path: path.join(dir, 'stepup-dialog-phone.png') });
    step('at 400 px the dialog fits the screen', fits);
    await dialog.locator('button', { hasText: 'Huỷ' }).click();
  } else {
    step('at 400 px the dialog fits the screen', false, 'no dialog');
  }
  step('no code was spent by giving up: still one step-up', stepUps().split(',').filter((entry) => entry === 'step_up.success').length === 1, stepUps());

  const csp = await page.evaluate(() => window.__csp ?? []);
  step('no CSP violation', csp.length === 0, csp.slice(0, 6));
  step('no page error', pageErrors.length === 0, pageErrors.slice(0, 6));
  step('no 5xx', httpErrors.length === 0, httpErrors.slice(0, 6));
}

async function main() {
  const dir = process.env.E2E_ARTIFACTS_DIR;
  await fs.mkdir(dir, { recursive: true });
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless: true,
  });
  let failed = false;
  try {
    const context = await browser.newContext({ viewport: { width: 1280, height: 900 }, ignoreHTTPSErrors: true });
    const page = await context.newPage();
    page.on('pageerror', (e) => pageErrors.push(`${e.name}: ${e.message}`.slice(0, 400)));
    page.on('console', (m) => { if (m.type() === 'error' && !m.text().includes('Failed to load resource')) pageErrors.push(`console: ${m.text()}`.slice(0, 400)); });
    page.on('response', (r) => { if (r.status() >= 500) httpErrors.push(`${r.status()} ${r.url()}`); });
    await run(page, dir);
  } catch (error) {
    step('the run ended by an error', false, String(error?.stack ?? error));
  } finally {
    failed = steps.some((s) => !s.ok) || steps.length === 0;
    await fs.writeFile(path.join(dir, 'stepup-steps.json'), JSON.stringify(steps, null, 1)).catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} step-up ${steps.filter((s) => s.ok).length}/${steps.length}`);
  process.exit(failed ? 1 : 0);
}

await main();

// Typed client for the admin auth API (/api/admin/*). Small and hand-written for Phase 1's three endpoints; when the
// API grows, a generated client from the OpenAPI document (served in Development) can replace it. Cookies ride along
// (same-origin): the opaque session is an HttpOnly __Host- cookie the browser sends; the CSRF token is a readable
// __Host- cookie this echoes in a header on mutating calls, matched against the session server-side.

export interface AdminUser {
  username: string
  displayName: string
  isSuperadmin: boolean
}

export type Result<T> = { ok: true; value: T } | { ok: false; error: string; status: number }

const CSRF_COOKIE = '__Host-admin_csrf'
const CSRF_HEADER = 'X-CSRF-Token'

function readCsrf(): string {
  const prefix = `${CSRF_COOKIE}=`
  for (const part of document.cookie.split('; ')) {
    if (part.startsWith(prefix)) {
      return decodeURIComponent(part.slice(prefix.length))
    }
  }
  return ''
}

async function errorCode(res: Response): Promise<string> {
  try {
    const body = (await res.json()) as { error?: unknown }
    return typeof body.error === 'string' ? body.error : 'error'
  } catch {
    return 'error'
  }
}

async function readUser(res: Response): Promise<AdminUser> {
  const body = (await res.json()) as { user: AdminUser }
  return body.user
}

export async function me(): Promise<Result<AdminUser>> {
  const res = await fetch('/api/admin/me', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: await readUser(res) } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function login(username: string, password: string, totp: string): Promise<Result<AdminUser>> {
  const res = await fetch('/api/admin/login', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
    body: JSON.stringify({ username, password, totp }),
  })
  return res.ok ? { ok: true, value: await readUser(res) } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function logout(): Promise<void> {
  try {
    await fetch('/api/admin/logout', {
      method: 'POST',
      headers: { [CSRF_HEADER]: readCsrf(), Accept: 'application/json' },
    })
  } catch {
    /* network error on logout: the client forgets the session either way */
  }
}

// ---- Step-up (B6, docs/THIET-KE-VONG-DOI-DU-LIEU.md §19): a dangerous write answers 403 step_up_required until the session gives a
// fresh TOTP code; the code opens five minutes. The dialog (StepUp.tsx) asks for it, then the very same request is sent once more. ----

/** The answer of a dangerous write that waits for a code, as it goes on the wire. */
export const STEP_UP_REQUIRED = 'step_up_required'

/** What a page says when the admin closed the dialog without a code: nothing was done. */
export const STEP_UP_WORDS = 'Thao tác này cần nhập lại mã TOTP. Chưa nhập mã nên chưa làm gì.'

/** What a page says when a jackpot pop is refused as "disabled" (409): the game's jackpot switch is off, or public sign-up is open —
 * which of the two, the audit row says (jackpot.pop.refused: jackpot_off / sign_up_open). */
export const JACKPOT_OFF_WORDS = 'Hũ đang tắt (công tắc hũ của game đang tắt, hoặc đăng ký đang mở).'

type StepUpPrompt = () => Promise<boolean>

let stepUpPrompt: StepUpPrompt | null = null
let stepUpAsked: Promise<boolean> | null = null

/** The dialog that asks for a code registers here (null: gone): true once the session stepped up, false when the admin gave up. */
export function onStepUp(prompt: StepUpPrompt | null): void {
  stepUpPrompt = prompt
}

/** A fresh code for this session: until (ISO) on success. Errors: bad_totp (403), totp_used (409), throttled (429), unauthenticated (401). */
export async function stepUp(totp: string): Promise<Result<{ until: string }>> {
  const res = await fetch('/api/admin/step-up', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ totp }),
  })
  return res.ok ? { ok: true, value: (await res.json()) as { until: string } } : { ok: false, error: await errorCode(res), status: res.status }
}

/**
 * A dangerous write: sent as given; when the server asks for a code, the dialog asks the admin and the same request — its body, its
 * request id — is sent once more. Writes asking at once share one dialog. Given up (or no dialog): the 403 as it came, for the page to say.
 */
async function guarded(input: string, init: RequestInit): Promise<Response> {
  const first = await fetch(input, init)
  if (first.status !== 403 || stepUpPrompt === null || (await errorCode(first.clone())) !== STEP_UP_REQUIRED) {
    return first
  }

  stepUpAsked ??= stepUpPrompt().finally(() => {
    stepUpAsked = null
  })
  return (await stepUpAsked) ? fetch(input, init) : first
}

export async function buildRevision(): Promise<string> {
  try {
    const res = await fetch('/health/version', { headers: { Accept: 'application/json' } })
    if (!res.ok) {
      return 'unknown'
    }

    const body = (await res.json()) as { revision: string }
    return body.revision
  } catch {
    return 'unknown'
  }
}

export interface AdminPlayer {
  id: number
  username: string
  displayName: string
  kind: number
  label: number | null
  effectiveLabel: number
  status: number
  isTestAccount: boolean
  createdAt: string
  /** Main account + safe. */
  balance: number
  /** The main account alone (what a money adjustment may take). */
  main: number
  /** The verified number, masked ('*****45678'), or null (V491; the full number on the player's phone drawer, a superadmin only). */
  phone: string | null
}

export interface PlayersPage {
  items: AdminPlayer[]
  total: number
}

export interface PlayerQuery {
  search?: string
  kind?: number
  label?: number
  status?: number
  /** With a verified number (true) or without (false). */
  hasPhone?: boolean
  page: number
  size: number
}

export async function listPlayers(query: PlayerQuery): Promise<Result<PlayersPage>> {
  const params = new URLSearchParams()
  if (query.search) params.set('search', query.search)
  if (query.kind != null) params.set('kind', String(query.kind))
  if (query.label != null) params.set('label', String(query.label))
  if (query.status != null) params.set('status', String(query.status))
  if (query.hasPhone != null) params.set('hasPhone', String(query.hasPhone))
  params.set('page', String(query.page))
  params.set('size', String(query.size))

  const res = await fetch(`/api/admin/players?${params.toString()}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as PlayersPage } : { ok: false, error: await errorCode(res), status: res.status }
}

// ---- A player's verified phone (Phase 2, V491; docs/THIET-KE-XAC-MINH-SDT.md §9) ----

/**
 * kind: 1 linked · 2 unlinked by the player · 3 unlinked by an admin. notice (kind 3): 0 to tell · 1 told · 2 could not · 3 too old.
 * telegramUserId: null when the number went through the player's inbox, not the bot (V824).
 */
export interface PlayerPhoneEvent {
  id: number
  kind: number
  phone: string
  telegramUserId: number | null
  at: string
  adminId: number | null
  reason: string | null
  notice: number | null
  noticeAt: string | null
}

/** full: the numbers are in full (a superadmin) — masked otherwise. link: none when the player has no number. */
export interface PlayerPhone {
  full: boolean
  link: { phone: string; telegramUserId: number | null; linkedAt: string } | null
  events: PlayerPhoneEvent[]
}

export async function getPlayerPhone(id: number): Promise<Result<PlayerPhone>> {
  const res = await fetch(`/api/admin/players/${id}/phone`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as PlayerPhone } : { ok: false, error: await errorCode(res), status: res.status }
}

/** Removes the player's link (a superadmin). Errors: bad_reason (400), not_linked (409), forbidden (403). */
export async function unlinkPlayerPhone(id: number, reason: string): Promise<Result<{ eventId: number; phone: string }>> {
  const res = await fetch(`/api/admin/players/${id}/phone/unlink`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ reason }),
  })
  return res.ok
    ? { ok: true, value: (await res.json()) as { eventId: number; phone: string } }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setPlayerLabel(id: number, label: number | null): Promise<Result<null>> {
  const res = await fetch(`/api/admin/players/${id}/label`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ label }),
  })
  return res.ok ? { ok: true, value: null } : { ok: false, error: await errorCode(res), status: res.status }
}

/**
 * A money adjustment of a person's main account (V475, V476, docs/THIET-KE-NAP-RUT.md): an admin's order (source 1), or a player's
 * request from the client (source 2) an admin decides. status: 0 awaiting the admin's decision · 1 waiting for the worker · 2 done ·
 * 3 refused (a withdrawal request's held coins given back) · 4 stuck.
 */
export interface MoneyAdjustment {
  id: number
  /** The transaction code the player reads ("mã giao dịch", MoneyCode.cs) — six symbols, never the id. */
  code: string
  playerId: number
  username: string
  displayName: string
  isTestAccount: boolean
  amount: number
  reason: string
  source: number
  status: number
  createdBy: string
  createdAt: string
  balanceAfter: number | null
  doneAt: string | null
  note: string | null
  /** 1 approved · 2 refused (a request's). */
  decision: number | null
  decidedBy: string | null
  decidedAt: string | null
  /** What the player typed in the client's slip: the sender or account holder, an account number, a note. */
  slipName: string | null
  slipNumber: string | null
  slipCode: string | null
  /** The bank the player chose, by its catalog key (a request's; null for an admin's own order). */
  bankKey: string | null
  /** The player's main account now, and the coins a withdrawal request holds now. */
  main: number | null
  held: number | null
}

/** One bank of the catalog with its configuration (V478), as the settings read gives it. */
export interface MoneyBank {
  key: string
  id: number
  name: string
  bin: string
  depositOpen: boolean
  withdrawOpen: boolean
  accountName: string
  accountNumber: string
  bankBranch: string
  bankNote: string
  sortOrder: number
  configured: boolean
  changedBy: string | null
  changedAt: string | null
}

/** The rules a player's request is admitted under (V476), the banks of the catalog (V478), and how many await and coins held. */
export interface MoneyRequestSettings {
  open: boolean
  depositLeast: number
  depositMost: number
  withdrawLeast: number
  withdrawMost: number
  pendingMost: number
  changedBy: string
  changedAt: string
  awaiting: number
  awaitingDeposits: number
  awaitingWithdrawals: number
  held: number
  banks: MoneyBank[]
}

export async function getMoneyRequestSettings(): Promise<Result<MoneyRequestSettings>> {
  const res = await fetch('/api/admin/money-requests/settings', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as MoneyRequestSettings } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setMoneyRequestSettings(rules: {
  open: boolean
  depositLeast: number
  depositMost: number
  withdrawLeast: number
  withdrawMost: number
  pendingMost: number
}): Promise<Result<null>> {
  const res = await guarded('/api/admin/money-requests/settings', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify(rules),
  })
  return res.ok ? { ok: true, value: null } : { ok: false, error: await errorCode(res), status: res.status }
}

/** The admin's VietQR preview (a same-origin PNG): /api/admin/money-requests/qr?key=&account= */
export const QR_PATH = '/api/admin/money-requests/qr'

/** Configure one bank (V478): whether it takes deposits (with its account) and withdrawals, and its place in the lists. */
export async function setMoneyRequestBank(bank: {
  key: string
  depositOpen: boolean
  withdrawOpen: boolean
  accountName: string
  accountNumber: string
  bankBranch: string
  bankNote: string
  sortOrder: number
}): Promise<Result<null>> {
  const res = await guarded('/api/admin/money-requests/banks', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify(bank),
  })
  return res.ok ? { ok: true, value: null } : { ok: false, error: await errorCode(res), status: res.status }
}

/** Approve a player's request awaiting a decision, or refuse it with a note the player reads. Approving a large one asks a code (B6). */
export async function decideMoneyRequest(id: number, approve: boolean, note: string): Promise<Result<null>> {
  const res = await guarded(`/api/admin/money-adjustments/${id}/decide`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ approve, note }),
  })
  return res.ok ? { ok: true, value: null } : { ok: false, error: await errorCode(res), status: res.status }
}

/** Orders `amount` coins added (> 0) or taken (< 0). The same requestId is the same order: a retry never adds twice. A large one asks a
 *  code (B6), then goes again with the same requestId. */
export async function adjustPlayerMoney(id: number, requestId: string, amount: number, reason: string): Promise<Result<{ orderId: number }>> {
  const res = await guarded(`/api/admin/players/${id}/adjust`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ requestId, amount, reason }),
  })
  return res.ok ? { ok: true, value: (await res.json()) as { orderId: number } } : { ok: false, error: await errorCode(res), status: res.status }
}

/**
 * The players' requests awaiting a decision, as the nav badges show them: any page that reads the counts tells them on this window event
 * (detail: { deposits?, withdrawals? }), so the badges follow without a request of their own.
 */
export const AWAITING_EVENT = 'mn:awaiting'

export function tellAwaiting(counts: { deposits?: number; withdrawals?: number }): void {
  window.dispatchEvent(new CustomEvent(AWAITING_EVENT, { detail: counts }))
}

export async function listMoneyAdjustments(query: {
  player?: number
  id?: number
  /** A transaction code: its one order, or nothing. */
  code?: string
  before?: number
  size?: number
  source?: number
  status?: number
  /** 1 coins in (a deposit, an addition) · -1 coins out (a withdrawal, a taking). */
  direction?: 1 | -1
}): Promise<Result<MoneyAdjustment[]>> {
  const params = new URLSearchParams()
  if (query.player != null) params.set('player', String(query.player))
  if (query.id != null) params.set('id', String(query.id))
  if (query.code != null) params.set('code', query.code)
  if (query.before != null) params.set('before', String(query.before))
  if (query.source != null) params.set('source', String(query.source))
  if (query.status != null) params.set('status', String(query.status))
  if (query.direction != null) params.set('direction', String(query.direction))
  params.set('size', String(query.size ?? 20))
  const res = await fetch(`/api/admin/money-adjustments?${params.toString()}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as MoneyAdjustment[] } : { ok: false, error: await errorCode(res), status: res.status }
}

// ---- News & mail (V480; the admin host writes an order, the worker carries it out, the page polls the order) ----

/** A posting order: kind 1 publish news · 2 retract news · 3 send mail. status 1 to carry out · 2 done · 3 refused. */
/** One posting order (V480, V832). kind: 1 publish news · 2 retract news · 3 send mail · 4 recall a mail send. */
export interface NewsPostOrder {
  id: number
  kind: 1 | 2 | 3 | 4
  title: string | null
  content: string | null
  url: string | null
  targetNewsId: number | null
  /** kind 4: the send this takes back. */
  targetOrderId: number | null
  audience: number | null
  usernames: string[] | null
  status: number
  note: string | null
  newsId: number | null
  notFound: string[] | null
  createdBy: string
  createdAt: string
  doneAt: string | null
  sentCount: number
  /** Of a send's mails, how many are hidden again (a recall carried out). */
  recalledCount: number
}

export interface NewsScheduleFire {
  fireSlot: string
  outcome: number
  newsId: number | null
  reason: string | null
  firedAt: string
}

/** A news schedule: cadence 1 once (runAt) · 2 daily · 3 weekly (minuteOfDay local, dayOfWeek 0=Sun). */
export interface NewsSchedule {
  id: number
  title: string
  content: string
  url: string | null
  cadence: number
  runAt: string | null
  minuteOfDay: number | null
  dayOfWeek: number | null
  graceMinutes: number
  active: boolean
  lastNewsId: number | null
  createdBy: string
  createdAt: string
  cancelledAt: string | null
  lastFire: NewsScheduleFire | null
}

export interface NewsInView {
  id: number
  title: string
  content: string
  url: string
  publishedAt: string
  publishedBy: string
  /** True for an automatic, self-retracting item (source 1, 2 or 3). */
  auto: boolean
  /** 0 admin · 1 automatic real jackpot · 2 automatic virtual jackpot (V482) · 3 the daily golden board (V485). */
  source: number
}

export interface NewsSchedulePlan {
  title: string
  content: string
  url: string | null
  cadence: number
  runAt: string | null
  minuteOfDay: number | null
  dayOfWeek: number | null
  graceMinutes: number
}

async function orderResult(res: Response): Promise<Result<{ orderId: number }>> {
  return res.ok ? { ok: true, value: (await res.json()) as { orderId: number } } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function publishNews(requestId: string, title: string, content: string, url: string | null): Promise<Result<{ orderId: number }>> {
  return orderResult(await fetch('/api/admin/news/publish', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ requestId, title, content, url }),
  }))
}

export async function retractNews(requestId: string, newsId: number): Promise<Result<{ orderId: number }>> {
  return orderResult(await fetch('/api/admin/news/retract', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ requestId, newsId }),
  }))
}

export async function sendMail(
  requestId: string, title: string, content: string, audience: 1 | 2, usernames: string[] | null): Promise<Result<{ orderId: number }>> {
  return orderResult(await fetch('/api/admin/mail/send', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ requestId, title, content, audience, usernames }),
  }))
}

/** Takes a mail send back: the worker hides every mail it wrote, and each bell falls. 404 `no_such_send` when the order is not a send. */
export async function recallMail(requestId: string, orderId: number): Promise<Result<{ orderId: number }>> {
  return orderResult(await fetch('/api/admin/mail/recall', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ requestId, orderId }),
  }))
}

export async function createNewsSchedule(requestId: string, plan: NewsSchedulePlan): Promise<Result<{ orderId: number }>> {
  return orderResult(await fetch('/api/admin/news/schedules', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ requestId, ...plan }),
  }))
}

export async function cancelNewsSchedule(id: number): Promise<Result<null>> {
  const res = await fetch(`/api/admin/news/schedules/${id}/cancel`, {
    method: 'POST',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok ? { ok: true, value: null } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function listNewsOrders(query: { id?: number; before?: number; limit?: number }): Promise<Result<NewsPostOrder[]>> {
  const params = new URLSearchParams()
  if (query.id != null) params.set('id', String(query.id))
  if (query.before != null) params.set('before', String(query.before))
  params.set('limit', String(query.limit ?? 50))
  const res = await fetch(`/api/admin/news/orders?${params.toString()}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as NewsPostOrder[] } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function listNewsSchedules(query: { before?: number; limit?: number }): Promise<Result<NewsSchedule[]>> {
  const params = new URLSearchParams()
  if (query.before != null) params.set('before', String(query.before))
  params.set('limit', String(query.limit ?? 50))
  const res = await fetch(`/api/admin/news/schedules?${params.toString()}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as NewsSchedule[] } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function newsInView(): Promise<Result<NewsInView[]>> {
  const res = await fetch('/api/admin/news/in-view', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as NewsInView[] } : { ok: false, error: await errorCode(res), status: res.status }
}

export interface AutoNewsSettings {
  jackpotNewsOn: boolean
  jackpotThreshold: number
  jackpotPerHour: number
  goldenBoardOn: boolean
  autoRetractHours: number
  updatedBy: string | null
  updatedAt: string | null
}

export async function getAutoNewsSettings(): Promise<Result<AutoNewsSettings>> {
  const res = await fetch('/api/admin/news/auto-settings', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as AutoNewsSettings } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setAutoNewsSettings(settings: {
  jackpotOn: boolean
  threshold: number
  perHour: number
  goldenOn: boolean
  retractHours: number
}): Promise<Result<null>> {
  const res = await fetch('/api/admin/news/auto-settings', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify(settings),
  })
  return res.ok ? { ok: true, value: null } : { ok: false, error: await errorCode(res), status: res.status }
}

/** The automatic mails (V487): each switch with the instant it went on (null: off), the big win's threshold, mails sent so far. */
export interface AutoMailSettings {
  welcomeOn: boolean
  welcomeSince: string | null
  jackpotMailOn: boolean
  jackpotMailSince: string | null
  bigWinOn: boolean
  bigWinSince: string | null
  bigWinThreshold: number
  welcomeSent: number
  jackpotSent: number
  bigWinSent: number
  updatedBy: string | null
  updatedAt: string | null
}

export async function getAutoMailSettings(): Promise<Result<AutoMailSettings>> {
  const res = await fetch('/api/admin/news/auto-mail', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as AutoMailSettings } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setAutoMailSettings(settings: {
  welcomeOn: boolean
  jackpotOn: boolean
  bigWinOn: boolean
  threshold: number
}): Promise<Result<null>> {
  const res = await fetch('/api/admin/news/auto-mail', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify(settings),
  })
  return res.ok ? { ok: true, value: null } : { ok: false, error: await errorCode(res), status: res.status }
}

/** One lobby ticker line ("Notify", V483): the words as the admin wrote them (DOMAIN.COM kept), on or off. */
export interface NotifyLine {
  id: number
  text: string
  enabled: boolean
  createdBy: string
  createdAt: string
  updatedBy: string | null
  updatedAt: string | null
}

/** The ticker's lines, with what the page needs to preview them as a player sees them. domain: the site's host, upper-case, or null. */
export interface NotifyBoard {
  domain: string | null
  token: string
  mostLines: number
  mostLength: number
  lines: NotifyLine[]
}

export async function getNotify(): Promise<Result<NotifyBoard>> {
  const res = await fetch('/api/admin/news/notify', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as NotifyBoard } : { ok: false, error: await errorCode(res), status: res.status }
}

async function postNotify(path: string, body: unknown): Promise<Result<{ id: number }>> {
  const res = await fetch(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify(body ?? {}),
  })
  return res.ok ? { ok: true, value: (await res.json()) as { id: number } } : { ok: false, error: await errorCode(res), status: res.status }
}

export const addNotify = (text: string): Promise<Result<{ id: number }>> => postNotify('/api/admin/news/notify', { text })
export const updateNotify = (id: number, text: string, enabled: boolean): Promise<Result<{ id: number }>> =>
  postNotify(`/api/admin/news/notify/${id}/update`, { text, enabled })
export const deleteNotify = (id: number): Promise<Result<{ id: number }>> => postNotify(`/api/admin/news/notify/${id}/delete`, {})
export const moveNotify = (id: number, up: boolean): Promise<Result<{ id: number }>> => postNotify(`/api/admin/news/notify/${id}/move`, { up })

/**
 * One row of "Banner sảnh" (V530, V831, V834) as the page reads it: no bytes. `tap` is what a tap does on this line's wire (BannerTap:
 * 0 nothing · 1 link · 2 a lobby tile · 3..17 a popup) and `tapArg` its one argument; `action`, `link` and `gameId` are Sunwin's, which no
 * portal of this line serves. `spot` says which list the row is in — 0 the lobby's banner strip, 1 the event popup's news, which alone
 * carries a `title`.
 */
export interface LobbyBanner {
  id: number
  spot: 0 | 1
  title: string | null
  imageType: 1 | 2
  imageHash: string
  bytes: number
  width: number
  height: number
  tap: number
  tapArg: string | null
  action: number
  link: string | null
  gameId: number | null
  enabled: boolean
  startsAt: string | null
  endsAt: string | null
  showing: boolean
  createdBy: string
  createdAt: string
  updatedBy: string | null
  updatedAt: string | null
}

/** The rules the page shows and checks with — the server's own numbers (BannerImages, BannerCommands). */
export interface LobbyBannerRules {
  mostBanners: number
  mostBytes: number
  heavyBytes: number
  leastSide: number
  mostSide: number
  frameWidth: number
  frameHeight: number
  suggestedWidth: number
  suggestedHeight: number
  framePercent: number
  mostLinkLength: number
  /** Banners the lobby draws; it drops the rest without a word. */
  mostShown: number
  /** The lobby tiles a tap may open, as the clients spell them. */
  lobbyTiles: string[]
  /** The keys the settings popup scrolls to. */
  settingKeys: string[]
  /** Sunwin's full-screen games: no page of this line reads it. */
  lobbyGames: number[]
  /** News the event popup holds, and how long one line may be (V834). */
  mostEvents: number
  mostTitleLength: number
  /** The popup's frame: a picture is drawn there at its own pixels, so one bigger is refused. */
  eventWidth: number
  eventHeight: number
  /** The taps the popup's button knows, a subset of a banner's. */
  eventTaps: number[]
}

/** The live-chat button's links (V531); null = unset. */
export interface LobbySupport {
  chatUrl: string | null
  vipChatUrl: string | null
  updatedBy: string | null
  updatedAt: string | null
}

export interface LobbyBannerBoard {
  rules: LobbyBannerRules
  support: LobbySupport
  banners: LobbyBanner[]
}

export async function getLobbyBanners(): Promise<Result<LobbyBannerBoard>> {
  const res = await fetch('/api/admin/lobby/banners', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as LobbyBannerBoard } : { ok: false, error: await errorCode(res), status: res.status }
}

/** The picture of a banner, from the admin host (its CSP shows its own origin's pictures only); ?h= names it, so a new one is a new URL. */
export const lobbyBannerImageUrl = (banner: LobbyBanner): string => `/api/admin/lobby/banners/${banner.id}/image?h=${banner.imageHash.slice(0, 16)}`

async function postBannerPicture(path: string, file: File): Promise<Result<{ id: number }>> {
  const res = await fetch(path, {
    method: 'POST',
    headers: { 'Content-Type': file.type || 'application/octet-stream', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: file,
  })
  return res.ok ? { ok: true, value: (await res.json()) as { id: number } } : { ok: false, error: await errorCode(res), status: res.status }
}

export const addLobbyBanner = (file: File): Promise<Result<{ id: number }>> => postBannerPicture('/api/admin/lobby/banners', file)
export const setLobbyBannerImage = (id: number, file: File): Promise<Result<{ id: number }>> => postBannerPicture(`/api/admin/lobby/banners/${id}/image`, file)

/** A news item of the event popup: the picture is the body, the line comes in the query (V834). */
export const addLobbyEvent = (file: File, title: string): Promise<Result<{ id: number }>> =>
  postBannerPicture(`/api/admin/lobby/events?title=${encodeURIComponent(title)}`, file)
export const setLobbyEventImage = (id: number, file: File): Promise<Result<{ id: number }>> => postBannerPicture(`/api/admin/lobby/events/${id}/image`, file)

/** The line, what the button opens, the switch and the window — what the event popup's rows save. */
export interface LobbyEventSettings {
  title: string
  tap: number
  argument: string | null
  enabled: boolean
  startsAt: string | null
  endsAt: string | null
}

export const setLobbyEvent = (id: number, settings: LobbyEventSettings): Promise<Result<{ id: number }>> =>
  postNotify(`/api/admin/lobby/events/${id}/update`, settings)

export interface LobbyBannerSettings {
  action: number
  link: string | null
  gameId: number | null
  enabled: boolean
  startsAt: string | null
  endsAt: string | null
}

export const updateLobbyBanner = (id: number, settings: LobbyBannerSettings): Promise<Result<{ id: number }>> =>
  postNotify(`/api/admin/lobby/banners/${id}/update`, settings)

/** What a tap does on the generation-B wire, the window and the switch (V831) — what "Banner sảnh" saves. */
export interface LobbyBannerTapSettings {
  tap: number
  argument: string | null
  enabled: boolean
  startsAt: string | null
  endsAt: string | null
}

export const setLobbyBannerTap = (id: number, settings: LobbyBannerTapSettings): Promise<Result<{ id: number }>> =>
  postNotify(`/api/admin/lobby/banners/${id}/tap`, settings)
export const moveLobbyBanner = (id: number, up: boolean): Promise<Result<{ id: number }>> => postNotify(`/api/admin/lobby/banners/${id}/move`, { up })
export const deleteLobbyBanner = (id: number): Promise<Result<{ id: number }>> => postNotify(`/api/admin/lobby/banners/${id}/delete`, {})
export const setLobbySupport = (chatUrl: string, vipChatUrl: string): Promise<Result<{ id: number }>> =>
  postNotify('/api/admin/lobby/support', { chatUrl, vipChatUrl })

/** How the lobby is dressed and where its support menu leads ("Mùa & link sảnh", V830); a link is null while unset. */
export interface LobbyLook {
  /** The client's own number, 0..7: 0 none, 1 Euro, 2 New Year, 3 Noel, 4 World Cup, 5 30/4, 6 Mid-Autumn, 7 Halloween. */
  season: number
  seasonBy: string | null
  seasonAt: string | null
  liveChatUrl: string | null
  /** The hotline popup's numbers, separated by commas. */
  hotlines: string | null
  telegramUrl: string | null
  facebookUrl: string | null
  linksBy: string | null
  linksAt: string | null
}

/** pictures: the folder of this portal's own client's seasons (public/season/<pictures>). */
export interface LobbyLookBoard {
  pictures: string
  mostHotlines: number
  look: LobbyLook
}

export async function getLobbyLook(): Promise<Result<LobbyLookBoard>> {
  const res = await fetch('/api/admin/lobby/look', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as LobbyLookBoard } : { ok: false, error: await errorCode(res), status: res.status }
}

/** The four links as typed; "" unsets one. */
export interface LobbyLinks {
  liveChatUrl: string
  hotlines: string
  telegramUrl: string
  facebookUrl: string
}

async function postLobbyLook(path: string, body: unknown): Promise<Result<null>> {
  const res = await fetch(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify(body),
  })
  return res.ok ? { ok: true, value: null } : { ok: false, error: await errorCode(res), status: res.status }
}

export const setLobbySeason = (season: number): Promise<Result<null>> => postLobbyLook('/api/admin/lobby/season', { season })
export const setLobbyLinks = (links: LobbyLinks): Promise<Result<null>> => postLobbyLook('/api/admin/lobby/links', links)

/** One quest of the lobby's popup ("Nhiệm vụ", V775/V841) as the page reads it; measure 1 rounds · 2 the stake played · 3 rounds won. */
export interface AdminQuest {
  id: number
  code: string
  /** true: the day's quest (counted again from 00:00 Vietnam time); false: a standing one, paid once an account. */
  daily: boolean
  title: string
  content: string
  measure: 1 | 2 | 3
  /** The games counted, their canonical ids; null = every game. */
  games: number[] | null
  cardTables: boolean
  target: number
  reward: number
  /** The lobby tile the "Đi tới" button opens (vgmn_100…); null = no button. */
  lobbyGameId: string | null
  position: number
  enabled: boolean
  createdAt: string
  claims: number
  paid: number
  claimsToday: number
  paidToday: number
}

/** A reward paid, as the "Ai đã nhận" list reads it. */
export interface AdminQuestClaim {
  playerId: number
  username: string
  questId: number
  code: string
  daily: boolean
  /** The business day "yyyy-MM-dd" of a daily quest, "once" of a standing one. */
  period: string
  amount: number
  claimedAt: string
}

/** The rules the page shows and checks with — the server's own numbers (QuestCatalogAdmin). */
export interface AdminQuestRules {
  mostQuests: number
  mostClaims: number
  mostGames: number
  mostTitle: number
  mostContent: number
  mostReward: number
  /** Words the client reads as a top-up, which turn a quest's button into its deposit popup: barred unless the quest has a tile. */
  topUpWords: string[]
}

export interface AdminQuestBoard {
  rules: AdminQuestRules
  quests: AdminQuest[]
}

export async function getQuests(): Promise<Result<AdminQuestBoard>> {
  const res = await fetch('/api/admin/quests', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as AdminQuestBoard } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getQuestClaims(quest: number | null, before: string | null, limit: number): Promise<Result<AdminQuestClaim[]>> {
  const query = new URLSearchParams({ limit: String(limit) })
  if (quest != null) query.set('quest', String(quest))
  if (before != null) query.set('before', before)
  const res = await fetch(`/api/admin/quests/claims?${query.toString()}`, { headers: { Accept: 'application/json' } })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { claims: AdminQuestClaim[] }).claims }
    : { ok: false, error: await errorCode(res), status: res.status }
}

/** A quest as the page writes it; `daily` is read at an add alone (a quest never changes group), `games` null = every game. */
export interface AdminQuestFields {
  code: string
  daily: boolean
  title: string
  content: string
  measure: number
  games: number[] | null
  cardTables: boolean
  target: number
  reward: number
  lobbyGameId: string | null
  enabled: boolean
}

export const addQuest = (fields: AdminQuestFields): Promise<Result<{ id: number }>> => postNotify('/api/admin/quests', fields)
export const updateQuest = (id: number, fields: AdminQuestFields): Promise<Result<{ id: number }>> => postNotify(`/api/admin/quests/${id}/update`, fields)
export const setQuestEnabled = (id: number, enabled: boolean): Promise<Result<{ id: number }>> => postNotify(`/api/admin/quests/${id}/enabled`, { enabled })
export const moveQuest = (id: number, up: boolean): Promise<Result<{ id: number }>> => postNotify(`/api/admin/quests/${id}/move`, { up })
export const deleteQuest = (id: number): Promise<Result<{ id: number }>> => postNotify(`/api/admin/quests/${id}/delete`, {})

// ---- The promotion budget ("Quỹ khuyến mãi", V842: the page writes the move, the worker moves the coins, the page asks the move) ----

/** What the page shows at the top. Every number is coins but `claims` and `waiting`, which are counts. */
export interface AdminPromoBudget {
  budget: number
  paid: number
  paidToday: number
  claims: number
  waiting: number
  filled: number
  taken: number
}

/** One move. status 0 waiting for the worker · 1 done (budgetAfter says what the budget held after it) · 2 refused (answer says why). */
export interface AdminPromoMove {
  id: number
  amount: number
  requestedBy: string
  note: string
  requestedAt: string
  status: number
  budgetAfter: number | null
  answer: string | null
  doneAt: string | null
}

export interface AdminPromoBudgetBoard {
  board: AdminPromoBudget
  moves: AdminPromoMove[]
  /** The most a move may be, either way (what the client can read: 2^53 − 1). */
  mostMove: number
}

export async function getPromoBudget(): Promise<Result<AdminPromoBudgetBoard>> {
  const res = await fetch('/api/admin/promo-budget', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as AdminPromoBudgetBoard } : { ok: false, error: await errorCode(res), status: res.status }
}

/** The moves before `before` (null: the newest), newest first. */
export async function getPromoMoves(before: number | null, limit: number): Promise<Result<AdminPromoMove[]>> {
  const query = new URLSearchParams({ limit: String(limit) })
  if (before != null) query.set('before', String(before))
  const res = await fetch(`/api/admin/promo-budget/moves?${query.toString()}`, { headers: { Accept: 'application/json' } })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { moves: AdminPromoMove[] }).moves }
    : { ok: false, error: await errorCode(res), status: res.status }
}

/** One move, for the page to ask until the worker has answered it. */
export async function getPromoMove(id: number): Promise<Result<AdminPromoMove>> {
  const res = await fetch(`/api/admin/promo-budget/moves/${id}`, { headers: { Accept: 'application/json' } })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { move: AdminPromoMove }).move }
    : { ok: false, error: await errorCode(res), status: res.status }
}

/** Orders `amount` coins into the budget (> 0) or back out of it (< 0). The same requestId is the same move: sent twice, the coins move
 *  once. A large one asks a code (B6), then goes again with the same requestId. */
export async function movePromoBudget(requestId: string, amount: number, note: string): Promise<Result<{ id: number }>> {
  const res = await guarded('/api/admin/promo-budget/move', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ requestId, amount, note }),
  })
  return res.ok ? { ok: true, value: (await res.json()) as { id: number } } : { ok: false, error: await errorCode(res), status: res.status }
}

export interface AdminGame {
  id: number
  open: boolean
  changedAt: string
  changedBy: string
  note: string | null
  tableHosted: boolean
  driven: boolean
  /** When the newest Dealer round of a Live game was first seen; null for any other game, and for one never seen. */
  lastDealerRoundAt: string | null
}

export async function listGames(): Promise<Result<AdminGame[]>> {
  const res = await fetch('/api/admin/games', { headers: { Accept: 'application/json' } })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { items: AdminGame[] }).items }
    : { ok: false, error: await errorCode(res), status: res.status }
}

/** Opens or closes a game: a dangerous write, it asks a code (B6). */
export async function setGameSwitch(id: number, open: boolean, note: string | null): Promise<Result<null>> {
  const res = await guarded(`/api/admin/games/${id}/switch`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ open, note }),
  })
  return res.ok ? { ok: true, value: null } : { ok: false, error: await errorCode(res), status: res.status }
}

// Set-result (chỉnh cầu, level 2): the dice the game's next round will be forced to. Tài Xỉu (gid 100) only for now.
export interface GameResult {
  die1: number
  die2: number
  die3: number
  createdBy: string
  createdAt: string
  note: string | null
}

export async function getGameResult(id: number): Promise<Result<GameResult | null>> {
  const res = await fetch(`/api/admin/games/${id}/result`, { headers: { Accept: 'application/json' } })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { result: GameResult | null }).result }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setGameResult(id: number, die1: number, die2: number, die3: number, note: string | null): Promise<Result<GameResult>> {
  const res = await fetch(`/api/admin/games/${id}/result`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ die1, die2, die3, note }),
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { result: GameResult }).result }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function clearGameResult(id: number): Promise<Result<boolean>> {
  const res = await fetch(`/api/admin/games/${id}/result`, {
    method: 'DELETE',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { cleared: boolean }).cleared }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// The live table the chỉnh-cầu page shows (built server-side by the read-only V040 gate). side: 1 Tài, 2 Xỉu.
// round.status: 1 open · 2 closed · 3 settled · 4 voided · 5 frozen.
// round totals (taiStake/taiPlayers/…) are the WHOLE round (every player). bettors is the LIST: only real players
// (kind 1) — bots and the crowd are hidden. pnl is lifetime net (can be
// negative); ip is the last-login IP (null when the account has never logged in).
export interface GameTable {
  round: {
    sid: number
    status: number
    opensAt: string
    closesAt: string
    die1: number | null
    die2: number | null
    die3: number | null
    taiStake: number
    taiPlayers: number
    xiuStake: number
    xiuPlayers: number
  } | null
  bettors: Array<{
    id: number
    name: string
    username: string
    kind: number
    effLabel: number
    side: number
    stake: number
    balance: number
    pnl: number
    ip: string | null
  }>
  history: Array<{ sid: number; die1: number; die2: number; die3: number }>
  pending: { die1: number; die2: number; die3: number; createdBy: string; createdAt: string; note: string | null } | null
  // The virtual jackpot (V577): on — whether it runs (its switch as the game's host reads it; off, the page shows "Tắt" and locks
  // its pop buttons) —, the pool (absent when the game has none) and its newest asks. gate: 1 Tài, 2 Xỉu. status: 1 asked,
  // 2 popped, 3 cancelled (reason). origin (V772): 1 an admin's ask, 2 the round's own result by the game's rule (born popped).
  jackpot: {
    on: boolean
    amount?: number
    seed?: number
    contributionBps?: number
    cap?: number | null
    asks?: Array<{
      id: number
      gn: number
      gate: number
      status: number
      origin: number
      askedBy: string
      askedAt: string
      decidedAt: string | null
      reason: string | null
      amount: number | null
      note: string | null
      shares: number
      realShares: number
      realPaid: number
    }>
  }
}

export async function getGameTable(id: number): Promise<Result<GameTable>> {
  const res = await fetch(`/api/admin/games/${id}/table`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as GameTable } : { ok: false, error: await errorCode(res), status: res.status }
}

// ---- Tài Xỉu 100's page (V970): the board the page polls, the business day with the newest hundred rounds, one round whole. "Real" is a
// player of kind 1; the rest of a side is the bots' and the crowd's. Sides: 1 Tài, 2 Xỉu. ----
export interface TaiXiuGate {
  side: number
  realStake: number
  realPlayers: number
  realBets: number
  crowdStake: number
  crowdPlayers: number
}

export interface TaiXiuPerson {
  id: number
  name: string
  username: string
  effLabel: number
  side: number
  stake: number
  bets: number
  // Written at the close; a voided round gave the stake back whole.
  refund: number | null
  payout: number | null
  jackpot: number
}

// Of a round of Tài Xỉu MD5 alone (2100): the md5 its players saw before the bets; the string shown for it, null until the round has
// closed; and whether that md5 is of that string: not once a set result or the auto-lose has changed the dice drawn. crowdKnown: its gates
// have the crowd's money; false for a round the virtual table no longer shows, whose chips no row kept.
export interface TaiXiuMd5Round {
  crowdKnown?: boolean
  md5?: string | null
  rs?: string | null
  matches?: boolean | null
}

export interface TaiXiuRound extends TaiXiuMd5Round {
  sid: number
  // 1 open · 2 closed, paying · 3 settled · 4 voided · 5 frozen, to void.
  status: number
  opensAt: string
  closesAt: string
  endedAt: string | null
  die1: number | null
  die2: number | null
  die3: number | null
  matched: number | null
  rakeBp: number
  gates: TaiXiuGate[]
  people: TaiXiuPerson[]
  set: { die1: number; die2: number; die3: number; by: string; at: string; note: string | null } | null
  // status 1 asked, 2 popped; origin 1 an admin's ask, 2 the old rule's.
  pop: { gate: number; status: number; origin: number; by: string; at: string; amount: number | null; realPaid: number } | null
}

// The live table's document (one read: no two parts are of two rounds) and, beside it, the split money.
export interface TaiXiuBoard extends GameTable {
  now: string
  live: {
    sid: number
    status: number
    payMs: number
    rakeBp: number
    closedAt: string | null
    gates: TaiXiuGate[]
    // What the house keeps of the real stakes were each side to win, the betting stopped now; null once it has stopped.
    house: { tai: number; xiu: number } | null
    // What it did keep, from the close on.
    net: number | null
  } & TaiXiuMd5Round | null
  last: TaiXiuRound | null
}

export interface TaiXiuDay {
  day: {
    rounds: number
    tai: number
    realRounds: number
    players: number
    staked: number
    returned: number
    jackpotPaid: number
    pops: number
    set: number
  }
  // Newest first. stake, returned: the real players'.
  rounds: Array<{
    sid: number
    status: number
    die1: number | null
    die2: number | null
    die3: number | null
    endedAt: string
    players: number
    stake: number
    returned: number
    set: boolean
    pop: { gate: number; amount: number; realPaid: number } | null
  }>
}

async function taiXiuRead<T>(id: number, path: string): Promise<Result<T>> {
  const res = await fetch(`/api/admin/games/${id}/${path}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as T } : { ok: false, error: await errorCode(res), status: res.status }
}

export const getTaiXiuBoard = (id: number): Promise<Result<TaiXiuBoard>> => taiXiuRead(id, 'taixiu-board')
export const getTaiXiuDay = (id: number): Promise<Result<TaiXiuDay>> => taiXiuRead(id, 'taixiu-day')
export const getTaiXiuRound = (id: number, sid: number): Promise<Result<TaiXiuRound>> => taiXiuRead(id, `taixiu-round/${sid}`)

// ---- The games only some portals serve (docs/cong/README.md §6): the canonical ids this portal's hosts serve, from the portal layer's one
// table. A page of such a game shows only when its id is here; its own endpoints still answer 404 on a portal that does not serve it. ----
export async function getPortalGames(): Promise<Result<number[]>> {
  const res = await fetch('/api/admin/portal-games', { headers: { Accept: 'application/json' } })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { games: number[] }).games }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// ---- Tài Xỉu MD5's board (V770; the owner, 2026-12-17: the house pays MD5 out of its capital, no fund, no cap). round: the round on
// the table now, its md5 as the players saw it before the bets, its book — what each side's winners would take (returnTai, returnXiu),
// the reserve its escrow holds above the stakes — never its drawn dice. day / week: what the house won (stakes less payouts) over the
// settled rounds since the start of the business day / of the seven business days to today. ----
export interface Md5Totals {
  rounds: number
  staked: number
  paid: number
  net: number
}

export interface Md5Board {
  gameId: number
  round: {
    sid: number
    status: number
    opensAt: string
    closesAt: string
    md5: string
    returnTai: number
    returnXiu: number
    reserve: number
    staked: number
  } | null
  day: Md5Totals
  week: Md5Totals
}

export async function getTaiXiuMd5Board(id: number): Promise<Result<Md5Board>> {
  const res = await fetch(`/api/admin/games/${id}/taixiu-md5`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as Md5Board } : { ok: false, error: await errorCode(res), status: res.status }
}

// Auto thua (auto-lose, standing per game): a page of its own, apart from chỉnh cầu. A 0–100 dial: the % of rounds the
// server forces onto the least-money result while sign-up is closed (0 off, 100 every round). Set any time; no effect
// until sign-up is closed.
export async function getAutoLose(id: number): Promise<Result<number>> {
  const res = await fetch(`/api/admin/games/${id}/auto-lose`, { headers: { Accept: 'application/json' } })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { percent: number }).percent }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setAutoLose(id: number, percent: number): Promise<Result<number>> {
  const res = await fetch(`/api/admin/games/${id}/auto-lose`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ percent }),
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { percent: number }).percent }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// Bầu Cua set-result (chỉnh cầu): three animals, eid 0..5 (0 nai, 1 bầu, 2 gà, 3 cá, 4 cua, 5 tôm).
// A bonus cell of Bầu Cua Bonus (3012, V956): the gate it lights, how many of the round's dice it names, and what it pays in profit —
// null only in a set that left it to the close to draw from the version's table.
export interface BauCuaCell {
  gate: number
  dice: number
  payout: number | null
}

export interface BauCuaResult {
  die1: number
  die2: number
  die3: number
  createdBy: string
  createdAt: string
  note: string | null
  cells: BauCuaCell[]
}

export async function getBauCuaResult(id: number): Promise<Result<BauCuaResult | null>> {
  const res = await fetch(`/api/admin/games/${id}/baucua-result`, { headers: { Accept: 'application/json' } })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { result: BauCuaResult | null }).result }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setBauCuaResult(
  id: number,
  die1: number,
  die2: number,
  die3: number,
  note: string | null,
  cells?: readonly BauCuaCell[],
): Promise<Result<BauCuaResult>> {
  const res = await fetch(`/api/admin/games/${id}/baucua-result`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ die1, die2, die3, note, cells: cells && cells.length > 0 ? cells : null }),
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { result: BauCuaResult }).result }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function clearBauCuaResult(id: number): Promise<Result<boolean>> {
  const res = await fetch(`/api/admin/games/${id}/baucua-result`, {
    method: 'DELETE',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { cleared: boolean }).cleared }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// Baccarat set-result (chỉnh cầu): a class of coup — winner 1 Con · 2 Cái · 3 Hoà, and whether each hand opens on a pair.
export interface BaccaratResult {
  winner: number
  playerPair: boolean
  bankerPair: boolean
  createdBy: string
  createdAt: string
  note: string | null
}

// Keno 2415's board (the gen-B portals' Keno, 20 balls of 80; game.keno_twenty_of_eighty_admin_table, V691, with what KenoTwentyOfEightyResultAdmin adds by the
// version's rules): the newest round of its one table — its twenty balls (as they fell) only once its bets are closed (status 2 closed, 3 settled; 1 open, 4 refunded,
// 5 refunding), with their total, how many are of 1..40, the gates they make win (the client's bet_type names) and what they left the house —, its money per gate and
// rate (rate: the hundredths the bets were taken at, paytable: what the table takes now), its real bettors, the newest 100 settled rounds, the set result waiting.
export interface KenoTwentyOfEightyTable {
  now: string
  round: {
    counter: number
    status: number
    opensAt: string
    closesAt: string
    settlesAt: string
    endsAt: string
    steered: boolean
    balls: number[] | null
    total?: number
    lowCount?: number
    wins?: string[]
    houseNet?: number
    players: number
  } | null
  gates: Array<{ gate: number; wire: string; rate: number; paytable: number; stake: number; players: number }>
  bettors: Array<{
    id: number
    name: string
    username: string
    kind: number
    effLabel: number
    stake: number
    returned: number | null
    gates: Array<{ gate: number; wire: string; stake: number }>
    balance: number
    pnl: number
    ip: string | null
  }>
  history: Array<{ counter: number; balls: number[]; steered: boolean; total: number; lowCount: number; wins: string[] }>
  pending: { balls: number[]; createdBy: string; createdAt: string; note: string | null } | null
}

// What twenty balls would do to Keno 2415's newest round (KenoTwentyOfEightyResultAdmin, by TwentyOfEightyRules.Settle): their total, how many are of 1..40,
// the gates they make win, what the round took and would give back, what the house would keep.
export interface KenoTwentyOfEightyPreview {
  balls: number[]
  total: number
  lowCount: number
  wins: string[]
  staked: number
  returned: number
  houseNet: number
}

export async function getKenoTwentyOfEightyTable(id: number): Promise<Result<KenoTwentyOfEightyTable>> {
  const res = await fetch(`/api/admin/games/${id}/keno80-table`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as KenoTwentyOfEightyTable } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function previewKenoTwentyOfEighty(id: number, balls: number[]): Promise<Result<KenoTwentyOfEightyPreview>> {
  const res = await fetch(`/api/admin/games/${id}/keno80-preview?balls=${balls.join(',')}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as KenoTwentyOfEightyPreview } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function bestKenoTwentyOfEighty(id: number): Promise<Result<KenoTwentyOfEightyPreview>> {
  const res = await fetch(`/api/admin/games/${id}/keno80-best`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as KenoTwentyOfEightyPreview } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setKenoTwentyOfEightyResult(id: number, balls: number[], note: string | null): Promise<Result<KenoTwentyOfEightyTable['pending']>> {
  const res = await fetch(`/api/admin/games/${id}/keno80-result`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ balls, note }),
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { result: KenoTwentyOfEightyTable['pending'] }).result }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function clearKenoTwentyOfEightyResult(id: number): Promise<Result<boolean>> {
  const res = await fetch(`/api/admin/games/${id}/keno80-result`, {
    method: 'DELETE',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { cleared: boolean }).cleared }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// Number Game 609's board for ONE of its six tables (the gen-B portals' Number Game, three balls of 75 — Mini 35; game.number_game_admin_table, V902, with what
// NumberGameResultAdmin adds by the version's rules): the table's newest round with its three windows — each window's status (0 waiting, 1 open, 2 closed, 3 settled,
// 4 voided), when it opens and closes, its ball once the close drew it (the operator's board, not the client's wire, where a ball waits for 3) and whether a lever
// chose it —, the round's money by settling window, gate and the rate the bets were taken at, its real bettors, the newest 60 settled rounds, the set result waiting
// for the table's NEXT round. A gate is a (kind, index) pair: the wire name is ambiguous (next_h is Next High, Blue and Warrior 2).
export interface NumberGameGate { kind: number; index: number }

export interface NumberGameTable {
  now: string
  board: number
  round: {
    counter: number
    status: number
    opensAt: string
    segmentSeconds: number
    endsAt: string
    settledAt: string | null
    players: number
    segments: Array<{ segment: number; status: number; opensAt: string; closesAt: string; ball: number | null; steered: boolean }>
    staked?: number
    returned?: number
    houseNet?: number
    wins?: NumberGameGate[]
  } | null
  gates: Array<{ segment: number; settles: number; kind: number; index: number; wire: string; rate: number; stake: number; players: number }>
  bettors: Array<{
    id: number
    name: string
    username: string
    kind: number
    effLabel: number
    stake: number
    returned: number | null
    gates: Array<{ segment: number; kind: number; index: number; wire: string; stake: number }>
    balance: number
    pnl: number
    ip: string | null
  }>
  history: Array<{ counter: number; balls: number[] | null; steered: boolean; settledAt: string }>
  pending: { balls: number[]; createdBy: string; createdAt: string; note: string | null } | null
}

// What one, two or three balls would do to a table's newest round (NumberGameResultAdmin, by NumberGameRules.SettleSegment), window by window and in total. A draw
// shorter than three balls settles only the windows it covers — the third is the one that pays Warrior.
export interface NumberGamePreview {
  tableId: number
  balls: number[]
  segments: Array<{ segment: number; ball: number; wins: NumberGameGate[]; staked: number; returned: number; houseNet: number }>
  staked: number
  returned: number
  houseNet: number
}

export async function getNumberGameTable(id: number, table: number): Promise<Result<NumberGameTable>> {
  const res = await fetch(`/api/admin/games/${id}/numbergame-table?table=${table}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as NumberGameTable } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function previewNumberGame(id: number, table: number, balls: number[]): Promise<Result<NumberGamePreview>> {
  const res = await fetch(`/api/admin/games/${id}/numbergame-preview?table=${table}&balls=${balls.join(',')}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as NumberGamePreview } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function bestNumberGame(id: number, table: number): Promise<Result<NumberGamePreview>> {
  const res = await fetch(`/api/admin/games/${id}/numbergame-best?table=${table}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as NumberGamePreview } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setNumberGameResult(
  id: number, table: number, balls: number[], note: string | null,
): Promise<Result<NumberGameTable['pending']>> {
  const res = await fetch(`/api/admin/games/${id}/numbergame-result`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ table, balls, note }),
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { result: NumberGameTable['pending'] }).result }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function clearNumberGameResult(id: number, table: number): Promise<Result<boolean>> {
  const res = await fetch(`/api/admin/games/${id}/numbergame-result?table=${table}`, {
    method: 'DELETE',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { cleared: boolean }).cleared }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// Bát Môn 601's board (the gen-B portals' eight gates on four wheels; game.batmon_admin_table, V752, with what BatMonResultAdmin adds by the game's
// rules): the newest round (or the one asked by number) — its cells (rs.d: a cell per wheel, wheel × 8 + gate) and X2 cells only once its bets are
// closed (status 2 closed, 3 settled; 1 open, 4 refunded, 5 refunding), with the gate each wheel stopped on, the wheels on their X2 cell (hits),
// what the round took, paid and left the house; lever 1 chỉnh cầu · 2 auto thua; jackpot: the round popped —, its real money per gate (0..7),
// its real bettors, the newest 100 settled rounds, the set result waiting, the jackpot and its newest asks (status 1 asked · 2 popped · 3 cancelled).
export interface BatMonTable {
  now: string
  round: {
    counter: number
    status: number
    opensAt: string
    closesAt: string
    settlesAt: string
    endsAt: string
    closedAt: string | null
    settledAt: string | null
    voidedAt: string | null
    cells: number[] | null
    bonus: number[] | null
    lever: number | null
    jackpot: boolean
    players: number
    gates?: number[]
    bonusGates?: number[]
    hits?: number[]
    staked?: number
    paid?: number
    houseNet?: number
  } | null
  gates: Array<{ gate: number; stake: number; players: number }>
  // The guests of the virtual table and their stakes by gate, as a game host told them within 2 s (V975): shown, never money. Null: none told.
  virtual: { people: number; gates: Array<{ gate: number; stake: number; people: number }> } | null
  houseIf?: number[] // by gate: what the house keeps if one wheel stops on it, off its X2 cell, and the others where nobody bet
  bettors: Array<{
    id: number
    name: string
    username: string
    kind: number
    effLabel: number
    stake: number
    returned: number | null
    gates: Array<{ gate: number; stake: number }>
    balance: number
    pnl: number
    ip: string | null
  }>
  history: Array<{
    counter: number
    cells: number[]
    bonus: number[]
    lever: number | null
    jackpot: boolean
    settledAt: string
    players: number
    stake: number
    returned: number
    gates: number[]
    bonusGates: number[]
    hits: number[]
  }>
  pending: { cells: number[]; gates: number[]; createdBy: string; createdAt: string; note: string | null } | null
  jackpot: {
    amount: number
    seed: number
    contributionBps: number
    cap: number | null
    asks: Array<{
      id: number
      gn: number
      gate: number
      status: number
      askedBy: string
      askedAt: string
      decidedAt: string | null
      reason: string | null
      amount: number | null
      note: string | null
      realShares: number
      realPaid: number
    }>
  } | null
}

// What four gates (one per wheel) would do to Bát Môn 601's newest round (BatMonResultAdmin, by RoundRules.Settle): the X2 cells are drawn at the
// close whatever is set, so the return lies between least (no wheel on its X2 cell) and most (every one); returned / houseNet: under the round's
// own X2 cells, once drawn (null before).
export interface BatMonPreview {
  gates: number[]
  staked: number
  leastReturned: number
  mostReturned: number
  returned: number | null
  leastHouseNet: number
  mostHouseNet: number
  houseNet: number | null
}

export interface BatMonSetResult {
  gates: number[]
  createdBy: string
  createdAt: string
  note: string | null
}

export async function getBatMonTable(id: number, counter: number | null = null): Promise<Result<BatMonTable>> {
  const query = counter === null ? '' : `?counter=${counter}`
  const res = await fetch(`/api/admin/games/${id}/batmon-table${query}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as BatMonTable } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function previewBatMon(id: number, gates: number[]): Promise<Result<BatMonPreview>> {
  const res = await fetch(`/api/admin/games/${id}/batmon-preview?gates=${gates.join(',')}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as BatMonPreview } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setBatMonResult(id: number, gates: number[], note: string | null): Promise<Result<BatMonSetResult>> {
  const res = await fetch(`/api/admin/games/${id}/batmon-result`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ gates, note }),
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { result: BatMonSetResult }).result }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function clearBatMonResult(id: number): Promise<Result<boolean>> {
  const res = await fetch(`/api/admin/games/${id}/batmon-result`, {
    method: 'DELETE',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { cleared: boolean }).cleared }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// Bát Môn's jackpot ask (V752): of the round taking bets, on a gate 0..7 — its close lays the four wheels on it. status 'asked' | 'not_asked';
// reason why not: 'closed' (no round taking bets, or its last second) · 'forced' (a set result waits) · 'standing' (the round has an ask) ·
// 'gate' · 'no_pool'. gn: the round. 409 'disabled': the game's jackpot switch is off.
export async function askBatMonJackpot(id: number, gate: number, note: string | null): Promise<Result<{ status: string; reason: string | null; gn: number | null }>> {
  const res = await fetch(`/api/admin/games/${id}/jackpot-pop`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ gate, note, room: null }),
  })
  return res.ok
    ? { ok: true, value: (await res.json()) as { status: string; reason: string | null; gn: number | null } }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// A pop of HITCLUB's (V812) and what came of it at our table (V813): round our round's status, null for none; due whether it opened from paidSince on;
// shared the jackpot our table shared, with its players, their shares' sum, when they were paid or what stopped it; reason why not (1 refunded · 2 a gate not ours · 3 no player on it · 4 the guests there not known · 5 our own pot popped).
export interface LiveSourcePop {
  gn: number
  gate: number | null
  eid: number | null
  amount: number | null
  at: string | null
  recordedAt: string
  otherEid: number | null
  otherAmount: number | null
  round: number | null
  due: boolean
  reason: number | null
  late: boolean | null
  shared: number | null
  players: number
  won: number
  paidAt: string | null
  payError: string | null
}

// The board of a gen-B live table's jackpot, 2305 or 2306 (game.live_jackpot_admin_table, V811): the newest round (status 1 open · 2 closed ·
// 3 settled · 4 refunded · 5 refunding) under the dealer's number, its result as the feed spells it once ours is settled, its real money per gate
// (the rules' numbers), its real bettors, the pot and its newest asks (status 1 asked · 2 popped · 3 cancelled). source (V812): HITCLUB's own
// jackpot while the table shows it, null otherwise, with its newest pops — eid null while HITCLUB has not told the gate, gate null for one
// that is none of ours too, amount null until HITCLUB's history has it (minutes later), at HITCLUB's own text, other… what a later telling said instead;
// paidSince (V813), from when on our rounds share those pops, null while none does.
export interface LiveJackpotTable {
  now: string
  round: {
    gn: number
    status: number
    opensAt: string
    closesAt: string
    closedAt: string | null
    settledAt: string | null
    voidedAt: string | null
    result: string | null
  } | null
  gates: Array<{ gate: number; stake: number; players: number }>
  bettors: Array<{ id: number; name: string; username: string; stake: number; returned: number | null; gates: Array<{ gate: number; stake: number }> }>
  jackpot: BatMonTable['jackpot']
  source: {
    amount: number
    paidSince: string | null
    pops: LiveSourcePop[]
  } | null
}

export async function getLiveJackpotTable(id: number): Promise<Result<LiveJackpotTable>> {
  const res = await fetch(`/api/admin/games/${id}/live-jackpot-table`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as LiveJackpotTable } : { ok: false, error: await errorCode(res), status: res.status }
}

// A live table's jackpot ask (V811), on the round taking bets: 2305 gates 1..2, 2306 gates 1..7. status, reason, gn as askBatMonJackpot's.
export const askLiveJackpot = askBatMonJackpot

// Cò Quay Nga 611's board (the gen-B portals' six-chamber cylinder: two gunmen — 10 Xanh · 11 Đỏ — and the six chambers 1..6;
// game.russianroulette_admin_table, V932, with what RussianRouletteResultAdmin adds by the game's rules): the newest round (or the one asked
// by number) — who fired first, who was left standing, which chamber was live, where the outcome came from (1 the draw · 2 chỉnh cầu ·
// 3 auto thua · 4 a pop) and the jackpot's three reels only once its bets are closed (status 2 closed, 3 settled; 1 open, 4 refunded,
// 5 refunding), never the outcome drawn at its open; what the round took, paid and left the house —, its real money per gate, its real
// bettors, the newest 100 settled rounds, the set result waiting, the jackpot and its newest asks (status 1 asked · 2 popped · 3 cancelled).
// houseIf: what the round's real money would leave the house under each of the twelve outcomes, in the rules' own order.
export interface RussianRouletteTable {
  now: string
  round: {
    counter: number
    status: number
    opensAt: string
    closesAt: string
    settlesAt: string
    endsAt: string
    closedAt: string | null
    settledAt: string | null
    voidedAt: string | null
    starter: number | null
    winner: number | null
    chamber: number | null
    source: number | null
    reels: number[] | null
    players: number
    staked?: number
    paid?: number
    houseNet?: number
  } | null
  gates: Array<{ gate: number; stake: number; players: number }>
  houseIf: Array<{ starter: number; winner: number; chamber: number; houseNet: number }>
  bettors: Array<{
    id: number
    name: string
    username: string
    kind: number
    effLabel: number
    stake: number
    returned: number | null
    gates: Array<{ gate: number; stake: number }>
    balance: number
    pnl: number
    ip: string | null
  }>
  history: Array<{
    counter: number
    starter: number
    winner: number
    chamber: number
    source: number
    reels: number[]
    settledAt: string
    players: number
    stake: number
    returned: number
  }>
  pending: { starter: number; winner: number; chamber: number; createdBy: string; createdAt: string; note: string | null } | null
  jackpot: {
    amount: number
    seed: number
    contributionBps: number
    cap: number | null
    asks: Array<{
      id: number
      gn: number
      gate: number
      status: number
      askedBy: string
      askedAt: string
      decidedAt: string | null
      reason: string | null
      amount: number | null
      note: string | null
      realShares: number
      realPaid: number
    }>
  } | null
}

// What an outcome shown would do to Cò Quay Nga 611's newest round (RussianRouletteResultAdmin, by RoundRules.Settle): the gunman left
// standing pays 2 times a stake on him, the live chamber 6 times a stake on it, the stake included.
export interface RussianRoulettePreview {
  starter: number
  winner: number
  chamber: number
  staked: number
  returned: number
  houseNet: number
}

export interface RussianRouletteSetResult {
  starter: number
  winner: number
  chamber: number
  createdBy: string
  createdAt: string
  note: string | null
}

export async function getRussianRouletteTable(id: number, counter: number | null = null): Promise<Result<RussianRouletteTable>> {
  const query = counter === null ? '' : `?counter=${counter}`
  const res = await fetch(`/api/admin/games/${id}/russianroulette-table${query}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as RussianRouletteTable } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function previewRussianRoulette(id: number, starter: number, chamber: number): Promise<Result<RussianRoulettePreview>> {
  const res = await fetch(`/api/admin/games/${id}/russianroulette-preview?starter=${starter}&chamber=${chamber}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as RussianRoulettePreview } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setRussianRouletteResult(
  id: number,
  starter: number,
  chamber: number,
  note: string | null,
): Promise<Result<RussianRouletteSetResult>> {
  const res = await fetch(`/api/admin/games/${id}/russianroulette-result`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ starter, chamber, note }),
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { result: RussianRouletteSetResult }).result }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function clearRussianRouletteResult(id: number): Promise<Result<boolean>> {
  const res = await fetch(`/api/admin/games/${id}/russianroulette-result`, {
    method: 'DELETE',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { cleared: boolean }).cleared }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// Cò Quay Nga's jackpot ask (V932): of the round taking bets, on a CHAMBER 1..6 — its close lays that chamber live, keeps the gunman the
// draw sent first, and shows the round's own picture on all three reels. status, reason and gn as askTamHoaJackpot's.
export const askRussianRouletteJackpot = askBatMonJackpot

// Tam Hoa 602's board (the gen-B portals' one wheel of three gates, 1 Ngô · 2 Thục · 3 Ngụy; game.tamhoa_admin_table, V792 and V1131, with what
// TamHoaResultAdmin adds by the game's rules): the newest round (or the one asked by number) — its result, the result's source (1 the draw ·
// 2 chỉnh cầu · 3 auto thua · 4 a pop) and the jackpot's four reels only once its bets are closed (status 2 closed, 3 settled; 1 open,
// 4 refunded, 5 refunding), never the result drawn at its open; what the round took, paid and left the house —, its real money per gate, its
// real bettors, the newest 100 settled rounds, the set result waiting, the jackpot and its newest asks (status 1 asked · 2 popped · 3 cancelled).
export interface TamHoaTable {
  now: string
  round: {
    counter: number
    status: number
    opensAt: string
    closesAt: string
    settlesAt: string
    endsAt: string
    closedAt: string | null
    settledAt: string | null
    voidedAt: string | null
    result: number | null
    source: number | null
    reels: number[] | null
    players: number
    staked?: number
    paid?: number
    houseNet?: number
  } | null
  gates: Array<{ gate: number; stake: number; players: number }>
  // The guests of the virtual table and their stakes by gate, as a game host told them within 2 s (V975): shown, never money. Null: none told.
  virtual: { people: number; gates: Array<{ gate: number; stake: number; people: number }> } | null
  bettors: Array<{
    id: number
    name: string
    username: string
    kind: number
    effLabel: number
    stake: number
    returned: number | null
    gates: Array<{ gate: number; stake: number }>
    balance: number
    pnl: number
    ip: string | null
  }>
  history: Array<{
    counter: number
    result: number
    source: number
    reels: number[]
    settledAt: string
    players: number
    stake: number
    returned: number
  }>
  pending: { result: number; createdBy: string; createdAt: string; note: string | null } | null
  jackpot: {
    amount: number
    seed: number
    contributionBps: number
    cap: number | null
    asks: Array<{
      id: number
      gn: number
      gate: number
      status: number
      askedBy: string
      askedAt: string
      decidedAt: string | null
      reason: string | null
      amount: number | null
      note: string | null
      realShares: number
      realPaid: number
    }>
  } | null
}

// What a gate shown would do to Tam Hoa 602's newest round (TamHoaResultAdmin, by RoundRules.Settle): its gate pays 2.94 times its stake.
export interface TamHoaPreview {
  result: number
  staked: number
  returned: number
  houseNet: number
}

export interface TamHoaSetResult {
  result: number
  createdBy: string
  createdAt: string
  note: string | null
}

export async function getTamHoaTable(id: number, counter: number | null = null): Promise<Result<TamHoaTable>> {
  const query = counter === null ? '' : `?counter=${counter}`
  const res = await fetch(`/api/admin/games/${id}/tamhoa-table${query}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as TamHoaTable } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function previewTamHoa(id: number, result: number): Promise<Result<TamHoaPreview>> {
  const res = await fetch(`/api/admin/games/${id}/tamhoa-preview?result=${result}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as TamHoaPreview } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setTamHoaResult(id: number, result: number, note: string | null): Promise<Result<TamHoaSetResult>> {
  const res = await fetch(`/api/admin/games/${id}/tamhoa-result`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ result, note }),
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { result: TamHoaSetResult }).result }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function clearTamHoaResult(id: number): Promise<Result<boolean>> {
  const res = await fetch(`/api/admin/games/${id}/tamhoa-result`, {
    method: 'DELETE',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { cleared: boolean }).cleared }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// Tam Hoa's jackpot ask (V792): of the round taking bets, on a gate 1..3 — its close lays the wheel and the four reels on it. status 'asked' |
// 'not_asked'; reason why not: 'closed' (no round taking bets, or its last second) · 'forced' (a set result waits) · 'standing' (the round has
// an ask) · 'gate' · 'no_pool'. gn: the round. 409 'disabled': the game's jackpot switch is off.
export async function askTamHoaJackpot(id: number, gate: number, note: string | null): Promise<Result<{ status: string; reason: string | null; gn: number | null }>> {
  const res = await fetch(`/api/admin/games/${id}/jackpot-pop`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ gate, note, room: null }),
  })
  return res.ok
    ? { ok: true, value: (await res.json()) as { status: string; reason: string | null; gn: number | null } }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// Long Tu 612's board (the gen-B portals' two sides of four cards, 1 xanh · 2 đỏ · 3 hoà; game.longtu_admin_table, V941, with what
// LongTuResultAdmin adds by the game's rules): the newest round (or the one asked by number) — the cards TURNED OVER on each side (three
// at the most while it runs: the fourth of each side is the one a lever may still swap, and the board never holds it), the six quotes it
// published at its open, its result and the result's source (1 the deal · 2 chỉnh cầu · 3 auto thua) once its bets are closed (status 2
// closed, 3 settled; 1 open, 4 refunded, 5 refunding) —, the real money on each of its six cells, its real bettors, the newest 100 settled
// rounds, the set result waiting with how many closes have passed it by, and the newest ten set results.
export interface LongTuTable {
  now: string
  round: {
    counter: number
    status: number
    opensAt: string
    closesAt: string
    settlesAt: string
    endsAt: string
    closedAt: string | null
    settledAt: string | null
    voidedAt: string | null
    /** The betting turn the database's clock is in, 0 first; null once the round takes no more bets. */
    turn: number | null
    /** The cards turned over, in order (0..51: suit = code % 4 + 1, rank = ⌊code / 4⌋ + 1); all four once they are shown. */
    blue: number[]
    red: number[]
    /** The three quotes of each side in hundredths, turn 1 first; 0 for a cell the round takes no bets on. */
    oddsBlue: number[]
    oddsRed: number[]
    result: number | null
    source: number | null
    players: number
    /** What the cards on the table score (the ace one, the king thirteen) — the rules', counted by the server. */
    blueScore: number
    redScore: number
    staked: number
    paid?: number
    houseNet?: number
    /**
     * What each result would leave the house on the money in the round, and whether a lever can still lay it: null until all three cards
     * of each side are up, because only then is it known which pairs are left to deal (contract §8.3).
     */
    weighed: Array<{ result: number; reachable: boolean | null; paid: number; houseNet: number }>
  } | null
  cells: Array<{ turn: number; side: number; odds: number; stake: number; players: number }>
  bettors: Array<{
    id: number
    name: string
    username: string
    kind: number
    effLabel: number
    stake: number
    returned: number | null
    cells: Array<{ turn: number; side: number; stake: number; odds: number }>
    balance: number
    pnl: number
    ip: string | null
  }>
  history: Array<{
    counter: number
    result: number
    source: number
    blue: number[]
    red: number[]
    settledAt: string
    players: number
    stake: number
    returned: number
  }>
  pending: { result: number; createdBy: string; createdAt: string; note: string | null; missed: number } | null
  sets: Array<{
    id: number
    result: number
    status: number
    createdBy: string
    createdAt: string
    note: string | null
    missed: number
    appliedAt: string | null
    appliedCounter: number | null
  }>
}

// What a result would do to Long Tu 612's newest round (LongTuResultAdmin, by RoundRules.Settle), and whether a lever can still reach it.
export interface LongTuPreview {
  result: number
  reachable: boolean | null
  staked: number
  returned: number
  houseNet: number
}

export interface LongTuSetResult {
  result: number
  createdBy: string
  createdAt: string
  note: string | null
  missed: number
}

export async function getLongTuTable(id: number, counter: number | null = null): Promise<Result<LongTuTable>> {
  const query = counter === null ? '' : `?counter=${counter}`
  const res = await fetch(`/api/admin/games/${id}/longtu-table${query}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as LongTuTable } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function previewLongTu(id: number, result: number): Promise<Result<LongTuPreview>> {
  const res = await fetch(`/api/admin/games/${id}/longtu-preview?result=${result}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as LongTuPreview } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setLongTuResult(id: number, result: number, note: string | null): Promise<Result<LongTuSetResult>> {
  const res = await fetch(`/api/admin/games/${id}/longtu-result`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ result, note }),
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { result: LongTuSetResult }).result }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function clearLongTuResult(id: number): Promise<Result<boolean>> {
  const res = await fetch(`/api/admin/games/${id}/longtu-result`, {
    method: 'DELETE',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { cleared: boolean }).cleared }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// Hắc Hồng 610's board (the gen-B portals' three cards on nine entries, 0 Đỏ · 1 Đen · 2 Sảnh · 3 Đôi · 4 Thùng · 5 Bích · 6 Nhép · 7 Rô ·
// 8 Cơ; game.hachong_admin_table, V922, with what HacHongResultAdmin adds by the game's rules): the newest round (or the one asked by number)
// — its cards (0..51: rank × 4 + suit, suits 0 bích · 1 nhép · 2 rô · 3 cơ) only once its bets are closed (status 2 closed, 3 settled; 1 open,
// 4 refunded, 5 refunding), never the hand drawn at its open (the commitment is the host's until the close); the entries they pay and what
// they leave the house; lever = where the cards came from: 1 the draw · 2 chỉnh cầu · 3 auto thua · 4 a pop —, its real money per entry with
// what each would pay, the guests of the virtual table, its real bettors, the newest 100 settled rounds, the set result waiting, the jackpot
// and its newest asks (status 1 asked · 2 popped · 3 cancelled).
export interface HacHongTable {
  now: string
  round: {
    counter: number
    status: number
    opensAt: string
    closesAt: string
    settlesAt: string
    endsAt: string
    closedAt: string | null
    settledAt: string | null
    voidedAt: string | null
    cards: number[] | null
    lever: number | null
    players: number
    winningEntries?: number[]
    straightFlush?: boolean
    houseNet?: number
  } | null
  entries: Array<{ entry: number; stake: number; players: number; pays?: number }>
  // The guests of the virtual table and their stakes by entry, as a game host told them within 2 s (V975): shown, never money. Null: none told.
  virtual: { people: number; entries: Array<{ gate: number; stake: number; people: number }> } | null
  bettors: Array<{
    id: number
    name: string
    username: string
    kind: number
    effLabel: number
    stake: number
    returned: number | null
    entries: Array<{ entry: number; stake: number }>
    balance: number
    pnl: number
    ip: string | null
  }>
  history: Array<{
    counter: number
    cards: number[]
    lever: number | null
    settledAt: string
    players: number
    stake: number
    returned: number
    winningEntries: number[]
    straightFlush: boolean
  }>
  pending: { cards: number[]; createdBy: string; createdAt: string; note: string | null; winningEntries: number[]; straightFlush: boolean; houseNet: number } | null
  jackpot: BatMonTable['jackpot']
}

// What three cards would do to Hắc Hồng 610's newest round (HacHongResultAdmin, by RoundRules.Settle): three cards settle a round outright,
// so there is one figure, not Bát Môn's range.
export interface HacHongPreview {
  cards: number[]
  winningEntries: number[]
  straightFlush: boolean
  staked: number
  returned: number
  houseNet: number
}

export interface HacHongSetResult {
  cards: number[]
  createdBy: string
  createdAt: string
  note: string | null
}

export async function getHacHongTable(id: number, counter: number | null = null): Promise<Result<HacHongTable>> {
  const query = counter === null ? '' : `?counter=${counter}`
  const res = await fetch(`/api/admin/games/${id}/hachong-table${query}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as HacHongTable } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function previewHacHong(id: number, cards: number[]): Promise<Result<HacHongPreview>> {
  const res = await fetch(`/api/admin/games/${id}/hachong-preview?cards=${cards.join(',')}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as HacHongPreview } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setHacHongResult(id: number, cards: number[], note: string | null): Promise<Result<HacHongSetResult>> {
  const res = await fetch(`/api/admin/games/${id}/hachong-result`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ cards, note }),
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { result: HacHongSetResult }).result }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function clearHacHongResult(id: number): Promise<Result<boolean>> {
  const res = await fetch(`/api/admin/games/${id}/hachong-result`, {
    method: 'DELETE',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { cleared: boolean }).cleared }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// Hắc Hồng's jackpot ask (V922): of the round taking bets, on a SUIT entry 5..8 — its close deals a straight flush of that suit. status,
// reason, gn as askBatMonJackpot's; 'gate' is any entry but 5..8.
export const askHacHongJackpot = askBatMonJackpot

// Baccarat's board (game.baccarat_admin_table, V152): the newest round — its cards (0..51: suit × 13 + rank − 1) only once
// its bets are closed (status 2 closed, 3 settled; 1 open, 4 refunded, 5 refunding) —, its real money per gate (1 Con · 2 Cái
// · 3 Hoà · 4 Con đôi · 5 Cái đôi) and real bettors, the newest 200 settled rounds (the client's road window), the pending set.
export interface BaccaratTable {
  now: string
  round: {
    gn: number
    status: number
    opensAt: string
    bettingAt: string
    closesAt: string
    revealsAt: string
    settlesAt: string
    endsAt: string
    md5: string
    steered: boolean
    playerCards: number[] | null
    bankerCards: number[] | null
    players: number
  } | null
  gates: Array<{ gate: number; stake: number; players: number }>
  bettors: Array<{
    id: number
    name: string
    username: string
    kind: number
    effLabel: number
    stake: number
    returned: number | null
    gates: Array<{ gate: number; stake: number }>
    balance: number
    pnl: number
    ip: string | null
  }>
  history: Array<{ gn: number; playerCards: number[]; bankerCards: number[]; steered: boolean }>
  pending: { winner: number; playerPair: boolean; bankerPair: boolean; createdBy: string; createdAt: string; note: string | null } | null
}

// Rồng Hổ Ktek set-result (chỉnh cầu, gid 2507): EITHER a coup kind (0 Rồng thắng lá đen · 1 Rồng thắng lá đỏ · 2 Hổ thắng
// lá đen · 3 Hổ thắng lá đỏ · 4 Hòa — Games.RongHo.CoupKind; the close deals a pair of that kind) OR the two cards (card kind
// 0..51 = 4 × (rank − 1) + suit; rank 1 = A … 13 = K; suit 0 bích · 1 tép · 2 rô · 3 cơ). 🔴 A steered round keeps the MD5 it
// published: the splice is not binding (docs/cong/go88/HOP-DONG-RONG-HO-3919.md §7), so a steered round no longer matches its hash.
export interface RongHoKtekResult {
  coupKind: number | null
  dragonCard: number | null
  tigerCard: number | null
  createdBy: string
  createdAt: string
  note: string | null
}

export type RongHoKtekChoice = { coupKind: number } | { dragonCard: number; tigerCard: number }

// A set is for the round running (V104): gn is that round. Refused with 409 'closed' (no round taking bets, or its last second).
export async function setRongHoKtekResult(
  id: number,
  choice: RongHoKtekChoice,
  note: string | null,
): Promise<Result<{ result: RongHoKtekResult; gn: number | null }>> {
  const res = await fetch(`/api/admin/games/${id}/rongho-result`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ ...choice, note }),
  })
  return res.ok
    ? { ok: true, value: (await res.json()) as { result: RongHoKtekResult; gn: number | null } }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function clearRongHoKtekResult(id: number): Promise<Result<boolean>> {
  const res = await fetch(`/api/admin/games/${id}/rongho-result`, {
    method: 'DELETE',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { cleared: boolean }).cleared }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// The live Rồng Hổ board (V102, V104, V105 game.rongho_admin_table, which takes the gid): the game's newest round.
// round.status: 1 open · 2 closed (cards shown) · 3 settled (shown until the next opens) · 5 frozen; dragonCard / tigerCard are
// null until the round is closed. The Ktek bundle has no gems and no jackpot: gems is null while the round takes bets and five
// nulls once it is closed (the family's board builds the array from five columns), and jackpot is null throughout. Gates 1..19 as
// RongHoKtekGate: 1 Rồng · 2 Hổ · 3 Hòa · 4 Rồng Đen · 5 Rồng Đỏ · 6 Hổ Đen · 7 Hổ Đỏ · 8/9 Rồng Tài/Xỉu · 10/11 Hổ Tài/Xỉu ·
// 12..19 the suits, Rồng then Hổ for cơ, rô, tép, bích — their stakes and players are the WALLETS' (real players), never the
// virtual table's. lever.result: the round's newest set result (status 1 waiting · 2 applied · 3 cancelled, with the reason).
export interface RongHoKtekLeverResult {
  status: number
  coupKind: number | null
  dragonCard: number | null
  tigerCard: number | null
  createdBy: string
  createdAt: string
  reason: string | null
}

// A real player of the round on the board (V105): label as the player directory's (effLabel), balance = main + safe,
// pnl = lifetime net over every game; returned (stake included) once the round is settled, null before.
export interface RongHoKtekBettor {
  id: number
  name: string
  username: string
  kind: number
  effLabel: number
  stake: number
  returned: number | null
  gates: Array<{ gate: number; stake: number }>
  jackpot: number | null
  balance: number
  pnl: number
  ip: string | null
}

export interface RongHoKtekTable {
  now: string
  round: {
    gn: number
    status: number
    opensAt: string
    bettingAt: string
    closesAt: string
    revealsAt: string
    settlesAt: string
    dragonCard: number | null
    tigerCard: number | null
    gems: Array<number | null> | null
    players: number
  } | null
  gates: Array<{ gate: number; stake: number; players: number }>
  bettors: RongHoKtekBettor[]
  history: Array<{ gn: number; dragonCard: number; tigerCard: number; gems: Array<number | null>; popped: boolean }>
  pending: { coupKind: number | null; dragonCard: number | null; tigerCard: number | null; createdBy: string; createdAt: string; note: string | null; gn: number | null } | null
  lever: { result: RongHoKtekLeverResult | null } | null
  jackpot: { pot: number; seed: number; cap: number | null } | null
}

export async function getRongHoKtekTable(id: number): Promise<Result<RongHoKtekTable>> {
  const res = await fetch(`/api/admin/games/${id}/rongho-table`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as RongHoKtekTable } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getBaccaratTable(id: number): Promise<Result<BaccaratTable>> {
  const res = await fetch(`/api/admin/games/${id}/baccarat-table`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as BaccaratTable } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getBaccaratResult(id: number): Promise<Result<BaccaratResult | null>> {
  const res = await fetch(`/api/admin/games/${id}/baccarat-result`, { headers: { Accept: 'application/json' } })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { result: BaccaratResult | null }).result }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setBaccaratResult(id: number, winner: number, playerPair: boolean, bankerPair: boolean, note: string | null): Promise<Result<BaccaratResult>> {
  const res = await fetch(`/api/admin/games/${id}/baccarat-result`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ winner, playerPair, bankerPair, note }),
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { result: BaccaratResult }).result }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function clearBaccaratResult(id: number): Promise<Result<boolean>> {
  const res = await fetch(`/api/admin/games/${id}/baccarat-result`, {
    method: 'DELETE',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { cleared: boolean }).cleared }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// Bầu Cua's board (V982): the newest round whatever became of it, its six gates with the players' money and the virtual table's, the
// round's bettors, its pop, the last sixty settled rounds, the result waiting to be laid, the jackpot with its last orders.
// round.status: 1 open · 2 closed (result known) · 3 settled · 4 voided · 5 frozen to void. die1..3 are null until the round is closed.
// reels: the slot cells (the Hitclub/Go88 version's four, 2012) as gates, null until the round is closed and on a game without them.
export interface BauCuaStake {
  gate: number
  amount: number
}
export interface BauCuaBettor {
  playerId: number
  name: string
  username: string | null
  label: number
  stake: number
  returned: number | null
  firstBetAt: string
  gates: BauCuaStake[]
}
export interface BauCuaPop {
  gate: number | null
  amount: number | null
  shares: number
  real: Array<{ playerId: number; stake: number; won: number }>
}
export interface BauCuaAsk {
  id: number
  gn: number
  gate: number | null
  status: number
  askedBy: string
  askedAt: string
  decidedAt: string | null
  reason: string | null
  amount: number | null
  realShares: number
  realPaid: number
}
export interface BauCuaTable {
  now: string
  round: {
    gn: number
    status: number
    opensAt: string
    bettingAt: string
    closesAt: string
    revealsAt: string
    settlesAt: string
    endsAt: string
    die1: number | null
    die2: number | null
    die3: number | null
    reels: number[] | null
    cells: BauCuaCell[] | null
    // The round's six-digit lucky number (Bầu Cua Mini 4012, V913). Absent on every version that draws none.
    jpTicket?: number
    set: boolean
    stake: number
    returned: number | null
  } | null
  gates: Array<{ gate: number; stake: number; players: number; virtualStake: number; virtualPlayers: number }>
  guests: number | null
  bettors: Array<BauCuaBettor & { balance: number }>
  pop: BauCuaPop | null
  history: Array<{
    gn: number
    die1: number
    die2: number
    die3: number
    reels: number[] | null
    cells: BauCuaCell[] | null
    jpTicket?: number
    set: boolean
    popped: boolean
    endedAt: string
    stake: number
    returned: number
    players: number
  }>
  pending: {
    die1: number
    die2: number
    die3: number
    createdBy: string
    createdAt: string
    note: string | null
    cells: BauCuaCell[] | null
  } | null
  jackpot: { pot: number; seed: number; cap: number | null; contributionBps: number; on: boolean; asks: BauCuaAsk[] } | null
  // The version's bonus table (3012 alone): the lines a cell is drawn from. Absent where the version lights no cell.
  bonus?: { cellsPerRound: number; totalWeight: number; rows: Array<{ dice: number; payout: number; weight: number }> }
}

export async function getBauCuaTable(id: number): Promise<Result<BauCuaTable>> {
  const res = await fetch(`/api/admin/games/${id}/baucua-table`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as BauCuaTable } : { ok: false, error: await errorCode(res), status: res.status }
}

// The business day so far: the rounds that ended since its start, by animal and by player.
export interface BauCuaDay {
  since: string
  totals: {
    rounds: number
    voided: number
    roundsWithBets: number
    players: number
    stake: number
    returned: number
    refunded: number
    pops: number
    jackpotPaid: number
    set: number
  }
  gates: Array<{ gate: number; shown: number; stake: number }>
  players: Array<{
    playerId: number
    name: string
    username: string | null
    label: number
    rounds: number
    wins: number
    stake: number
    returned: number
    refunded: number
    jackpot: number
    lastAt: string
  }>
}

export async function getBauCuaDay(id: number): Promise<Result<BauCuaDay>> {
  const res = await fetch(`/api/admin/games/${id}/baucua-day`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as BauCuaDay } : { ok: false, error: await errorCode(res), status: res.status }
}

// One round by its number, as the page opens it from the history or its search.
export interface BauCuaRoundDetail {
  round: {
    gn: number
    status: number
    opensAt: string
    closesAt: string
    settledAt: string | null
    voidedAt: string | null
    die1: number | null
    die2: number | null
    die3: number | null
    reels: number[] | null
    cells: BauCuaCell[] | null
    jpTicket?: number
  }
  bettors: BauCuaBettor[]
  pop: (BauCuaPop & { askedBy: string; askedAt: string }) | null
  set: { createdBy: string; createdAt: string } | null
}

export async function getBauCuaRound(id: number, gn: number): Promise<Result<BauCuaRoundDetail>> {
  const res = await fetch(`/api/admin/games/${id}/baucua-round/${gn}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as BauCuaRoundDetail } : { ok: false, error: await errorCode(res), status: res.status }
}

// Aviator's board and crash lever, every version's (Classic's 2506, V670). Rates are whole hundredths
// (1.05 is 105). round.status: 1 open · 2 closed (taking off until flyingAt is set, in flight after) · 3 settled · 4 refunded ·
// 5 refunding; its crash is null until it flies. bets are the wallets' alone: status 1 open · 2 cashed out · 3 lost · 4 refunded.
// An order: kind 1 set before the flight · 2 moved in flight · 3 auto-lose; status 1 waiting · 2 applied · 3 cancelled.
export interface AviatorOrder {
  kind: number
  status: number
  crashRate: number
  fromRate: number | null
  createdBy: string
  createdAt: string
  reason: string | null
  note: string | null
}

// A real player's bet (V204 adds playerId, the effective label coalesce(label, kind) and its times). status 1 open · 2 cashed out ·
// 3 lost · 4 refunded; jackpot: won at the crash because its round popped.
export interface AviatorBet {
  id: number
  playerId: number
  name: string
  username: string | null
  label: number
  panel: number
  stake: number
  autoRate: number | null
  status: number
  cashRate: number | null
  won: number | null
  auto: boolean
  jackpot: boolean
  placedAt: string
  cashedAt: string | null
}

export interface AviatorShare {
  playerId: number
  stake: number
  won: number
}

export interface AviatorTable {
  now: string
  round: {
    gn: number
    status: number
    opensAt: string
    closesAt: string
    fliesAt: string
    flyingAt: string | null
    crashRate: number | null
    crashMs: number | null
    crashAt: string | null
    settledAt: string | null
    voidedAt: string | null
    crashToEndMs: number
    restMs: number
    // The round pops the jackpot (V203): set at its take-off with the crash.
    jackpot: boolean
  } | null
  bets: AviatorBet[]
  // The round's real players' shares of its pop (V204): paid by the house, beside the bets' own payouts.
  shares: AviatorShare[]
  lever: AviatorOrder | null
  pending: { crashRate: number; createdBy: string; createdAt: string; note: string | null; gn: number | null } | null
  autoLose: number
  log: Array<AviatorOrder & { id: number; gn: number | null }>
  history: Array<{
    gn: number
    crashRate: number
    stake: number
    won: number
    steered: boolean
    jackpot: boolean
    // V204: how many real players bet, the real shares its pop paid, when it settled.
    players: number
    jackpotPaid: number
    endedAt: string
  }>
  // The jackpot (model A version 2, V203): the pool, and the newest asks — status 1 waiting for the take-off · 2 popped · 3 cancelled,
  // with the reason; shares: how many it was shared to, realShares/realPaid the real players' part, paid by the house. on: whether it runs
  // (JackpotSwitch: the game's jackpot switch and sign-up closed), as the ask reads it — the page offers no ask while it is off.
  jackpot: {
    on: boolean
    amount: number
    seed: number
    contributionBps: number
    asks: Array<{
      id: number
      gn: number
      status: number
      askedBy: string
      askedAt: string
      decidedAt: string | null
      reason: string | null
      amount: number | null
      note: string | null
      shares: number
      realShares: number
      realPaid: number
    }>
  } | null
}

// Aviator's jackpot ask (V203): of the round taking bets, on gate 0 — every bet of the round. status 'asked' | 'not_asked'; reason why
// not: 'closed' (no round taking bets, or its last second) · 'forced' (its crash is set) · 'standing' (it has an ask) · 'no_pool'.
export async function askAviatorJackpot(id: number, note: string | null): Promise<Result<{ status: string; reason: string | null; gn: number | null }>> {
  const res = await fetch(`/api/admin/games/${id}/jackpot-pop`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ gate: 0, note, room: null }),
  })
  return res.ok
    ? { ok: true, value: (await res.json()) as { status: string; reason: string | null; gn: number | null } }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// The business day so far (V204): the rounds that ended since its start (the admin computes it, Asia/Ho_Chi_Minh). Money in coins;
// stake and won leave refunded bets out (refunded counts them apart); jackpotPaid is the real players' shares, paid by the house.
export interface AviatorDay {
  since: string
  totals: {
    rounds: number
    voided: number
    pops: number
    roundsWithBets: number
    players: number
    bets: number
    wins: number
    losses: number
    stake: number
    won: number
    refunded: number
    jackpotPaid: number
    crashSet: number
    autoLost: number
  }
  players: Array<{
    playerId: number
    name: string
    username: string | null
    label: number
    rounds: number
    bets: number
    wins: number
    losses: number
    stake: number
    won: number
    refunded: number
    jackpot: number
    bestRate: number | null
    lastAt: string
  }>
  // The rounds real players bet in, oldest first (the newest 500).
  rounds: Array<{
    gn: number
    crashRate: number | null
    jackpot: boolean
    endedAt: string
    voided: boolean
    stake: number
    won: number
    players: number
    jackpotPaid: number
    steered: boolean
  }>
}

// One round by its number (V204), as the history opens it.
export interface AviatorRoundDetail {
  round: {
    gn: number
    status: number
    opensAt: string
    closesAt: string
    flyingAt: string | null
    crashRate: number | null
    crashMs: number | null
    crashAt: string | null
    settledAt: string | null
    voidedAt: string | null
    jackpot: boolean
  }
  bets: AviatorBet[]
  shares: AviatorShare[]
  levers: Array<AviatorOrder & { id: number }>
  pop: { amount: number; askedBy: string; askedAt: string; decidedAt: string | null; shares: number; realShares: number } | null
}

export async function getAviatorDay(id: number): Promise<Result<AviatorDay>> {
  const res = await fetch(`/api/admin/games/${id}/aviator-day`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as AviatorDay } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getAviatorRound(id: number, gn: number): Promise<Result<AviatorRoundDetail>> {
  const res = await fetch(`/api/admin/games/${id}/aviator-round/${gn}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as AviatorRoundDetail } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getAviatorTable(id: number): Promise<Result<AviatorTable>> {
  const res = await fetch(`/api/admin/games/${id}/aviator-table`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as AviatorTable } : { ok: false, error: await errorCode(res), status: res.status }
}

// A set is for the round running. phase 'ground': waits for its take-off; 'flight': the crash moved now, fromRate what it was.
// Refused with 409 'closed' (no round, or the bird is dead), 'soon' (less than a second ahead of the bird), 'disabled' (sign-up open).
export async function setAviatorCrash(id: number, crashRate: number, note: string | null): Promise<Result<{ phase: string; gn: number | null; fromRate: number | null }>> {
  const res = await fetch(`/api/admin/games/${id}/aviator-crash`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ crashRate, note }),
  })
  return res.ok
    ? { ok: true, value: (await res.json()) as { phase: string; gn: number | null; fromRate: number | null } }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// NỔ NGAY: the bird in flight crashes about a second and a quarter from now, at crashRate. fromRate null: it was to crash sooner on its
// own, and does. Refused with 409 'closed' when no bird flies — never an order for a round on the ground —, 'jackpot', 'soon', 'disabled'.
export async function crashAviatorNow(id: number): Promise<Result<{ gn: number; fromRate: number | null; crashRate: number }>> {
  const res = await fetch(`/api/admin/games/${id}/aviator-crash-now`, {
    method: 'POST',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: (await res.json()) as { gn: number; fromRate: number | null; crashRate: number } }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function clearAviatorCrash(id: number): Promise<Result<boolean>> {
  const res = await fetch(`/api/admin/games/${id}/aviator-crash`, {
    method: 'DELETE',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { cleared: boolean }).cleared }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// Trên Dưới's page (V184 game.trenduoi_admin_board, trenduoi_admin_period). The board never holds a stored next card nor the
// game's guess for a timeout; a step's `drawn` is the card a lever replaced, history only. People and bots (kind 2) apart.
// Amounts are whole coins; times are ISO instants.
export interface TrenDuoiStep {
  step: number
  dir: number
  card: number
  drawn: number | null
  steered: boolean
  auto: boolean
  before: number
  after: number
  jackpot: number | null
  at: string
}

export interface TrenDuoiOpenSession {
  sessionId: number
  playerId: number
  username: string
  name: string | null
  effLabel: number
  balance: number
  pnl: number
  login: { ip: string | null; device: string | null; at: string } | null
  stake: number
  credit: number
  step: number
  aces: number
  jackpotWon: number | null
  startedAt: string
  lastStepAt: string
  deadlineAt: string
  pendingCard: number | null
  steps: TrenDuoiStep[]
  today: { sessions: number; staked: number; returned: number }
}

export interface TrenDuoiPlayerDay {
  playerId: number
  username: string
  name: string | null
  effLabel: number
  sessions: number
  staked: number
  returned: number
  stopped: number
  lost: number
  jackpots: number
  best: number | null
  playing: boolean
  lastAt: string
}

export interface TrenDuoiPool {
  stake: number
  seed: number
  contributeBp: number
  amount: number
  pendingAmount: number | null
  popOrder: { id: number; by: string; at: string } | null
  pops: number
  botSessionsToday: number
  botContributedToday: number
}

export interface TrenDuoiBoard {
  now: string
  open: boolean
  leversOn: boolean
  botsOn: boolean
  autoLosePercent: number
  pools: TrenDuoiPool[]
  sessions: TrenDuoiOpenSession[]
  players: TrenDuoiPlayerDay[]
  day: {
    sessions: number
    players: number
    open: number
    staked: number
    returned: number
    stopped: number
    lost: number
    jackpots: number
    jackpotPaid: number
    best: number
    guesses: number
    steered: number
    auto: number
  }
  bots: {
    open: number
    sessions: number
    players: number
    staked: number
    returned: number
    pops: number
    recent: Array<{ sessionId: number; username: string; name: string | null; stake: number; credit: number; status: number; step: number; jackpotWon: number | null; popOrder: boolean; at: string }>
  }
  hours: Array<{ hour: number; sessions: number; staked: number; returned: number }>
  pops: Array<{ sessionId: number; username: string; effLabel: number; bot: boolean; ordered: boolean; stake: number; amount: number; at: string }>
  recent: Array<{
    sessionId: number
    playerId: number
    username: string
    name: string | null
    effLabel: number
    stake: number
    credit: number
    status: number
    step: number
    jackpotWon: number | null
    startedAt: string
    endedAt: string | null
    steps: Array<{ dir: number; card: number; steered: boolean; auto: boolean; after: number; jackpot: number | null }>
  }>
}

export interface TrenDuoiPeriod {
  rolledUpDay: string | null
  totals: { sessions: number; players: number; staked: number; returned: number; jackpots: number }
  days: Array<{ day: string; rolled: boolean; sessions: number; players: number; staked: number; returned: number }>
  players: Array<{
    playerId: number
    username: string
    name: string | null
    effLabel: number
    days: number
    sessions: number
    staked: number
    returned: number
    jackpots: number | null
    lastAt: string | null
  }>
}

export async function getTrenDuoiPeriod(from: string, to: string): Promise<Result<TrenDuoiPeriod>> {
  const res = await fetch(`/api/admin/tren-duoi/period?from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as TrenDuoiPeriod } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getTrenDuoiBoard(): Promise<Result<TrenDuoiBoard>> {
  const res = await fetch('/api/admin/tren-duoi', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as TrenDuoiBoard } : { ok: false, error: await errorCode(res), status: res.status }
}

async function trenDuoiWrite(path: string, method: string, body: unknown): Promise<Result<boolean>> {
  const res = await fetch(path, {
    method,
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: body === null ? undefined : JSON.stringify(body),
  })
  return res.ok ? { ok: true, value: true } : { ok: false, error: await errorCode(res), status: res.status }
}

export function setTrenDuoiCard(playerId: number, card: number, note: string | null): Promise<Result<boolean>> {
  return trenDuoiWrite('/api/admin/tren-duoi/card', 'POST', { playerId, card, note })
}

export function clearTrenDuoiCard(playerId: number): Promise<Result<boolean>> {
  return trenDuoiWrite(`/api/admin/tren-duoi/card?playerId=${playerId}`, 'DELETE', null)
}

export function setTrenDuoiJackpot(stake: number, amount: number): Promise<Result<boolean>> {
  return trenDuoiWrite('/api/admin/tren-duoi/jackpot', 'POST', { stake, amount })
}

export function setTrenDuoiBots(enabled: boolean): Promise<Result<boolean>> {
  return trenDuoiWrite('/api/admin/tren-duoi/bots', 'POST', { enabled })
}

export function orderTrenDuoiPop(stake: number): Promise<Result<boolean>> {
  return trenDuoiWrite('/api/admin/tren-duoi/pop', 'POST', { stake })
}

export function cancelTrenDuoiPop(stake: number): Promise<Result<boolean>> {
  return trenDuoiWrite(`/api/admin/tren-duoi/pop?stake=${stake}`, 'DELETE', null)
}

// Nổ hũ (jackpot pop, Model A LAB): ask a pop of the open round on a gate. room null → Bầu Cua (per game); a room number
// → Xóc Đĩa (that room only). The next empty-round close pops it. status: 'asked' | 'not_asked' (no open round / asked).
export async function popJackpot(id: number, gate: number, note: string | null, room: number | null = null): Promise<Result<string>> {
  const res = await fetch(`/api/admin/games/${id}/jackpot-pop`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ gate, note, room }),
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { status: string }).status }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// Xóc Đĩa set-cầu (chỉnh cầu) per ROOM: four coins (0 red / 1 white). The result is the white-coin count rt (0..4).
export interface XocDiaResult {
  room: number
  coin1: number
  coin2: number
  coin3: number
  coin4: number
  createdBy: string
  createdAt: string
  note: string | null
}

export async function setXocDiaResult(
  id: number, room: number, coin1: number, coin2: number, coin3: number, coin4: number, note: string | null,
): Promise<Result<XocDiaResult>> {
  const res = await fetch(`/api/admin/games/${id}/xocdia-result?room=${room}`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ coin1, coin2, coin3, coin4, note }),
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { result: XocDiaResult }).result }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function clearXocDiaResult(id: number, room: number): Promise<Result<boolean>> {
  const res = await fetch(`/api/admin/games/${id}/xocdia-result?room=${room}`, {
    method: 'DELETE',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { cleared: boolean }).cleared }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// The live Xóc Đĩa board for a room. round.status: 1 open · 2 closed (result revealed) · 5 frozen. coins/rt null until closed.
export interface XocDiaTable {
  now: string
  room: number
  round: {
    gn: number
    status: number
    opensAt: string
    bettingAt: string
    closesAt: string
    revealsAt: string
    settlesAt: string
    coin1: number | null
    coin2: number | null
    coin3: number | null
    coin4: number | null
    rt: number | null
    // 2009's Phoenix room (V803): the mini slot's four cells, each a figure 0..4 (white coins), once the round is locked; null otherwise.
    slots: number[] | null
  } | null
  // Real money and real players by gate; bettors: the round's real players in all.
  gates: Array<{ gate: number; stake: number; people: number }>
  bettors: number
  // What the room's virtual table shows (V975): guests in the room, and by gate its money with how many seated guests hold some. Null where
  // no host told any (the players' tables).
  virtual: { people: number; gates: Array<{ gate: number; stake: number; people: number }> } | null
  // The newest 100 rounds, newest first.
  history: Array<{ gn: number; rt: number; slots: number[] | null }>
  pending: { coin1: number; coin2: number; coin3: number; coin4: number; createdBy: string; createdAt: string; note: string | null } | null
  // The jackpot's room alone. asks: the newest 10 asks and pops — status 1 asked, 2 popped, 3 cancelled (reason); origin 1 an admin's
  // ask, 2 the round's own cells by the game's rule; gate 7 "the bowl's gate" until it pops on a real one.
  jackpot: {
    pot: number
    seed: number
    cap: number | null
    asks: Array<{
      id: number
      gn: number
      gate: number
      status: number
      origin: number
      askedBy: string
      askedAt: string
      decidedAt: string | null
      reason: string | null
      amount: number | null
      note: string | null
      shares: number
      realShares: number
      realPaid: number
    }>
  } | null
}

// "Hũ Phụng" (2009's Phoenix room, V803): asks the open round of the room to pop the jackpot on "the bowl's gate" (7) — the gate of the
// bowl as it ends. reason when not asked: closed | standing | room | gate | no_pool.
export async function askXocDiaPhoenixJackpot(id: number, room: number, note: string | null): Promise<Result<{ status: string; reason: string | null; gn: number | null }>> {
  const res = await fetch(`/api/admin/games/${id}/jackpot-pop`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ gate: 7, note, room }),
  })
  return res.ok
    ? { ok: true, value: (await res.json()) as { status: string; reason: string | null; gn: number | null } }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getXocDiaTable(id: number, room: number): Promise<Result<XocDiaTable>> {
  const res = await fetch(`/api/admin/games/${id}/xocdia-table?room=${room}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as XocDiaTable } : { ok: false, error: await errorCode(res), status: res.status }
}

// Card-game intervention (P8 LAB, docs/THIET-KE-CAN-THIEP-GAME-BAI.md): a per-game bias dial — the % of deals steered by
// the seats' labels — with the rank it gives each label (0–4, docs/THIET-KE-BOT-GAME-BAI.md §7.2: TEST 3 > BOT 2 > the
// rest 0 by default), and a one-round set hand for a player (kind 'strongest', 'weakest' or 'named:<hand>'). The game host
// applies both only while sign-up is closed (labClosed).
// setHands[].status: 1 pending · 2 applied · 3 cancelled. steered[].lever: 1 bias · 2 set hand · 3 a bot's recovery
// (goal recover:light / recover:strong). steered[].roundStatus: 1 playing · 2 settled · 3 voided · 4 quarantined.
// seats[].rank: as the game's ranks gave it (1 VIP in rounds before 2026-10-29); net once settled.
export interface CardRanks {
  test: number
  bot: number
  vip: number
  other: number
}

export interface CardDealPage {
  labClosed: boolean
  bias: Array<{ gameId: number; percent: number; updatedBy: string | null; updatedAt: string | null; ranks: CardRanks }>
  namedHands: Record<string, string[]>
  setHands: Array<{
    id: number
    gameId: number
    playerId: number
    username: string
    kind: string
    status: number
    createdBy: string
    createdAt: string
    note: string | null
    appliedRoundId: number | null
    appliedAt: string | null
  }>
  steered: Array<{
    roundId: number
    gameId: number
    lever: number
    setHandId: number | null
    goal: string
    candidates: number
    reached: boolean
    at: string
    roundStatus: number | null
    seats: Array<{ seat: number; playerId: number; username: string | null; rank: number; strength: number; net: number | null }>
  }>
}

export async function getCardDeal(): Promise<Result<CardDealPage>> {
  const res = await fetch('/api/admin/card-deal', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as CardDealPage } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setCardBias(gameId: number, percent: number): Promise<Result<number>> {
  const res = await fetch(`/api/admin/card-deal/bias/${gameId}`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ percent }),
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { percent: number }).percent }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setCardRanks(gameId: number, ranks: CardRanks): Promise<Result<CardRanks>> {
  const res = await fetch(`/api/admin/card-deal/ranks/${gameId}`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify(ranks),
  })
  return res.ok ? { ok: true, value: (await res.json()) as CardRanks } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setCardHand(gameId: number, username: string, kind: string, note: string | null): Promise<Result<null>> {
  const res = await fetch('/api/admin/card-deal/set-hand', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ gameId, username, kind, note }),
  })
  return res.ok ? { ok: true, value: null } : { ok: false, error: await errorCode(res), status: res.status }
}

// Card-game bots (docs/THIET-KE-BOT-GAME-BAI.md §7.1): each card game's settings — times in ms, a null stake bound is no
// bound — and the bots' reserve at a glance. skill: 1 novice · 2 baseline · 3 expert. recoveryMode: 0 off · 1 light (the
// bias) · 2 strong (a set hand). The game host reads the settings every two seconds.
export interface CardBotSettings {
  gameId: number
  enabled: boolean
  botsPerTable: number
  joinMinMs: number
  joinMaxMs: number
  stakeMin: number | null
  stakeMax: number | null
  roundsMin: number
  roundsMax: number
  thinkMinMs: number
  thinkMaxMs: number
  arrangeMinMs: number
  arrangeMaxMs: number
  skill: number
  decoyTables: number
  buyInMinStakes: number
  buyInMaxStakes: number
  lossCap: number
  recoveryMode: number
  recoveryExit: number
  recoverWithPeopleOnly: boolean
  // How many bots sit and wait at the busiest stake at the evening peak — what its tile then shows; scaled down to what
  // the reserve covers; 0 none.
  listPeak: number
  // The share of the deals where a person sits that the bots give away, 0 to 100, and whether it follows the person's day
  // (docs/THIET-KE-BOT-GAME-BAI.md §4.9, V098).
  givePercent: number
  giveAuto: boolean
  // In the rounds not given away, the strongest cards of the table are a bot's.
  winDeals: boolean
}

// The bots at work: who sits where now (rounds and net: the rounds settled at its table since it sat down; waiting: nobody
// but bots sits at its table), each game's bots since 00:00 Vietnam time (today.since) — in rounds a person was dealt in
// (games), and in rounds of bots alone staged for a person, with the rake they paid there (staged) — and the reserve by main
// balance (most null: no top).
export interface CardBotsPage {
  settings: CardBotSettings[]
  // Each card game with no row yet, as the row the database would make for it (its columns' defaults): saving it makes the row.
  unstored: CardBotSettings[]
  reserve: { bots: number; coins: number }
  bands: Array<{ least: number; most: number | null; bots: number; coins: number }>
  sittings: Array<{
    gameId: number
    tableId: number
    stake: number
    seats: number
    seat: number
    playerId: number
    username: string
    seatedAt: string
    rounds: number
    net: number
    balance: number
    waiting: boolean
  }>
  today: {
    since: string
    // housePaid: what the house paid into those rounds (Cào Rùa's bonus; 0 at every other game), once a round; a bot's part is in net.
    games: Array<{ gameId: number; rounds: number; bots: number; net: number; rake: number; housePaid: number }>
    staged: Array<{ gameId: number; rounds: number; rake: number; housePaid: number }>
  }
}

// Every game's bots off at once: each leaves at the end of its round. The number of games that were on.
export async function stopCardBots(): Promise<Result<number>> {
  const res = await fetch('/api/admin/card-bots/stop', {
    method: 'POST',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { stopped: number }).stopped }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getCardBots(): Promise<Result<CardBotsPage>> {
  const res = await fetch('/api/admin/card-bots', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as CardBotsPage } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function setCardBots(settings: CardBotSettings): Promise<Result<CardBotSettings>> {
  const res = await fetch(`/api/admin/card-bots/${settings.gameId}`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify(settings),
  })
  return res.ok ? { ok: true, value: (await res.json()) as CardBotSettings } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function cancelCardHand(id: number): Promise<Result<boolean>> {
  const res = await fetch(`/api/admin/card-deal/set-hand/${id}`, {
    method: 'DELETE',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { cancelled: boolean }).cancelled }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// ---- Lô Đề (302): the board over a span of business days (V133, V134). region: 1 Bắc, 2 Trung, 3 Nam (Games.LoDe.Region). ----

export interface LoDeTotals {
  draws: number
  tickets: number
  players: number
  cost: number
  returned: number
  waitingTickets: number
  waitingCost: number
  voidedTickets: number
  voidedCost: number
}

export interface LoDeKindRow {
  betKind: number
  name: string | null
  tickets: number
  cost: number
  returned: number
}

// A station of 302 (its code, name).
export interface LoDeStreamRow {
  stream: string
  name: string | null
  region: number
  draws: number
  tickets: number
  cost: number
  returned: number
}

export interface LoDePlayerRow {
  id: number
  name: string
  username: string
  // identity.player.label (V034): 1 USER, 2 BOT, 3 CROWD, 5 ADMIN, 6 TEST, 7 VIP; null is a plain user.
  label: number | null
  test: boolean
  tickets: number
  cost: number
  returned: number
}

// from: how the sheet was decided (1 drawn, 2 set, 3 auto-lose, 4 the state's two sources, 5 confirmed by hand).
// sheet: every number, the special first, as Games.LoDe.SheetLayout orders them (27 in the North, 18 elsewhere).
export interface LoDeRecentDraw {
  drawKey: string
  stream: string
  name: string | null
  region: number
  day: string
  special: string | null
  sheet: string[]
  from: number | null
  tickets: number
  cost: number
  returned: number
}

// A station's draw not settled yet — status 1 on sale, 2 closed awaiting the results.
export interface LoDeLiveDraw {
  stream: string
  name: string | null
  region: number
  drawKey: string
  day: string
  status: number
  closesAt: string
  tickets: number
  cost: number
  // 302 only, and only once the draw has a ticket: its money number by number (V852 read, Games.LoDe.Exposure).
  exposure?: LoDeDrawExposure
}

/** A 302 draw's money number by number — the shape 2303's draws carry, plus whether the read was cut at its cap. */
export interface LoDeDrawExposure extends LoDeMd5Exposure {
  // true: only the draw's dearest tickets are in these numbers, not all of them.
  partial: boolean
}

// status: 1 pending, 2 applied, 3 cancelled (reason says why).
export interface LoDeOverride {
  stream: string
  drawKey: string
  special: string
  whole: boolean
  status: number
  createdBy: string
  createdAt: string
  note: string | null
  appliedAt: string | null
  reason: string | null
}

export interface LoDeBoard {
  now: string
  from: string
  to: string
  totals: LoDeTotals
  kinds: LoDeKindRow[]
  streams: LoDeStreamRow[]
  players: LoDePlayerRow[]
  recent: LoDeRecentDraw[]
  live: LoDeLiveDraw[]
  overrides: LoDeOverride[]
}

// from, to: yyyy-MM-dd business days, at most 62 of them.
export async function getLoDeBoard(id: number, from: string, to: string): Promise<Result<LoDeBoard>> {
  const res = await fetch(`/api/admin/games/${id}/lode-board?from=${from}&to=${to}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as LoDeBoard } : { ok: false, error: await errorCode(res), status: res.status }
}

// ---- Lô Đề Siêu Tốc MD5 (2303; docs/cong/go88/HOP-DONG-LO-DE.md §7.1): its board and its draws (V850, with what LoDeMd5ResultAdmin works
// out by the rules), and the set result of a stream's NEXT draw to open. A sheet is North's 27 numbers, the special first. ----

/** A draw's tickets number by number (Games.LoDe.Exposure): numbers no ticket is on are left out. */
export interface LoDeMd5Exposure {
  // staked: Đề Đặc Biệt; paysIfSpecial: what đầu, đuôi and đề get back if the special ends in it; loPaysPerMatch: Lô 2 số, for each match.
  numbers: Array<{ number: string; staked: number; paysIfSpecial: number; loStaked: number; loPaysPerMatch: number }>
  triples: Array<{ number: string; staked: number; paysIfSpecial: number }>
  // kind: Games.LoDe.BetKind.
  kinds: Array<{ kind: number; tickets: number; cost: number }>
  tickets: number
  cost: number
  // What the đầu, đuôi and đề tickets cost, and the 3 càng tickets.
  specialCost: number
  tripleCost: number
}

export interface LoDeMd5LiveDraw {
  stream: string
  drawKey: string
  // 0 not open yet (tickets bought ahead), 1 on sale, 2 closed, its tickets being paid.
  status: number
  opensAt: string
  closesAt: string
  // Drawn and committed to at the opening: the admin is told, no player is.
  sheet: string[] | null
  source: number | null
  md5: string | null
  tickets: number
  cost: number
  // Of the draw on sale and of the stream's first draw not open yet; returned: what its tickets get back from its sheet, once it is drawn.
  exposure?: LoDeMd5Exposure
  returned?: number | null
  bettors?: Array<{ playerId: number; tickets: number; cost: number; returned: number | null }>
}

export interface LoDeMd5Player {
  id: number
  name: string
  username: string
  label: number | null
  test: boolean
}

export interface LoDeMd5RecentDraw {
  drawKey: string
  // 3 paid, 4 void (its tickets refunded).
  status: number
  special: string | null
  source: number | null
  closesAt: string
  tickets: number
  players: number
  cost: number
  returned: number
}

export interface LoDeMd5Pending {
  stream: string
  special: string
  numbers: string[] | null
  createdBy: string
  createdAt: string
  note: string | null
}

// status: 1 pending, 2 laid on drawKey, 3 cancelled or replaced (reason says).
export interface LoDeMd5Set {
  id: number
  stream: string
  special: string
  whole: boolean
  status: number
  createdBy: string
  createdAt: string
  note: string | null
  appliedAt: string | null
  drawKey: string | null
  reason: string | null
}

export interface LoDeMd5Board {
  now: string
  streams: Array<{ stream: string; seconds: number; next: { drawKey: string; opensAt: string; closesAt: string } }>
  live: LoDeMd5LiveDraw[]
  players: LoDeMd5Player[]
  last: Array<{ stream: string; drawKey: string; sheet: string[]; source: number; md5: string; settledAt: string }>
  recent: LoDeMd5RecentDraw[]
  pending: LoDeMd5Pending[]
  sets: LoDeMd5Set[]
}

export interface LoDeMd5Draw {
  stream: string
  drawKey: string
  status: number
  opensAt: string
  closesAt: string
  settledAt: string | null
  voidedAt: string | null
  sheet: string[] | null
  source: number | null
  md5: string | null
  // The string the md5 is of: a paid draw's alone.
  origin: string | null
  tickets: number
  players: number
  cost: number
  returned: number
  // Its 300 newest tickets; hits and returned are null until it is paid.
  rows: Array<{
    id: number
    playerId: number
    name: string
    username: string
    label: number | null
    test: boolean
    kind: number
    kindName: string | null
    numbers: string[]
    unitStake: number
    rateBp: number
    cost: number
    hits: number | null
    returned: number | null
    placedAt: string
  }>
  set: { special: string; whole: boolean; createdBy: string; createdAt: string; note: string | null } | null
}

export async function getLoDeMd5Board(id: number, history: string): Promise<Result<LoDeMd5Board>> {
  const res = await fetch(`/api/admin/games/${id}/lode-md5?history=${history}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as LoDeMd5Board } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getLoDeMd5Draw(id: number, stream: string, key: string): Promise<Result<LoDeMd5Draw>> {
  const res = await fetch(`/api/admin/games/${id}/lode-md5-draw?stream=${stream}&key=${key}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as LoDeMd5Draw } : { ok: false, error: await errorCode(res), status: res.status }
}

// special: its last two to five digits, the ones before them drawn by the server. numbers: null (the others are drawn at the opening) or the
// sheet's 27, the special's place empty, an empty one drawn by the server. Answers what was stored.
export async function setLoDeMd5Result(
  id: number,
  stream: string,
  special: string,
  numbers: string[] | null,
  note: string | null,
): Promise<Result<{ stream: string; special: string; numbers: string[] | null }>> {
  const res = await fetch(`/api/admin/games/${id}/lode-md5-result`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ stream, special, numbers, note }),
  })
  return res.ok
    ? { ok: true, value: (await res.json()) as { stream: string; special: string; numbers: string[] | null } }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function clearLoDeMd5Result(id: number, stream: string): Promise<Result<boolean>> {
  const res = await fetch(`/api/admin/games/${id}/lode-md5-result?stream=${stream}`, {
    method: 'DELETE',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { cleared: boolean }).cleared }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// ---- The mini slots' page (docs/THIET-KE-MINI-SLOT.md §8, §12; game.admin_slot_board, V172 then V173). source: 1 drawn,
// 2 forced, 3 auto-lose. bot: the spin's player is a bot of the reserve (identity.player.kind 2).
export interface SlotPoolRow {
  stake: number
  seed: number
  contributionBp: number
  amount: number
  // Over the board's span: what the spins put in the jackpot, and how often it popped.
  contributed: number
  pops: number
}

export interface SlotSourceRow {
  bot: boolean
  source: number
  spins: number
  // What left the wallets: a big slot's free spin bet nothing (V222).
  bet: number
  won: number
  jackpotWon: number
  pops: number
  contributed: number
  toppedUp: number
  // A big slot's (V222): free spins spun and won, bonus rounds and what they paid; 0 for a mini slot.
  freeSpins: number
  freeSpinsWon: number
  bonusRounds: number
  bonusWon: number
  // A chain of free spins (V228): the chains whose first free spin was spun in the span, those at ×2, and what every free spin's lines
  // paid (Hải Tặc's panel shows them); absent before V228.
  chainsStarted?: number
  chainsDoubled?: number
  freeWon?: number
}

// An X2 gamble of a big slot's spin (V222): status 2 playing, 3 collected (credit paid back), 4 lost; picks made.
export interface SlotGambleLine {
  status: number
  picks: number
  base: number
  credit: number
}

// A big slot's X2 over the board's span (V222): gambles started and how they ended, what they took out of the wallets and paid
// back, the picks the lever lost.
export interface SlotGambles {
  started: number
  playing: number
  collected: number
  lost: number
  gambled: number
  paidBack: number
  steered: number
}

export interface SlotRecentSpin {
  id: number
  username: string
  displayName: string
  bot: boolean
  stake: number
  bet: number
  symbols: number[]
  won: number
  jackpotWon: number
  contributed: number
  source: number
  // A player's spin of a big slot (V222): free, the free spins it won, its bonus round, its X2.
  free?: boolean
  freeSpinsWon?: number
  bonusWon?: number
  // What a free spin of a chain was paid at: 2 for Hải Tặc's five Free symbols (V228's board; absent from the watch).
  multiplier?: number
  gamble?: SlotGambleLine | null
  at: string
}

export interface SlotOrderRow {
  id: number
  username: string
  symbols: number[] | null
  status: number
  createdBy: string
  createdAt: string
  appliedSpinId: number | null
}

export interface SlotBoard {
  open: boolean
  autoLoseBp: number
  // A big slot's X2 lose lever, parts of ten thousand (V222); 0 for a mini slot.
  gambleLoseBp: number
  botsOn: boolean
  // Its virtual jackpot history and top beside the real ones (V350, docs/THIET-KE-SLOT-LON.md §19 VH3).
  virtualOn: boolean
  pools: SlotPoolRow[]
  bySource: SlotSourceRow[]
  // The players' last 30 spins of the span, and the bots' last 20 apart (V173).
  recent: SlotRecentSpin[]
  recentBots: SlotRecentSpin[]
  orders: SlotOrderRow[]
  gambles: SlotGambles
}

// The watch (V174, GET /api/admin/slots/watch): the people only, never a bot. "houseNet" is the bets less what the spins paid,
// the jackpot's pops included: above 0 the house kept money. A player's "net" is theirs: above 0 they won.
export interface SlotJackpot {
  stake: number
  seed: number
  amount: number
}

export interface SlotGameTile {
  gameId: number
  open: boolean
  botsOn: boolean
  autoLoseBp: number
  // A big slot's (V222): its X2 lever, the free spins its players hold, the gambles that play and the credit they hold.
  gambleLoseBp: number
  freeSpinsHeld: number
  gamblesPlaying: number
  gambleHeld: number
  jackpots: SlotJackpot[]
}

export interface SlotLiveSpin {
  id: number
  stake: number
  bet: number
  symbols: number[]
  won: number
  jackpotWon: number
  source: number
  // A big slot's (V222): free, the free spins it won, its bonus round, its X2.
  free?: boolean
  freeSpinsWon?: number
  bonusWon?: number
  // What a free spin of a chain was paid at: 2 for Hải Tặc's five Free symbols (V228's board; absent from the watch).
  multiplier?: number
  gamble?: SlotGambleLine | null
  at: string
}

export interface SlotLivePlayer {
  playerId: number
  username: string
  displayName: string | null
  test: boolean
  gameId: number
  spins: number
  // A big slot's X2 gambles of the day (V222): their wins gambled are in bet, what they paid back in paid.
  gambles: number
  bet: number
  paid: number
  net: number
  lastAt: string
  recent: SlotLiveSpin[]
}

export interface SlotPeriodNumbers {
  spins: number
  players: number
  bet: number
  paid: number
  houseNet: number
}

// A day rolled up keeps its spins and nets, not its bets: bet and paid are null for it.
export interface SlotPeriodDay {
  day: string
  rolled: boolean
  spins: number
  players: number
  bet: number | null
  paid: number | null
  houseNet: number
}

export interface SlotPeriodGame extends SlotPeriodNumbers {
  gameId: number
}

// Everyone who spun in the span (the 300 who spun the most). bet and paid count only the days not rolled up, null when
// all of theirs are; lastAt is a raw spin's, null likewise.
export interface SlotPeriodPlayer {
  playerId: number
  username: string
  displayName: string | null
  test: boolean
  games: number[]
  spins: number
  bet: number | null
  paid: number | null
  net: number
  lastAt: string | null
}

export interface SlotPeriod {
  rolledUpDay: string | null
  totals: SlotPeriodNumbers
  days: SlotPeriodDay[]
  games: SlotPeriodGame[]
  players: SlotPeriodPlayer[]
}

export interface SlotWatch {
  now: string
  today: string
  games: SlotGameTile[]
  // botsByGame: bots spinning now, by game id ("199"); a game none spins is not listed.
  live: { botsActive: number; botsByGame: Record<string, number>; players: SlotLivePlayer[] }
  todayByGame: SlotPeriodGame[]
  period: SlotPeriod
}

// game: one slot, or undefined for all of them; from, to: yyyy-MM-dd business days, at most 92 of them.
export async function getSlotWatch(game: number | undefined, from: string, to: string): Promise<Result<SlotWatch>> {
  const res = await fetch(`/api/admin/slots/watch?${game ? `game=${game}&` : ''}from=${from}&to=${to}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as SlotWatch } : { ok: false, error: await errorCode(res), status: res.status }
}

// from, to: yyyy-MM-dd business days, at most 62 of them.
export async function getSlotBoard(id: number, from: string, to: string): Promise<Result<SlotBoard>> {
  const res = await fetch(`/api/admin/slots/${id}/board?from=${from}&to=${to}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as SlotBoard } : { ok: false, error: await errorCode(res), status: res.status }
}

async function slotWrite(path: string, method: string, body: unknown): Promise<Result<null>> {
  const res = await fetch(path, {
    method,
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: body === null ? undefined : JSON.stringify(body),
  })
  return res.ok ? { ok: true, value: null } : { ok: false, error: await errorCode(res), status: res.status }
}

// bp: parts of ten thousand of the game's spins. Refused with 409 'disabled' while public sign-up is open.
export function setSlotAutoLose(id: number, bp: number): Promise<Result<null>> {
  return slotWrite(`/api/admin/slots/${id}/auto-lose`, 'POST', { bp })
}

// A big slot's X2 lose lever (V222), bp parts of ten thousand of the picks that would have won. 400 'bad_request' for a game
// without X2, 409 'disabled' while public sign-up is open.
export function setSlotGambleLose(id: number, bp: number): Promise<Result<null>> {
  return slotWrite(`/api/admin/slots/${id}/gamble-lose`, 'POST', { bp })
}

// symbols: what to lay, as the game's own codes; null to pop the jackpot. 404 'no_such_player', 400 'bad_request' for symbols the game cannot show.
export function orderSlotSpin(id: number, username: string, symbols: number[] | null): Promise<Result<null>> {
  return slotWrite(`/api/admin/slots/${id}/order`, 'POST', { username, symbols })
}

export function cancelSlotOrder(id: number, username: string): Promise<Result<null>> {
  return slotWrite(`/api/admin/slots/${id}/order?username=${encodeURIComponent(username)}`, 'DELETE', null)
}

// The game's bots on or off (§12): they grow its jackpots 3% of the seed a day and pop them now and then. 409 'disabled' while
// public sign-up is open.
export function setSlotBots(id: number, enabled: boolean): Promise<Result<null>> {
  return slotWrite(`/api/admin/slots/${id}/bots`, 'POST', { enabled })
}

export function setSlotVirtual(id: number, enabled: boolean): Promise<Result<null>> {
  return slotWrite(`/api/admin/slots/${id}/virtual`, 'POST', { enabled })
}

// ---- The cc30 slot family (docs/cong/go88/THEM-SLOT-KTEK.md): the versions it runs, one version's board, its levers. ----

// An order kind the version takes, as its rules declare it (ICc30Slot.Orders): tier is the jackpot a kind names, null for one
// that names none. The page names them; the server decides which exist.
export interface Cc30SlotOrderKind {
  kind: number
  tier: number | null
}

export interface Cc30SlotGame {
  gameId: number
  serviceId: string
  open: boolean
  autoLoseBp: number
  waitingOrders: number
  // What every pool of the game holds together.
  pool: number
  orders: Cc30SlotOrderKind[]
}

export interface Cc30SlotPool {
  betLevel: number
  tier: number
  seed: number
  contributionBp: number
  amount: number
}

// The sessions by where their paid spin's outcome came from: 1 drawn, 2 an operator's order, 3 the auto-lose.
export interface Cc30SlotBySource {
  source: number
  sessions: number
  bet: number
  won: number
  pops: number
  jackpotWon: number
}

export interface Cc30SlotDay {
  day: string
  sessions: number
  players: number
  bet: number
  won: number
}

export interface Cc30SlotPlayer {
  username: string
  sessions: number
  bet: number
  won: number
  lastAt: string | null
}

export interface Cc30SlotLivePlayer {
  username: string
  lastAt: string
  waiting: boolean
}

// status: 1 waiting, 2 laid on a spin, 3 cancelled.
export interface Cc30SlotOrderLine {
  id: number
  username: string
  kind: number
  tier: number | null
  status: number
  createdBy: string
  createdAt: string
  appliedAt: string | null
  appliedSessionId: number | null
}

export interface Cc30SlotSessionLine {
  id: number
  username: string
  betLevel: number
  extraLevel: number
  bet: number
  won: number
  source: number
  finished: boolean
  pops: number
  /** A gamble round, not a spin: its own session, staked at what the player put up (V1057). */
  gamble: boolean
  at: string
}

// What the version's gamble took and gave back over the period (V1057). It pays back every coin it takes, so it is counted apart
// from the spins: bySource, days and players are the SPINS alone, and the return is read off them.
export interface Cc30SlotGamble {
  rounds: number
  bet: number
  won: number
}

export interface Cc30SlotBoard {
  now: string
  today: string
  // Its virtual jackpot history beside the real pops (V1129); setSlotVirtual writes it, as any slot's.
  virtualOn: boolean
  board: {
    open: boolean
    autoLoseBp: number
    pools: Cc30SlotPool[]
    bySource: Cc30SlotBySource[]
    days: Cc30SlotDay[]
    players: Cc30SlotPlayer[]
    live: Cc30SlotLivePlayer[]
    orders: Cc30SlotOrderLine[]
    recent: Cc30SlotSessionLine[]
    gamble: Cc30SlotGamble
  }
}

export async function getCc30Slots(): Promise<Result<Cc30SlotGame[]>> {
  const res = await fetch('/api/admin/cc30-slots', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as Cc30SlotGame[] } : { ok: false, error: await errorCode(res), status: res.status }
}

// from, to: yyyy-MM-dd business days.
export async function getCc30SlotBoard(id: number, from: string, to: string): Promise<Result<Cc30SlotBoard>> {
  const res = await fetch(`/api/admin/cc30-slots/${id}/board?from=${from}&to=${to}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as Cc30SlotBoard } : { ok: false, error: await errorCode(res), status: res.status }
}

// bp: parts of ten thousand of the game's paid spins drawn again until they pay nothing. 409 'disabled' while public sign-up is open.
export function setCc30SlotAutoLose(id: number, bp: number): Promise<Result<null>> {
  return slotWrite(`/api/admin/cc30-slots/${id}/auto-lose`, 'POST', { bp })
}

// The player's next paid spin of the game: one of the version's own kinds, with the jackpot a kind names. Replaces the order
// waiting. 404 'no_such_player', 400 'bad_request' for a kind no bet of the version takes.
export function orderCc30SlotSpin(id: number, username: string, kind: number, tier: number | null): Promise<Result<null>> {
  return slotWrite(`/api/admin/cc30-slots/${id}/order`, 'POST', { username, kind, tier })
}

export function cancelCc30SlotOrder(id: number, username: string): Promise<Result<null>> {
  return slotWrite(`/api/admin/cc30-slots/${id}/order?username=${encodeURIComponent(username)}`, 'DELETE', null)
}

// A grid one step of a session showed (V963): the cells by reel, rows a reel — cell (reel, row) is cells[reel * rows + row], row 0
// at the top — in the version's own symbol codes, which of them a win covered, and which carry the version's sub-symbol. The codes
// are numbers only: the pictures are declared in cc30Slots.ts.
export interface Cc30SlotGrid {
  reels: number
  rows: number
  cells: number[]
  lit: number[]
  marks: number[]
  free: boolean
  // Of marks, the cells the version marks a second way: Kho Báu Aztec's GOLD boxes against its silver ones. Empty for the rest.
  gilt: number[]
}

// command: Games.Slots.Cc30.PlayCommand — 1 the paid spin, 3 a free spin. jackpotWon counts what the house added on top of the pool.
export interface Cc30SlotStepLine {
  version: number
  command: number
  won: number
  jackpotTier: number | null
  jackpotWon: number
  grid: Cc30SlotGrid | null
}

export interface Cc30SlotSessionSteps {
  id: number
  steps: Cc30SlotStepLine[]
}

// How many steps of a session one read may ask for (Cc30SlotAdmin.MostSteps): a Witcher session runs to ten.
export const CC30_SLOT_MOST_STEPS = 16

// The grids of the sessions named, at most thirty of them, at most `steps` steps of each from its first (the server allows sixteen).
// An open session answers without what its player has not seen yet.
export async function getCc30SlotGrids(id: number, ids: readonly number[], steps: number): Promise<Result<Cc30SlotSessionSteps[]>> {
  if (ids.length === 0) {
    return { ok: true, value: [] }
  }

  const res = await fetch(`/api/admin/cc30-slots/${id}/grids?ids=${ids.join(',')}&steps=${steps}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as Cc30SlotSessionSteps[] } : { ok: false, error: await errorCode(res), status: res.status }
}

// ---- The "Game bài" section (docs/THIET-KE-ADMIN-GAME-BAI.md): every card game at a glance, every open table (V210). ----

export interface CardGameGlance {
  gameId: number
  open: boolean
  botsOn: boolean | null
  tables: number
  inPlay: number
  oldestInPlaySince: string | null
  peopleSeated: number
  botsSeated: number
  settled: number
  withPeople: number
  voided: number
  quarantined: number
  rake: number
  stagedRake: number
  peopleNet: number
  botNet: number
  people: number
  // What the house paid into the settled rounds (Cào Rùa's bonus; 0 at every other game): peopleNet + botNet + rake − stagedRake
  // = housePaid − stagedHousePaid.
  housePaid: number
  stagedHousePaid: number
}

export interface CardOverview {
  at: string
  since: string
  games: CardGameGlance[]
}

export interface CardTableSeat {
  seat: number
  playerId: number
  username: string
  displayName: string
  kind: number
  label: number | null
  seatedAt: string
  balance: number
  dealt: boolean
}

export interface CardOpenTable {
  tableId: number
  gameId: number
  stake: number
  seats: number
  hostSlot: number
  openedAt: string
  closeRequestedAt: string | null
  round: { roundId: number; heldAt: string; dealt: number; hold: number } | null
  lastRoundEnded: string | null
  roundsSettled: number
  players: CardTableSeat[]
}

export interface CardTables {
  at: string
  tables: CardOpenTable[]
}

export async function getCardOverview(): Promise<Result<CardOverview>> {
  const res = await fetch('/api/admin/card-tables/overview', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as CardOverview } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getCardTables(): Promise<Result<CardTables>> {
  const res = await fetch('/api/admin/card-tables', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as CardTables } : { ok: false, error: await errorCode(res), status: res.status }
}

// ---- Card games: round history (docs/THIET-KE-ADMIN-GAME-BAI.md, step 3) ----

/** A seat of a round. net / rake / balanceAfter / turns are null until the round is settled; chipsAfter only in a table-stack game. */
export type CardRoundSeat = {
  seat: number
  playerId: number
  username: string
  displayName: string
  kind: number
  label: number | null
  hold: number
  net: number | null
  rake: number | null
  balanceAfter: number | null
  turns: number | null
  machineTurns: number | null
  chipsAfter: number | null
}

/** status: 1 playing · 2 settled · 3 voided · 4 quarantined. voidReason: 1 host died · 2 retire limit · 3 table fault · 4 stop · 5 operator · 6 not dealt. */
export type CardRoundLine = {
  roundId: number
  tableId: number
  gameId: number
  stake: number
  status: number
  dealt: number
  heldAt: string
  endedAt: string | null
  rake: number | null
  voidReason: number | null
  moneyModel: number
  peopled: boolean
  seats: CardRoundSeat[]
}

export type CardRounds = { at: string; rounds: CardRoundLine[]; next: number | null }

/** A card's code: face = floor(code / 4) + 1 (1 = A … 13 = K), suit = code % 4 (♠ ♣ ♦ ♥). */
export type ReplaySeat = { seat: number; cards: number[]; chips: number | null }
export type ReplayStep = { seat: number | null; kind: string; cards: number[]; amount: number; machine: boolean; street: number | null }
export type ReplayLayout = { seat: number; back: number[]; middle: number[]; front: number[]; natural: number | null; laidOutByServer: boolean }
export type CardReplay = {
  deal: ReplaySeat[]
  board: number[]
  firstSeat: number | null
  button: number | null
  smallBlind: number | null
  bigBlind: number | null
  steps: ReplayStep[]
  layouts: ReplayLayout[]
  replayed: boolean
  problem: string | null
}

export type CardRound = {
  round: CardRoundLine
  hold: number
  rakeBasisPoints: number
  rulesVersion: number
  parameters: string
  collected: number | null
  quarantinedAt: string | null
  voidedBy: string | null
  voidNote: string | null
  replay: CardReplay | null
  /** What the house paid into the round (Cào Rùa's bonus); 0 at every other game and on a round not settled. */
  housePaid: number
}

export type CardRoundFilter = { game?: number; table?: number; status?: number; player?: string; people?: boolean; before?: number }

export async function getCardRounds(filter: CardRoundFilter): Promise<Result<CardRounds>> {
  const query = new URLSearchParams()
  if (filter.game) query.set('game', String(filter.game))
  if (filter.table) query.set('table', String(filter.table))
  if (filter.status) query.set('status', String(filter.status))
  if (filter.player?.trim()) query.set('player', filter.player.trim())
  if (filter.people) query.set('people', '1')
  if (filter.before) query.set('before', String(filter.before))
  const res = await fetch(`/api/admin/card-rounds?${query.toString()}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as CardRounds } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getCardRound(roundId: number): Promise<Result<CardRound>> {
  const res = await fetch(`/api/admin/card-rounds/${roundId}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as CardRound } : { ok: false, error: await errorCode(res), status: res.status }
}

// ---- Card games: statistics and players (docs/THIET-KE-ADMIN-GAME-BAI.md, step 4) ----

export type CardDayStat = {
  day: string
  gameId: number
  settled: number
  withPeople: number
  voided: number
  rake: number
  stagedRake: number
  peopleNet: number
  botNet: number
  people: number
  seats: number
  averageSeconds: number
  personTurns: number
  personMachineTurns: number
  /** What the house paid into the settled rounds (Cào Rùa's bonus; 0 at every other game); stagedHousePaid of it into the rounds of bots alone. */
  housePaid: number
  stagedHousePaid: number
}

export type CardStakeStat = {
  gameId: number
  stake: number
  settled: number
  withPeople: number
  rake: number
  peopleNet: number
  botNet: number
  people: number
  housePaid: number
}

export type CardStats = { from: string; to: string; days: CardDayStat[]; stakes: CardStakeStat[] }

export type CardPlayerGame = { gameId: number; rounds: number; won: number; net: number }

export type CardPlayerStat = {
  playerId: number
  username: string
  displayName: string
  kind: number
  label: number | null
  rounds: number
  won: number
  lost: number
  net: number
  rake: number
  turns: number
  machineTurns: number
  lastPlayed: string
  balance: number
  seatedGame: number | null
  seatedTable: number | null
  games: CardPlayerGame[]
}

export type CardPlayers = { from: string; to: string; players: CardPlayerStat[] }

/** from / to: business days "yyyy-MM-dd" (Vietnam time); both empty for the last 7 days. */
export type CardRange = { from?: string; to?: string; game?: number }

function rangeQuery(range: CardRange): URLSearchParams {
  const query = new URLSearchParams()
  if (range.from && range.to) {
    query.set('from', range.from)
    query.set('to', range.to)
  }
  if (range.game) {
    query.set('game', String(range.game))
  }
  return query
}

export async function getCardStats(range: CardRange): Promise<Result<CardStats>> {
  const res = await fetch(`/api/admin/card-stats?${rangeQuery(range).toString()}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as CardStats } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getCardPlayers(range: CardRange & { search?: string; bots?: boolean }): Promise<Result<CardPlayers>> {
  const query = rangeQuery(range)
  if (range.search?.trim()) {
    query.set('search', range.search.trim())
  }
  if (range.bots) {
    query.set('bots', '1')
  }
  const res = await fetch(`/api/admin/card-players?${query.toString()}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as CardPlayers } : { ok: false, error: await errorCode(res), status: res.status }
}

// ---- Card games: live view and actions (docs/THIET-KE-ADMIN-GAME-BAI.md, step 5) ----

/** A table watched live: its round in play as its host last wrote it (every hand). Each call asks the watch again. */
export type CardLive = {
  at: string
  tableId: number
  open: boolean
  gameId: number | null
  roundId: number | null
  writtenAt: string | null
  replay: CardReplay | null
}

export async function getCardLive(tableId: number): Promise<Result<CardLive>> {
  const res = await fetch(`/api/admin/card-tables/${tableId}/live`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as CardLive } : { ok: false, error: await errorCode(res), status: res.status }
}

async function postAction(path: string, body: unknown): Promise<Result<string>> {
  const res = await fetch(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify(body),
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { result: string }).result }
    : { ok: false, error: await errorCode(res), status: res.status }
}

/** "asking" (asked now) · "asked" (asked before) · "closed". */
export function closeCardTable(tableId: number, note: string): Promise<Result<string>> {
  return postAction(`/api/admin/card-tables/${tableId}/close`, { note: note.trim() || null })
}

/** "ordered" · "waiting" (an order waits already) · "settled" · "voided". */
export function orderCardVoid(roundId: number, note: string): Promise<Result<string>> {
  return postAction(`/api/admin/card-rounds/${roundId}/void`, { note: note.trim() })
}

/** "opened" · "closed" · "unchanged"; 409 no_host when no table server serves. A dangerous write: it asks a code (B6). */
export async function setCardGameSwitch(gameId: number, open: boolean, note: string): Promise<Result<string>> {
  const res = await guarded(`/api/admin/card-games/${gameId}/switch`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ open, note: note.trim() || null }),
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { result: string }).result }
    : { ok: false, error: await errorCode(res), status: res.status }
}

/** status: 0 waiting · 1 voided · 2 refused. */
export type CardVoidOrder = {
  roundId: number
  askedBy: string
  note: string
  askedAt: string
  status: number
  answer: string | null
  tries: number
  answeredAt: string | null
  gameId: number | null
  tableId: number | null
}

export async function getCardVoidOrders(): Promise<Result<CardVoidOrder[]>> {
  const res = await fetch('/api/admin/card-void-orders', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: ((await res.json()) as { orders: CardVoidOrder[] }).orders } : { ok: false, error: await errorCode(res), status: res.status }
}

// ---- Card games: operations (docs/THIET-KE-ADMIN-GAME-BAI.md, step 6) ----

/** state: 0 stopped · 1 serving · 2 retiring. */
export type CardHostLine = {
  slot: number
  state: number
  epoch: number
  heartbeatAt: string | null
  readyAt: string | null
  retireBy: string | null
  suspectAt: string | null
  openTables: number
  roundsInPlay: number
}
export type CardHostSwitchLine = { id: number; switchedAt: string; fromSlot: number | null; toSlot: number; retireLimitMs: number; retireBy: string | null; switchedBy: string; stopped: number[] }
/** why: "quarantined" · "in_doubt" (playing under a closed table) · "long". */
export type CardStuckRound = { roundId: number; gameId: number; tableId: number; stake: number; status: number; dealt: number; heldAt: string; quarantinedAt: string | null; hostSlot: number; why: string }
export type CardStackLine = { playerId: number; username: string; displayName: string; kind: number; balance: number; tableId: number | null; gameId: number | null; seatedAt: string | null; leftAt: string | null }
export type CardBuyInLine = { seatRowId: number; n: number; applied: boolean; refusal: number | null; answeredAt: string; playerId: number; displayName: string; kind: number; tableId: number; gameId: number; stake: number }
export type CardReportLine = { id: number; tableId: number; gameId: number; roundId: number | null; reporterId: number; reporter: string; seated: string; createdAt: string }
export type CardAuditLine = { id: number; occurredAt: string; actor: string | null; action: string; target: string | null; detail: string | null }
/** violations: [{check, subject, detail}] · notices: [{subject, detail}], as JSON text. */
export type ReconcileRunLine = { id: number; ranAt: string; clean: boolean; accounts: number; transactions: number; entries: number; violations: string; notices: string; failed: string | null }
export type CardOperations = {
  at: string
  hosts: CardHostLine[]
  switches: CardHostSwitchLine[]
  stuck: CardStuckRound[]
  stacks: CardStackLine[]
  buyIns: CardBuyInLine[]
  reports: CardReportLine[]
  audit: CardAuditLine[]
  runs: ReconcileRunLine[]
}

export async function getCardOperations(): Promise<Result<CardOperations>> {
  const res = await fetch('/api/admin/card-operations', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as CardOperations } : { ok: false, error: await errorCode(res), status: res.status }
}

// A Sicbo version's board (its own gid: 407 Tài Phú, 2407 Dragon; game.sicbo_admin_table, V301, with what SicboResultAdmin adds by the game's rules; docs/HOP-DONG-SICBO-ADMIN.md §4): the newest round — its dice and bonus
// only once its bets are closed (status 2 closed, 3 settled; 1 open, 4 refunded, 5 refunding), whether its close steered it and with which lever, what it was drawn with —, the 52
// gates with their real money, the round's people, the house's net on each of the 56 results (no bonus), sixty settled rounds, the set result waiting and the newest one.
export interface SicboBonus {
  gate: number
  multiple: number
}

export interface SicboDrawn {
  dice: number[]
  bonus: SicboBonus | null
}

// A round's person (game.sicbo_admin_players, V302): label, wallet + safe, lifetime net, latest IP, money on each gate, its bet rows.
export interface SicboPlayer {
  id: number
  name: string
  username: string
  kind: number
  effLabel: number
  stake: number
  returned: number | null
  gates: Array<{ gate: number; stake: number }>
  bets: number
  balance: number
  pnl: number
  ip: string | null
  firstBetAt: string
}

// A set result as the lever log shows it (status 1 waiting, 2 applied, 3 cancelled with its reason).
export interface SicboOrder {
  id: number
  gn: number | null
  status: number
  dice: number[]
  bonus: SicboBonus | null
  createdBy: string
  createdAt: string
  appliedAt: string | null
  reason: string | null
  note: string | null
}

export interface SicboTable {
  now: string
  open: boolean
  round: {
    gn: number
    status: number
    opensAt: string
    bettingAt: string
    closesAt: string
    revealsAt: string
    // Null before the close: they would say whether the drawn result has a bonus.
    settlesAt: string | null
    endsAt: string | null
    dice: number[] | null
    bonus: SicboBonus | null
    steered: boolean
    lever: 'set' | 'auto' | null
    drawn: SicboDrawn | null
    players: number
    staked: number
    returned: number | null
    total?: number
    type?: number
    houseNet?: number
  } | null
  // kind: Games.Sicbo.GateKind (1 Chẵn, 2 Lẻ, 3 Tài, 4 Xỉu, 5 Đôi, 6 Bão bất kỳ, 7 Bộ ba, 8 Cặp số, 9 Một mặt, 10 Tổng); rate: "1 ăn N".
  gates: Array<{ gate: number; name: string; kind: number; rate: number; stake: number; players: number }>
  bettors: SicboPlayer[]
  // The round that ended last (3 settled, 4 refunded: its dice never shown), with its people (V302).
  last: {
    gn: number
    status: number
    dice: number[] | null
    bonus: SicboBonus | null
    steered: boolean
    lever: 'set' | 'auto' | null
    drawn: SicboDrawn | null
    endedAt: string
    players: SicboPlayer[]
  } | null
  combos: Array<{ dice: number[]; total: number; type: number; houseNet: number }>
  bestNet: number
  // Whether THIS version has the Thiềm Thừ bonus (SicboVariant.HasBonus): Tài Phú does, Dragon 2407 does not — its bundle has no gate
  // bonus at all, so the page draws no bonus picker, no "Có thưởng" filter and no Thiềm Thừ words for it, and the gate refuses 400 to
  // an order carrying one. Read from the server, never from a gid written here.
  hasBonus: boolean
  history: Array<{
    gn: number
    dice: number[]
    bonus: SicboBonus | null
    settledAt: string
    players: number
    staked: number
    returned: number
    houseNet: number
    total: number
    type: number
    steered: boolean
    lever: 'set' | 'auto' | null
    drawn: SicboDrawn | null
  }>
  pending: { gn: number | null; dice: number[]; bonus: SicboBonus | null; createdBy: string; createdAt: string; note: string | null } | null
  // status: 1 waiting, 2 applied, 3 cancelled (reason).
  lastOrder: {
    gn: number | null
    status: number
    dice: number[]
    bonus: SicboBonus | null
    createdBy: string
    createdAt: string
    appliedAt: string | null
    reason: string | null
  } | null
  // The 30 newest set results whatever came of them (V302).
  log: SicboOrder[]
}

// The business day so far (game.sicbo_admin_day, V302): people only (kind <> 2), a refunded round counted apart.
export interface SicboDay {
  since: string
  totals: {
    rounds: number
    voided: number
    roundsWithBets: number
    players: number
    stake: number
    returned: number
    refunded: number
    steered: number
    setResults: number
    autoLost: number
    bonuses: number
  }
  faces: Array<{ face: number; count: number }>
  sums: Array<{ total: number; rounds: number }>
  types: { tai: number; xiu: number; bao: number }
  bonuses: Array<{ multiple: number; rounds: number }>
  players: Array<{
    id: number
    name: string
    username: string
    effLabel: number
    rounds: number
    wins: number
    losses: number
    stake: number
    returned: number
    refunded: number
    lastAt: string
  }>
  rounds: Array<{
    gn: number
    dice: number[] | null
    bonus: SicboBonus | null
    steered: boolean
    lever: 'set' | 'auto' | null
    endedAt: string
    voided: boolean
    stake: number
    returned: number
    refunded: number
    players: number
  }>
}

// One round as the page opens it (game.sicbo_admin_round, V302): its result only once closed, never its key.
export interface SicboRoundDetail {
  round: {
    gn: number
    status: number
    opensAt: string
    bettingAt: string
    closesAt: string
    revealsAt: string
    settlesAt: string | null
    endsAt: string | null
    closedAt: string | null
    settledAt: string | null
    voidedAt: string | null
    dice: number[] | null
    bonus: SicboBonus | null
    steered: boolean
    lever: 'set' | 'auto' | null
    drawn: SicboDrawn | null
  }
  gates: Array<{ gate: number; stake: number; players: number }>
  players: SicboPlayer[]
  levers: Array<Omit<SicboOrder, 'gn'>>
}

export async function getSicboDay(gameId: number): Promise<Result<SicboDay>> {
  const res = await fetch(`/api/admin/games/${gameId}/sicbo-day`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as SicboDay } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getSicboRound(gameId: number, gn: number): Promise<Result<SicboRoundDetail>> {
  const res = await fetch(`/api/admin/games/${gameId}/sicbo-round/${gn}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as SicboRoundDetail } : { ok: false, error: await errorCode(res), status: res.status }
}

export interface SicboPreview {
  dice: number[]
  total: number
  type: number
  winning: number[]
  bonus: SicboBonus | null
  staked: number
  returned: number
  houseNet: number
}

export interface SicboPeriod {
  rolledUpDay: string | null
  // plays: a person's round counted once per person; rounds and steered: rounds with real money (raw days only).
  totals: { plays: number; players: number; staked: number; returned: number; rounds: number; steered: number }
  days: Array<{ day: string; rolled: boolean; plays: number; players: number; staked: number; returned: number; rounds: number | null; steered: number | null }>
  players: Array<{ playerId: number; username: string; name: string; effLabel: number; days: number; rounds: number; staked: number; returned: number; lastAt: string | null }>
}

export async function getSicboTable(gameId: number): Promise<Result<SicboTable>> {
  const res = await fetch(`/api/admin/games/${gameId}/sicbo-table`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as SicboTable } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getSicboPreview(gameId: number, dice: number[], bonus: SicboBonus | null): Promise<Result<SicboPreview>> {
  const query = new URLSearchParams({ dice: dice.join(',') })
  if (bonus) {
    query.set('gate', String(bonus.gate))
    query.set('multiple', String(bonus.multiple))
  }
  const res = await fetch(`/api/admin/games/${gameId}/sicbo-preview?${query.toString()}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as SicboPreview } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getSicboBest(gameId: number): Promise<Result<SicboPreview>> {
  const res = await fetch(`/api/admin/games/${gameId}/sicbo-best`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as SicboPreview } : { ok: false, error: await errorCode(res), status: res.status }
}

// The set result for the round taking bets: refused 409 "closed" between two rounds or in its last second, "disabled" while sign-up is open.
export async function setSicboResult(gameId: number, dice: number[], bonus: SicboBonus | null, note: string | null): Promise<Result<{ gn: number | null }>> {
  const res = await fetch(`/api/admin/games/${gameId}/sicbo-result`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ dice, bonus, note }),
  })
  return res.ok
    ? { ok: true, value: (await res.json()) as { gn: number | null } }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function clearSicboResult(gameId: number): Promise<Result<boolean>> {
  const res = await fetch(`/api/admin/games/${gameId}/sicbo-result`, {
    method: 'DELETE',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { cleared: boolean }).cleared }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getSicboPeriod(gameId: number, from: string, to: string): Promise<Result<SicboPeriod>> {
  const res = await fetch(`/api/admin/games/${gameId}/sicbo-period?from=${from}&to=${to}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as SicboPeriod } : { ok: false, error: await errorCode(res), status: res.status }
}

// Xì Dách's board (a version's gid; game.xidach_admin_table, V266, with what XiDachResultAdmin adds by the rules; docs/THIET-KE-XI-HOANG-GIA.md
// §18.6, §18.7): every table, each with its limits, who sits (people and guests), its newest round and the
// round that ended before it ('last', with its people) — the dealer's cards and every hand's (card indexes suit × 13 + rank − 1, hearts
// diamonds clubs spades), each hand's result once checked, the bets with what each paid, each gate's money, the positions, the lever — and its
// pending set result; the people; the newest set results; the newest sixty settled rounds real money was in. kind (a set result's):
// Games.XiDach.HandKind — 0 a plain hand of `points`, 1 a bust, 3 a Ngũ Linh, 4 a Xì Dách, 5 a Xì Bàng. A hand's result: Games.XiDach.HandResult,
// −2 lose ×2 · −1 lose · 0 tie · 1 win · 2 win ×2. A gate: 1 main ("Tụ chính"), 2 the dealer's pair, 3 the hand's pair, 4 a cross bet.
export interface XiDachSetResult {
  id: number
  kind: number
  points: number | null
  pair: boolean
  createdBy: string
  createdAt: string
  note: string | null
}
export interface XiDachHand {
  playerId: number
  name: string
  cards: number[]
  stood: boolean
  autoDrawn: boolean
  dealerCount: number | null
  // A guest's hand (docs/THIET-KE-XI-HOANG-GIA.md section 19): its shown bet - no money; null for a player's.
  guestBet?: number | null
  total?: number
  label?: string
  pair?: boolean
  result?: number
}
export interface XiDachBet {
  playerId: number
  gate: number
  targetId: number | null
  total: number
  // What it paid back and what a double loss asked on top, once its gate's result is known.
  returned?: number
  extra?: number
}
export interface XiDachGateMoney {
  gate: number
  stake: number
  bettors: number
  returned: number | null
  extra: number | null
}
export interface XiDachPerson {
  id: number
  name: string
  username: string
  kind: number
  effLabel: number
  stake: number
  returned: number | null
  extraDue: number | null
  extraPaid: number | null
  balance: number
  pnl: number
  ip: string | null
  firstBetAt: string
}
export interface XiDachRound {
  id: number
  gn: number
  tableId: number
  status: number
  stake: number
  mainMost: number
  sideLeast: number
  sideMost: number
  opensAt: string
  bettingAt: string
  closesAt: string
  dealtAt: string | null
  drawAt: string | null
  autoDrawAt: string | null
  hostAt: string | null
  resultAt: string | null
  finishAt: string | null
  endAt: string | null
  endsAt: string | null
  settledAt: string | null
  voidedAt: string | null
  dealer: number[] | null
  dealerTotal?: number
  dealerLabel?: string
  dealerPair?: boolean
  steered: boolean
  lever: 'set' | 'auto' | null
  order: {
    id: number
    kind: number
    points: number | null
    pair: boolean
    reached: boolean | null
    reason: string | null
    createdBy: string
    createdAt: string
    appliedAt: string | null
    note: string | null
  } | null
  hands: XiDachHand[]
  bets: XiDachBet[]
  gates?: XiDachGateMoney[]
  positions: { playerId: number; name: string; kind: number; stake: number; returned: number | null; extraDue: number | null; extraPaid: number | null }[]
}
export interface XiDachTableRow {
  id: number
  stake: number
  entry: number
  mainMost: number
  sideLeast: number
  sideMost: number
  capacity: number
  alwaysOn: boolean
  seated: number
  guests: number
  seats: { playerId: number; name: string; username: string; kind: number; effLabel: number; joinedAt: string; idleRounds: number }[]
  guestSeats: { playerId: number; name: string; joinedAt: string; wallet: number }[]
  round: XiDachRound | null
  last: (XiDachRound & { players: XiDachPerson[] }) | null
  pending: XiDachSetResult | null
}
export interface XiDachTable {
  now: string
  open: boolean
  autoLosePercent: number
  tables: XiDachTableRow[]
  bettors: {
    id: number
    name: string
    username: string
    kind: number
    effLabel: number
    tableId: number
    gn: number
    stake: number
    returned: number | null
    extraPaid: number | null
    balance: number
    pnl: number
    ip: string | null
  }[]
  orders: {
    id: number
    tableId: number
    kind: number
    points: number | null
    pair: boolean
    status: number
    createdBy: string
    createdAt: string
    note: string | null
    gn: number | null
    appliedAt: string | null
    reached: boolean | null
    reason: string | null
  }[]
  history: {
    gn: number
    tableId: number
    stake: number
    dealer: number[]
    dealerTotal: number
    dealerLabel: string
    settledAt: string
    players: number
    guests: number
    staked: number
    returned: number
    extraPaid: number
    houseNet: number
    steered: boolean
    lever: 'set' | 'auto' | null
    order: { kind: number; points: number | null; pair: boolean; reached: boolean | null } | null
  }[]
}

// The business day so far (game.xidach_admin_day, V266): the rounds real money was in that ended since 00:00 Asia/Ho_Chi_Minh. 'outcomes'
// (XiDachResultAdmin): how often the dealer ended on xibang · xidach · ngulinh · quac · 15..21 · non, and what the house kept on those rounds.
export interface XiDachDay {
  since: string
  totals: {
    rounds: number
    voided: number
    guestRounds: number
    emptyRounds: number
    players: number
    stake: number
    returned: number
    extraPaid: number
    refunded: number
    set: number
    reached: number
    auto: number
  }
  gates: { gate: number; stake: number; bets: number; bettors: number }[]
  players: {
    id: number
    name: string
    username: string
    effLabel: number
    rounds: number
    wins: number
    losses: number
    stake: number
    returned: number
    extraPaid: number
    refunded: number
    lastAt: string
  }[]
  rounds: {
    gn: number
    tableId: number
    level: number
    endedAt: string
    voided: boolean
    dealer: number[] | null
    dealerTotal?: number
    dealerLabel?: string
    outcome?: string
    steered: boolean
    lever: 'set' | 'auto' | null
    reached: boolean | null
    stake: number
    returned: number
    extraPaid: number
    refunded: number
    houseNet: number
    players: number
  }[]
  outcomes: { key: string; rounds: number; houseNet: number }[]
}

// One round by its number (game.xidach_admin_round, V266): the body as the board's, its table, its people and its moves (kind 1 a draw, 2 a stand).
export interface XiDachRoundDetail extends XiDachRound {
  table: { id: number; capacity: number }
  players: XiDachPerson[]
  moves: { playerId: number; name: string; kind: number; madeAt: string }[]
}

// Each call names the version by its gid (a version of Games.XiDach.XiDachVariants: 2422); any other id answers 404.
export async function getXiDachTable(gameId: number): Promise<Result<XiDachTable>> {
  const res = await fetch(`/api/admin/games/${gameId}/xidach-table`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as XiDachTable } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getXiDachDay(gameId: number): Promise<Result<XiDachDay>> {
  const res = await fetch(`/api/admin/games/${gameId}/xidach-day`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as XiDachDay } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getXiDachRound(gameId: number, gn: number): Promise<Result<XiDachRoundDetail>> {
  const res = await fetch(`/api/admin/games/${gameId}/xidach-round/${gn}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as XiDachRoundDetail } : { ok: false, error: await errorCode(res), status: res.status }
}

// A table's set result for its next deal: refused 409 "disabled" while sign-up is open, "table" for a table of no such game.
export async function setXiDachResult(
  gameId: number,
  tableId: number,
  kind: number,
  points: number | null,
  pair: boolean,
  note: string | null,
): Promise<Result<{ id: number }>> {
  const res = await fetch(`/api/admin/games/${gameId}/xidach-result`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ tableId, kind, points, pair, note }),
  })
  return res.ok
    ? { ok: true, value: (await res.json()) as { id: number } }
    : { ok: false, error: await errorCode(res), status: res.status }
}

export async function clearXiDachResult(gameId: number, tableId: number): Promise<Result<boolean>> {
  const res = await fetch(`/api/admin/games/${gameId}/xidach-result?table=${tableId}`, {
    method: 'DELETE',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { cleared: boolean }).cleared }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// The Bắn Cá board (V346 game.banca_admin_board; docs/THIET-KE-BAN-CA.md §11): the rooms with their return and jackpot, the pop orders
// (status 1 pending · 2 taken · 3 cancelled), the open desks and their seats, the people's (kind <> 2) business day by room, the latest
// pops (cause 1 the dragon's seventh ball · 2 the frog's last stage · 3 a critical shot · 4 the golden god · 5 the silver god).
// A jackpot is a room's and a pot's (V605): pot 0 the room's one — `jackpot` and `seed` of a room, null in Hải Thần's room 4 —, 79 the
// golden god's and 39 the silver god's (Hải Thần's room 4); `pots` every jackpot of a room, its ceiling `fullAt` (null: none).
export interface BanCaJackpotPot { pot: number; jackpot: number | null; seed: number; fullAt: number | null }
export interface BanCaBoard {
  day: string
  leversOn: boolean
  autoLosePercent: number
  rooms: Array<{ room: number; rtpBp: number; bets: number[]; jackpot: number | null; seed: number | null; pots: BanCaJackpotPot[] }>
  orders: Array<{ id: number; room: number; pot: number; playerId: number; player: string; status: number; createdBy: string; note: string | null; createdAt: string; doneAt: string | null }>
  desks: Array<{
    id: number
    room: number
    openedAt: string
    seats: Array<{ seat: number; sessionId: number; playerId: number; player: string; bot: boolean; buyIn: number; holds: number; staked: number; won: number; flying: number; openedAt: string }>
  }>
  today: Array<{ room: number; sessions: number; players: number; staked: number; won: number; houseNet: number }>
  pops: Array<{ id: number; room: number; pot: number; cause: number; player: string; bet: number; amount: number; ordered: boolean; at: string }>
  // The jackpots' virtual pops switches (V347, docs/THIET-KE-BAN-CA.md §12.3; by pot V605): display only, beside the real pops in the popup.
  virtual: Array<{ room: number; pot: number; enabled: boolean; changedAt: string; changedBy: string }>
  // The guests' switch (V349, docs/THIET-KE-BAN-CA.md §12.2): within the hosts' configuration.
  bots: { enabled: boolean; mostPerDesk: number; changedAt: string; changedBy: string } | null
}

// Every Bắn Cá route names its version (V591): `game` 400 Thiềm Thừ (Sunwin's) or 2400 Hải Thần (the gen-B portals'), REQUIRED — the
// server answers 400 without it, never a default; a lever on a room the version lacks answers 404 'no_room'.
export const BAN_CA_VERSIONS: ReadonlyArray<{ game: number; name: string }> = [
  { game: 400, name: 'Thiềm Thừ' },
  { game: 2400, name: 'Hải Thần' },
]

export async function getBanCaBoard(game: number): Promise<Result<BanCaBoard>> {
  const res = await fetch(`/api/admin/ban-ca?game=${game}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as BanCaBoard } : { ok: false, error: await errorCode(res), status: res.status }
}

async function banCaWrite(path: string, method: string, body: unknown): Promise<Result<boolean>> {
  const res = await fetch(path, {
    method,
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: body === null ? undefined : JSON.stringify(body),
  })
  return res.ok ? { ok: true, value: true } : { ok: false, error: await errorCode(res), status: res.status }
}

export function setBanCaRtp(game: number, room: number, rtpBp: number): Promise<Result<boolean>> {
  return banCaWrite(`/api/admin/ban-ca/rtp?game=${game}`, 'POST', { room, rtpBp })
}

// An order, its cancel and the virtual pops name the jackpot by room and pot (V605): pot 0 a room's one, 79 / 39 a god's.
export function orderBanCaPop(game: number, room: number, pot: number, playerId: number, note: string | null): Promise<Result<boolean>> {
  return banCaWrite(`/api/admin/ban-ca/pop?game=${game}`, 'POST', { room, pot, playerId, note })
}

export function cancelBanCaPop(game: number, room: number, pot: number): Promise<Result<boolean>> {
  return banCaWrite(`/api/admin/ban-ca/pop?game=${game}&room=${room}&pot=${pot}`, 'DELETE', null)
}

export function setBanCaVirtual(game: number, room: number, pot: number, enabled: boolean): Promise<Result<boolean>> {
  return banCaWrite(`/api/admin/ban-ca/virtual?game=${game}`, 'POST', { room, pot, enabled })
}

export function setBanCaBots(game: number, enabled: boolean, mostPerDesk: number): Promise<Result<boolean>> {
  return banCaWrite(`/api/admin/ban-ca/bots?game=${game}`, 'POST', { enabled, mostPerDesk })
}

// Bắn Cá's admin section (V348, V349; docs/THIET-KE-BAN-CA.md §11.2). Money as the batches hold it: staked is net of refunds, won is
// every catch, award and pop paid into the session; the players' loss (staked − won) is the house's and the jackpots'.
export interface BanCaFishLine { kind: number; caught: number; won: number; best: number }

export interface BanCaDay {
  from: string
  to: string
  now: string
  rooms: Array<{ room: number; sessions: number; players: number; shots: number; hits: number; caught: number; staked: number; won: number; rtpBp: number }>
  series: Array<{ at: string; staked: number; won: number; shots: number }>
  fish: BanCaFishLine[]
  awards: Array<{ kind: number; count: number; won: number }>
  pops: Array<{ id: number; room: number; pot: number; cause: number; sessionId: number; playerId: number; player: string; username: string; bet: number; amount: number; ordered: boolean; at: string }>
  top: Array<{ id: number; name: string; username: string; effLabel: number; sessions: number; shots: number; staked: number; won: number }>
  live: Array<{ room: number; desks: number; seated: number }>
  jackpots: Array<{ room: number; pot: number; amount: number | null; seed: number; fullAt: number | null; contributeBp: number }>
}

export interface BanCaSessionLine {
  id: number
  room: number
  deskId: number
  seat: number
  status: number
  playerId: number
  player: string
  username: string
  effLabel: number
  buyIn: number
  topUps: number
  topUpCount: number
  staked: number
  won: number
  refunded: number
  cashedOut: number | null
  holds: number
  batches: number
  pops: number
  day: string
  openedAt: string
  lastBatchAt: string | null
  closedAt: string | null
}

export interface BanCaSessionDetail extends Omit<BanCaSessionLine, 'playerId' | 'player' | 'username' | 'effLabel' | 'pops'> {
  flying: number
  player: { id: number; name: string; username: string; kind: number; effLabel: number; balance: number; pnl: number; ip: string | null }
  minutes: Array<{ at: string; shots: number; staked: number; won: number }>
  fish: BanCaFishLine[]
  catches: Array<{ kind: number; bet: number; multiplier: number; won: number; via: number; at: string }>
  levels: Array<{ bet: number; bullets: number }>
  pops: Array<{ id: number; cause: number; bet: number; amount: number; ordered: boolean; at: string }>
  awards: Array<{ kind: number; count: number; won: number }>
  lasers: Array<{ id: number; bet: number; budget: number; status: number; spent: number | null; granted: boolean; grantedAt: string; endedAt: string | null }>
  guns: Array<{ id: number; bet: number; bullets: number; fired: number; status: number; grantedAt: string; endedAt: string | null }>
}

export interface BanCaStats {
  from: string
  to: string
  days: Array<{ day: string; room: number; sessions: number; players: number; shots: number; staked: number; won: number }>
  players: number
  fish: BanCaFishLine[]
  levels: Array<{ bet: number; caught: number; won: number }>
  pops: Array<{ room: number; count: number; amount: number }>
}

export interface BanCaPlayerLine {
  id: number
  name: string
  username: string
  effLabel: number
  sessions: number
  staked: number
  won: number
  rooms: number[]
  playing: boolean
  pops: number
  firstAt: string
  lastAt: string
  balance: number
  pnl: number
  ip: string | null
}

export interface BanCaRange { from?: string; to?: string }

async function banCaRead<T>(path: string, query: Record<string, string | number | undefined>): Promise<Result<T>> {
  const params = new URLSearchParams()
  for (const [key, value] of Object.entries(query)) {
    if (value !== undefined && value !== '') {
      params.set(key, String(value))
    }
  }
  const text = params.toString()
  const res = await fetch(text ? `${path}?${text}` : path, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as T } : { ok: false, error: await errorCode(res), status: res.status }
}

export function getBanCaDay(game: number): Promise<Result<BanCaDay>> {
  return banCaRead<BanCaDay>('/api/admin/ban-ca/day', { game })
}

export function getBanCaSessions(game: number, range: BanCaRange, room: number | undefined, q: string, offset: number, limit: number): Promise<Result<{ total: number; items: BanCaSessionLine[] }>> {
  return banCaRead('/api/admin/ban-ca/sessions', { game, ...range, room, q, offset, limit })
}

export function getBanCaSession(game: number, id: number): Promise<Result<BanCaSessionDetail>> {
  return banCaRead<BanCaSessionDetail>(`/api/admin/ban-ca/sessions/${id}`, { game })
}

export function getBanCaStats(game: number, range: BanCaRange): Promise<Result<BanCaStats>> {
  return banCaRead<BanCaStats>('/api/admin/ban-ca/stats', { game, ...range })
}

export function getBanCaPlayers(game: number, range: BanCaRange, q: string, offset: number, limit: number): Promise<Result<{ total: number; items: BanCaPlayerLine[] }>> {
  return banCaRead('/api/admin/ban-ca/players', { game, ...range, q, offset, limit })
}

// ---------------------------------------------------------------------------------------------------
// The page "Bot & bàn ảo" (docs/THIET-KE-QUAN-LY-BOT.md §9): one read for the whole page, a preview, a save, a cancel.
// ---------------------------------------------------------------------------------------------------

export interface BotGame {
  gameId: number
  visible: boolean
  seatsSize: number
  seatsStay: number
  guestsSize: number
  guestsStay: number
  day: number[]
  racers: number
  perDeskMost: number | null
  betPercent: number | null
  audiencePeak: number | null
  chatOn: boolean | null
  chatPerHour: number | null
  iconPermille: number | null
  talkUnwatched: boolean | null
  historyLines: number | null
  tipEverySeconds: number | null
  tipsPerMinute: number | null
  topOn: boolean | null
  leaderLeast: number | null
  leaderMost: number | null
}

export interface BotVersion {
  version: number
  effectiveAt: string
  reserve: number
  createdAt: string
  by: string | null
  note: string | null
  cancelled: boolean
  placed: number
  placeable: number
  games: BotGame[]
}

export interface BotChange {
  gameId: number
  knob: string
  from: string | null
  to: string | null
}

export interface BotLog {
  version: number
  createdAt: string
  effectiveAt: string
  by: string | null
  note: string | null
  cancelled: boolean
  changes: BotChange[]
}

export interface BotHost {
  host: string
  appliedVersion: number | null
  newestSeen: number | null
  refused: string | null
  seenAt: string
}

export interface BotCrowdGame {
  gameId: number
  seatsShown: number
  guestsShown: number
  seatsHeld: number
  guestsHeld: number
  racing: number
}

export interface BotPoint {
  at: string
  games: { gameId: number; seats: number; guests: number }[]
}

export interface BotCrowd {
  names: number
  reserve: number
  big: number
  racers: number
  free: number
  games: BotCrowdGame[]
  day: BotPoint[]
}

export interface BotWallets {
  total: number
  live: number
  coins: number
  busyBots: number
  idle: number
  busy: Record<string, number>
  bands: { least: number; most: number | null; bots: number; coins: number }[]
}

export interface BotPools {
  settings: Record<string, unknown> | null
  pools: { gameId: number; side: number; playerId: number; name: string; balance: number }[]
}

export interface BotsPage {
  now: string
  dayStart: string
  newestVersion: number
  current: BotVersion | null
  pending: BotVersion[]
  log: BotLog[]
  hosts: BotHost[]
  crowd: BotCrowd
  wallets: BotWallets
  pools: BotPools
}

export interface BotEdit {
  baseVersion: number
  games: BotGame[]
  reserve: number | null
  note: string | null
}

export interface BotPreview {
  problems: string[]
  placedBefore: number
  placedAfter: number
  placeable: number
  movesNames: boolean
  racersChange: boolean
  places: { gameId: number; place: string; kept: number; left: number; came: number }[]
  changes: BotChange[]
}

export async function getBots(): Promise<Result<BotsPage>> {
  const res = await fetch('/api/admin/bots', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as BotsPage } : { ok: false, error: await errorCode(res), status: res.status }
}

async function postBots<T>(path: string, body: unknown): Promise<Result<T>> {
  const res = await fetch(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: body === undefined ? undefined : JSON.stringify(body),
  })
  if (res.ok) {
    return { ok: true, value: (await res.json()) as T }
  }
  if (res.status === 422) {
    const refused = (await res.json()) as { problems?: string[] }
    return { ok: false, error: (refused.problems ?? ['refused']).join(' · '), status: res.status }
  }
  return { ok: false, error: await errorCode(res), status: res.status }
}

export function previewBots(edit: BotEdit): Promise<Result<BotPreview>> {
  return postBots<BotPreview>('/api/admin/bots/preview', edit)
}

export function saveBots(edit: BotEdit): Promise<Result<{ version: number; effectiveAt: string }>> {
  return postBots('/api/admin/bots/save', edit)
}

export function cancelBotVersion(version: number): Promise<Result<{ version: number }>> {
  return postBots(`/api/admin/bots/cancel/${version}`, undefined)
}

export function setBotCrowd(peakBettors: number, hourlyPercent: number[], bigEntriesPeak: number): Promise<Result<{ saved: boolean }>> {
  return postBots('/api/admin/bots/crowd', { peakBettors, hourlyPercent, bigEntriesPeak })
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The Slot section (docs/THIET-KE-ADMIN-SLOT.md; GET /api/admin/slot/*). Money is the people's (never a bot's) unless named.
// ---------------------------------------------------------------------------------------------------------------------------------

export interface SlotMoney {
  plays: number
  players: number
  bet: number
  paid: number
  pops?: number
  popped?: number
  free?: number
  bonus?: number
}

export interface SlotTile {
  gameId: number
  family: 'spin' | 'cc30'
  open: boolean
  autoLoseBp: number
  gambleLoseBp?: number
  botsOn?: boolean
  ordersWaiting: number
  people: SlotMoney
  bots?: SlotMoney
  playing: number
  gambles?: { ended: number; staked: number; paid: number; playing: number; held: number; stale: number }
  freeSpinsHeld?: number
  waiting?: { count: number; bet: number; stale: number }
  pools: { count: number; top: number | null; underSeed: number }
}

export interface SlotOverview {
  now: string
  today: string
  playingWithinMinutes: number
  games: SlotTile[]
  reconcile: { ranAt: string; clean: boolean; failed: string | null; violations: number; lines: { check: string; subject: string; detail: string }[] } | null
}

export interface SlotNowSpin {
  id: number
  stake: number
  bet: number
  symbols: number[]
  won: number
  bonusWon: number
  jackpotWon: number
  free: boolean
  freeSpinsWon: number
  source: number
  at: string
}

export interface SlotStepLine {
  version: number
  command: number
  argument: number
  won: number
  jackpotTier: number | null
  jackpotWon: number
  boost: number
  // The version's own JSON (docs/THIET-KE-ADMIN-SLOT.md §4.1); an open session's without what it drew ahead (§7.2).
  shown: unknown
}

export interface SlotNowSession {
  id: number
  betLevel: number
  extraLevel: number
  bet: number
  won: number
  version: number
  open: boolean
  nextCommand: number | null
  source: number
  openedAt: string
  steppedAt: string
  step: SlotStepLine | null
}

export interface SlotNowPlayer {
  playerId: number
  username: string
  displayName: string | null
  test: boolean
  gameId: number
  family: 'spin' | 'cc30'
  lastAt: string
  day: { plays: number; bet: number; paid: number }
  recent: SlotNowSpin[] | null
  session: SlotNowSession | null
}

export interface SlotNow {
  now: string
  today: string
  live: { botsByGame: Record<string, number>; players: SlotNowPlayer[] }
}

async function slotRead<T>(path: string): Promise<Result<T>> {
  const res = await fetch(path, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as T } : { ok: false, error: await errorCode(res), status: res.status }
}

export function getSlotOverview(): Promise<Result<SlotOverview>> {
  return slotRead<SlotOverview>('/api/admin/slot/overview')
}

export function getSlotLive(): Promise<Result<SlotNow>> {
  return slotRead<SlotNow>('/api/admin/slot/live')
}

export interface SlotPlayLine {
  family: 'spin' | 'cc30'
  id: number
  gameId: number
  playerId: number
  username: string
  displayName: string | null
  test: boolean
  bot: boolean
  // A spin's stake, a session's bet level.
  level: number
  extraLevel: number
  bet: number
  paid: number
  pops: number
  popped: number
  source: number
  at: string
  extra: { free?: boolean; bonus?: boolean; freeSpinsWon?: number; gamble?: boolean; open?: boolean; steps?: number; nextCommand?: number | null }
}

export interface SlotPlays {
  from: string
  to: string
  page: { total: number; sums: { bet: number; paid: number; pops: number }; lines: SlotPlayLine[] }
}

export interface SlotPlayFilter {
  from: string
  to: string
  games?: number[]
  q?: string
  level?: number
  source?: number
  bots?: boolean
  pops?: boolean
  least?: number
  offset?: number
  limit?: number
}

export interface SlotWho {
  id: number
  username: string
  displayName: string | null
  test: boolean
  bot: boolean
}

export interface SlotSpinDetail {
  id: number
  gameId: number
  player: SlotWho
  stake: number
  lines: number[]
  totalBet: number
  bet: number
  symbols: number[]
  paidLines: number[]
  contribution: number
  topUp: number
  won: number
  jackpotWon: number
  free: boolean
  freeSpinsWon: number
  freeSpinsLeft: number
  freeSpinsFrom: number | null
  stickyReels: number
  multiplier: number
  bonusMultiplier: number | null
  bonusItems: number[] | null
  bonusWon: number
  source: number
  at: string
  next: number[]
  order: { id: number; symbols: number[] | null; createdBy: string; createdAt: string } | null
  gamble: {
    id: number
    base: number
    credit: number
    step: number
    status: number
    collectedBy: number | null
    createdAt: string
    endedAt: string | null
    steps: { step: number; won: boolean; before: number; after: number; steered: boolean; at: string }[]
  } | null
}

export function getSlotPlays(f: SlotPlayFilter): Promise<Result<SlotPlays>> {
  const q = new URLSearchParams({ from: f.from, to: f.to })
  if (f.games && f.games.length > 0) q.set('games', f.games.join(','))
  if (f.q) q.set('q', f.q)
  if (f.level !== undefined) q.set('level', String(f.level))
  if (f.source !== undefined) q.set('source', String(f.source))
  if (f.bots) q.set('bots', '1')
  if (f.pops) q.set('pops', '1')
  if (f.least !== undefined) q.set('least', String(f.least))
  q.set('offset', String(f.offset ?? 0))
  q.set('limit', String(f.limit ?? 50))
  return slotRead<SlotPlays>(`/api/admin/slot/plays?${q.toString()}`)
}

export function getSlotSpin(id: number): Promise<Result<SlotSpinDetail>> {
  return slotRead<SlotSpinDetail>(`/api/admin/slot/spins/${id}`)
}

export interface SlotStatsDay {
  day: string
  // built: from the daily summary; raw: from the spins and sessions; net: compacted with no summary, its net alone.
  kind: 'built' | 'raw' | 'net'
  people: { plays: number; players: number; bet: number | null; paid: number | null; houseNet: number; pops: number; popped: number }
  bots: { plays: number; bet: number | null; paid: number | null; houseNet: number }
}

export interface SlotStatsGame {
  gameId: number
  bot: boolean
  plays: number
  playerDays: number
  bet: number
  paid: number
  contribution: number
  topUp: number
  pops: number
  popped: number
  freePlayed: number
  freeWon: number
  bonusRounds: number
  bonusWon: number
  optionSteps: number
  freeSteps: number
  pickSteps: number
  respinSteps: number
  withOption: number
  withFree: number
  withPick: number
  withRespin: number
  openPlays: number
  gambles: number
  gambleStaked: number
  gamblePaid: number
  gamblesLost: number
  netOnly: number
  netOnlyPlays: number
}

export interface SlotStats {
  from: string
  to: string
  today: string
  stats: {
    compactedUntil: string | null
    days: SlotStatsDay[]
    games: SlotStatsGame[]
    sources: { gameId: number; source: number; plays: number; bet: number; paid: number; pops: number }[]
    levels: { gameId: number; level: number; extraLevel: number; plays: number; bet: number; paid: number; pops: number; popped: number }[]
  }
}

export interface SlotPlayerLine {
  playerId: number
  username: string
  displayName: string | null
  test: boolean
  plays: number
  bet: number
  paid: number
  best: number
  pops: number
  popped: number
  lastAt: string
  games: number[]
  freeSpinsHeld: number
  gamblesPlaying: number
  sessionsOpen: number
}

export interface SlotPlayers {
  from: string
  to: string
  page: { total: number; lines: SlotPlayerLine[] }
}

export interface SlotPlayerDetail {
  player: SlotWho
  games: { gameId: number; plays: number; bet: number; paid: number; best: number; pops: number; popped: number; free: number; bonus: number; lastAt: string }[]
  freeSpins: { gameId: number; stake: number; remaining: number }[]
  gambles: { id: number; gameId: number; spinId: number; base: number; credit: number; step: number; lastStepAt: string }[]
  sessions: { id: number; gameId: number; betLevel: number; bet: number; won: number; version: number; nextCommand: number | null; steppedAt: string }[]
}

export function getSlotStats(from: string, to: string, games?: number[]): Promise<Result<SlotStats>> {
  const q = new URLSearchParams({ from, to })
  if (games && games.length > 0) q.set('games', games.join(','))
  return slotRead<SlotStats>(`/api/admin/slot/stats?${q.toString()}`)
}

export function getSlotPlayers(from: string, to: string, search: string, offset: number, limit: number): Promise<Result<SlotPlayers>> {
  const q = new URLSearchParams({ from, to, offset: String(offset), limit: String(limit) })
  if (search) q.set('q', search)
  return slotRead<SlotPlayers>(`/api/admin/slot/players?${q.toString()}`)
}

export function getSlotPlayer(id: number, from: string, to: string): Promise<Result<SlotPlayerDetail>> {
  return slotRead<SlotPlayerDetail>(`/api/admin/slot/players/${id}?from=${from}&to=${to}`)
}

export interface SlotPoolLine {
  family: 'spin' | 'cc30'
  gameId: number
  level: number
  tier: number | null
  seed: number
  contributionBp: number
  balance: number | null
  amount: number
  lastPopAt: string | null
  lastPopAmount: number | null
}

export interface SlotPopLine {
  family: 'spin' | 'cc30'
  id: number
  gameId: number
  level: number
  tier: number | null
  amount: number
  boost: number
  playerId: number
  username: string
  displayName: string | null
  bot: boolean
  test: boolean
  source: number
  at: string
}

export interface SlotJackpots {
  from: string
  to: string
  jackpots: {
    pools: SlotPoolLine[]
    pops: SlotPopLine[]
    feeds: { gameId: number; contribution: number; topUp: number; pops: number; popped: number }[]
    virtual: Record<string, boolean>
  }
}

export interface SlotOperations {
  now: string
  operations: {
    sessions: {
      open: number
      waiting: number
      lines: { id: number; gameId: number; playerId: number; username: string; displayName: string | null; test: boolean; betLevel: number; bet: number; won: number; version: number; nextCommand: number | null; source: number; openedAt: string; steppedAt: string }[]
    }
    gambles: { id: number; gameId: number; playerId: number; username: string; spinId: number; base: number; credit: number; step: number; createdAt: string; lastStepAt: string }[]
    freeSpins: {
      byGame: { gameId: number; players: number; remaining: number }[]
      holders: { playerId: number; username: string; gameId: number; stake: number; remaining: number; changedAt: string }[]
    }
    orders: { family: 'spin' | 'cc30'; id: number; gameId: number; username: string; what: 'pop' | 'symbols' | 'kind'; kind: number | null; tier: number | null; createdBy: string; createdAt: string; old: boolean }[]
    switches: { gameId: number; open: boolean; changedAt: string | null; changedBy: string | null; note: string | null }[]
  }
  switchLog: { at: string; action: string; target: string; actor: string | null }[]
  reconcile: { ranAt: string; clean: boolean; failed: string | null; violations: { check: string; subject: number | null; detail: string }[]; notices: { subject: number | null; detail: string }[] }[]
}

export function getSlotJackpots(from: string, to: string): Promise<Result<SlotJackpots>> {
  return slotRead<SlotJackpots>(`/api/admin/slot/jackpots?from=${from}&to=${to}`)
}

export function getSlotOperations(): Promise<Result<SlotOperations>> {
  return slotRead<SlotOperations>('/api/admin/slot/operations')
}

// ---- Hệ thống › Bảo trì (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, step 15) ----

/** One night's host report (report.host_check, V512), as deploy/scripts/maintenance.sh measured it. A group not measured is null (and named
 * in unmeasured), never 0. diskPercent: how full the disk is, the build cache BuildKit can give back not counted (MaintenanceVerdict). */
export interface HostCheckLine {
  id: number
  checkedAt: string
  dryRun: boolean
  diskBytes: number | null
  diskUsedBytes: number | null
  diskFreeBytes: number | null
  imagesBytes: number | null
  containersBytes: number | null
  volumesBytes: number | null
  buildCacheBytes: number | null
  buildCacheReclaimableBytes: number | null
  dbBytes: number
  removed: string[]
  unmeasured: string[]
  revision: string | null
  diskPercent: number | null
}

/** What the maintenance warns of: level, kind (disk, disk_raw, unmeasured, no_report, stale_report, compaction_stuck, compaction_died,
 * compaction_stale, compaction_not_clean, compaction_refused, compaction_failed, compaction_partly, reconcile_dirty, reconcile_failed,
 * reconcile_stale, retention_failed, retention_stale, db_growth), what it is of (subject: a group not measured — disk, docker, containers —,
 * a table, a failure, what a compaction attempt said; for compaction_stale what it is told from, 'attempts' or — before the first —
 * 'runs'), the number it is told from (percent, amount: hours, a count, bytes a day; for compaction_died minutes, for compaction_partly
 * how many attempts in a row, 1 or 2), and the server's own English words. */
export interface MaintenanceAlert {
  level: 'warning' | 'urgent'
  kind: string
  subject: string | null
  percent: number | null
  amount: number | null
  words: string
}

/** The thresholds the server judges by (MaintenanceVerdict.Thresholds): the page draws and words these, never numbers of its own. */
export interface MaintenanceThresholds {
  diskWarningPercent: number
  diskUrgentPercent: number
  diskRawUrgentPercent: number
  reportStaleHours: number
  compactionStuckHours: number
  compactionStaleHours: number
  reconcileStaleMinutes: number
  retentionStaleHours: number
  dbGrowthWarningBytesPerDay: number
  growthLeastHours: number
  compactionDeadAfterMinutes: number
  /** V560 (§20): an order of the page "Tác vụ nền" waiting longer than this — no worker takes the orders. */
  orderWaitingMinutes: number
  /** An order found lost (its worker went away mid-run) is told this long. */
  orderLostHours: number
}

/** One attempt of the ledger's compaction (report.compaction_attempt, V514; docs/THIET-KE-VONG-DOI-DU-LIEU.md §14): every attempt ends
 * with one, run or not. refusal: why it was refused (verdict 'refused' only); why: what it said (a failure's kind, never its message);
 * runId: its run in ledger.compaction_run, null when it compacted nothing. */
export interface CompactionAttemptLine {
  id: number
  endedAt: string
  tookMs: number
  askedBy: string
  dryRun: boolean
  verdict: 'done' | 'done_not_clean' | 'refused' | 'done_partly' | 'planned' | 'failed'
  refusal: 'lock_held' | 'books_not_clean' | null
  why: string | null
  runId: number | null
}

/** host: the newest night that was not a dry run (what is judged); hosts: the newest reports of any kind; compaction: the newest run;
 * attempts: the compaction's newest attempts of any kind (a dry run, or one refused for the lock, is shown, not judged); lastJudged: the
 * newest attempt the page judges, however far back; compactionLockHeld: whether a session holds the compaction's lock, read before the
 * rest; retention: the newest real pass of each table (a dry run is never judged); retentionFamilies: every table the retention keeps. */
export interface MaintenanceView {
  now: string
  host: HostCheckLine | null
  hosts: HostCheckLine[]
  dbBytes: number
  dbGrowthPerDay: number | null
  compaction: {
    id: number
    startedAt: string
    startedBy: string
    cutoff: string
    finishedAt: string | null
    compactedUntil: string | null
    /** V557: when the run ended without finishing — 'partly' (failedKinds stopped) or 'abandoned' (left open by an attempt that died). */
    endedAt: string | null
    endedAs: 'partly' | 'abandoned' | null
    failedKinds: string[]
  } | null
  attempts: CompactionAttemptLine[]
  lastJudged: CompactionAttemptLine | null
  compactionLockHeld: boolean
  reconcile: { id: number; ranAt: string; clean: boolean; violations: number; notices: number; failed: string | null } | null
  retention: { family: string; dryRun: boolean; rows: number; startedAt: string; finishedAt: string; ranBy: string; failed: string | null }[]
  retentionFamilies: string[]
  thresholds: MaintenanceThresholds
  alerts: MaintenanceAlert[]
}

export async function getMaintenance(): Promise<Result<MaintenanceView>> {
  const res = await fetch('/api/admin/maintenance', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as MaintenanceView } : { ok: false, error: await errorCode(res), status: res.status }
}

// ---- Hệ thống › Tác vụ nền (docs/THIET-KE-VONG-DOI-DU-LIEU.md §20, V560): the ledger's compaction and the data retention — the two
// nightly tasks that delete data — tried, run now and paused from the panel, each click an order the worker carries out. ----

export type BackgroundTaskName = 'compaction' | 'retention'
export type BackgroundActionName = 'dry-run' | 'run' | 'pause' | 'resume'
export type BackgroundOrderStatus = 'waiting' | 'running' | 'done' | 'failed' | 'expired' | 'lost' | 'merged' | 'unchanged'

/** What a run came to, as the worker wrote it (BackgroundOutcomes): the task's own summary, cut down. A compaction says its verdict as
 *  the page Bảo trì words an attempt, its counts (planned, for a dry run) and the kinds of round with rounds or a failure; a retention
 *  says each table's rows (would-be rows, for a dry run). listDropped: the list was too long to keep. */
export interface BackgroundOutcome {
  verdict: string
  refusal?: 'lock_held' | 'books_not_clean' | null
  why?: string | null
  days?: number
  rounds?: number
  tables?: number
  transactions?: number
  cutoff?: string | null
  run?: number | null
  compactedUntil?: string | null
  violationsBefore?: number | null
  violationsAfter?: number | null
  kinds?: { game: string; rounds: number; failed: string | null }[] | null
  rows?: number
  families?: { family: string; rows: number; batches: number; failed: string | null }[] | null
  seconds?: number
  listDropped?: boolean
}

/** An order: merged into another waiting (mergedInto), claimed and ended by a worker; error: the kind of what a failed run threw. */
export interface BackgroundOrderLine {
  id: number
  task: BackgroundTaskName
  action: BackgroundActionName
  status: BackgroundOrderStatus
  note: string | null
  orderedBy: string
  orderedAt: string
  mergedInto: number | null
  claimedAt: string | null
  finishedAt: string | null
  outcome: BackgroundOutcome | null
  error: string | null
}

/** A task: its schedule as the worker last said it (scheduleOn null: no worker said it yet; scheduleAt 'HH:mm' business time), the pause,
 *  and whether a run holds its lock now (the schedule's, an order's or a command's). */
export interface BackgroundTaskLine {
  task: BackgroundTaskName
  scheduleOn: boolean | null
  scheduleAt: string | null
  nextRunAt: string | null
  saidAt: string | null
  pausedAt: string | null
  pausedBy: string | null
  pauseNote: string | null
  lockHeld: boolean
}

export interface BackgroundTasksView {
  now: string
  tasks: BackgroundTaskLine[]
  /** The compaction's newest attempts of any kind (the schedule's, the orders', the commands'). */
  attempts: CompactionAttemptLine[]
  /** The retention's newest pass of each table, a dry run too. */
  passes: { family: string; dryRun: boolean; rows: number; startedAt: string; finishedAt: string; ranBy: string; failed: string | null }[]
  /** The orders of the last keptDays, newest first. */
  orders: BackgroundOrderLine[]
  limits: { waitLimitMinutes: number; lostAfterMinutes: number; keptDays: number }
}

export async function getBackgroundTasks(): Promise<Result<BackgroundTasksView>> {
  const res = await fetch('/api/admin/background-tasks', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as BackgroundTasksView } : { ok: false, error: await errorCode(res), status: res.status }
}

/** An order of a task. The same requestId is the same order: sent again, the first answer (replayed). A run now and a pause ask a code
 *  (B6), then go again with the same requestId. Errors: bad_request, bad_note (400); task_not_found, action_not_found (404);
 *  request_conflict (409); step_up_required (403, the code not given); forbidden (403, not a superadmin). */
export async function orderBackground(
  task: BackgroundTaskName, action: BackgroundActionName, requestId: string, note: string | null,
): Promise<Result<{ order: BackgroundOrderLine; replayed: boolean }>> {
  const res = await guarded(`/api/admin/background-tasks/${task}/${action}`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ requestId, note }),
  })
  return res.ok
    ? { ok: true, value: (await res.json()) as { order: BackgroundOrderLine; replayed: boolean } }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// ---- Hệ thống › Nhật ký kiểm toán (B8, docs/THIET-KE-VONG-DOI-DU-LIEU.md §21): every act audit.event holds, filtered. A superadmin's
// page: the acts carry the admins' addresses and the names typed at failed logins. ----

/** One act: who (actor null: no admin known — a failed login under an unknown name, a bootstrap), what, on what, the detail, from where. */
export interface AuditLine {
  id: number
  at: string
  actorId: number | null
  actor: string | null
  action: string
  target: string | null
  detail: unknown
  ip: string | null
}

export interface AuditFacet {
  name: string
  count: number
}

/** The values the filters can take, with the first page only: every action, every kind of target, every admin. */
export interface AuditFacets {
  actions: AuditFacet[]
  targetKinds: AuditFacet[]
  admins: { id: number; username: string; count: number }[]
  noActor: number
  total: number
}

/** A page, newest first. next: the id to ask the next page before (null: the last page). matched, facets: with the first page only. */
export interface AuditView {
  rows: AuditLine[]
  next: number | null
  matched: number | null
  facets: AuditFacets | null
}

/** The filters, all optional. actor: an admin's id or 'none'; action: a code, or a family ending with a dot ('login.'); target: one
 *  target exactly; kind: the part of a target before its colon; from, to: business days (yyyy-MM-dd), both counted. */
export interface AuditFilters {
  actor?: string
  action?: string
  target?: string
  kind?: string
  from?: string
  to?: string
}

/** A page of acts. Errors: bad_actor, bad_action, bad_target, bad_kind, bad_range, bad_page, bad_request (400); forbidden (403). */
export async function getAudit(filters: AuditFilters, before: number | null): Promise<Result<AuditView>> {
  const query = new URLSearchParams()
  for (const [key, value] of Object.entries(filters)) {
    if (value !== undefined && value !== '') query.set(key, value)
  }
  if (before !== null) query.set('before', String(before))
  const res = await fetch(`/api/admin/audit?${query.toString()}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as AuditView } : { ok: false, error: await errorCode(res), status: res.status }
}

// ---- The machine (Hệ thống › Máy chủ; docs/THIET-KE-VONG-DOI-DU-LIEU.md §15) ----

/** A container as the sampler saw it: docker's state; CPU in thousandths of a core and memory as docker counts it, null when not measured
 * (stopped, or new since the sampler's previous run). */
export interface HostSampleContainer {
  name: string
  state: 'created' | 'restarting' | 'running' | 'removing' | 'paused' | 'exited' | 'dead'
  cpuMilli: number | null
  memoryBytes: number | null
}

/** The processes of one name in one container (null: the host's own): how many, their CPU (thousandths of a core) and the memory they alone
 * hold. */
export interface HostSampleProcess {
  name: string
  container: string | null
  count: number
  cpuMilli: number
  memoryBytes: number
}

/** One sample of the machine (report.host_sample, V515): CPU in thousandths of a core over windowMs; loads in hundredths; a group not
 * measured is null, never 0. */
export interface HostSample {
  takenAt: string
  windowMs: number
  cores: number
  cpuMilli: number
  memoryBytes: number
  memoryAvailableBytes: number
  swapBytes: number
  swapFreeBytes: number
  load1Hundredths: number
  load5Hundredths: number
  load15Hundredths: number
  uptimeSeconds: number
  processes: number
  zombies: number
  network: { interface: string; rxBytesPerSecond: number; txBytesPerSecond: number } | null
  diskIo: { readBytesPerSecond: number; writeBytesPerSecond: number } | null
  containers: HostSampleContainer[] | null
  top: HostSampleProcess[]
}

/** One point of the charts: the average of the samples of its bucket (cpuMostMilli the most), at its start. */
export interface ServerPoint {
  at: string
  cpuMilli: number
  cpuMostMilli: number
  memoryUsedBytes: number
  swapUsedBytes: number
  load1Hundredths: number
  netRxBytesPerSecond: number | null
  netTxBytesPerSecond: number | null
  diskReadBytesPerSecond: number | null
  diskWriteBytesPerSecond: number | null
}

/** The thresholds the server judges by (ServerVerdict.Thresholds): the page draws and words these, never numbers of its own. */
export interface ServerThresholds {
  staleMinutes: number
  cpuWarningPercent: number
  cpuUrgentPercent: number
  cpuWindowMinutes: number
  memoryWarningPercent: number
  memoryUrgentPercent: number
  swapWarningPercent: number
  loadWarningPerCore: number
  zombiesWarning: number
}

export type ServerRange = 'hour' | 'day' | 'week'

/** latest: the newest sample whole; unmeasured: what it could not measure (network, disk_io, containers); recentCpuMilli: the average CPU
 * of the last ten minutes, over recentSamples samples; series: the range's points; alerts: what ServerVerdict warns of (no_sample,
 * sample_stale, cpu_high, memory_low, swap_high, load_high, zombies, container_restarting — subject its name —, containers_unmeasured,
 * unmeasured — subject network, disk_io or cgroup —, clock_ahead — amount the minutes; such samples are left out of the page). */
export interface ServerView {
  now: string
  range: ServerRange
  latest: HostSample | null
  unmeasured: string[]
  recentCpuMilli: number | null
  recentSamples: number
  series: ServerPoint[]
  thresholds: ServerThresholds
  alerts: MaintenanceAlert[]
}

export async function getServer(range: ServerRange): Promise<Result<ServerView>> {
  const res = await fetch(`/api/admin/server?range=${range}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as ServerView } : { ok: false, error: await errorCode(res), status: res.status }
}

// ---- The players' Telegram bot (Hệ thống › Bot Telegram; docs/THIET-KE-XAC-MINH-SDT.md §9) ----

/**
 * The bot as the page shows it — never its token. status: 'off' | 'no-token' | 'checking' (a new token the worker has not checked yet:
 * no name shown) | 'key' (the hosts' key does not open the token: set it again) | 'unauthorized' | 'not-a-bot' | 'ok'. username and botId
 * belong to the current version only.
 */
export interface TelegramBotView {
  status: string
  enabled: boolean
  hasToken: boolean
  version: number
  username: string | null
  botId: number | null
  changedAt: string | null
  checkedAt: string | null
  lastPollAt: string | null
  pollError: string | null
  hostHasKey: boolean
}

export async function getTelegramBot(): Promise<Result<TelegramBotView>> {
  const res = await fetch('/api/admin/telegram-bot', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as TelegramBotView } : { ok: false, error: await errorCode(res), status: res.status }
}

/** What the bot and the players did in today's business day (V491 identity.admin_phone_stats). */
export interface TelegramBotToday {
  day: string
  linkCodes: number
  linkCodesUsed: number
  unlinkCodes: number
  unlinkCodesUsed: number
  codesDead: number
  codesUndelivered: number
  links: number
  playerUnlinks: number
  adminUnlinks: number
}

export async function getTelegramBotToday(): Promise<Result<TelegramBotToday>> {
  const res = await fetch('/api/admin/telegram-bot/today', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as TelegramBotToday } : { ok: false, error: await errorCode(res), status: res.status }
}

/** A new token from @BotFather: sealed by the admin host, never shown again; it asks a code (B6). Errors: not_a_token (400), no_key (409). */
export async function setTelegramBotToken(token: string): Promise<Result<null>> {
  const res = await guarded('/api/admin/telegram-bot/token', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ token }),
  })
  return res.ok ? { ok: true, value: null } : { ok: false, error: await errorCode(res), status: res.status }
}

/** The bot's switch. Error: no_token (409) — on without a token. */
export async function setTelegramBotEnabled(enabled: boolean): Promise<Result<null>> {
  const res = await fetch('/api/admin/telegram-bot/enabled', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify({ enabled }),
  })
  return res.ok ? { ok: true, value: null } : { ok: false, error: await errorCode(res), status: res.status }
}

// ---- The operations alerts (Hệ thống › Cảnh báo vận hành; docs/THIET-KE-VONG-DOI-DU-LIEU.md §17, V556) ----

/**
 * The operations bot as the page shows it — never its token, the chat's id, a binding's code or the ping URL, only whether there are
 * ones. status: 'no-token' | 'checking' | 'key' | 'unauthorized' | 'not-a-bot' | 'player-bot' | 'no-chat' | 'off' | 'ok'. Times are the
 * database's (now is its clock).
 */
export interface OpsBotView {
  now: string
  status: string
  enabled: boolean
  hasToken: boolean
  version: number
  username: string | null
  changedAt: string | null
  checkedAt: string | null
  bindExpiresAt: string | null
  chatBound: boolean
  chatBoundAt: string | null
  hasPing: boolean
  pingChangedAt: string | null
  lastPingAt: string | null
  pingError: string | null
  quietFrom: number
  quietUntil: number
  testAskedAt: string | null
  testDoneAt: string | null
  testError: string | null
  lastSentAt: string | null
  sendError: string | null
  sendFailingSince: string | null
  hostHasKey: boolean
}

/** An alert open now, as the worker last judged it; told at what level and when (null: not yet). */
export interface OpsAlertLine {
  source: 'maintenance' | 'server'
  kind: string
  subject: string | null
  level: 'urgent' | 'warning'
  words: string
  firstSeenAt: string
  lastSeenAt: string
  absent: number
  toldLevel: 'urgent' | 'warning' | null
  toldAt: string | null
}

/** A message the bot delivered, newest first. */
export interface OpsMessageLine {
  id: number
  sentAt: string
  purpose: 'alerts' | 'test' | 'bound'
  loud: boolean
  alerts: number
  body: string
}

/** The policy the page explains, from the code that applies it. */
export interface OpsAlertRules {
  warningSightings: number
  resolveAfter: number
  mostMessagesPerHour: number
  urgentRemindHours: number
  warningRemindHours: number
  roundSeconds: number
}

export interface OpsAlertsView {
  bot: OpsBotView
  alerts: OpsAlertLine[]
  messages: OpsMessageLine[]
  rules: OpsAlertRules
}

/** A binding started: the link to open on the phone that will get the alerts, live until expiresAt. */
export interface OpsBindStarted {
  link: string
  expiresAt: string
}

export async function getOpsAlerts(): Promise<Result<OpsAlertsView>> {
  const res = await fetch('/api/admin/ops-alerts', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as OpsAlertsView } : { ok: false, error: await errorCode(res), status: res.status }
}

// Every write of the page but the test message asks a code (B6); the test goes through guarded too and is never asked.
async function postOpsAlerts(path: string, body: unknown): Promise<Response> {
  return guarded('/api/admin/ops-alerts' + path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify(body ?? {}),
  })
}

async function opsAlertsDone(res: Response): Promise<Result<null>> {
  return res.ok ? { ok: true, value: null } : { ok: false, error: await errorCode(res), status: res.status }
}

/** A new token for the operations bot: sealed by the admin host, never shown again; turns the switch off and forgets the chat.
 *  Errors: not_a_token (400); player_bot, no_key (409). */
export async function setOpsBotToken(token: string): Promise<Result<null>> {
  return opsAlertsDone(await postOpsAlerts('/token', { token }))
}

/** The switch. Error: no_token, no_chat (409) — on without a token or a chat. */
export async function setOpsBotEnabled(enabled: boolean): Promise<Result<null>> {
  return opsAlertsDone(await postOpsAlerts('/enabled', { enabled }))
}

/** A binding's link, live 15 minutes. Errors: no_token, not_checked (409). */
export async function startOpsBotBind(): Promise<Result<OpsBindStarted>> {
  const res = await postOpsAlerts('/bind', {})
  return res.ok ? { ok: true, value: (await res.json()) as OpsBindStarted } : { ok: false, error: await errorCode(res), status: res.status }
}

/** Forget the bound chat (the switch goes off with it). */
export async function unbindOpsBot(): Promise<Result<null>> {
  return opsAlertsDone(await postOpsAlerts('/unbind', {}))
}

/** The healthchecks.io ping URL ('' forgets it): sealed, never shown again. Errors: not_a_ping_url (400), no_key (409). */
export async function setOpsPing(url: string): Promise<Result<null>> {
  return opsAlertsDone(await postOpsAlerts('/ping', { url }))
}

/** The quiet hours (Vietnam time, from = until: none). Error: bad_hours (400). */
export async function setOpsQuietHours(from: number, until: number): Promise<Result<null>> {
  return opsAlertsDone(await postOpsAlerts('/quiet', { from, until }))
}

/** Ask the worker for a test message. Errors: no_token, no_chat (409). */
export async function askOpsTest(): Promise<Result<null>> {
  return opsAlertsDone(await postOpsAlerts('/test', {}))
}

// ---------------------------------------------------------------------------------------------------
// Giftcodes (docs/THIET-KE-GIFTCODE.md §8): campaigns, their codes and their uses. A refusal names what it lists in `reason`.
// ---------------------------------------------------------------------------------------------------

export type GiftcodeKind = 1 | 2 | 3
export type GiftcodeStatus = 1 | 2 | 3

export interface GiftcodeCampaign {
  id: number
  name: string
  note: string | null
  kind: GiftcodeKind
  status: GiftcodeStatus
  amountLeast: number
  amountMost: number
  startsAt: string
  endsAt: string
  dailyFrom: number | null
  dailyTo: number | null
  mostUses: number | null
  budget: number | null
  perPlayer: number
  dailyMost: number | null
  newWithinDays: number | null
  needsPhone: boolean
  leastDeposit: number | null
  labels: number[] | null
  mail: boolean
  used: number
  paid: number
  createdBy: string
  createdAt: string
  changedBy: string | null
  changedAt: string | null
  codes: number
  revoked: number
  usedToday: number
  paidToday: number
}

export interface GiftcodeCode {
  id: number
  code: string
  playerId: number | null
  username: string | null
  mostUses: number
  used: number
  createdAt: string
  revokedAt: string | null
  revokedBy: string | null
  /** Who took the code last, and when (V522): the one taker of a one-use code. */
  takenBy: string | null
  takenAt: string | null
}

export interface GiftcodeUse {
  id: number
  codeId: number
  code: string
  playerId: number
  username: string
  displayName: string
  amount: number
  redeemedAt: string
}

export interface GiftcodeCodesBody {
  code: string | null
  count: number
  randomLength: number
  prefix: string | null
  uses: number
  players: string[] | null
}

export interface GiftcodeCampaignBody {
  requestId: string
  name: string
  note: string | null
  kind: GiftcodeKind
  amountLeast: number
  amountMost: number
  startsAt: string
  endsAt: string
  dailyFrom: number | null
  dailyTo: number | null
  mostUses: number | null
  budget: number | null
  perPlayer: number
  dailyMost: number | null
  newWithinDays: number | null
  needsPhone: boolean
  leastDeposit: number | null
  labels: number[] | null
  mail: boolean
  codes: GiftcodeCodesBody | null
}

export type GiftcodeResult<T> = { ok: true; value: T } | { ok: false; error: string; reason: string | null; status: number }

async function giftcodeFailure(res: Response): Promise<{ ok: false; error: string; reason: string | null; status: number }> {
  try {
    const body = (await res.json()) as { error?: unknown; reason?: unknown }
    return { ok: false, error: typeof body.error === 'string' ? body.error : 'error', reason: typeof body.reason === 'string' ? body.reason : null, status: res.status }
  } catch {
    return { ok: false, error: 'error', reason: null, status: res.status }
  }
}

async function giftcodeGet<T>(path: string): Promise<GiftcodeResult<T>> {
  const res = await fetch(path, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as T } : giftcodeFailure(res)
}

async function giftcodePost<T>(path: string, body: unknown): Promise<GiftcodeResult<T>> {
  const res = await fetch(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify(body),
  })
  return res.ok ? { ok: true, value: (await res.json()) as T } : giftcodeFailure(res)
}

export type GiftcodeDone = { campaignId: number | null; codes: number }

export const listGiftcodeCampaigns = (before?: number): Promise<GiftcodeResult<GiftcodeCampaign[]>> =>
  giftcodeGet(`/api/admin/giftcodes?limit=100${before != null ? `&before=${before}` : ''}`)

export const getGiftcodeCampaign = (id: number): Promise<GiftcodeResult<GiftcodeCampaign>> => giftcodeGet(`/api/admin/giftcodes/${id}`)

export function listGiftcodeCodes(id: number, search: string, before?: number, limit = 100): Promise<GiftcodeResult<GiftcodeCode[]>> {
  const params = new URLSearchParams({ limit: String(limit) })
  if (search.trim()) params.set('search', search.trim())
  if (before != null) params.set('before', String(before))
  return giftcodeGet(`/api/admin/giftcodes/${id}/codes?${params.toString()}`)
}

export const listGiftcodeUses = (id: number, before?: number): Promise<GiftcodeResult<GiftcodeUse[]>> =>
  giftcodeGet(`/api/admin/giftcodes/${id}/uses?limit=100${before != null ? `&before=${before}` : ''}`)

export const giftcodeCsvPath = (id: number): string => `/api/admin/giftcodes/${id}/codes.csv`

export const createGiftcodeCampaign = (body: GiftcodeCampaignBody): Promise<GiftcodeResult<GiftcodeDone>> => giftcodePost('/api/admin/giftcodes', body)

export const changeGiftcodeCampaign = (id: number, body: GiftcodeCampaignBody): Promise<GiftcodeResult<GiftcodeDone>> =>
  giftcodePost(`/api/admin/giftcodes/${id}/settings`, body)

export const addGiftcodes = (id: number, requestId: string, codes: GiftcodeCodesBody): Promise<GiftcodeResult<GiftcodeDone>> =>
  giftcodePost(`/api/admin/giftcodes/${id}/codes`, { requestId, codes })

export const setGiftcodeStatus = (id: number, status: GiftcodeStatus): Promise<GiftcodeResult<GiftcodeDone>> =>
  giftcodePost(`/api/admin/giftcodes/${id}/status`, { status })

export const revokeGiftcode = (codeId: number): Promise<GiftcodeResult<GiftcodeDone>> => giftcodePost(`/api/admin/giftcode-codes/${codeId}/revoke`, {})

// ---- Hệ thống › Lịch bảo trì (B10, docs/THIET-KE-VONG-DOI-DU-LIEU.md §23, V561): windows that close one game or the whole site from a
// time to a time, carried out by the worker, and the pass list of the persons let in while the whole site is closed. Every write asks a
// code (B6). ----

export type MaintenanceWindowState = 'scheduled' | 'running' | 'ending' | 'ended' | 'missed' | 'cancelled'

/** A window: gameId null is the whole site (target says it in words). beganAt/endedAt: the worker's progress; closedSwitch: whether its
 *  close changed the game's switch (it reopens the game only then). */
export interface MaintenanceWindowLine {
  id: number
  gameId: number | null
  target: string
  startsAt: string
  endsAt: string
  note: string | null
  createdBy: string
  createdAt: string
  cancelledAt: string | null
  cancelledBy: string | null
  beganAt: string | null
  closedSwitch: boolean | null
  endedAt: string | null
  state: MaintenanceWindowState
}

export interface MaintenancePassLine {
  playerId: number
  username: string
  displayName: string
  testAccount: boolean
  addedBy: string
  addedAt: string
  note: string | null
}

export interface MaintenancePersonLine {
  playerId: number
  username: string
  displayName: string
  testAccount: boolean
}

export interface MaintenanceScheduleView {
  now: string
  windows: MaintenanceWindowLine[]
  passes: MaintenancePassLine[]
  /** The persons not on the list (the first ones), and how many in all: a window of the site keeps them out. */
  others: MaintenancePersonLine[]
  othersCount: number
  games: { gameId: number; name: string; open: boolean }[]
  limits: { mostDays: number; noticeLeadHours: number; periodSeconds: number; mostNote: number }
}

export async function getMaintenanceSchedule(): Promise<Result<MaintenanceScheduleView>> {
  const res = await fetch('/api/admin/maintenance-schedule', { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as MaintenanceScheduleView } : { ok: false, error: await errorCode(res), status: res.status }
}

async function postMaintenance<T>(path: string, body: unknown): Promise<Result<T> & { overlapping?: number | null }> {
  const res = await guarded('/api/admin/maintenance-schedule' + path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify(body),
  })
  if (res.ok) return { ok: true, value: (await res.json()) as T }
  try {
    const failed = (await res.json()) as { error?: unknown; overlapping?: unknown }
    return {
      ok: false,
      error: typeof failed.error === 'string' ? failed.error : 'error',
      status: res.status,
      overlapping: typeof failed.overlapping === 'number' ? failed.overlapping : null,
    }
  } catch {
    return { ok: false, error: 'error', status: res.status }
  }
}

/** A window (gameId null: the whole site); times as ISO instants. The same requestId is the same window: sent again, the first answer.
 *  Errors: bad_request, bad_note, starts_past, bad_period, no_game (400); request_conflict, overlaps {overlapping} (409);
 *  step_up_required (403, the code not given); forbidden (403, not a superadmin). */
export const createMaintenanceWindow = (body: {
  requestId: string
  gameId: number | null
  startsAt: string
  endsAt: string
  note: string | null
}) => postMaintenance<{ window: MaintenanceWindowLine; replayed: boolean }>('/windows', body)

/** A cancel: outcome cancelled | already_cancelled | already_over. Errors: window_not_found (404), step_up_required, forbidden (403). */
export const cancelMaintenanceWindow = (id: number) =>
  postMaintenance<{ window: MaintenanceWindowLine; outcome: 'cancelled' | 'already_cancelled' | 'already_over' }>(`/windows/${id}/cancel`, {})

/** A person let in while the whole site is closed, by user name: outcome added | unchanged. Errors: bad_request (400), player_not_found (404). */
export const addMaintenancePass = (username: string, note: string | null) =>
  postMaintenance<{ playerId: number; outcome: 'added' | 'unchanged' }>('/passes', { username, note })

/** A person taken off the list: outcome removed | unchanged. */
export const removeMaintenancePass = (playerId: number) =>
  postMaintenance<{ playerId: number; outcome: 'removed' | 'unchanged' }>(`/passes/${playerId}/remove`, {})

// ---------------------------------------------------------------------------------------------------------------------
// Đào Vàng 607 (the gen-B portals' vgmn_230; docs/cong/go88/HOP-DONG-DAO-VANG.md §11)
// ---------------------------------------------------------------------------------------------------------------------

// The day's board (game.daovang_admin_board, V882; DaoVangAdmin adds each session's factor by the game's own paytable). Đào Vàng has
// no round: a session is one player's alone, from the first rock to the bomb or the NHẬN. status 1 open · 2 the money was taken
// (by the player, by the clock, or because the board was cleared) · 3 a bomb. source 1 nobody set it · 2 an admin's order ·
// 3 the auto-lose dial.
export interface DaoVangSessionRow {
  id: number
  playerId: number
  name: string
  username: string
  stake: number
  mines: number
  gold: number
  status: number
  paid: number
  factor: number
  auto: boolean
  autoTaken: boolean
  source: number
  rigGold: number | null
  rigId: number | null
  startedAt: string
  endedAt: string
}

export interface DaoVangOpenRow {
  id: number
  playerId: number
  name: string
  username: string
  stake: number
  mines: number
  gold: number
  held: number
  factor: number
  auto: boolean
  source: number
  rigGold: number | null
  opened: number[]
  startedAt: string
  deadlineAt: string
}

export interface DaoVangOrderRow {
  id: number
  playerId: number
  name: string
  username: string
  mines: number | null
  stake: number | null
  gold: number | null
  status: number
  createdBy: string
  createdAt: string
  note: string | null
  appliedSessionId: number | null
  appliedAt: string | null
}

export interface DaoVangBoard {
  now: string
  day: string
  switchOpen: boolean
  autoLosePercent: number
  totals: {
    sessions: number
    players: number
    staked: number
    paid: number
    houseNet: number
    blown: number
    taken: number
    auto: number
    autoTaken: number
    ordered: number
    autoLost: number
    riggedNet: number
  }
  mines: Array<{ mines: number; sessions: number; staked: number; paid: number; blown: number }>
  open: DaoVangOpenRow[]
  sessions: DaoVangSessionRow[]
  orders: DaoVangOrderRow[]
  players: Array<{
    id: number
    name: string
    username: string
    balance: number
    sessions: number
    staked: number
    paid: number
    waiting: boolean
  }>
}

// One session whole (game.daovang_admin_session, V882): the rocks broken in the order they were broken, the board's bombs, and the
// ladder of factors the paytable gives that board — what the page walks the dig with.
export interface DaoVangSessionDetail {
  id: number
  playerId: number
  name: string
  username: string
  kind: number
  stake: number
  mines: number
  opened: number[]
  bombs: number[]
  gold: number
  status: number
  paid: number
  factor: number
  auto: boolean
  autoTaken: boolean
  source: number
  rigGold: number | null
  businessDay: string
  startedAt: string
  lastBreakAt: string
  deadlineAt: string
  endedAt: string | null
  balance: number
  ladder: Array<{ gold: number; factor: number; paid: number }>
  order: {
    id: number
    mines: number | null
    stake: number | null
    gold: number | null
    createdBy: string
    createdAt: string
    note: string | null
    appliedAt: string | null
  } | null
}

export async function getDaoVangBoard(id: number, day: string | null = null): Promise<Result<DaoVangBoard>> {
  const query = day === null ? '' : `?day=${day}`
  const res = await fetch(`/api/admin/games/${id}/daovang-board${query}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as DaoVangBoard } : { ok: false, error: await errorCode(res), status: res.status }
}

export async function getDaoVangSession(id: number, sessionId: number): Promise<Result<DaoVangSessionDetail>> {
  const res = await fetch(`/api/admin/games/${id}/daovang-session/${sessionId}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as DaoVangSessionDetail } : { ok: false, error: await errorCode(res), status: res.status }
}

/** The order waiting for that player's next session, replacing the one that waits. mines/stake null: whatever they pick.
 *  gold null: the whole board (no bomb at all); 0: the very first rock blows up. 409 'disabled' while public sign-up is open. */
export async function setDaoVangOrder(
  id: number,
  body: { playerId: number; mines: number | null; stake: number | null; gold: number | null; note: string | null },
): Promise<Result<number>> {
  const res = await fetch(`/api/admin/games/${id}/daovang-order`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: JSON.stringify(body),
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { id: number }).id }
    : { ok: false, error: await errorCode(res), status: res.status }
}

/** Cancels the order waiting for a player: a brake, never refused. */
export async function clearDaoVangOrder(id: number, playerId: number): Promise<Result<boolean>> {
  const res = await fetch(`/api/admin/games/${id}/daovang-order?playerId=${playerId}`, {
    method: 'DELETE',
    headers: { Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
  })
  return res.ok
    ? { ok: true, value: ((await res.json()) as { cleared: boolean }).cleared }
    : { ok: false, error: await errorCode(res), status: res.status }
}

// ---- Plinko 608 (the Hitclub and Go88 vgs_270, docs/cong/go88/HOP-DONG-PLINKO.md §14): its page's board and its two levers. ----

export interface PlinkoPoolLine {
  stake: number
  /** What the pool holds now; never below its seed. */
  amount: number
  seed: number
  contributionBp: number
  pops: number
  lastPopWon: number
  lastPopAt: string | null
  lastPopName: string | null
}

/** day: a business day "yyyy-MM-dd", null for the whole span. houseNet: what the house account kept, the pools' money apart. */
export interface PlinkoFigures {
  day: string | null
  spins: number
  minis: number
  players: number
  totalBet: number
  paid: number
  jackpotWon: number
  houseNet: number
}

/** kind: 1 a paid drop · 2 the mini game a won "Thử Vận May" opened. outcomeFrom: 1 drawn · 2 an order · 3 auto thua. */
export interface PlinkoSpinLine {
  id: number
  kind: number
  username: string
  displayName: string
  test: boolean
  stake: number
  balls: number
  totalBet: number
  paid: number
  jackpotWon: number
  wheelBp: number | null
  outcomeFrom: number
  at: string
}

/** steps: where every ball falls, as distances from the middle bin. pop: the order makes that drop pop stake's jackpot. */
export interface PlinkoOrderLine {
  id: number
  username: string
  displayName: string
  steps: number[]
  pop: boolean
  stake: number | null
  createdBy: string
  createdAt: string
}

export interface PlinkoPlayerLine {
  username: string
  displayName: string
  test: boolean
  spins: number
  totalBet: number
  paid: number
  houseNet: number
}

/** betLevels, ballCounts, bins and multipliers come from the game's own rules: the page cannot offer an order the rules refuse. */
export interface PlinkoBoard {
  open: boolean
  autoLoseBp: number
  betLevels: number[]
  ballCounts: number[]
  /** How many middle-bin balls fill the Spin Bonus bar, one for each of ballCounts. */
  bars: number[]
  bins: number
  multipliers: number[]
  pools: PlinkoPoolLine[]
  period: PlinkoFigures
  days: PlinkoFigures[]
  spins: PlinkoSpinLine[]
  orders: PlinkoOrderLine[]
  players: PlinkoPlayerLine[]
}

// from, to: yyyy-MM-dd business days, from the oldest day the compaction leaves whole (AdminDays).
export async function getPlinkoBoard(id: number, from: string, to: string): Promise<Result<PlinkoBoard>> {
  const res = await fetch(`/api/admin/games/${id}/plinko-board?from=${from}&to=${to}`, { headers: { Accept: 'application/json' } })
  return res.ok ? { ok: true, value: (await res.json()) as PlinkoBoard } : { ok: false, error: await errorCode(res), status: res.status }
}

async function plinkoWrite(path: string, method: string, body: unknown): Promise<Result<null>> {
  const res = await fetch(path, {
    method,
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', [CSRF_HEADER]: readCsrf() },
    body: body === null ? undefined : JSON.stringify(body),
  })
  return res.ok ? { ok: true, value: null } : { ok: false, error: await errorCode(res), status: res.status }
}

/** Where every ball of that player's next drop falls, as distances from the middle bin (0..7); stake null fits any bet level.
 *  404 'no_such_player'; 400 'bad_request' for a ball count, a bin or a bet level the game has none of; 409 'disabled' while
 *  public sign-up is open. */
export function orderPlinkoDrop(id: number, username: string, steps: number[], stake: number | null): Promise<Result<null>> {
  return plinkoWrite(`/api/admin/games/${id}/plinko-order`, 'POST', { username, steps, stake })
}

/** The same order, made to pop that bet level's jackpot: every ball in the middle bin, which fills the Spin Bonus bar. */
export function popPlinkoJackpot(id: number, username: string, stake: number, balls: number): Promise<Result<null>> {
  return plinkoWrite(`/api/admin/games/${id}/plinko-pop`, 'POST', { username, stake, balls })
}

export function cancelPlinkoOrder(id: number, username: string): Promise<Result<null>> {
  return plinkoWrite(`/api/admin/games/${id}/plinko-order?username=${encodeURIComponent(username)}`, 'DELETE', null)
}

/** bp: parts of ten thousand of the drops drawn only from the losing bins. Turning it up is refused with 409 'disabled' while
 *  public sign-up is open; turning it off (0) never is. */
export function setPlinkoAutoLose(id: number, bp: number): Promise<Result<null>> {
  return plinkoWrite(`/api/admin/games/${id}/plinko-auto-lose`, 'POST', { bp })
}

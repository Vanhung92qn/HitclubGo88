// The player detail page's reads (V540; docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §2). Kept apart from api.ts: the page's own types and calls.

import type { Result } from './api'

export interface DetailLogin {
  id: number
  createdAt: string
  lastUsedAt: string
  expiresAt: string
  revokedAt: string | null
  revokeReason: number | null
  live: boolean
}

export interface DetailProfile {
  id: number
  username: string
  displayName: string
  kind: number
  label: number | null
  effectiveLabel: number
  status: number
  isTestAccount: boolean
  createdAt: string
  /** A superadmin's only: null otherwise. */
  createdIp: string | null
  avatarId: number | null
  /**
   * The player's one number, whichever way it was activated (V824). In full for a superadmin, masked ('*****45678') otherwise;
   * telegramUserId is null when the number was activated through the player's inbox instead of the bot.
   */
  phone: { phone: string; telegramUserId: number | null; linkedAt: string } | null
  /**
   * The code open right now for an activation through the inbox (V823) — this sandbox sends no SMS, the code goes to the player's
   * inbox and here. The number it was asked for is masked unless a superadmin; the code itself: a superadmin's only.
   */
  phoneGenB: { code: string | null; codePhone: string | null; codeUntil: string | null } | null
  email: { email: string; setAt: string } | null
  login: DetailLogin | null
}

export interface DetailMoney {
  /** kind: 1 main · 2 safe · 3 card table stack · 69 Poker AOF table stack. */
  accounts: { kind: number; balance: number }[]
  banca: { id: number; gameId: number; deskId: number; seat: number; buyIn: number; topUps: number; openedAt: string; escrow: number | null } | null
  trenDuoi: { id: number; gameId: number; stake: number; credit: number; startedAt: string } | null
  /** stake: what its escrow holds; held: what taking the money now pays. */
  daoVang: { id: number; gameId: number; stake: number; gold: number; held: number; startedAt: string } | null
  withdrawalsHeld: { id: number; amount: number; createdAt: string; held: number }[]
  orders: { deposited: number; withdrawn: number; added: number; taken: number }
  giftcodes: { count: number; amount: number }
}

export interface DetailSeat {
  family: 'card' | 'poker' | 'chan' | 'coup' | 'xidach' | 'blackjack' | 'banca' | 'trenduoi' | 'daovang'
  gameId: number
  tableId?: number
  deskId?: number
  room?: number
  seat?: number
  since: string
}

/** One game's (or, gameId null, one reference kind's) net on the main account since an instant. */
export interface DetailNet {
  gameId: number | null
  refKind: number | null
  entries: number
  references: number
  net: number
}

export interface DetailLifetime {
  gameId: number
  rounds: number
  voidedRounds: number
  staked: number
  won: number
  lost: number
  rake: number
  net: number
}

export interface PlayerDetail {
  full: boolean
  at: string
  profile: DetailProfile
  money: DetailMoney
  seats: DetailSeat[]
  today: { from: string; day: string; nets: DetailNet[] }
  week: { from: string; days: number; nets: DetailNet[] }
  lifetime: DetailLifetime[]
}

export interface StatementLine {
  seq: number
  at: string
  amount: number
  balanceAfter: number
  txKind: number
  refKind: number | null
  refId: number | null
  gameId: number | null
}

export interface LoginLine extends DetailLogin {
  ip: string | null
  userAgent: string | null
  deviceId: string | null
  platformId: number | null
}

export interface MailLine {
  id: number
  sender: string
  title: string
  sentAt: string
  sentBy: string
  readAt: string | null
}

export interface GiftcodeLine {
  id: number
  campaignId: number
  codeId: number
  amount: number
  redeemedAt: string
}

export interface AuditLine {
  id: number
  at: string
  actorId: number | null
  actor: string | null
  action: string
  detail: unknown
  ip: string | null
}

async function read<T>(path: string): Promise<Result<T>> {
  const res = await fetch(path, { headers: { Accept: 'application/json' } })
  if (res.ok) {
    return { ok: true, value: (await res.json()) as T }
  }

  let error = 'error'
  try {
    const body = (await res.json()) as { error?: unknown }
    error = typeof body.error === 'string' ? body.error : 'error'
  } catch {
    /* no body */
  }
  return { ok: false, error, status: res.status }
}

function page(before: number | null, limit: number): string {
  const params = new URLSearchParams()
  if (before != null) params.set('before', String(before))
  params.set('limit', String(limit))
  return params.toString()
}

export function getDetail(id: number): Promise<Result<PlayerDetail>> {
  return read<PlayerDetail>(`/api/admin/players/${id}/detail`)
}

export function getStatement(id: number, before: number | null, limit = 50): Promise<Result<StatementLine[]>> {
  return read<StatementLine[]>(`/api/admin/players/${id}/statement?${page(before, limit)}`)
}

export function getLogins(id: number, before: number | null, limit = 50): Promise<Result<LoginLine[]>> {
  return read<LoginLine[]>(`/api/admin/players/${id}/logins?${page(before, limit)}`)
}

export function getMail(id: number, before: number | null, limit = 50): Promise<Result<MailLine[]>> {
  return read<MailLine[]>(`/api/admin/players/${id}/mail?${page(before, limit)}`)
}

export function getGiftcodes(id: number, before: number | null, limit = 50): Promise<Result<GiftcodeLine[]>> {
  return read<GiftcodeLine[]>(`/api/admin/players/${id}/giftcodes?${page(before, limit)}`)
}

export function getAudit(id: number, before: number | null, limit = 50): Promise<Result<AuditLine[]>> {
  return read<AuditLine[]>(`/api/admin/players/${id}/audit?${page(before, limit)}`)
}

// ---- Part B1: the account's writes (V541; docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3) ----

/** what: 1 a lock · 2 a ban from a game · 3 a ban from chat · 4 closed for good. until null: for good. */
export interface Restriction {
  id: number
  what: number
  gameId: number | null
  until: string | null
  reason: string
  setAt: string
  setBy: number
  liftedAt: string | null
  liftedBy: number | null
  liftReason: string | null
  inForce: boolean
}

/** What a write answered: the restriction it wrote, how many logins it ended, a new password (this once). */
export interface AccountAnswer {
  restrictionId: number | null
  endedLogins: number
  password: string | null
  /** A ban or a lift of games: how many it changed. */
  games: number
}

export function getRestrictions(id: number): Promise<Result<Restriction[]>> {
  return read<Restriction[]>(`/api/admin/players/${id}/restrictions`)
}

// The CSRF token the session's readable cookie holds, echoed in the header of every write (api.ts does the same).
function csrf(): string {
  const prefix = '__Host-admin_csrf='
  for (const part of document.cookie.split('; ')) {
    if (part.startsWith(prefix)) {
      return decodeURIComponent(part.slice(prefix.length))
    }
  }
  return ''
}

async function write(path: string, body: unknown): Promise<Result<AccountAnswer>> {
  const res = await fetch(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json', 'X-CSRF-Token': csrf() },
    body: JSON.stringify(body),
    cache: 'no-store',
  })
  if (res.ok) {
    return { ok: true, value: (await res.json()) as AccountAnswer }
  }

  let error = 'error'
  try {
    const answer = (await res.json()) as { error?: unknown }
    error = typeof answer.error === 'string' ? answer.error : 'error'
  } catch {
    /* no body */
  }
  return { ok: false, error, status: res.status }
}

export const lockPlayer = (id: number, until: string | null, reason: string) => write(`/api/admin/players/${id}/lock`, { until, reason })
export const unlockPlayer = (id: number, reason: string) => write(`/api/admin/players/${id}/unlock`, { reason })
export const logoutPlayer = (id: number, reason: string) => write(`/api/admin/players/${id}/logout`, { reason })
export const resetPassword = (id: number, reason: string) => write(`/api/admin/players/${id}/password`, { reason })
export const renamePlayer = (id: number, displayName: string, reason: string) => write(`/api/admin/players/${id}/rename`, { displayName, reason })
export const closePlayer = (id: number, reason: string, confirm: string) => write(`/api/admin/players/${id}/close`, { reason, confirm })

// One call names 64 games at most (PlayerAccountAdmin.MostGames, V542) and the portals play more: a longer choice goes in turns, and the
// first refusal stops them. Sending the whole choice again is safe: a ban replaces the one that stands of the same game.
const GAMES_A_CALL = 64
async function inTurns(games: number[], send: (some: number[], first: boolean) => Promise<Result<AccountAnswer>>): Promise<Result<AccountAnswer>> {
  let told = await send(games.slice(0, GAMES_A_CALL), true)
  for (let at = GAMES_A_CALL; told.ok && at < games.length; at += GAMES_A_CALL) {
    told = await send(games.slice(at, at + GAMES_A_CALL), false)
  }
  return told
}

// Part B2 (§4): a ban of games, one row a game, until a time or for good; and its lift.
export const banGames = (id: number, games: number[], until: string | null, reason: string) =>
  inTurns(games, (some) => write(`/api/admin/players/${id}/game-bans`, { games: some, until, reason }))
export const liftGameBans = (id: number, games: number[], reason: string) =>
  inTurns(games, (some) => write(`/api/admin/players/${id}/game-bans/lift`, { games: some, reason }))
// Part B3: a chat ban everywhere (no game) or of the games named; its lift, of the everywhere ban and/or of games.
export const banChat = (id: number, everywhere: boolean, games: number[], until: string | null, reason: string) =>
  inTurns(everywhere ? [] : games, (some) => write(`/api/admin/players/${id}/chat-bans`, { everywhere, games: some, until, reason }))
export const liftChatBans = (id: number, everywhere: boolean, games: number[], reason: string) =>
  inTurns(games, (some, first) => write(`/api/admin/players/${id}/chat-bans/lift`, { everywhere: everywhere && first, games: some, reason }))

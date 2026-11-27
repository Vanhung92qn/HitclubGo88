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
  /** In full for a superadmin, masked ('*****45678') otherwise. */
  phone: { phone: string; telegramUserId: number; linkedAt: string } | null
  email: { email: string; setAt: string } | null
  login: DetailLogin | null
}

export interface DetailMoney {
  /** kind: 1 main · 2 safe · 3 card table stack · 69 Poker AOF table stack. */
  accounts: { kind: number; balance: number }[]
  banca: { id: number; gameId: number; deskId: number; seat: number; buyIn: number; topUps: number; openedAt: string; escrow: number | null } | null
  trenDuoi: { id: number; gameId: number; stake: number; credit: number; startedAt: string } | null
  withdrawalsHeld: { id: number; amount: number; createdAt: string; held: number }[]
  orders: { deposited: number; withdrawn: number; added: number; taken: number }
  giftcodes: { count: number; amount: number }
}

export interface DetailSeat {
  family: 'card' | 'poker' | 'chan' | 'coup' | 'xidach' | 'blackjack' | 'banca' | 'trenduoi'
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

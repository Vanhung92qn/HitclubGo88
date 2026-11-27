import { useEffect, useMemo, useState } from 'react'
import type { ReactNode } from 'react'
import { createPortal } from 'react-dom'
import { Icon } from './icons'
import * as api from './api'
import type { GiftcodeCampaign, GiftcodeCampaignBody, GiftcodeCode, GiftcodeCodesBody, GiftcodeKind, GiftcodeStatus, GiftcodeUse } from './api'
import { formatMoney } from './MoneyAdjust'
import './money.css'
import './giftcode.css'

// "Giftcode" (docs/THIET-KE-GIFTCODE.md §8): campaigns, their codes and their uses. "Tạo mã" makes a batch of one-use codes by default —
// the owner hands them out himself (2026-11-27: "tạo 10 mã, 1 mã 1 user") — and shows them at once to copy; every other choice (who may,
// when, limits, the mail) is grouped under one fold, its options in force shown when folded. The codes list says who took each one.
// The player types a code in the client's top-up popup (tab Giftcode) and the API pays it — this page never moves coins. A campaign's kind, amounts and secret never change once made (V520):
// the edit form shows them locked. The admin host allows 60 requests a minute per address: the list reads itself every 15 s, an open
// campaign, its uses and its codes every 10 s (22 a minute in all).

const LIST_EVERY = 15_000
const DETAIL_EVERY = 10_000

const KINDS: ReadonlyArray<{ kind: GiftcodeKind; label: string; icon: string; say: string }> = [
  { kind: 2, label: 'Mã trao tay', icon: 'cube', say: 'Nhiều mã, mỗi mã 1 người. Bạn tự gửi mã cho từng người.' },
  { kind: 1, label: 'Mã chung', icon: 'key', say: 'Một mã, nhiều người cùng nhập (vd. TET2027).' },
  { kind: 3, label: 'Mã theo tài khoản', icon: 'user', say: 'Mỗi tài khoản bạn chọn có sẵn 1 mã riêng.' },
]

const STATUS: Record<GiftcodeStatus, { label: string; cls: string }> = {
  1: { label: 'Đang chạy', cls: 'ok' },
  2: { label: 'Tạm dừng', cls: 'wait' },
  3: { label: 'Đã kết thúc', cls: 'fail' },
}

// The effective labels a campaign may be for (persons only, V034).
const LABELS: ReadonlyArray<{ code: number; label: string }> = [
  { code: 1, label: 'Người chơi' },
  { code: 4, label: 'Marketing' },
  { code: 5, label: 'Admin' },
  { code: 6, label: 'Test' },
  { code: 7, label: 'VIP' },
]

const ERRORS: Record<string, string> = {
  bad_amount: 'Số tiền từ 1đ đến 1.000.000.000đ, ít nhất không lớn hơn nhiều nhất.',
  bad_amount_step: 'Tiền ngẫu nhiên phải là bội của 1.000đ.',
  bad_time: 'Thời gian kết thúc phải sau thời gian bắt đầu.',
  bad_hours: 'Khung giờ không hợp lệ.',
  bad_limits: 'Giới hạn không hợp lệ.',
  bad_budget: 'Ngân sách phải từ mức tiền cao nhất trở lên.',
  bad_labels: 'Nhãn không hợp lệ.',
  bad_name: 'Tên chiến dịch 1–80 ký tự.',
  bad_note: 'Ghi chú tối đa 500 ký tự.',
  bad_code: 'Mã gồm 4–24 chữ hoặc số.',
  bad_prefix: 'Tiền tố tối đa 8 chữ hoặc số.',
  bad_length: 'Phần ngẫu nhiên dài 6–16 ký tự.',
  bad_count: 'Số mã từ 1 đến 5.000.',
  bad_uses: 'Lượt dùng mỗi mã không hợp lệ.',
  bad_players: 'Cần 1–5.000 tài khoản.',
  bad_request: 'Dữ liệu không hợp lệ.',
  not_persons: 'Không phải tài khoản người chơi:',
  code_taken: 'Mã đã tồn tại:',
  already_named: 'Đã có mã trong chiến dịch:',
  conflict: 'Thao tác trùng với một thao tác khác. Hãy thử lại.',
  ended: 'Chiến dịch đã kết thúc.',
  below_used_uses: 'Tổng lượt không được nhỏ hơn số lượt đã dùng.',
  below_used_budget: 'Ngân sách không được nhỏ hơn số tiền đã phát.',
  below_used_per_player: 'Mã / người không được nhỏ hơn số mã một người đã nhận.',
  forbidden: 'Chỉ superadmin được thao tác hoặc xem mã.',
  csrf: 'Phiên làm việc hết hạn bảo vệ. Hãy tải lại trang.',
  not_found: 'Không tìm thấy.',
}

function errorText(error: string, reason: string | null): string {
  const words = ERRORS[error] ?? 'Có lỗi xảy ra. Hãy thử lại.'
  return reason ? `${words} ${reason}` : words
}

function newRequestId(): string {
  return crypto.randomUUID()
}

const pad = (n: number): string => String(n).padStart(2, '0')

/** An instant as the browser's datetime-local input holds it (the admin's clock: Vietnam). */
function toLocalInput(iso: string): string {
  const d = new Date(iso)
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`
}

function whenOf(iso: string): string {
  const d = new Date(iso)
  return `${pad(d.getHours())}:${pad(d.getMinutes())} ${pad(d.getDate())}/${pad(d.getMonth() + 1)}/${d.getFullYear()}`
}

const clockOf = (minutes: number): string => `${pad(Math.floor(minutes / 60))}:${pad(minutes % 60)}`

function minutesOf(text: string): number | null {
  const m = /^(\d{2}):(\d{2})$/.exec(text)
  return m ? Number(m[1]) * 60 + Number(m[2]) : null
}

/** A whole number typed with or without dots, or null for nothing typed. */
function numberOf(text: string): number | null {
  const digits = text.replace(/[^\d]/g, '')
  return digits ? Number(digits) : null
}

const grouped = (n: number | null): string => (n == null ? '' : n.toLocaleString('vi-VN'))

function amountOf(c: GiftcodeCampaign): string {
  return c.amountLeast === c.amountMost ? formatMoney(c.amountLeast) : `${formatMoney(c.amountLeast)} – ${formatMoney(c.amountMost)}`
}

function KindChip({ kind }: { kind: GiftcodeKind }): ReactNode {
  const k = KINDS.find((x) => x.kind === kind) ?? KINDS[0]
  return <span className={`gc-kind k${kind}`}><Icon name={k.icon} />{k.label}</span>
}

function Meter({ value, most }: { value: number; most: number | null }): ReactNode {
  const share = most ? Math.min(1, value / most) : 0
  return (
    <div className="gc-meter" aria-hidden="true">
      <span style={{ width: `${(most ? share : value > 0 ? 1 : 0) * 100}%` }} className={most && share >= 1 ? 'full' : most ? '' : 'open'} />
    </div>
  )
}

export default function GiftcodePage({ onExpired }: { onExpired: () => void }): ReactNode {
  const [campaigns, setCampaigns] = useState<GiftcodeCampaign[] | null>(null)
  const [selected, setSelected] = useState<number | null>(null)
  const [form, setForm] = useState<FormMode | null>(null)
  const [ready, setReady] = useState<{ campaignId: number; count: number; name: string } | null>(null)
  const [tick, setTick] = useState(0)
  const [filter, setFilter] = useState<0 | GiftcodeStatus>(0)

  useEffect(() => {
    let live = true
    const ask = (): void => {
      api.listGiftcodeCampaigns().then((result) => {
        if (!live) return
        if (result.ok) setCampaigns(result.value)
        else if (result.status === 401) onExpired()
      }).catch(() => undefined)
    }
    ask()
    const timer = setInterval(ask, LIST_EVERY)
    return () => { live = false; clearInterval(timer) }
  }, [tick, onExpired])

  const running = campaigns?.filter((c) => c.status === 1).length ?? 0
  const shown = useMemo(() => (campaigns ?? []).filter((c) => filter === 0 || c.status === filter), [campaigns, filter])

  return (
    <>
      <div className="page-head mn-head-gold gc-gold">
        <div>
          <h1 className="page-title reveal">Giftcode</h1>
        </div>
        <div className="mn-head-stat reveal d1">
          <span className="mn-head-stat-n">{running}</span>
          <span className="mn-head-stat-l">chiến dịch<br />đang chạy</span>
        </div>
        <button type="button" className="btn mn-gold-btn reveal d1" onClick={() => setForm({ mode: 'create' })}>
          <Icon name="key" /> Tạo mã
        </button>
      </div>

      {selected != null ? (
        <CampaignDetail
          id={selected}
          tick={tick}
          onBack={() => setSelected(null)}
          onForm={setForm}
          onChanged={() => setTick((x) => x + 1)}
          onExpired={onExpired}
        />
      ) : (
        <div className="card card-pad reveal d2 gc-gold">
          <div className="chips gc-filter" role="tablist" aria-label="Lọc theo trạng thái">
            {([0, 1, 2, 3] as const).map((s) => (
              <button key={s} type="button" role="tab" aria-selected={filter === s} className={`chip${filter === s ? ' active' : ''}`} onClick={() => setFilter(s)}>
                {s === 0 ? 'Tất cả' : STATUS[s].label}
              </button>
            ))}
          </div>
          {campaigns == null ? (
            <div className="muted-sm gc-empty">Đang tải…</div>
          ) : shown.length === 0 ? (
            <div className="muted-sm gc-empty">Chưa có chiến dịch nào.</div>
          ) : (
            <div className="gc-grid">
              {shown.map((c, i) => (
                <button key={c.id} type="button" className={`gc-tile s${c.status}`} style={{ animationDelay: `${Math.min(i, 12) * 35}ms` }} onClick={() => setSelected(c.id)}>
                  <div className="gc-tile-top">
                    <KindChip kind={c.kind} />
                    <span className={`pill ${STATUS[c.status].cls}`}>{STATUS[c.status].label}</span>
                  </div>
                  <div className="gc-tile-name">{c.name}</div>
                  <div className="gc-tile-amount">{amountOf(c)}</div>
                  <Meter value={c.used} most={c.mostUses} />
                  <div className="gc-tile-row">
                    <span><b>{grouped(c.used)}</b>{c.mostUses ? ` / ${grouped(c.mostUses)}` : ''} lượt</span>
                    <span>{formatMoney(c.paid)}{c.budget ? ` / ${formatMoney(c.budget)}` : ''}</span>
                  </div>
                  <div className="gc-tile-row muted-sm">
                    <span>Hôm nay {grouped(c.usedToday)}</span>
                    <span>đến {whenOf(c.endsAt)}</span>
                  </div>
                </button>
              ))}
            </div>
          )}
        </div>
      )}

      {form ? (
        <CampaignForm
          mode={form}
          onClose={() => setForm(null)}
          onDone={(id, codes, name) => {
            setForm(null)
            setTick((x) => x + 1)
            if (id != null) setSelected(id)
            if (id != null && codes > 0) setReady({ campaignId: id, count: codes, name })
          }}
          onExpired={onExpired}
        />
      ) : null}

      {ready ? (
        <CodesReady
          campaignId={ready.campaignId}
          name={ready.name}
          count={ready.count}
          onClose={() => setReady(null)}
          onOpen={() => {
            setSelected(ready.campaignId)
            setReady(null)
          }}
          onExpired={onExpired}
        />
      ) : null}
    </>
  )
}

type FormMode = { mode: 'create' } | { mode: 'edit'; campaign: GiftcodeCampaign } | { mode: 'add'; campaign: GiftcodeCampaign }

function CampaignDetail({ id, tick, onBack, onForm, onChanged, onExpired }: {
  id: number
  tick: number
  onBack: () => void
  onForm: (mode: FormMode) => void
  onChanged: () => void
  onExpired: () => void
}): ReactNode {
  const [campaign, setCampaign] = useState<GiftcodeCampaign | null>(null)
  const [uses, setUses] = useState<GiftcodeUse[]>([])
  const [usesError, setUsesError] = useState<string | null>(null)
  const [own, setOwn] = useState(0)
  const [ending, setEnding] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    let live = true
    const ask = (): void => {
      api.getGiftcodeCampaign(id).then((result) => {
        if (!live) return
        if (result.ok) setCampaign(result.value)
        else if (result.status === 401) onExpired()
      }).catch(() => undefined)
      api.listGiftcodeUses(id).then((result) => {
        if (!live) return
        if (result.ok) {
          setUses(result.value)
          setUsesError(null)
        } else if (result.status !== 401) setUsesError(errorText(result.error, result.reason))
      }).catch(() => undefined)
    }
    ask()
    const timer = setInterval(ask, DETAIL_EVERY)
    return () => { live = false; clearInterval(timer) }
  }, [id, tick, own, onExpired])

  const setStatus = async (status: GiftcodeStatus): Promise<void> => {
    setBusy(true)
    setError(null)
    const result = await api.setGiftcodeStatus(id, status)
    setBusy(false)
    setEnding(false)
    if (result.ok) {
      setOwn((x) => x + 1)
      onChanged()
    } else if (result.status === 401) onExpired()
    else setError(errorText(result.error, result.reason))
  }

  if (!campaign) {
    return <div className="card card-pad gc-gold"><div className="muted-sm">Đang tải…</div></div>
  }

  const c = campaign
  const conditions = [
    c.dailyFrom != null && c.dailyTo != null ? `${clockOf(c.dailyFrom)}–${clockOf(c.dailyTo)} mỗi ngày` : null,
    c.perPlayer > 1 ? `${c.perPlayer} mã / người` : '1 mã / người',
    c.dailyMost ? `${grouped(c.dailyMost)} lượt / ngày` : null,
    c.newWithinDays ? `Tài khoản mới ${c.newWithinDays} ngày` : null,
    c.needsPhone ? 'Đã xác minh SĐT' : null,
    c.leastDeposit ? `Đã nạp từ ${formatMoney(c.leastDeposit)}` : null,
    c.labels ? `Nhãn: ${c.labels.map((l) => LABELS.find((x) => x.code === l)?.label ?? l).join(', ')}` : null,
    c.mail ? 'Gửi thư' : 'Không gửi thư',
  ].filter((x): x is string => x != null)

  return (
    <div className="gc-detail gc-gold">
      <div className="card card-pad mn-card-gold reveal">
        <div className="gc-detail-head">
          <button type="button" className="btn sm ghost" onClick={onBack}>← Danh sách</button>
          <KindChip kind={c.kind} />
          <span className={`pill ${STATUS[c.status].cls}`}>{STATUS[c.status].label}</span>
          <div className="spacer" />
          {c.status === 1 ? <button type="button" className="btn sm" disabled={busy} onClick={() => void setStatus(2)}>Tạm dừng</button> : null}
          {c.status === 2 ? <button type="button" className="btn sm primary" disabled={busy} onClick={() => void setStatus(1)}>Tiếp tục</button> : null}
          {c.status !== 3 ? (
            <>
              <button type="button" className="btn sm" onClick={() => onForm({ mode: 'edit', campaign: c })}><Icon name="pencil" /> Sửa</button>
              <button type="button" className="btn sm" onClick={() => onForm({ mode: 'add', campaign: c })}>+ Thêm mã</button>
              {ending ? (
                <span className="gc-confirm">
                  Kết thúc vĩnh viễn?
                  <button type="button" className="btn sm danger" disabled={busy} onClick={() => void setStatus(3)}>Kết thúc</button>
                  <button type="button" className="btn sm ghost" onClick={() => setEnding(false)}>Huỷ</button>
                </span>
              ) : (
                <button type="button" className="btn sm ghost gc-end" onClick={() => setEnding(true)}>Kết thúc</button>
              )}
            </>
          ) : null}
        </div>
        <h2 className="gc-detail-name">{c.name}</h2>
        {c.note ? <div className="muted-sm">{c.note}</div> : null}
        {error ? <p className="mn-error">{error}</p> : null}
        <div className="gc-kpis">
          <div><span>Tiền mỗi lần nhận</span><b>{amountOf(c)}</b></div>
          <div><span>Đã dùng</span><b>{grouped(c.used)}{c.mostUses ? <small> / {grouped(c.mostUses)}</small> : null}</b><Meter value={c.used} most={c.mostUses} /></div>
          <div><span>Đã phát</span><b>{formatMoney(c.paid)}</b>{c.budget ? <small>/ {formatMoney(c.budget)}</small> : null}</div>
          <div><span>Hôm nay</span><b>{grouped(c.usedToday)}</b><small>{formatMoney(c.paidToday)}</small></div>
          <div><span>Mã</span><b>{grouped(c.codes)}</b>{c.revoked ? <small>{grouped(c.revoked)} thu hồi</small> : null}</div>
        </div>
        <div className="gc-when">{whenOf(c.startsAt)} → {whenOf(c.endsAt)}</div>
        <div className="chips gc-conds">{conditions.map((x) => <span key={x} className="tag">{x}</span>)}</div>
      </div>

      <CodesCard campaign={c} tick={tick + own} onChanged={() => { setOwn((x) => x + 1); onChanged() }} onExpired={onExpired} />

      <div className="card card-pad reveal d2">
        <div className="card-head"><Icon name="coins" /><h3>Lượt nhận</h3></div>
        {usesError ? (
          <p className="mn-error">{usesError}</p>
        ) : uses.length === 0 ? (
          <div className="muted-sm gc-empty">Chưa có lượt nhận.</div>
        ) : (
          <div className="table-wrap">
            <table className="tbl">
              <thead><tr><th>Lúc</th><th>Người chơi</th><th>Mã</th><th className="num">Tiền</th></tr></thead>
              <tbody>
                {uses.map((u) => (
                  <tr key={u.id}>
                    <td>{whenOf(u.redeemedAt)}</td>
                    <td><b>{u.displayName}</b> <span className="muted-sm">@{u.username} · #{u.playerId}</span></td>
                    <td><code className="gc-code">{u.code}</code></td>
                    <td className="num gc-plus">+{formatMoney(u.amount)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  )
}

type CodeState = 'all' | 'unused' | 'used'

/** What a code is now, as the page says it. */
function stateOf(x: GiftcodeCode): { label: string; cls: string } {
  if (x.revokedAt) return { label: 'Thu hồi', cls: 'fail' }
  if (x.used >= x.mostUses) return { label: x.mostUses === 1 ? 'Đã dùng' : 'Hết lượt', cls: 'wait' }
  if (x.used > 0) return { label: 'Đang dùng', cls: 'ok' }
  return { label: 'Chưa dùng', cls: 'ok' }
}

/** Copies text; true when the browser took it. */
async function copyText(text: string): Promise<boolean> {
  try {
    await navigator.clipboard.writeText(text)
    return true
  } catch {
    return false
  }
}

/** Saves text as a file of the browser's downloads. */
function saveText(name: string, text: string): void {
  const url = URL.createObjectURL(new Blob([text], { type: 'text/plain;charset=utf-8' }))
  const link = document.createElement('a')
  link.href = url
  link.download = name
  link.click()
  setTimeout(() => URL.revokeObjectURL(url), 1_000)
}

/** Every code of a campaign not used up nor revoked, oldest first (up to 5.000 a read, as the page reads them). */
async function unusedCodesOf(campaignId: number): Promise<api.GiftcodeResult<string[]>> {
  const result = await api.listGiftcodeCodes(campaignId, '', undefined, 5_000)
  return result.ok
    ? { ok: true, value: result.value.filter((x) => !x.revokedAt && x.used < x.mostUses).map((x) => x.code).reverse() }
    : result
}

function CodesCard({ campaign, tick, onChanged, onExpired }: { campaign: GiftcodeCampaign; tick: number; onChanged: () => void; onExpired: () => void }): ReactNode {
  const [search, setSearch] = useState('')
  const [state, setState] = useState<CodeState>('all')
  const [codes, setCodes] = useState<GiftcodeCode[] | null>(null)
  const [revoking, setRevoking] = useState<number | null>(null)
  const [copied, setCopied] = useState<number | 'unused' | null>(null)
  const [error, setError] = useState<string | null>(null)

  // Read at once (a search after a pause in typing), then every 10 s like the campaign: a code handed in shows its taker by itself.
  useEffect(() => {
    let live = true
    let timer: ReturnType<typeof setInterval> | undefined
    const ask = (): void => {
      api.listGiftcodeCodes(campaign.id, search, undefined, 500).then((result) => {
        if (!live) return
        if (result.ok) {
          setCodes(result.value)
          setError(null)
        } else if (result.status === 401) onExpired()
        else setError(errorText(result.error, result.reason))
      }).catch(() => undefined)
    }
    const t = setTimeout(() => {
      ask()
      timer = setInterval(ask, DETAIL_EVERY)
    }, search ? 300 : 0)
    return () => { live = false; clearTimeout(t); if (timer) clearInterval(timer) }
  }, [campaign.id, search, tick, onExpired])

  const shown = useMemo(() => (codes ?? []).filter((x) => state === 'all' || (state === 'used' ? x.used > 0 : !x.revokedAt && x.used < x.mostUses)), [codes, state])

  const revoke = async (code: GiftcodeCode): Promise<void> => {
    setError(null)
    const result = await api.revokeGiftcode(code.id)
    setRevoking(null)
    if (result.ok) onChanged()
    else if (result.status === 401) onExpired()
    else setError(errorText(result.error, result.reason))
  }

  const flash = (what: number | 'unused'): void => {
    setCopied(what)
    setTimeout(() => setCopied((x) => (x === what ? null : x)), 1_400)
  }

  const copyUnused = async (): Promise<void> => {
    setError(null)
    const result = await unusedCodesOf(campaign.id)
    if (!result.ok) {
      if (result.status === 401) onExpired()
      else setError(errorText(result.error, result.reason))
      return
    }
    if (await copyText(result.value.join('\n'))) flash('unused')
  }

  return (
    <div className="card card-pad reveal d1">
      <div className="card-head">
        <Icon name="key" /><h3>Mã</h3>
        <div className="spacer" />
        <button type="button" className="btn sm" onClick={() => void copyUnused()}>{copied === 'unused' ? 'Đã chép' : 'Sao chép mã chưa dùng'}</button>
        <a className="btn sm" href={api.giftcodeCsvPath(campaign.id)} download>Tải CSV</a>
      </div>
      <div className="gc-codebar">
        <div className="input-ic gc-search">
          <Icon name="search" />
          <input className="input" placeholder="Tìm mã hoặc người dùng" value={search} onChange={(e) => setSearch(e.target.value)} />
        </div>
        <div className="chips" role="tablist" aria-label="Lọc mã">
          {([['all', 'Tất cả'], ['unused', 'Chưa dùng'], ['used', 'Đã dùng']] as const).map(([value, label]) => (
            <button key={value} type="button" role="tab" aria-selected={state === value} className={`chip${state === value ? ' active' : ''}`} onClick={() => setState(value)}>{label}</button>
          ))}
        </div>
      </div>
      {error ? <p className="mn-error">{error}</p> : null}
      {codes == null ? null : shown.length === 0 ? (
        <div className="muted-sm gc-empty">Không có mã nào.</div>
      ) : (
        <div className="table-wrap">
          <table className="tbl">
            <thead>
              <tr>
                <th>Mã</th>{campaign.kind === 3 ? <th>Dành cho</th> : null}<th>Người dùng</th><th>Lúc</th><th className="num">Lượt</th><th>Trạng thái</th><th />
              </tr>
            </thead>
            <tbody>
              {shown.map((x) => {
                const s = stateOf(x)
                return (
                  <tr key={x.id} className={x.revokedAt ? 'gc-revoked' : ''}>
                    <td>
                      <button type="button" className="gc-code gc-copy" title="Sao chép" onClick={() => void copyText(x.code).then((ok) => { if (ok) flash(x.id) })}>{x.code}</button>
                      {copied === x.id ? <span className="gc-copied">Đã chép</span> : null}
                    </td>
                    {campaign.kind === 3 ? <td>{x.username ? `@${x.username}` : ''}</td> : null}
                    <td>{x.takenBy ? <b>@{x.takenBy}</b> : <span className="muted-sm">—</span>}</td>
                    <td className="muted-sm">{x.takenAt ? whenOf(x.takenAt) : ''}</td>
                    <td className="num">{grouped(x.used)} / {grouped(x.mostUses)}</td>
                    <td><span className={`pill ${s.cls}`}>{s.label}</span></td>
                    <td className="num">
                      {x.revokedAt || campaign.status === 3 || x.used >= x.mostUses ? null : revoking === x.id ? (
                        <span className="gc-confirm">
                          <button type="button" className="btn sm danger" onClick={() => void revoke(x)}>Thu hồi</button>
                          <button type="button" className="btn sm ghost" onClick={() => setRevoking(null)}>Huỷ</button>
                        </span>
                      ) : (
                        <button type="button" className="btn sm ghost" onClick={() => setRevoking(x.id)}>Thu hồi</button>
                      )}
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      )}
      {codes != null && codes.length >= 500 ? <div className="muted-sm gc-more">Hiện 500 mã mới nhất — tìm theo mã hoặc tải CSV để xem hết.</div> : null}
    </div>
  )
}

/** The codes a creation (or an addition) just made, to hand out: every one, to copy or save. */
export function CodesReady({ campaignId, name, count, onClose, onOpen, onExpired }: {
  campaignId: number
  name: string
  count: number
  onClose: () => void
  onOpen: () => void
  onExpired: () => void
}): ReactNode {
  const [codes, setCodes] = useState<string[] | null>(null)
  const [copied, setCopied] = useState(false)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    let live = true
    // The newest codes of the campaign are this click's (newest first): as many as it made, back in the order made.
    api.listGiftcodeCodes(campaignId, '', undefined, Math.min(Math.max(count, 1), 5_000)).then((result) => {
      if (!live) return
      if (result.ok) setCodes(result.value.slice(0, count).map((x) => x.code).reverse())
      else if (result.status === 401) onExpired()
      else setError(errorText(result.error, result.reason))
    }).catch(() => undefined)
    return () => { live = false }
  }, [campaignId, count, onExpired])

  const copyAll = async (): Promise<void> => {
    if (codes && await copyText(codes.join('\n'))) {
      setCopied(true)
      setTimeout(() => setCopied(false), 1_400)
    }
  }

  return createPortal(
    <div className="mn-back" role="presentation" onClick={(e) => { if (e.target === e.currentTarget) onClose() }}>
      <div className="mn-modal gc-modal gc-ready gc-gold" role="dialog" aria-modal="true" aria-label="Mã đã tạo">
        <div className="mn-head">
          <span className="mn-badge gc-badge"><Icon name="check" /></span>
          <div>
            <h3>Đã tạo {grouped(count)} mã</h3>
            <div className="mn-who">{name}</div>
          </div>
          <button type="button" className="icon-btn mn-x" aria-label="Đóng" onClick={onClose}>×</button>
        </div>
        {error ? <p className="mn-error">{error}</p> : null}
        {codes == null ? <div className="muted-sm">Đang tải…</div> : (
          <div className="gc-ready-list">
            {codes.map((code) => (
              <button key={code} type="button" className="gc-ready-code" title="Sao chép" onClick={() => void copyText(code)}>{code}</button>
            ))}
          </div>
        )}
        <div className="mn-actions">
          <button type="button" className="btn ghost" onClick={onOpen}>Xem chiến dịch</button>
          <button type="button" className="btn" disabled={!codes} onClick={() => codes && saveText(`giftcode-${campaignId}.txt`, `${codes.join('\n')}\n`)}>Tải .txt</button>
          <button type="button" className="btn mn-gold-btn" disabled={!codes} onClick={() => void copyAll()}>{copied ? 'Đã chép' : 'Sao chép tất cả'}</button>
        </div>
      </div>
    </div>,
    document.body,
  )
}

function CampaignForm({ mode, onClose, onDone, onExpired }: {
  mode: FormMode
  onClose: () => void
  onDone: (campaignId: number | null, codes: number, name: string) => void
  onExpired: () => void
}): ReactNode {
  const base = mode.mode === 'create' ? null : mode.campaign
  const now = new Date()
  const [requestId] = useState(newRequestId)
  const [name, setName] = useState(base?.name ?? '')
  const [note, setNote] = useState(base?.note ?? '')
  // A creation is codes handed out by hand by default (the owner, 2026-11-27: "tạo 10 mã, 1 mã 1 user").
  const [kind, setKind] = useState<GiftcodeKind>(base?.kind ?? 2)
  const [random, setRandom] = useState(base ? base.amountLeast !== base.amountMost : false)
  const [least, setLeast] = useState(grouped(base?.amountLeast ?? 50_000))
  const [most, setMost] = useState(grouped(base?.amountMost ?? 100_000))
  const [startsAt, setStartsAt] = useState(toLocalInput(base?.startsAt ?? now.toISOString()))
  const [endsAt, setEndsAt] = useState(toLocalInput(base?.endsAt ?? new Date(now.getTime() + 30 * 86_400_000).toISOString()))
  const [hours, setHours] = useState(base?.dailyFrom != null)
  const [from, setFrom] = useState(base?.dailyFrom != null ? clockOf(base.dailyFrom) : '20:00')
  const [to, setTo] = useState(base?.dailyTo != null ? clockOf(base.dailyTo) : '22:00')
  const [mostUses, setMostUses] = useState(grouped(base?.mostUses ?? null))
  const [budget, setBudget] = useState(grouped(base?.budget ?? null))
  const [perPlayer, setPerPlayer] = useState(String(base?.perPlayer ?? 1))
  const [dailyMost, setDailyMost] = useState(grouped(base?.dailyMost ?? null))
  const [newOn, setNewOn] = useState(base?.newWithinDays != null)
  const [newDays, setNewDays] = useState(String(base?.newWithinDays ?? 7))
  const [phone, setPhone] = useState(base?.needsPhone ?? false)
  const [depositOn, setDepositOn] = useState(base?.leastDeposit != null)
  const [deposit, setDeposit] = useState(grouped(base?.leastDeposit ?? 100_000))
  const [labels, setLabels] = useState<number[]>(base?.labels ?? [])
  const [mail, setMail] = useState(base?.mail ?? true)
  // The codes (a creation, or "Thêm mã").
  const [code, setCode] = useState('')
  const [count, setCount] = useState('10')
  const [prefix, setPrefix] = useState('')
  const [length, setLength] = useState('8')
  const [uses, setUses] = useState('1')
  const [players, setPlayers] = useState('')
  const [more, setMore] = useState(mode.mode === 'edit')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const editing = mode.mode === 'edit'
  const adding = mode.mode === 'add'
  const amountLocked = mode.mode !== 'create'

  const codesBody = (): GiftcodeCodesBody => ({
    code: kind === 1 && code.trim() ? code.trim() : null,
    count: kind === 2 ? numberOf(count) ?? 0 : kind === 1 ? 1 : 0,
    randomLength: numberOf(length) ?? 8,
    prefix: prefix.trim() || null,
    uses: kind === 3 ? 1 : numberOf(uses) ?? 0,
    players: kind === 3 ? players.split(/[\s,;]+/).map((x) => x.trim()).filter((x) => x) : null,
  })

  const submit = async (): Promise<void> => {
    setError(null)
    setBusy(true)
    let result: api.GiftcodeResult<api.GiftcodeDone>
    if (adding) {
      result = await api.addGiftcodes(mode.campaign.id, requestId, codesBody())
    } else {
      const leastAmount = numberOf(least) ?? 0
      const body: GiftcodeCampaignBody = {
        requestId,
        name: name.trim(),
        note: note.trim() || null,
        kind,
        amountLeast: leastAmount,
        amountMost: random ? numberOf(most) ?? 0 : leastAmount,
        startsAt: new Date(startsAt).toISOString(),
        endsAt: new Date(endsAt).toISOString(),
        dailyFrom: hours ? minutesOf(from) : null,
        dailyTo: hours ? minutesOf(to) : null,
        mostUses: numberOf(mostUses),
        budget: numberOf(budget),
        perPlayer: numberOf(perPlayer) ?? 1,
        dailyMost: numberOf(dailyMost),
        newWithinDays: newOn ? numberOf(newDays) : null,
        needsPhone: phone,
        leastDeposit: depositOn ? numberOf(deposit) : null,
        labels: labels.length ? [...labels].sort((a, b) => a - b) : null,
        mail,
        codes: editing ? null : codesBody(),
      }
      result = editing ? await api.changeGiftcodeCampaign(mode.campaign.id, body) : await api.createGiftcodeCampaign(body)
    }
    setBusy(false)
    if (result.ok) onDone(result.value.campaignId, editing ? 0 : result.value.codes, base?.name ?? name.trim())
    else if (result.status === 401) onExpired()
    else setError(errorText(result.error, result.reason))
  }

  // A shared code is for many people, a code handed out for one: the people a code serves follow the kind until the admin types them.
  const pickKind = (next: GiftcodeKind): void => {
    setKind(next)
    if (next === 1 && uses === '1') setUses('100')
    if (next === 2 && uses === '100') setUses('1')
  }

  const title = mode.mode === 'create' ? 'Tạo mã' : editing ? 'Sửa chiến dịch' : 'Thêm mã'
  const digits = (set: (value: string) => void) => (e: { target: { value: string } }) => set(e.target.value.replace(/[^\d]/g, ''))
  const money = (set: (value: string) => void) => (e: { target: { value: string } }) => set(grouped(numberOf(e.target.value)))

  // What the folded options hold now, in a line: the options in force, so nothing is hidden by the fold.
  const summary = [
    phone ? 'Đã xác minh SĐT' : null,
    newOn ? `TK mới ≤ ${newDays || '?'} ngày` : null,
    depositOn ? `Đã nạp ≥ ${deposit || '?'}đ` : null,
    labels.length ? `Nhãn: ${labels.map((l) => LABELS.find((x) => x.code === l)?.label ?? l).join(', ')}` : null,
    hours ? `${from}–${to} mỗi ngày` : null,
    mostUses ? `Tổng ${mostUses} lượt` : null,
    budget ? `Ngân sách ${budget}đ` : null,
    `${perPlayer || '1'} mã / người`,
    dailyMost ? `${dailyMost} lượt / ngày` : null,
    mail ? 'Gửi thư báo' : 'Không gửi thư',
  ].filter((x): x is string => x != null)

  // The codes of the click, by kind.
  const codeFields = kind === 2 ? (
    <div className="field"><label>Số mã</label><input className="input num gc-big" inputMode="numeric" value={count} onChange={digits(setCount)} /></div>
  ) : kind === 1 ? (
    <div className="gc-row">
      <div className="field grow"><label>Mã</label><input className="input gc-mono" placeholder="Để trống: tạo ngẫu nhiên" value={code} onChange={(e) => setCode(e.target.value.toUpperCase())} /></div>
      <div className="field"><label>Số người dùng được</label><input className="input num" inputMode="numeric" value={uses} onChange={digits(setUses)} /></div>
    </div>
  ) : (
    <div className="field grow"><label>Tài khoản nhận mã (mỗi dòng một tên đăng nhập)</label><textarea className="input gc-players" value={players} onChange={(e) => setPlayers(e.target.value)} /></div>
  )

  const batchShape = (
    <div className="gc-grid4">
      <div className="field"><label>Mỗi mã cho mấy người</label><input className="input num" inputMode="numeric" value={uses} onChange={digits(setUses)} /></div>
      <div className="field"><label>Chữ đầu mã</label><input className="input gc-mono" maxLength={8} placeholder="Không có" value={prefix} onChange={(e) => setPrefix(e.target.value.toUpperCase())} /></div>
      <div className="field"><label>Độ dài phần ngẫu nhiên</label><input className="input num" inputMode="numeric" value={length} onChange={digits(setLength)} /></div>
    </div>
  )

  return createPortal(
    <div className="mn-back" role="presentation" onClick={(e) => { if (e.target === e.currentTarget && !busy) onClose() }}>
      <div className="mn-modal gc-modal gc-gold" role="dialog" aria-modal="true" aria-label={title}>
        <div className="mn-head">
          <span className="mn-badge gc-badge"><Icon name="key" /></span>
          <div>
            <h3>{title}</h3>
            {base ? <div className="mn-who">{base.name}</div> : null}
          </div>
          <button type="button" className="icon-btn mn-x" aria-label="Đóng" onClick={onClose} disabled={busy}>×</button>
        </div>

        {adding ? (
          <div className="gc-codes">
            {codeFields}
            {kind === 2 ? batchShape : null}
          </div>
        ) : (
          <>
            {editing ? null : (
              <div className="gc-kinds" role="radiogroup" aria-label="Loại mã">
                {KINDS.map((k) => (
                  <button key={k.kind} type="button" role="radio" aria-checked={kind === k.kind} className={`gc-kindcard${kind === k.kind ? ' on' : ''}`} onClick={() => pickKind(k.kind)}>
                    <span className="gc-kindcard-top"><Icon name={k.icon} />{k.label}</span>
                    <span className="gc-kindcard-say">{k.say}</span>
                  </button>
                ))}
              </div>
            )}
            <div className="field"><label>Tên chiến dịch</label><input className="input" maxLength={80} value={name} onChange={(e) => setName(e.target.value)} /></div>
            <div className="gc-row gc-main">
              {editing ? null : codeFields}
              <div className="field grow">
                <label>Tiền mỗi lần nhận {amountLocked ? <span className="gc-lock"><Icon name="lock" />không đổi được</span> : null}</label>
                <div className="gc-row">
                  <input className="input num gc-big" inputMode="numeric" disabled={amountLocked} value={least} onChange={money(setLeast)} />
                  {random ? <><span className="gc-dash">đến</span><input className="input num gc-big" inputMode="numeric" disabled={amountLocked} value={most} onChange={money(setMost)} /></> : null}
                  {amountLocked ? null : (
                    <button type="button" className={`chip${random ? ' active' : ''}`} onClick={() => setRandom((x) => !x)}>Ngẫu nhiên</button>
                  )}
                </div>
              </div>
            </div>
            <div className="gc-row">
              <div className="field grow"><label>Dùng từ</label><input className="input" type="datetime-local" value={startsAt} onChange={(e) => setStartsAt(e.target.value)} /></div>
              <div className="field grow"><label>Đến hết</label><input className="input" type="datetime-local" value={endsAt} onChange={(e) => setEndsAt(e.target.value)} /></div>
            </div>

            <button type="button" className="gc-more-toggle" aria-expanded={more} onClick={() => setMore((x) => !x)}>
              {more ? '▾' : '▸'} Tuỳ chọn: ai được dùng, giờ dùng, giới hạn, thư báo
            </button>
            {more ? null : <div className="chips gc-summary">{summary.map((x) => <span key={x} className="tag">{x}</span>)}</div>}
            {more ? (
              <div className="gc-advanced">
                <section className="gc-group">
                  <h4>Ai được dùng</h4>
                  <label className="mn-switch"><input type="checkbox" checked={phone} onChange={(e) => setPhone(e.target.checked)} />Chỉ tài khoản đã xác minh số điện thoại</label>
                  <div className="gc-row gc-check">
                    <label className="mn-switch"><input type="checkbox" checked={newOn} onChange={(e) => setNewOn(e.target.checked)} />Chỉ tài khoản mới tạo trong</label>
                    {newOn ? <><input className="input num gc-small" inputMode="numeric" value={newDays} onChange={digits(setNewDays)} /><span>ngày</span></> : null}
                  </div>
                  <div className="gc-row gc-check">
                    <label className="mn-switch"><input type="checkbox" checked={depositOn} onChange={(e) => setDepositOn(e.target.checked)} />Chỉ tài khoản đã nạp từ</label>
                    {depositOn ? <><input className="input num gc-small" inputMode="numeric" value={deposit} onChange={money(setDeposit)} /><span>đ trở lên</span></> : null}
                  </div>
                  <div className="gc-row gc-check">
                    <span className="gc-label">Nhãn tài khoản</span>
                    <div className="chips">
                      {LABELS.map((l) => (
                        <button key={l.code} type="button" className={`chip${labels.includes(l.code) ? ' active' : ''}`}
                          onClick={() => setLabels((xs) => (xs.includes(l.code) ? xs.filter((x) => x !== l.code) : [...xs, l.code]))}>
                          {l.label}
                        </button>
                      ))}
                    </div>
                    <span className="muted-sm">{labels.length ? '' : 'không chọn = mọi nhãn'}</span>
                  </div>
                </section>

                <section className="gc-group">
                  <h4>Dùng lúc nào</h4>
                  <div className="gc-row gc-check">
                    <label className="mn-switch"><input type="checkbox" checked={hours} onChange={(e) => setHours(e.target.checked)} />Chỉ trong khung giờ mỗi ngày</label>
                    {hours ? <><input className="input gc-time" type="time" value={from} onChange={(e) => setFrom(e.target.value)} /><span>đến</span><input className="input gc-time" type="time" value={to} onChange={(e) => setTo(e.target.value)} /></> : null}
                  </div>
                </section>

                <section className="gc-group">
                  <h4>Giới hạn <span className="muted-sm">— để trống là không giới hạn</span></h4>
                  <div className="gc-grid4">
                    <div className="field"><label>Mỗi người tối đa (mã)</label><input className="input num" inputMode="numeric" value={perPlayer} onChange={digits(setPerPlayer)} /></div>
                    <div className="field"><label>Tổng số lượt cả chiến dịch</label><input className="input num" inputMode="numeric" value={mostUses} onChange={money(setMostUses)} /></div>
                    <div className="field"><label>Mỗi ngày tối đa (lượt)</label><input className="input num" inputMode="numeric" value={dailyMost} onChange={money(setDailyMost)} /></div>
                    <div className="field"><label>Tổng tiền tối đa (đ)</label><input className="input num" inputMode="numeric" value={budget} onChange={money(setBudget)} /></div>
                  </div>
                  {kind === 2 && !editing ? batchShape : null}
                </section>

                <section className="gc-group">
                  <h4>Thông báo</h4>
                  <label className="mn-switch"><input type="checkbox" checked={mail} onChange={(e) => setMail(e.target.checked)} />Gửi thư vào hộp thư người chơi khi họ nhận tiền</label>
                  <div className="field"><label>Ghi chú (chỉ admin thấy)</label><input className="input" maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} /></div>
                </section>
              </div>
            ) : null}
          </>
        )}

        {error ? <p className="mn-error">{error}</p> : null}
        <div className="mn-actions">
          <button type="button" className="btn ghost" onClick={onClose} disabled={busy}>Huỷ</button>
          <button type="button" className="btn mn-gold-btn" disabled={busy} onClick={() => void submit()}>
            {busy ? <span className="mn-spin" /> : null}{mode.mode === 'create' ? 'Tạo mã' : editing ? 'Lưu' : 'Thêm'}
          </button>
        </div>
      </div>
    </div>,
    document.body,
  )
}

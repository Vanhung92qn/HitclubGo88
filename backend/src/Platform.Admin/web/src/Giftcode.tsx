import { useEffect, useMemo, useState } from 'react'
import type { ReactNode } from 'react'
import { createPortal } from 'react-dom'
import { Icon } from './icons'
import * as api from './api'
import type { GiftcodeCampaign, GiftcodeCampaignBody, GiftcodeCode, GiftcodeCodesBody, GiftcodeKind, GiftcodeStatus, GiftcodeUse } from './api'
import { formatMoney } from './MoneyAdjust'
import './money.css'
import './giftcode.css'

// "Giftcode" (docs/THIET-KE-GIFTCODE.md §8): campaigns, their codes and their uses. The player types a code in the client's top-up popup
// (tab Giftcode) and the API pays it — this page never moves coins. A campaign's kind, amounts and secret never change once made (V520):
// the edit form shows them locked. The admin host allows 60 requests a minute per address: the list reads itself every 15 s, an open
// campaign every 10 s.

const LIST_EVERY = 15_000
const DETAIL_EVERY = 10_000

const KINDS: ReadonlyArray<{ kind: GiftcodeKind; label: string; icon: string }> = [
  { kind: 1, label: 'Mã chung', icon: 'key' },
  { kind: 2, label: 'Lô mã', icon: 'cube' },
  { kind: 3, label: 'Mã đích danh', icon: 'user' },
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
          <Icon name="key" /> Tạo chiến dịch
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
          onDone={(id) => {
            setForm(null)
            setTick((x) => x + 1)
            if (id != null) setSelected(id)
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
          <div><span>Tiền mỗi lượt</span><b>{amountOf(c)}</b></div>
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

function CodesCard({ campaign, tick, onChanged, onExpired }: { campaign: GiftcodeCampaign; tick: number; onChanged: () => void; onExpired: () => void }): ReactNode {
  const [search, setSearch] = useState('')
  const [codes, setCodes] = useState<GiftcodeCode[] | null>(null)
  const [revoking, setRevoking] = useState<number | null>(null)
  const [copied, setCopied] = useState<number | null>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    let live = true
    const t = setTimeout(() => {
      api.listGiftcodeCodes(campaign.id, search).then((result) => {
        if (!live) return
        if (result.ok) setCodes(result.value)
        else if (result.status === 401) onExpired()
        else setError(errorText(result.error, result.reason))
      }).catch(() => undefined)
    }, search ? 300 : 0)
    return () => { live = false; clearTimeout(t) }
  }, [campaign.id, search, tick, onExpired])

  const revoke = async (code: GiftcodeCode): Promise<void> => {
    setError(null)
    const result = await api.revokeGiftcode(code.id)
    setRevoking(null)
    if (result.ok) onChanged()
    else if (result.status === 401) onExpired()
    else setError(errorText(result.error, result.reason))
  }

  const copy = (code: GiftcodeCode): void => {
    void navigator.clipboard?.writeText(code.code).then(() => {
      setCopied(code.id)
      setTimeout(() => setCopied((x) => (x === code.id ? null : x)), 1200)
    })
  }

  return (
    <div className="card card-pad reveal d1">
      <div className="card-head">
        <Icon name="key" /><h3>Mã</h3>
        <div className="spacer" />
        <a className="btn sm" href={api.giftcodeCsvPath(campaign.id)} download>Tải CSV</a>
      </div>
      <div className="input-ic gc-search">
        <Icon name="search" />
        <input className="input" placeholder="Tìm mã hoặc tài khoản" value={search} onChange={(e) => setSearch(e.target.value)} />
      </div>
      {error ? <p className="mn-error">{error}</p> : null}
      {codes == null ? null : codes.length === 0 ? (
        <div className="muted-sm gc-empty">Không có mã nào khớp.</div>
      ) : (
        <div className="table-wrap">
          <table className="tbl">
            <thead><tr><th>Mã</th>{campaign.kind === 3 ? <th>Tài khoản</th> : null}<th className="num">Đã dùng</th><th>Trạng thái</th><th /></tr></thead>
            <tbody>
              {codes.map((x) => (
                <tr key={x.id} className={x.revokedAt ? 'gc-revoked' : ''}>
                  <td>
                    <button type="button" className="gc-code gc-copy" title="Sao chép" onClick={() => copy(x)}>{x.code}</button>
                    {copied === x.id ? <span className="gc-copied">Đã chép</span> : null}
                  </td>
                  {campaign.kind === 3 ? <td>{x.username ? `@${x.username}` : ''}</td> : null}
                  <td className="num">{grouped(x.used)} / {grouped(x.mostUses)}</td>
                  <td>
                    {x.revokedAt
                      ? <span className="pill fail">Thu hồi</span>
                      : x.used >= x.mostUses ? <span className="pill wait">Hết lượt</span> : <span className="pill ok">Dùng được</span>}
                  </td>
                  <td className="num">
                    {x.revokedAt || campaign.status === 3 ? null : revoking === x.id ? (
                      <span className="gc-confirm">
                        <button type="button" className="btn sm danger" onClick={() => void revoke(x)}>Thu hồi</button>
                        <button type="button" className="btn sm ghost" onClick={() => setRevoking(null)}>Huỷ</button>
                      </span>
                    ) : (
                      <button type="button" className="btn sm ghost" onClick={() => setRevoking(x.id)}>Thu hồi</button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  )
}

function CampaignForm({ mode, onClose, onDone, onExpired }: {
  mode: FormMode
  onClose: () => void
  onDone: (campaignId: number | null) => void
  onExpired: () => void
}): ReactNode {
  const base = mode.mode === 'create' ? null : mode.campaign
  const now = new Date()
  const [requestId] = useState(newRequestId)
  const [name, setName] = useState(base?.name ?? '')
  const [note, setNote] = useState(base?.note ?? '')
  const [kind, setKind] = useState<GiftcodeKind>(base?.kind ?? 1)
  const [random, setRandom] = useState(base ? base.amountLeast !== base.amountMost : false)
  const [least, setLeast] = useState(grouped(base?.amountLeast ?? 50_000))
  const [most, setMost] = useState(grouped(base?.amountMost ?? 100_000))
  const [startsAt, setStartsAt] = useState(toLocalInput(base?.startsAt ?? now.toISOString()))
  const [endsAt, setEndsAt] = useState(toLocalInput(base?.endsAt ?? new Date(now.getTime() + 7 * 86_400_000).toISOString()))
  const [hours, setHours] = useState(base?.dailyFrom != null)
  const [from, setFrom] = useState(base?.dailyFrom != null ? clockOf(base.dailyFrom) : '20:00')
  const [to, setTo] = useState(base?.dailyTo != null ? clockOf(base.dailyTo) : '22:00')
  const [mostUses, setMostUses] = useState(grouped(base?.mostUses ?? null))
  const [budget, setBudget] = useState(grouped(base?.budget ?? null))
  const [perPlayer, setPerPlayer] = useState(String(base?.perPlayer ?? 1))
  const [dailyMost, setDailyMost] = useState(grouped(base?.dailyMost ?? null))
  const [newDays, setNewDays] = useState(base?.newWithinDays != null ? String(base.newWithinDays) : '')
  const [phone, setPhone] = useState(base?.needsPhone ?? false)
  const [deposit, setDeposit] = useState(grouped(base?.leastDeposit ?? null))
  const [labels, setLabels] = useState<number[]>(base?.labels ?? [])
  const [mail, setMail] = useState(base?.mail ?? true)
  // The codes (a creation, or "Thêm mã").
  const [code, setCode] = useState('')
  const [count, setCount] = useState('100')
  const [prefix, setPrefix] = useState('')
  const [length, setLength] = useState('10')
  const [uses, setUses] = useState('1')
  const [players, setPlayers] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const editing = mode.mode === 'edit'
  const adding = mode.mode === 'add'
  const amountLocked = mode.mode !== 'create'

  const codesBody = (): GiftcodeCodesBody => ({
    code: kind === 1 && code.trim() ? code.trim() : null,
    count: kind === 2 ? numberOf(count) ?? 0 : kind === 1 ? 1 : 0,
    randomLength: numberOf(length) ?? 10,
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
        newWithinDays: numberOf(newDays),
        needsPhone: phone,
        leastDeposit: numberOf(deposit),
        labels: labels.length ? [...labels].sort((a, b) => a - b) : null,
        mail,
        codes: editing ? null : codesBody(),
      }
      result = editing ? await api.changeGiftcodeCampaign(mode.campaign.id, body) : await api.createGiftcodeCampaign(body)
    }
    setBusy(false)
    if (result.ok) onDone(result.value.campaignId)
    else if (result.status === 401) onExpired()
    else setError(errorText(result.error, result.reason))
  }

  const title = mode.mode === 'create' ? 'Tạo chiến dịch' : editing ? 'Sửa chiến dịch' : 'Thêm mã'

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

        {adding ? null : (
          <>
            <div className="gc-row">
              <div className="field grow"><label>Tên chiến dịch</label><input className="input" maxLength={80} value={name} onChange={(e) => setName(e.target.value)} /></div>
            </div>
            <div className="field"><label>Ghi chú</label><input className="input" maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} /></div>
            <div className="field">
              <label>Loại mã</label>
              <div className="gc-seg">
                {KINDS.map((k) => (
                  <button key={k.kind} type="button" className={kind === k.kind ? 'on' : ''} disabled={amountLocked} onClick={() => setKind(k.kind)}>
                    <Icon name={k.icon} />{k.label}
                  </button>
                ))}
              </div>
            </div>
            <div className="field">
              <label>Tiền mỗi lượt {amountLocked ? <span className="gc-lock"><Icon name="lock" />không đổi được</span> : null}</label>
              <div className="gc-row">
                <div className="gc-seg sm">
                  <button type="button" className={random ? '' : 'on'} disabled={amountLocked} onClick={() => setRandom(false)}>Cố định</button>
                  <button type="button" className={random ? 'on' : ''} disabled={amountLocked} onClick={() => setRandom(true)}>Ngẫu nhiên</button>
                </div>
                <input className="input num" inputMode="numeric" disabled={amountLocked} value={least} onChange={(e) => setLeast(grouped(numberOf(e.target.value)))} />
                {random ? <><span className="gc-dash">–</span><input className="input num" inputMode="numeric" disabled={amountLocked} value={most} onChange={(e) => setMost(grouped(numberOf(e.target.value)))} /></> : null}
              </div>
            </div>
            <div className="gc-row">
              <div className="field grow"><label>Bắt đầu</label><input className="input" type="datetime-local" value={startsAt} onChange={(e) => setStartsAt(e.target.value)} /></div>
              <div className="field grow"><label>Kết thúc</label><input className="input" type="datetime-local" value={endsAt} onChange={(e) => setEndsAt(e.target.value)} /></div>
            </div>
            <div className="gc-row">
              <label className="mn-switch"><input type="checkbox" checked={hours} onChange={(e) => setHours(e.target.checked)} />Khung giờ mỗi ngày</label>
              {hours ? <><input className="input gc-time" type="time" value={from} onChange={(e) => setFrom(e.target.value)} /><span className="gc-dash">–</span><input className="input gc-time" type="time" value={to} onChange={(e) => setTo(e.target.value)} /></> : null}
            </div>
            <div className="gc-grid4">
              <div className="field"><label>Tổng lượt</label><input className="input num" inputMode="numeric" placeholder="Không giới hạn" value={mostUses} onChange={(e) => setMostUses(grouped(numberOf(e.target.value)))} /></div>
              <div className="field"><label>Ngân sách</label><input className="input num" inputMode="numeric" placeholder="Không giới hạn" value={budget} onChange={(e) => setBudget(grouped(numberOf(e.target.value)))} /></div>
              <div className="field"><label>Mã / người</label><input className="input num" inputMode="numeric" value={perPlayer} onChange={(e) => setPerPlayer(e.target.value.replace(/[^\d]/g, ''))} /></div>
              <div className="field"><label>Lượt / ngày</label><input className="input num" inputMode="numeric" placeholder="Không giới hạn" value={dailyMost} onChange={(e) => setDailyMost(grouped(numberOf(e.target.value)))} /></div>
            </div>
            <div className="gc-grid4">
              <div className="field"><label>Tài khoản mới (ngày)</label><input className="input num" inputMode="numeric" placeholder="Mọi tài khoản" value={newDays} onChange={(e) => setNewDays(e.target.value.replace(/[^\d]/g, ''))} /></div>
              <div className="field"><label>Đã nạp từ</label><input className="input num" inputMode="numeric" placeholder="Không cần" value={deposit} onChange={(e) => setDeposit(grouped(numberOf(e.target.value)))} /></div>
              <label className="mn-switch gc-switch"><input type="checkbox" checked={phone} onChange={(e) => setPhone(e.target.checked)} />Đã xác minh SĐT</label>
              <label className="mn-switch gc-switch"><input type="checkbox" checked={mail} onChange={(e) => setMail(e.target.checked)} />Gửi thư</label>
            </div>
            <div className="field">
              <label>Nhãn tài khoản</label>
              <div className="chips">
                {LABELS.map((l) => (
                  <button key={l.code} type="button" className={`chip${labels.includes(l.code) ? ' active' : ''}`}
                    onClick={() => setLabels((xs) => (xs.includes(l.code) ? xs.filter((x) => x !== l.code) : [...xs, l.code]))}>
                    {l.label}
                  </button>
                ))}
              </div>
            </div>
          </>
        )}

        {editing ? null : (
          <div className="gc-codes">
            {kind === 1 ? (
              <div className="gc-row">
                <div className="field grow"><label>Mã</label><input className="input gc-mono" placeholder="Để trống để tạo ngẫu nhiên" value={code} onChange={(e) => setCode(e.target.value.toUpperCase())} /></div>
                <div className="field"><label>Lượt dùng</label><input className="input num" inputMode="numeric" value={uses} onChange={(e) => setUses(e.target.value.replace(/[^\d]/g, ''))} /></div>
              </div>
            ) : kind === 2 ? (
              <div className="gc-grid4">
                <div className="field"><label>Số mã</label><input className="input num" inputMode="numeric" value={count} onChange={(e) => setCount(e.target.value.replace(/[^\d]/g, ''))} /></div>
                <div className="field"><label>Lượt / mã</label><input className="input num" inputMode="numeric" value={uses} onChange={(e) => setUses(e.target.value.replace(/[^\d]/g, ''))} /></div>
                <div className="field"><label>Tiền tố</label><input className="input gc-mono" maxLength={8} value={prefix} onChange={(e) => setPrefix(e.target.value.toUpperCase())} /></div>
                <div className="field"><label>Độ dài</label><input className="input num" inputMode="numeric" value={length} onChange={(e) => setLength(e.target.value.replace(/[^\d]/g, ''))} /></div>
              </div>
            ) : (
              <>
                <div className="field"><label>Tài khoản (mỗi dòng một tên đăng nhập)</label><textarea className="input gc-players" value={players} onChange={(e) => setPlayers(e.target.value)} /></div>
                <div className="gc-row">
                  <div className="field"><label>Tiền tố</label><input className="input gc-mono" maxLength={8} value={prefix} onChange={(e) => setPrefix(e.target.value.toUpperCase())} /></div>
                  <div className="field"><label>Độ dài</label><input className="input num" inputMode="numeric" value={length} onChange={(e) => setLength(e.target.value.replace(/[^\d]/g, ''))} /></div>
                </div>
              </>
            )}
          </div>
        )}

        {error ? <p className="mn-error">{error}</p> : null}
        <div className="mn-actions">
          <button type="button" className="btn ghost" onClick={onClose} disabled={busy}>Huỷ</button>
          <button type="button" className="btn mn-gold-btn" disabled={busy} onClick={() => void submit()}>
            {busy ? <span className="mn-spin" /> : null}{mode.mode === 'create' ? 'Tạo' : editing ? 'Lưu' : 'Thêm'}
          </button>
        </div>
      </div>
    </div>,
    document.body,
  )
}

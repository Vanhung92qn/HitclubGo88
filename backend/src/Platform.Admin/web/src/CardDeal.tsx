import { useEffect, useState } from 'react'
import type { FormEvent, ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { CardDealPage, CardRanks } from './api'

// The card games the tables host: gid -> name (game.card_game carries no name).
const GAMES: Record<number, string> = {
  1: 'Tiến Lên',
  2: 'Sâm Lốc',
  4: 'Mậu Binh',
  5: 'Liêng',
  6: 'Poker',
  7: 'Xì Tố',
  8: 'Phỏm',
  603: 'Catte',
  604: 'Cào Rùa',
}

// A named hand of a set hand, as the owner calls it, by game: the server's codes (ISteerableDeal.NamedHands).
const NAMED: Record<string, string> = {
  '1:instant_win': 'Ăn trắng',
  '2:instant_win': 'Tới trắng',
  '4:natural': 'Mậu Binh tới trắng',
  '5:triple': 'Sáp',
  '5:straight': 'Liêng',
  '6:four_of_a_kind': 'Tứ Quý',
  '6:straight_flush': 'Thùng Phá Sảnh',
  '7:straight_flush': 'Thùng phá sảnh',
  '7:four_of_a_kind': 'Tứ quý',
  '603:four_of_a_kind': 'Ăn trắng tứ quý',
  '603:same_suit': 'Ăn trắng đồng chất',
  '603:all_below_six': 'Ăn trắng 6 lá nhỏ hơn 6',
  '604:three_faces': 'Ba Tây',
  '604:jqk_hearts': 'J♥ Q♥ K♥ (nhà thưởng x3)',
}

// A seat's rank in the bias, as its game's ranks gave its effective label (V034; ranks V097, 0–4): by default 3 TEST ·
// 2 BOT · 0 everybody else — a VIP too since 2026-10-29 (owner: a VIP is a user). The journal keeps the number, not the
// label: the colour says how high, the label is the game's order of the day.
const RANKS: Record<number, { cls: string }> = {
  4: { cls: 'test' },
  3: { cls: 'test' },
  2: { cls: 'bot' },
  1: { cls: 'vip' },
  0: { cls: 'user' },
}

// The orders of labels the page offers (docs/THIET-KE-BOT-GAME-BAI.md §7.2); any other ranks are "Tuỳ chỉnh".
const TEST_FIRST: CardRanks = { test: 3, bot: 2, vip: 0, other: 0 }
const BOT_FIRST: CardRanks = { test: 2, bot: 3, vip: 0, other: 0 }

function sameRanks(a: CardRanks, b: CardRanks): boolean {
  return a.test === b.test && a.bot === b.bot && a.vip === b.vip && a.other === b.other
}

function ranksName(r: CardRanks): string {
  if (sameRanks(r, TEST_FIRST)) return 'TEST trước'
  if (sameRanks(r, BOT_FIRST)) return 'BOT trước'
  return `Tuỳ chỉnh: TEST ${r.test} · BOT ${r.bot} · VIP ${r.vip} · còn lại ${r.other}`
}

const STATUS: Record<number, { name: string; cls: string }> = {
  1: { name: 'Đang chờ', cls: 'wait' },
  2: { name: 'Đã áp', cls: 'ok' },
  3: { name: 'Đã huỷ', cls: 'fail' },
}

const REFRESH_MS = 5000

function kindName(gameId: number, kind: string): string {
  if (kind === 'strongest') return 'Mạnh nhất'
  if (kind === 'weakest') return 'Yếu nhất'
  const named = kind.startsWith('named:') ? kind.slice('named:'.length) : kind
  return NAMED[`${gameId}:${named}`] ?? named
}

function goalName(gameId: number, goal: string): string {
  if (goal === 'bias') return 'Bias theo nhãn'
  if (goal === 'recover:light') return 'Gỡ lỗ bot: nhẹ (bài đẹp nhất bàn)'
  if (goal === 'recover:strong') return 'Gỡ lỗ bot: mạnh (bài mạnh nhất)'
  if (goal === 'give') return 'Nhả cho người'
  if (goal === 'win') return 'Ván thường: bài mạnh nhất về bot'
  return `Set bài: ${kindName(gameId, goal)}`
}

function time(at: string | null): string {
  return at ? new Date(at).toLocaleString('vi-VN') : '—'
}

function money(n: number): string {
  return n.toLocaleString('vi-VN')
}

export default function CardDeal({ onExpired }: { onExpired: () => void }): ReactNode {
  const [page, setPage] = useState<CardDealPage | null>(null)
  const [draft, setDraft] = useState<Record<number, string>>({})
  const [ranks, setRanks] = useState<Record<number, CardRanks>>({})
  const [custom, setCustom] = useState<Record<number, boolean>>({})
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [game, setGame] = useState(5)
  const [username, setUsername] = useState('')
  const [kind, setKind] = useState('strongest')
  const [note, setNote] = useState('')

  useEffect(() => {
    let alive = true
    function load(first: boolean): void {
      api.getCardDeal().then((r) => {
        if (!alive) {
          return
        }
        if (r.ok) {
          setPage(r.value)
          if (first) {
            setDraft(Object.fromEntries(r.value.bias.map((b) => [b.gameId, String(b.percent)])))
            setRanks(Object.fromEntries(r.value.bias.map((b) => [b.gameId, b.ranks])))
            setCustom(Object.fromEntries(r.value.bias.map((b) => [b.gameId, !sameRanks(b.ranks, TEST_FIRST) && !sameRanks(b.ranks, BOT_FIRST)])))
          }
        } else if (r.status === 401) {
          onExpired()
        } else {
          setError('Không tải được trang can thiệp game bài.')
        }
      })
    }
    load(true)
    const timer = setInterval(() => load(false), REFRESH_MS)
    return () => {
      alive = false
      clearInterval(timer)
    }
  }, [reload, onExpired])

  function failed(r: { error: string; status: number }, what: string): void {
    if (r.status === 401) {
      onExpired()
    } else if (r.error === 'forbidden') {
      setError('Cần quyền Super Admin.')
    } else if (r.error === 'disabled') {
      setError('Đăng ký đang mở: server không áp can thiệp (chỉ áp khi đăng ký đóng).')
    } else if (r.error === 'no_such_player') {
      setError('Không có tài khoản này.')
    } else if (r.error === 'out_of_bounds') {
      setError('Hạng của mỗi nhãn là số 0–4.')
    } else {
      setError(`Không ${what} được.`)
    }
  }

  function choose(gameId: number, order: string): void {
    setCustom((c) => ({ ...c, [gameId]: order === 'custom' }))
    if (order === 'test') setRanks((r) => ({ ...r, [gameId]: TEST_FIRST }))
    if (order === 'bot') setRanks((r) => ({ ...r, [gameId]: BOT_FIRST }))
  }

  function rank(gameId: number, label: keyof CardRanks, text: string): void {
    const n = Math.round(Number(text))
    setRanks((r) => ({ ...r, [gameId]: { ...(r[gameId] ?? TEST_FIRST), [label]: Number.isFinite(n) ? n : 0 } }))
  }

  async function saveRanks(gameId: number): Promise<void> {
    const r0 = ranks[gameId]
    if (!r0) {
      return
    }
    setBusy(true)
    setError('')
    const r = await api.setCardRanks(gameId, r0)
    setBusy(false)
    if (r.ok) {
      setReload((x) => x + 1)
    } else {
      failed(r, 'lưu thứ tự nhãn')
    }
  }

  async function saveBias(gameId: number): Promise<void> {
    const n = Math.round(Number(draft[gameId]))
    if (!Number.isFinite(n) || n < 0 || n > 100) {
      setError('Nhập số 0–100.')
      return
    }
    setBusy(true)
    setError('')
    const r = await api.setCardBias(gameId, n)
    setBusy(false)
    if (r.ok) {
      setReload((x) => x + 1)
    } else {
      failed(r, 'lưu bias')
    }
  }

  async function setHand(event: FormEvent<HTMLFormElement>): Promise<void> {
    event.preventDefault()
    if (!username.trim()) {
      setError('Nhập tên đăng nhập.')
      return
    }
    setBusy(true)
    setError('')
    const r = await api.setCardHand(game, username.trim(), kind, note.trim() || null)
    setBusy(false)
    if (r.ok) {
      setNote('')
      setReload((x) => x + 1)
    } else {
      failed(r, 'đặt bài')
    }
  }

  async function cancel(id: number): Promise<void> {
    setBusy(true)
    setError('')
    const r = await api.cancelCardHand(id)
    setBusy(false)
    if (r.ok) {
      setReload((x) => x + 1)
    } else {
      failed(r, 'huỷ')
    }
  }

  const named = page?.namedHands[String(game)] ?? []
  const kinds: ReadonlyArray<{ value: string; label: string }> = [
    { value: 'strongest', label: 'Mạnh nhất' },
    { value: 'weakest', label: 'Yếu nhất' },
    ...named.map((n) => ({ value: `named:${n}`, label: NAMED[`${game}:${n}`] ?? n })),
  ]

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Can thiệp game bài</h1>
          <p className="page-sub reveal d1">
            Server rút nhiều bộ chia bằng chính hàm chia của game (RNG mật mã) rồi chọn một bộ. Thứ tự ưu tiên: set bài một ván,
            rồi gỡ lỗ bot (trang Bot game bài), rồi bias. Không đụng tiền: ván chọn ra quyết toán như mọi ván.
          </p>
        </div>
        <div className="page-actions reveal d2">
          {page ? (
            <span className={`pill ${page.labClosed ? 'ok' : 'fail'}`}>
              {page.labClosed ? 'Đang áp (đăng ký đóng)' : 'Không áp: đăng ký đang mở'}
            </span>
          ) : null}
        </div>
      </div>

      {error ? (
        <div className="card card-pad reveal" style={{ color: 'var(--danger)', marginBottom: '1rem' }} role="alert">{error}</div>
      ) : null}

      <h2 className="t-h reveal" style={{ margin: '0 0 .5rem' }}>Bias chia bài theo nhãn</h2>
      <p className="page-sub" style={{ marginTop: 0 }}>
        % số ván server chọn bộ chia xếp tay bài theo hạng của nhãn: hạng cao được bài mạnh hơn. Mặc định "TEST trước": TEST 3,
        BOT 2, còn lại 0 (VIP vẫn là user; admin; chưa gắn nhãn). "BOT trước": BOT 3, TEST 2. "Tuỳ chỉnh": hạng 0–4 cho từng nhãn —
        chỗ duy nhất VIP có thể được hạng. 0% = tắt · 100% = mọi ván. Bàn chỉ có một hạng thì không có gì để nghiêng. Gắn nhãn ở
        trang Người chơi.
      </p>
      <div className="table-wrap reveal d1" style={{ marginBottom: '1.5rem' }}>
        <table className="tbl">
          <thead>
            <tr>
              <th>Game</th>
              <th>Bias hiện tại</th>
              <th>Sửa lần cuối</th>
              <th style={{ textAlign: 'right' }}>Đổi</th>
              <th>Thứ tự nhãn</th>
            </tr>
          </thead>
          <tbody>
            {(page?.bias ?? []).map((b) => (
              <tr key={b.gameId}>
                <td>
                  <div className="acct">
                    <span className="av"><Icon name="trophy" /></span>
                    <div>
                      <div className="nm">{GAMES[b.gameId] ?? `Game ${b.gameId}`}</div>
                      <div className="id">#{b.gameId}</div>
                    </div>
                  </div>
                </td>
                <td><span className={`pill ${b.percent > 0 ? 'wait' : 'ok'}`}>{b.percent > 0 ? `Nghiêng ${b.percent}%` : 'Tắt (0%)'}</span></td>
                <td className="muted-sm">{b.updatedBy ? `${b.updatedBy} · ${time(b.updatedAt)}` : '—'}</td>
                <td style={{ textAlign: 'right' }}>
                  <span className="row-confirm">
                    <input
                      className="input"
                      style={{ maxWidth: '5rem' }}
                      type="number"
                      min={0}
                      max={100}
                      inputMode="numeric"
                      value={draft[b.gameId] ?? ''}
                      disabled={busy}
                      onChange={(e) => setDraft((d) => ({ ...d, [b.gameId]: e.target.value }))}
                    />
                    <span className="muted-sm">%</span>
                    <button type="button" className="btn sm primary" disabled={busy} onClick={() => saveBias(b.gameId)}>Lưu</button>
                  </span>
                </td>
                <td>
                  <div className="muted-sm" style={{ marginBottom: '.25rem' }}>Đang lưu: {ranksName(b.ranks)}</div>
                  <span className="row-confirm">
                    <select
                      className="input"
                      value={custom[b.gameId] ? 'custom' : sameRanks(ranks[b.gameId] ?? b.ranks, BOT_FIRST) ? 'bot' : 'test'}
                      disabled={busy}
                      onChange={(e) => choose(b.gameId, e.target.value)}
                    >
                      <option value="test">TEST trước</option>
                      <option value="bot">BOT trước</option>
                      <option value="custom">Tuỳ chỉnh</option>
                    </select>
                    {custom[b.gameId]
                      ? (['test', 'bot', 'vip', 'other'] as const).map((label) => (
                          <label key={label} className="muted-sm">
                            {label === 'other' ? 'còn lại' : label.toUpperCase()}{' '}
                            <input
                              className="input"
                              style={{ maxWidth: '3.5rem' }}
                              type="number"
                              min={0}
                              max={4}
                              inputMode="numeric"
                              value={(ranks[b.gameId] ?? b.ranks)[label]}
                              disabled={busy}
                              onChange={(e) => rank(b.gameId, label, e.target.value)}
                            />
                          </label>
                        ))
                      : null}
                    <button type="button" className="btn sm primary" disabled={busy} onClick={() => saveRanks(b.gameId)}>Lưu</button>
                  </span>
                </td>
              </tr>
            ))}
            {page === null ? <tr><td colSpan={5} className="tbl-empty">Đang tải…</td></tr> : null}
          </tbody>
        </table>
      </div>

      <h2 className="t-h reveal" style={{ margin: '0 0 .5rem' }}>Set bài một ván</h2>
      <p className="page-sub" style={{ marginTop: 0 }}>
        Áp đúng một lần, ở ván kế tiếp tài khoản đó được chia ở game đó. Mạnh/yếu nhất: chọn trong 200 bộ chia. Bài đích danh:
        tìm trong 20.000 bộ; không thấy thì lấy bộ mạnh nhất và ghi "không đạt". Mậu Binh tới trắng: người chơi vẫn phải báo binh.
      </p>
      <form className="card card-pad reveal d1" style={{ marginBottom: '1rem' }} onSubmit={setHand}>
        <div className="toolbar" style={{ marginBottom: 0 }}>
          <select className="select" aria-label="Game" value={game} onChange={(e) => { setGame(Number(e.target.value)); setKind('strongest') }}>
            {Object.entries(GAMES).map(([id, name]) => (
              <option key={id} value={id}>{name}</option>
            ))}
          </select>
          <div className="input-ic">
            <Icon name="user" />
            <input className="input" placeholder="Tên đăng nhập (vd admingame4)" value={username} onChange={(e) => setUsername(e.target.value)} />
          </div>
          <select className="select" aria-label="Kiểu" value={kind} onChange={(e) => setKind(e.target.value)}>
            {kinds.map((k) => (
              <option key={k.value} value={k.value}>{k.label}</option>
            ))}
          </select>
          <input className="input" style={{ maxWidth: '14rem' }} placeholder="Ghi chú (tuỳ chọn)" value={note} onChange={(e) => setNote(e.target.value)} />
          <button type="submit" className="btn primary" disabled={busy || page?.labClosed === false}>Đặt bài</button>
        </div>
      </form>
      <div className="table-wrap reveal d2" style={{ marginBottom: '1.5rem' }}>
        <table className="tbl">
          <thead>
            <tr>
              <th>#</th>
              <th>Game</th>
              <th>Tài khoản</th>
              <th>Kiểu</th>
              <th>Trạng thái</th>
              <th>Tạo lúc</th>
              <th>Ván đã áp</th>
              <th style={{ textAlign: 'right' }} />
            </tr>
          </thead>
          <tbody>
            {(page?.setHands ?? []).map((h) => (
              <tr key={h.id}>
                <td className="num">{h.id}</td>
                <td>{GAMES[h.gameId] ?? h.gameId}</td>
                <td>{h.username}</td>
                <td>{kindName(h.gameId, h.kind)}{h.note ? <div className="muted-sm">{h.note}</div> : null}</td>
                <td><span className={`pill ${STATUS[h.status]?.cls ?? ''}`}>{STATUS[h.status]?.name ?? h.status}</span></td>
                <td className="muted-sm">{time(h.createdAt)}</td>
                <td className="num">{h.appliedRoundId ?? '—'}</td>
                <td style={{ textAlign: 'right' }}>
                  {h.status === 1 ? (
                    <button type="button" className="btn sm" disabled={busy} onClick={() => cancel(h.id)}>Huỷ</button>
                  ) : null}
                </td>
              </tr>
            ))}
            {page !== null && page.setHands.length === 0 ? <tr><td colSpan={8} className="tbl-empty">Chưa có lệnh nào.</td></tr> : null}
          </tbody>
        </table>
      </div>

      <h2 className="t-h reveal" style={{ margin: '0 0 .5rem' }}>Ván đã can thiệp</h2>
      <p className="page-sub" style={{ marginTop: 0 }}>
        Mỗi ván server chọn bộ chia: các ghế, hạng nhãn, điểm sức bài (không lộ lá bài) và tiền thắng/thua khi ván đã quyết toán.
        Tự làm mới mỗi 5 giây.
      </p>
      <div className="table-wrap reveal d3">
        <table className="tbl">
          <thead>
            <tr>
              <th>Ván</th>
              <th>Lúc</th>
              <th>Game</th>
              <th>Cần gạt</th>
              <th>Đạt</th>
              <th>Các ghế (hạng · sức bài · thắng/thua)</th>
            </tr>
          </thead>
          <tbody>
            {(page?.steered ?? []).map((r) => (
              <tr key={r.roundId}>
                <td className="num">{r.roundId}</td>
                <td className="muted-sm">{time(r.at)}</td>
                <td>{GAMES[r.gameId] ?? r.gameId}</td>
                <td>{goalName(r.gameId, r.goal)}<div className="muted-sm">{r.candidates} bộ chia</div></td>
                <td><span className={`pill ${r.reached ? 'ok' : 'fail'}`}>{r.reached ? 'Đạt' : 'Không đạt'}</span></td>
                <td>
                  {r.seats.map((s) => (
                    <div key={s.seat} style={{ whiteSpace: 'nowrap' }}>
                      <span className={`tag ${RANKS[s.rank]?.cls ?? 'user'}`}>hạng {s.rank}</span>{' '}
                      {s.username ?? `#${s.playerId}`} · <span className="muted-sm">{money(s.strength)}</span>
                      {s.net !== null ? (
                        <b style={{ marginLeft: '.4rem', color: s.net > 0 ? 'var(--success)' : s.net < 0 ? 'var(--danger)' : undefined }}>
                          {s.net > 0 ? '+' : ''}{money(s.net)}
                        </b>
                      ) : r.roundStatus === 1 ? <span className="muted-sm"> · đang chơi</span> : null}
                    </div>
                  ))}
                </td>
              </tr>
            ))}
            {page !== null && page.steered.length === 0 ? <tr><td colSpan={6} className="tbl-empty">Chưa có ván nào bị can thiệp.</td></tr> : null}
          </tbody>
        </table>
      </div>
    </>
  )
}

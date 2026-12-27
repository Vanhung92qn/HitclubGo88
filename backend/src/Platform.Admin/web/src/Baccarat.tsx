import { createContext, useContext, useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import * as R from './baccaratRoads'
import './baccarat.css'

// Chỉnh cầu — Baccarat, ONE page a VERSION by the gid it is given (420 Kim Tài, 2420 Classic — the gen-B portals' ktrng_3997;
// Games.Baccarat.BaccaratVariants, docs/THIET-KE-BACCARAT.md §4.11; Sicbo.tsx does the same). The live table as the game lays
// it out — the phases, both hands (face down until the bets close: the board never gives a card before it, V152), the five
// boxes with their real money — beside the set result: a CLASS of coup (who wins, a pair on each hand or not) laid at the next
// close, with what each of the twelve classes would leave the house on the money on the table; then the roads exactly as the
// client draws them (baccaratRoads.ts), the real bettors and the last rounds.
const POLL_MS = 2000
const TICK_MS = 500
const HISTORY_SHOWN = 12
const NOTE_MAX = 500

const TITLES: Record<number, string> = { 420: 'Baccarat Kim Tài', 2420: 'Baccarat' }
// 🔴 The rates every number on this page is reckoned by — the odds under a box, the twelve classes' grid, what the house
// would keep — are the VERSION's (Games.Baccarat.BaccaratVariants.PaytableOf). A gid with no table here gets no page rather
// than another version's figures: a steer chosen by numbers that are not this game's is a steer the owner did not make
// (CLAUDE.md rule 20 — no default on the money path). AdminPaytableTests holds the two tables to Games.Baccarat.Paytable.
const PAYS: Record<number, R.Paytable> = { 420: R.PAYS_KIM_TAI, 2420: R.PAYS_CLASSIC }
function paysOf(gameId: number): R.Paytable {
  const pays = PAYS[gameId]
  if (pays === undefined) {
    throw new Error(`Baccarat ${gameId}: this page has no paytable for that version.`)
  }

  return pays
}
// The pictures: the FAMILY's folder below (Kim Tài's, cut from its client), with a version's own laid over it where that
// version has its own (public/baccarat-classic/SOURCES.md: Classic's five felt words and its road marks, cut from
// ktek_rng_3997). Everything else — the cards, the chips, the avatars, the badges — is the family's, and the page keeps the
// panel's own colours: no version wraps it in its game's skin (the owner has said so). A version's gate colours come from
// .bac.v<gid> in baccarat.css.
const ART = '/baccarat/'
const SKINS: Record<number, { folder: string; own: ReadonlySet<string> }> = {
  2420: {
    folder: '/baccarat-classic/',
    own: new Set([
      'tu_player.png', 'tu_banker.png', 'tu_tie.png', 'tu_ppair.png', 'tu_bpair.png',
      'ball_player.png', 'ball_banker.png', 'ball_tie.png',
      'circle_player.png', 'circle_banker.png', 'circle_pair.png', 'dot_player.png', 'dot_banker.png',
      'ic_slash_player.png', 'ic_slash_banker.png', 'ic_slash_tie.png',
      'ic_triangle_player.png', 'ic_triangle_banker.png', 'ic_triangle_tie.png',
    ]),
  },
}
type Art = (name: string) => string
const FAMILY_ART: Art = (name) => `${ART}${name}.png`
function artOf(gameId: number): Art {
  const skin = SKINS[gameId]
  return skin === undefined ? FAMILY_ART : (name) => (skin.own.has(`${name}.png`) ? skin.folder + `${name}.png` : `${ART}${name}.png`)
}
// Which version's pictures the tree below draws with: the page puts its own in (one page a version, remounted by key).
const ArtContext = createContext<Art>(FAMILY_ART)
function useArt(): Art {
  return useContext(ArtContext)
}

/** A gate's "1 ăn N" as the client writes it (DynamicPayout3971.ts): the whole return of a winning stake, by this version's table. */
function multipleOf(units: number): string {
  return String(units / 10_000)
}

type Toast = { id: number; kind: 'ok' | 'err' | 'info'; text: string; leaving?: boolean }
type Table = api.BaccaratTable
type Round = NonNullable<Table['round']>

/** The boxes as the felt lays them out, left to right, with the client's art; the odds are the version's (multipleOf). */
const BOXES: ReadonlyArray<{ gate: number; cls: string; art: string; name: string; pays: (p: R.Paytable) => number }> = [
  { gate: R.GATE_PLAYER_PAIR, cls: 'pair', art: 'tu_ppair', name: 'Con đôi', pays: (p) => p.pair },
  { gate: R.GATE_PLAYER, cls: 'player', art: 'tu_player', name: 'Con', pays: (p) => p.player },
  { gate: R.GATE_TIE, cls: 'tie', art: 'tu_tie', name: 'Hoà', pays: (p) => p.tie },
  { gate: R.GATE_BANKER, cls: 'banker', art: 'tu_banker', name: 'Cái', pays: (p) => p.banker },
  { gate: R.GATE_BANKER_PAIR, cls: 'pair', art: 'tu_bpair', name: 'Cái đôi', pays: (p) => p.pair },
]

const SIDES: Record<R.Side, { cls: 'player' | 'banker' | 'tie'; name: string; ball: string; win: string }> = {
  1: { cls: 'player', name: 'Con', ball: 'ball_player', win: 'Con thắng' },
  2: { cls: 'banker', name: 'Cái', ball: 'ball_banker', win: 'Cái thắng' },
  3: { cls: 'tie', name: 'Hoà', ball: 'ball_tie', win: 'Hoà' },
}

const STEPS: ReadonlyArray<string> = ['Chuẩn bị', 'Đặt cược', 'Khoá', 'Lật bài', 'Trả thưởng']

// Identity label → its tag, as the player directory and the Tài Xỉu board show them.
const LABELS: Record<number, { name: string; cls: string }> = {
  1: { name: 'USER', cls: 'user' },
  2: { name: 'BOT', cls: 'bot' },
  3: { name: 'CROWD', cls: 'crowd' },
  5: { name: 'ADMIN', cls: 'admin' },
  6: { name: 'TEST', cls: 'test' },
  7: { name: 'VIP', cls: 'vip' },
}

function money(n: number): string {
  return n.toLocaleString('vi-VN')
}

function signed(n: number): string {
  return (n > 0 ? '+' : n < 0 ? '−' : '') + money(Math.abs(n))
}

/** A compact amount for the twelve-class grid: 1,2tr · 340k · 2,1 tỷ. */
function short(n: number): string {
  const sign = n > 0 ? '+' : n < 0 ? '−' : ''
  const a = Math.abs(n)
  const fmt = (v: number, digits: number): string => v.toLocaleString('vi-VN', { maximumFractionDigits: digits })
  if (a >= 1e9) return `${sign}${fmt(a / 1e9, 2)} tỷ`
  if (a >= 1e6) return `${sign}${fmt(a / 1e6, a >= 1e8 ? 0 : 1)}tr`
  if (a >= 1e3) return `${sign}${fmt(a / 1e3, 0)}k`
  return `${sign}${a}`
}

function describe(cls: R.CoupClass): string {
  return [SIDES[cls.winner].win, cls.playerPair ? 'Con đôi' : null, cls.bankerPair ? 'Cái đôi' : null].filter(Boolean).join(' + ')
}

function ago(iso: string, now: number): string {
  const s = Math.max(0, Math.round((now - Date.parse(iso)) / 1000))
  if (s < 60) return `${s} giây trước`
  if (s < 3600) return `${Math.floor(s / 60)} phút trước`
  return `${Math.floor(s / 3600)} giờ trước`
}

/** Where the round stands at `now` (the database's clock): its phase on the rail, its window, and what is shown for it. */
function phaseOf(round: Round, now: number): { index: number; from: number; to: number; waiting: boolean; voided: boolean } {
  const times = [round.opensAt, round.bettingAt, round.closesAt, round.revealsAt, round.settlesAt, round.endsAt].map((t) => Date.parse(t))
  if (round.status === 4 || round.status === 5) {
    return { index: 2, from: times[2], to: times[2], waiting: false, voided: true }
  }
  let index = times.findIndex((t, i) => i > 0 && now < t) - 1
  if (index < 0) {
    index = now < times[0] ? 0 : 5
  }
  // The status bounds it, as the table tells it (BaccaratNarration.Shown): an open round past its close is locking; a closed
  // one shows its result until it is settled.
  if (round.status === 1 && index > 2) index = 2
  if (round.status === 2 && index > 3) index = 3
  if (index >= 5) {
    return { index: 4, from: times[5], to: times[5], waiting: true, voided: false }
  }
  return { index, from: times[index], to: times[index + 1], waiting: false, voided: false }
}

export default function Baccarat({ gameId, onExpired }: { gameId: number; onExpired: () => void }): ReactNode {
  const title = TITLES[gameId] ?? `Baccarat ${gameId}`
  const pays = paysOf(gameId)
  const art = useMemo(() => artOf(gameId), [gameId])
  const [table, setTable] = useState<Table | null>(null)
  const [loaded, setLoaded] = useState(false)
  const [offset, setOffset] = useState(0)
  const [now, setNow] = useState(() => Date.now())
  const [winner, setWinner] = useState<R.Side | 0>(0)
  const [playerPair, setPlayerPair] = useState(false)
  const [bankerPair, setBankerPair] = useState(false)
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)
  const [toasts, setToasts] = useState<Toast[]>([])
  const toastId = useRef(0)
  const picked = useRef(false)

  useEffect(() => {
    let alive = true
    async function tick(): Promise<void> {
      const asked = Date.now()
      const r = await api.getBaccaratTable(gameId)
      if (!alive) {
        return
      }
      if (r.ok) {
        // The database's clock, as the countdowns run on it: its now, half the round trip later.
        setOffset(Date.parse(r.value.now) - (asked + Date.now()) / 2)
        setTable(r.value)
        setLoaded(true)
        if (!picked.current && r.value.pending) {
          setWinner(r.value.pending.winner as R.Side)
          setPlayerPair(r.value.pending.playerPair)
          setBankerPair(r.value.pending.bankerPair)
        }
        picked.current = true
      } else if (r.status === 401) {
        onExpired()
      }
    }
    void tick()
    const h = window.setInterval(() => void tick(), POLL_MS)
    return () => {
      alive = false
      window.clearInterval(h)
    }
  }, [reload, gameId, onExpired])

  useEffect(() => {
    const h = window.setInterval(() => setNow(Date.now()), TICK_MS)
    return () => window.clearInterval(h)
  }, [])

  function toast(kind: Toast['kind'], text: string): void {
    const id = (toastId.current += 1)
    setToasts((list) => [...list, { id, kind, text }])
    window.setTimeout(() => setToasts((list) => list.map((t) => (t.id === id ? { ...t, leaving: true } : t))), 3400)
    window.setTimeout(() => setToasts((list) => list.filter((t) => t.id !== id)), 3700)
  }

  const clock = now + offset
  const round = table?.round ?? null
  const phase = round ? phaseOf(round, clock) : null
  const outcome = round?.playerCards && round.bankerCards ? R.outcomeOf(round.playerCards, round.bankerCards) : null
  const stakes = useMemo(() => new Map((table?.gates ?? []).map((g) => [g.gate, g.stake])), [table])
  const gatePlayers = (gate: number): number => table?.gates.find((g) => g.gate === gate)?.players ?? 0
  const totalStake = [...stakes.values()].reduce((s, v) => s + v, 0)
  const results = useMemo(() => [...(table?.history ?? [])].reverse().map((h) => R.outcomeOf(h.playerCards, h.bankerCards)), [table])
  const roads = useMemo(() => R.roadsOf(results), [results])
  const stats = useMemo(() => R.statisticsOf(results), [results])
  const askPlayer = useMemo(() => R.askNext(results, R.PLAYER), [results])
  const askBanker = useMemo(() => R.askNext(results, R.BANKER), [results])
  const nets = R.CLASSES.map((c) => ({ cls: c, net: R.houseNet(stakes, c, pays) }))
  const most = Math.max(...nets.map((n) => n.net))
  const least = Math.min(...nets.map((n) => n.net))
  const spread = Math.max(Math.abs(most), Math.abs(least), 1)
  const best = totalStake > 0 ? nets.find((n) => n.net === most)?.cls ?? null : null
  const chosen: R.CoupClass | null = winner === 0 ? null : { winner, playerPair, bankerPair }
  const lastSide = results.length > 0 ? [...results].reverse().find((r) => r.winner !== R.TIE)?.winner ?? null : null
  const pending = table?.pending ?? null
  const open = round?.status === 1
  const live = round !== null && (round.status === 1 || round.status === 2)
  const countdown = phase && !phase.waiting && !phase.voided ? Math.max(0, Math.ceil((phase.to - clock) / 1000)) : null
  const leftShare = phase && phase.to > phase.from ? Math.max(0, Math.min(1, (phase.to - clock) / (phase.to - phase.from))) : 0
  const winning = outcome ? winningGates(outcome) : null
  const early = outcome !== null && round !== null && clock < Date.parse(round.revealsAt)

  function choose(cls: R.CoupClass): void {
    setWinner(cls.winner)
    setPlayerPair(cls.playerPair)
    setBankerPair(cls.bankerPair)
  }

  async function setCau(): Promise<void> {
    if (chosen === null) return
    setBusy(true)
    const r = await api.setBaccaratResult(gameId, chosen.winner, chosen.playerPair, chosen.bankerPair, note.trim() === '' ? null : note.trim())
    setBusy(false)
    if (r.ok) { toast('ok', `Đã đặt cầu: ${describe(chosen)} — áp lúc chốt cược ${open ? `ván #${round?.gn}` : 'ván kế tiếp'}.`); setNote(''); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else if (r.error === 'disabled') toast('err', 'Chỉ đặt được khi đăng ký đóng.')
    else if (r.error === 'forbidden') toast('err', 'Cần quyền Super Admin.')
    else toast('err', 'Không đặt được cầu.')
  }

  async function clearCau(): Promise<void> {
    setBusy(true)
    const r = await api.clearBaccaratResult(gameId)
    setBusy(false)
    if (r.ok) { toast('info', 'Đã huỷ cầu chờ.'); setReload((x) => x + 1) }
    else if (r.status === 401) onExpired()
    else toast('err', 'Không huỷ được.')
  }

  return (
    <ArtContext.Provider value={art}>
    <div className={`bac v${gameId}`}>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">{title} — chỉnh cầu</h1>
          <p className="page-sub reveal d1">
            Bàn đang chạy, tiền thật từng tụ và cầu như người chơi thấy. Đặt cầu theo bên thắng và đôi: áp lúc chốt cược, bài vẫn chia đúng luật.
          </p>
        </div>
        <div className="page-actions reveal d2">
          <span className="bac-head-meta">
            {live ? <span className="live"><span className="live-dot" />LIVE</span> : null}
            <span className="bac-gn"><small>Phiên</small>#{round?.gn ?? '—'}</span>
          </span>
        </div>
      </div>

      <div className="bac-top">
        <div className="bac-left">
        {/* The felt */}
        <div className="bac-felt reveal d2">
          <div className="bac-rail-row">
            <div className="bac-rail" aria-label="Pha của ván">
              {STEPS.map((name, i) => {
                const state = !phase ? '' : phase.voided ? (i < 2 ? 'done' : '') : i < phase.index || (phase.waiting && i === 4) ? 'done' : i === phase.index ? 'now' : ''
                return (
                  <span key={name} style={{ display: 'contents' }}>
                    {i > 0 ? <span className={`bac-link${phase && (phase.waiting || i <= phase.index) && !phase.voided ? ' done' : ''}`} /> : null}
                    <span className={`bac-step ${state}`}><i /><span>{name}</span></span>
                  </span>
                )
              })}
            </div>
            <Clock seconds={countdown} share={leftShare} idle={!round ? 'Chờ' : phase?.voided ? 'Huỷ' : phase?.waiting ? 'Chờ' : null} />
          </div>

          <div className="bac-hands">
            <HandView side={R.PLAYER} hand={outcome?.player ?? null} outcome={outcome} />
            <div className="bac-vs">
              <Medal round={round} outcome={outcome} phase={phase} loaded={loaded} />
              {round?.steered && outcome ? <span className="bac-steered" title="Lúc chốt cược, cầu đã đặt bộ bài khác: MD5 công bố đầu ván không khớp với ván này.">✦ Đã lái</span> : null}
              {early && round ? <span className="bac-early">Người chơi chưa thấy — lật lúc {new Date(Date.parse(round.revealsAt) - offset).toLocaleTimeString('vi-VN')}</span> : null}
            </div>
            <HandView side={R.BANKER} hand={outcome?.banker ?? null} outcome={outcome} />
          </div>

          <div className="bac-boxes">
            {BOXES.map((box, i) => {
              const stake = stakes.get(box.gate) ?? 0
              const state = !winning ? '' : winning.won.has(box.gate) ? ' win' : winning.refunded.has(box.gate) ? '' : ' lose'
              return (
                <div key={box.gate} className={`bac-box ${box.cls} pos-${i}${state}`}>
                  <img className="bac-box-label" src={art(box.art)} alt={box.name} />
                  <div className="bac-box-odds">
                    {winning?.won.has(box.gate) ? <span className="bac-box-flag">Thắng</span> : winning?.refunded.has(box.gate) ? <span className="bac-box-flag refund">Hoàn</span> : null}
                    1 ăn {multipleOf(box.pays(pays))}
                  </div>
                  <div className="bac-box-stake num" title={money(stake)}>{money(stake)}</div>
                  <div className="bac-box-people"><PeopleIcon /> {gatePlayers(box.gate)}</div>
                  <div className="bac-box-share"><i style={{ width: `${totalStake > 0 ? Math.round((stake / totalStake) * 100) : 0}%` }} /></div>
                </div>
              )
            })}
          </div>

          <div className="bac-felt-foot">
            <span>Tiền thật <b>{money(totalStake)}</b></span>
            <span className="sep" />
            <span><b>{round?.players ?? 0}</b> người chơi thật</span>
            {round ? (<><span className="sep" /><span title={round.md5}>MD5 <span className="md5">{round.md5.slice(0, 10)}…</span></span></>) : null}
            <span className="sep" />
            <span>Bàn ảo không tính</span>
          </div>
        </div>

        {/* The real bettors */}
        <div className="card card-pad reveal d3 bac-bettors">
          <div className="card-head">
            <h3>Người cược thật</h3>
            <span className="sub">{round ? `ván #${round.gn} · ${table?.bettors.length ?? 0} người` : '—'}</span>
          </div>
          <div className="table-wrap">
            <table className="tbl compact">
              <thead>
                <tr>
                  <th>Người chơi · IP</th>
                  <th className="num">Số dư</th>
                  <th>Cược</th>
                  <th className="num">Tổng</th>
                  <th className="num">Ván này</th>
                  <th className="num">Lãi/lỗ trọn đời</th>
                </tr>
              </thead>
              <tbody>
                {(table?.bettors ?? []).length === 0 ? (
                  <tr><td colSpan={6} className="tbl-empty">Chưa có người chơi thật cược ván này.</td></tr>
                ) : (
                  (table?.bettors ?? []).map((b) => (
                    <tr key={b.id}>
                      <td>
                        <div className="nmcell">
                          <span className={`tag ${LABELS[b.effLabel]?.cls ?? 'user'}`}>{LABELS[b.effLabel]?.name ?? 'USER'}</span>
                          <span className="u" title={b.name}>{b.username}</span>
                        </div>
                        <span className="ipcell">{b.ip ?? 'chưa có IP'}</span>
                      </td>
                      <td className="num">{money(b.balance)}</td>
                      <td>
                        <span className="bac-bets">
                          {BOXES.filter((box) => (b.gates.find((g) => g.gate === box.gate)?.stake ?? 0) > 0).map((box) => (
                            <span key={box.gate} className={`bac-bet ${box.cls}`}>{box.name} <b>{money(b.gates.find((g) => g.gate === box.gate)?.stake ?? 0)}</b></span>
                          ))}
                        </span>
                      </td>
                      <td className="num"><b>{money(b.stake)}</b></td>
                      <td className={`num ${b.returned === null ? '' : b.returned - b.stake >= 0 ? 'pnl-up' : 'pnl-dn'}`}>{b.returned === null ? '—' : signed(b.returned - b.stake)}</td>
                      <td className={`num ${b.pnl >= 0 ? 'pnl-up' : 'pnl-dn'}`}>{signed(b.pnl)}</td>
                    </tr>
                  ))
                )}
              </tbody>
            </table>
          </div>
        </div>
        </div>

        {/* The set result */}
        <div className="card card-pad bac-ctl reveal d3">
          <div className="bac-ctl-head">
            <h3>🎯 Chỉnh cầu</h3>
            <span className="bac-target">{open ? `áp lúc chốt cược ván #${round?.gn}` : 'áp lúc chốt cược ván kế tiếp'}</span>
          </div>

          {pending ? (
            <div className="bac-ticket">
              <Bead cls={{ winner: pending.winner as R.Side, playerPair: pending.playerPair, bankerPair: pending.bankerPair }} />
              <div className="bac-ticket-body">
                <span>Đang chờ: <b>{describe({ winner: pending.winner as R.Side, playerPair: pending.playerPair, bankerPair: pending.bankerPair })}</b></span>
                <span className="muted-sm">bởi {pending.createdBy} · {ago(pending.createdAt, clock)}{pending.note ? ` · “${pending.note}”` : ''}</span>
              </div>
              <button type="button" className="btn sm" disabled={busy} onClick={clearCau}>Huỷ</button>
            </div>
          ) : null}

          <div className="bac-section-label">Bên thắng</div>
          <div className="bac-pick3">
            {([R.PLAYER, R.TIE, R.BANKER] as R.Side[]).map((side) => (
              <button key={side} type="button" className={`bac-tile ${SIDES[side].cls}${winner === side ? ' on' : ''}`} onClick={() => setWinner(side)}>
                <img className="ball" src={art(SIDES[side].ball)} alt="" />
                <span className="bac-tile-name">{SIDES[side].name.toUpperCase()}</span>
                <span className="bac-tile-odds">
                  1 ăn {multipleOf(side === R.PLAYER ? pays.player : side === R.BANKER ? pays.banker : pays.tie)}
                  {side === R.TIE ? ' · hoàn Con/Cái' : ''}
                </span>
              </button>
            ))}
          </div>
          <div className="bac-pairs">
            <button type="button" className={`bac-toggle${playerPair ? ' on' : ''}`} onClick={() => setPlayerPair((v) => !v)}>
              <img src={art('circle_pair')} alt="" /> Con đôi <span className="sw" />
            </button>
            <button type="button" className={`bac-toggle${bankerPair ? ' on' : ''}`} onClick={() => setBankerPair((v) => !v)}>
              <img src={art('circle_pair')} alt="" /> Cái đôi <span className="sw" />
            </button>
          </div>

          <div className="bac-proj">
            {chosen ? <Bead cls={chosen} /> : <span className="bac-points unknown" style={{ color: 'var(--text-faint)' }}>?</span>}
            <div className="bac-proj-main">
              <div className="bac-proj-label">Nhà cái dự tính trên tiền thật đang có</div>
              <div className={`bac-proj-value${chosen ? (R.houseNet(stakes, chosen, pays) >= 0 ? ' up' : ' dn') : ''}`}>
                {chosen ? signed(R.houseNet(stakes, chosen, pays)) : '—'}
              </div>
            </div>
            <div className="bac-proj-desc">{chosen ? describe(chosen) : 'Chưa chọn'}</div>
          </div>

          <div className="bac-section-label">12 kết quả · nhà cái lời / lỗ</div>
          <div className="bac-matrix">
            <span />
            <span className="mh">Không đôi</span>
            <span className="mh">Con đôi</span>
            <span className="mh">Cái đôi</span>
            <span className="mh">Cả hai</span>
            {([R.PLAYER, R.TIE, R.BANKER] as R.Side[]).map((side) => (
              <MatrixRow key={side} side={side} nets={nets.filter((n) => n.cls.winner === side)} spread={spread} chosen={chosen} best={best} actual={outcome ? R.classOf(outcome) : null} onPick={choose} />
            ))}
          </div>

          <div className="bac-quick">
            <button type="button" className="btn sm" disabled={best === null} title={best ? describe(best) : 'Chưa có tiền thật trên bàn'} onClick={() => best && choose(best)}>♛ Nhà lời nhất</button>
            <button type="button" className="btn sm" disabled={lastSide === null} onClick={() => lastSide && choose({ winner: lastSide, playerPair: false, bankerPair: false })}>
              ↻ Theo cầu{lastSide ? ` · ${SIDES[lastSide].name}` : ''}
            </button>
            <button type="button" className="btn sm" disabled={lastSide === null} onClick={() => lastSide && choose({ winner: lastSide === R.PLAYER ? R.BANKER : R.PLAYER, playerPair: false, bankerPair: false })}>
              ⇄ Bẻ cầu{lastSide ? ` · ${SIDES[lastSide === R.PLAYER ? R.BANKER : R.PLAYER].name}` : ''}
            </button>
          </div>

          <div className="bac-actions">
            <input className="input" maxLength={NOTE_MAX} placeholder="Ghi chú (không bắt buộc)" value={note} onChange={(e) => setNote(e.target.value)} />
            <button type="button" className="btn bac-go" disabled={busy || chosen === null} onClick={setCau}><span className="sheen" />Đặt cầu</button>
            {pending ? <button type="button" className="btn" disabled={busy} onClick={clearCau}>Huỷ cầu</button> : null}
          </div>
          <p className="bac-foot-note">
            Server xáo lại bài (RNG mật mã) tới khi ra đúng kết quả đã chọn, lúc chốt cược; ván bị lái có MD5 không khớp với mã công bố đầu ván. Chỉ áp khi đăng ký đóng. Cầu được ưu tiên hơn auto thua.
          </p>
        </div>
      </div>

      {/* The roads */}
      <div className="card card-pad reveal d3" style={{ marginTop: '1rem' }}>
        <div className="bac-roads-head">
          <h3>Soi cầu</h3>
          <span className="muted-sm">{stats.rounds} ván gần nhất · như popup thống kê của game</span>
          <div className="bac-stats">
            <span className="bac-stat"><img src={art('ball_player')} alt="" />Con <b>{stats.player}</b></span>
            <span className="bac-stat"><img src={art('ball_banker')} alt="" />Cái <b>{stats.banker}</b></span>
            <span className="bac-stat"><img src={art('ball_tie')} alt="" />Hoà <b>{stats.tie}</b></span>
            <span className="bac-stat"><img src={art('circle_pair')} alt="" />Con đôi <b>{stats.playerPair}</b> · Cái đôi <b>{stats.bankerPair}</b></span>
            <span className="bac-stat">Tự nhiên <b>{stats.natural}</b></span>
            {stats.streak ? <span className="bac-stat streak">{SIDES[stats.streak.side].name} {stats.streak.length > 1 ? `bệt ${stats.streak.length}` : 'vừa ra'}{stats.longest && stats.longest.length > stats.streak.length ? ` · dài nhất ${SIDES[stats.longest.side].name} ${stats.longest.length}` : ''}</span> : null}
          </div>
        </div>
        <div className="bac-ratio" aria-hidden>
          <i className="p" style={{ width: `${pct(stats.player, stats.rounds)}%` }} />
          <i className="t" style={{ width: `${pct(stats.tie, stats.rounds)}%` }} />
          <i className="b" style={{ width: `${pct(stats.banker, stats.rounds)}%` }} />
        </div>

        {results.length === 0 ? <div className="bac-empty">Chưa có ván nào đã trả thưởng.</div> : (
          <>
            <div className="bac-road-grid">
              <div className="bac-road">
                <div className="bac-road-title">Bảng hạt</div>
                <div className="bac-scroll">
                  <div className="bac-grid bead" style={{ gridTemplateColumns: `repeat(${R.SIZES.bead.columns}, var(--cell))` }}>
                    {roads.bead.map((cell, i) => (
                      <span key={i} style={{ gridRow: cell.row + 1, gridColumn: cell.column + 1 }} title={titleOf(cell.result)}>
                        <img src={art(SIDES[cell.result.winner].ball)} alt="" />
                        <b className="pts">{cell.result.winner === R.BANKER ? cell.result.banker.points : cell.result.player.points}</b>
                        {cell.result.banker.pair ? <i className="bp" /> : null}
                        {cell.result.player.pair ? <i className="pp" /> : null}
                        {cell.result.natural ? <i className="nat">★</i> : null}
                        {i === roads.bead.length - 1 ? <img className="newest" src={art('ball_light')} alt="" /> : null}
                      </span>
                    ))}
                  </div>
                </div>
              </div>
              <div className="bac-road">
                <div className="bac-road-title">Cầu lớn</div>
                <div className="bac-scroll">
                  <div className="bac-grid" style={{ gridTemplateColumns: `repeat(${R.SIZES.big.columns}, var(--cell))` }}>
                    {roads.big.map((cell, i) => {
                      const bankerPairShown = (cell.result?.banker.pair ?? false) || cell.ties.some((t) => t.banker.pair)
                      const playerPairShown = (cell.result?.player.pair ?? false) || cell.ties.some((t) => t.player.pair)
                      return (
                        <span key={i} style={{ gridRow: cell.row + 1, gridColumn: cell.column + 1 }} title={cell.result ? titleOf(cell.result) : `${cell.ties.length} Hoà`}>
                          {cell.result ? <img src={art(cell.result.winner === R.PLAYER ? 'circle_player' : 'circle_banker')} alt="" /> : null}
                          {cell.ties.length > 0 ? <img className="slash" src={art('ic_slash_tie')} alt="" /> : null}
                          {cell.ties.length > 1 ? <b className="ties">{cell.ties.length}</b> : null}
                          {bankerPairShown ? <i className="bp" /> : null}
                          {playerPairShown ? <i className="pp" /> : null}
                        </span>
                      )
                    })}
                  </div>
                </div>
              </div>
            </div>

            <div className="bac-road-grid small4">
              <div className="bac-road">
                <div className="bac-road-title">Cầu điểm</div>
                <div className="bac-scroll">
                  <div className="bac-grid" style={{ gridTemplateColumns: `repeat(${R.SIZES.score.columns}, var(--cell))` }}>
                    {roads.score.map((cell, i) => {
                      const won = cell.result.winner === R.BANKER ? cell.result.banker.points : cell.result.player.points
                      const lost = cell.result.winner === R.BANKER ? cell.result.player.points : cell.result.banker.points
                      return (
                        <span key={i} style={{ gridRow: cell.row + 1, gridColumn: cell.column + 1 }} title={titleOf(cell.result)}>
                          <img className="tri" src={art(cell.result.winner === R.PLAYER ? 'ic_triangle_player' : cell.result.winner === R.BANKER ? 'ic_triangle_banker' : 'ic_triangle_tie')} alt="" />
                          <span className="score">{won}{cell.result.winner === R.TIE ? null : <small>{lost}</small>}</span>
                        </span>
                      )
                    })}
                  </div>
                </div>
              </div>
              <MarkRoad title="Mắt to" cells={roads.bigEye} columns={R.SIZES.bigEye.columns} art={{ red: 'circle_banker', blue: 'circle_player' }} />
              <MarkRoad title="Cầu nhỏ" cells={roads.small} columns={R.SIZES.small.columns} art={{ red: 'ball_banker', blue: 'ball_player' }} />
              <MarkRoad title="Gián" cells={roads.cockroach} columns={R.SIZES.cockroach.columns} art={{ red: 'ic_slash_banker', blue: 'ic_slash_player' }} />
            </div>

            <div className="bac-ask" title="Ô mỗi cầu phụ sẽ thêm nếu ván tới ra Con / Cái">
              <span className="h">Hỏi cầu</span>
              <span className="h">Mắt to</span>
              <span className="h">Cầu nhỏ</span>
              <span className="h">Gián</span>
              <span className="who player">Nếu Con</span>
              <AskMark mark={askPlayer.bigEye} red="circle_banker" blue="circle_player" />
              <AskMark mark={askPlayer.small} red="ball_banker" blue="ball_player" />
              <AskMark mark={askPlayer.cockroach} red="ic_slash_banker" blue="ic_slash_player" />
              <span className="who banker">Nếu Cái</span>
              <AskMark mark={askBanker.bigEye} red="circle_banker" blue="circle_player" />
              <AskMark mark={askBanker.small} red="ball_banker" blue="ball_player" />
              <AskMark mark={askBanker.cockroach} red="ic_slash_banker" blue="ic_slash_player" />
            </div>
          </>
        )}
      </div>

      {/* The last rounds */}
      <div className="card card-pad reveal d4" style={{ marginTop: '1rem' }}>
        <div className="card-head">
          <h3>Lịch sử ván</h3>
          <span className="sub">{HISTORY_SHOWN} ván gần nhất</span>
        </div>
        {(table?.history ?? []).length === 0 ? <div className="bac-empty">Chưa có.</div> : (
          <div className="bac-tickets">
            {(table?.history ?? []).slice(0, HISTORY_SHOWN).map((h) => {
              const o = R.outcomeOf(h.playerCards, h.bankerCards)
              return (
                <div key={h.gn} className={`bac-hist ${SIDES[o.winner].cls}`}>
                  <div className="bac-hist-top">
                    <span className="gn">#{h.gn}</span>
                    <span className="who">{SIDES[o.winner].win.toUpperCase()}</span>
                  </div>
                  <div className="bac-hist-hands">
                    <span className="bac-hist-hand">{h.playerCards.map((c, i) => <MiniCard key={i} card={c} />)}</span>
                    <span className="bac-hist-score"><span className="p">{o.player.points}</span> : <span className="b">{o.banker.points}</span></span>
                    <span className="bac-hist-hand banker">{h.bankerCards.map((c, i) => <MiniCard key={i} card={c} />)}</span>
                  </div>
                  <div className="bac-hist-tags">
                    {o.player.pair ? <span className="pair">Con đôi</span> : null}
                    {o.banker.pair ? <span className="pair">Cái đôi</span> : null}
                    {o.natural ? <span className="nat">Tự nhiên</span> : null}
                    {h.steered ? <span className="steer">Đã lái</span> : null}
                  </div>
                </div>
              )
            })}
          </div>
        )}
      </div>

      <div className="toasts">
        {toasts.map((t) => <div key={t.id} className={`toast ${t.kind}${t.leaving ? ' leaving' : ''}`}>{t.text}</div>)}
      </div>
    </div>
    </ArtContext.Provider>
  )
}

/** The gates a coup wins, and those it gives back (a tie: Con and Cái). */
function winningGates(outcome: R.Outcome): { won: Set<number>; refunded: Set<number> } {
  const won = new Set<number>([outcome.winner === R.PLAYER ? R.GATE_PLAYER : outcome.winner === R.BANKER ? R.GATE_BANKER : R.GATE_TIE])
  if (outcome.player.pair) won.add(R.GATE_PLAYER_PAIR)
  if (outcome.banker.pair) won.add(R.GATE_BANKER_PAIR)
  return { won, refunded: outcome.winner === R.TIE ? new Set([R.GATE_PLAYER, R.GATE_BANKER]) : new Set() }
}

function pct(part: number, whole: number): number {
  return whole > 0 ? Math.round((part / whole) * 1000) / 10 : 0
}

function titleOf(o: R.Outcome): string {
  return `${SIDES[o.winner].win} · Con ${o.player.points} – Cái ${o.banker.points}${o.player.pair ? ' · Con đôi' : ''}${o.banker.pair ? ' · Cái đôi' : ''}${o.natural ? ' · tự nhiên' : ''}`
}

function Clock({ seconds, share, idle }: { seconds: number | null; share: number; idle: string | null }): ReactNode {
  const radius = 27
  const length = 2 * Math.PI * radius
  return (
    <div className={`bac-clock${idle ? ' idle' : ''}`} aria-label={idle ?? `còn ${seconds ?? 0} giây`}>
      <svg viewBox="0 0 62 62" aria-hidden>
        <circle className="track" cx="31" cy="31" r={radius} />
        <circle className="left" cx="31" cy="31" r={radius} strokeDasharray={length} strokeDashoffset={idle ? length : length * (1 - share)} />
      </svg>
      <b>{idle ?? `${seconds ?? 0}`}</b>
    </div>
  )
}

function Medal({ round, outcome, phase, loaded }: {
  round: Round | null
  outcome: R.Outcome | null
  phase: ReturnType<typeof phaseOf> | null
  loaded: boolean
}): ReactNode {
  if (!round) return <div className="bac-medal">{loaded ? 'Chờ ván' : '…'}</div>
  if (phase?.voided) return <div className="bac-medal void">Ván huỷ<br />hoàn tiền</div>
  if (outcome) {
    const side = SIDES[outcome.winner]
    return (
      <div className={`bac-medal ${side.cls}`}>
        <span>{side.win}<b>{outcome.player.points} : {outcome.banker.points}</b></span>
      </div>
    )
  }
  return (
    <div className="bac-medal vs">
      <span>VS<small>{phase && phase.index <= 1 ? 'bài úp' : 'đang chốt'}</small></span>
    </div>
  )
}

function HandView({ side, hand, outcome }: { side: typeof R.PLAYER | typeof R.BANKER; hand: R.Hand | null; outcome: R.Outcome | null }): ReactNode {
  const art = useArt()
  const meta = SIDES[side]
  const state = !outcome ? '' : outcome.winner === side ? ' win' : outcome.winner === R.TIE ? ' tie' : ''
  return (
    <div className={`bac-hand ${meta.cls}${state}`}>
      <div className="bac-hand-head">
        <img className="bac-hand-label" src={art(side === R.PLAYER ? 'tu_player' : 'tu_banker')} alt={meta.name} />
        <span className={`bac-points${hand ? '' : ' unknown'}`}>{hand ? hand.points : '?'}</span>
        <span className="bac-tags">
          {hand && hand.twoCardPoints >= 8 ? <span className="bac-chip natural">Tự nhiên</span> : null}
          {hand?.pair ? <span className="bac-chip pair">Đôi</span> : null}
        </span>
      </div>
      <div className="bac-cards">
        {hand
          ? [...hand.cards.map((c, i) => <CardFace key={`${c}-${i}`} card={c} third={i === 2} />), ...(hand.cards.length < 3 ? [<span key="slot" className="bac-card slot" />] : [])]
          : [<span key="a" className="bac-card back" />, <span key="b" className="bac-card back" />, <span key="c" className="bac-card slot" />]}
      </div>
    </div>
  )
}

function CardFace({ card, third }: { card: number; third: boolean }): ReactNode {
  const suit = R.SUITS[R.suitOf(card)]
  const rank = R.RANK_NAMES[R.rankOf(card) - 1]
  return (
    <span className={`bac-card${suit.red ? ' red' : ''}${third ? ' third' : ''}`} title={`${rank} ${suit.name}`}>
      <span className="r">{rank}</span>
      <span className="s">{suit.symbol}</span>
      <span className="c">{suit.symbol}</span>
    </span>
  )
}

function MiniCard({ card }: { card: number }): ReactNode {
  const suit = R.SUITS[R.suitOf(card)]
  return <span className={`bac-mini${suit.red ? ' red' : ''}`}>{R.RANK_NAMES[R.rankOf(card) - 1]}<small>{suit.symbol}</small></span>
}

/** A class drawn as a bead of the road: its winner's ball, a dot for each pair. */
function Bead({ cls }: { cls: R.CoupClass }): ReactNode {
  const art = useArt()
  return (
    <span className="bac-grid bead" style={{ display: 'inline-grid', gridTemplateColumns: 'var(--cell)', gridTemplateRows: 'var(--cell)', backgroundImage: 'none', flex: '0 0 auto' }}>
      <span>
        <img src={art(SIDES[cls.winner].ball)} alt="" />
        {cls.bankerPair ? <i className="bp" /> : null}
        {cls.playerPair ? <i className="pp" /> : null}
      </span>
    </span>
  )
}

function MatrixRow({ side, nets, spread, chosen, best, actual, onPick }: {
  side: R.Side
  nets: ReadonlyArray<{ cls: R.CoupClass; net: number }>
  spread: number
  chosen: R.CoupClass | null
  best: R.CoupClass | null
  actual: R.CoupClass | null
  onPick: (cls: R.CoupClass) => void
}): ReactNode {
  const art = useArt()
  return (
    <>
      <span className={`rh ${SIDES[side].cls}`}><img src={art(SIDES[side].ball)} alt="" />{SIDES[side].name.toUpperCase()}</span>
      {nets.map(({ cls, net }) => {
        const strength = Math.min(1, Math.abs(net) / spread)
        const background = net > 0 ? `rgba(var(--success-rgb), ${0.07 + 0.33 * strength})` : net < 0 ? `rgba(var(--danger-rgb), ${0.07 + 0.33 * strength})` : undefined
        const on = chosen !== null && R.sameClass(chosen, cls)
        const isBest = best !== null && R.sameClass(best, cls)
        const isActual = actual !== null && R.sameClass(actual, cls)
        return (
          <button
            key={`${cls.playerPair}-${cls.bankerPair}`}
            type="button"
            className={`bac-cell${on ? ' on' : ''}${isActual ? ' actual' : ''}`}
            style={{ background }}
            title={`${describe(cls)}: nhà cái ${signed(net)}${isActual ? ' — kết quả ván này' : ''}`}
            onClick={() => onPick(cls)}
          >
            {isBest ? <span className="crown">♛</span> : null}
            {short(net)}
          </button>
        )
      })}
    </>
  )
}

function MarkRoad({ title, cells, columns, art: icons }: {
  title: string
  cells: R.MarkCell[]
  columns: number
  art: { red: string; blue: string }
}): ReactNode {
  const art = useArt()
  return (
    <div className="bac-road">
      <div className="bac-road-title">{title}</div>
      <div className="bac-scroll">
        <div className="bac-grid mini" style={{ gridTemplateColumns: `repeat(${columns}, var(--cell))` }}>
          {cells.map((cell, i) => (
            <span key={i} style={{ gridRow: cell.row + 1, gridColumn: cell.column + 1 }}>
              <img src={art(icons[cell.result])} alt={cell.result === 'red' ? 'đỏ' : 'xanh'} />
            </span>
          ))}
        </div>
      </div>
    </div>
  )
}

function AskMark({ mark, red, blue }: { mark: R.Mark | null; red: string; blue: string }): ReactNode {
  const art = useArt()
  return <span className="mk">{mark ? <><img src={art(mark === 'red' ? red : blue)} alt="" />{mark === 'red' ? 'đỏ' : 'xanh'}</> : <span className="muted-sm">chưa đủ cầu</span>}</span>
}

function PeopleIcon(): ReactNode {
  return (
    <svg viewBox="0 0 24 24" aria-hidden="true">
      <path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2" />
      <circle cx="9" cy="7" r="4" />
      <path d="M23 21v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75" />
    </svg>
  )
}

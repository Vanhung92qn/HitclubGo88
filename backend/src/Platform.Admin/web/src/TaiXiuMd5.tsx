import { memo, useCallback, useEffect, useRef, useState } from 'react'
import type { MouseEvent as ReactMouseEvent, ReactNode } from 'react'
import * as api from './api'
import type { Md5Board, Md5Totals, TaiXiuRound } from './api'
import {
  Bettors, CLOSING_MS, CardHead, GateFigures, History, LiveMark, Net, Ratio, RoundDrawer, SIDE_NAMES, SetResult, ThreeDice, Toasts, Today,
  clamp, fmt, gateClass, sideOf, statusWords, streakOf, sum, useTaiXiu,
} from './taixiuParts'
import type { RoadRound, Side, TaiXiuPage } from './taixiuParts'
import './taixiumd5.css'

// Chỉnh cầu — Tài Xỉu MD5 (canonical id 2100; the gen-B clients' gid 101), shown only where /api/admin/portal-games names 2100
// (docs/cong/README.md §6). The round's md5 is what the page is built round: the players see it before the bets, and the string it was made
// from once the round has closed — then, and not before, here too, with the dice (V971). A set result or the auto-lose lays other dice in
// that string, and the md5 is no longer of it (the owner, 2026-12-14): the page says so where it happens. The house pays the game out of
// its capital, with no fund and no cap (the owner, 2026-12-17), and the game has no jackpot. The auto-lose is set on its own page alone.
const GID = 2100
// The host allows 60 requests a minute from an address: the page's round and day (taixiuParts.tsx) take 36, the house's book 8.
const HOUSE_POLL_MS = 8000

export default function TaiXiuMd5Page({ onExpired }: { onExpired: () => void }): ReactNode {
  const page = useTaiXiu(GID, onExpired, ' md5 của ván này sẽ không khớp rs.')
  const [drawer, setDrawer] = useState<number | null>(null)
  const { still } = page
  return (
    <div className={`tm txp${still ? ' calm' : ''}`}>
      <header className="page-head">
        <div>
          <h1 className="page-title">Chỉnh cầu Tài Xỉu MD5 <span className="txp-dim">#{GID}</span></h1>
          <p className="page-sub">
            Kết quả đặt trước áp cho <b>ván đang chạy</b>, khi ván khoá cược; md5 của ván đó sẽ <b>không khớp</b>. Nhà cái trả thưởng thẳng từ
            <b> vốn nhà cái</b>, không quỹ riêng, không trần. Auto thua chỉnh ở mục <b>Auto thua</b>.
          </p>
        </div>
        <LiveMark page={page} />
      </header>

      {page.missing ? <section className="txp-card"><p className="txp-empty">Cổng này không chạy Tài Xỉu MD5.</p></section> : (
        <>
          <Stage page={page} />
          <div className="tm-controls">
            <SetResult page={page} hint={<span className="tm-warn">Kết quả đặt (và auto thua) đổi xúc xắc trong chuỗi rs mà người chơi thấy lúc mở ván, nên md5 họ đã giữ không khớp chuỗi đó.</span>} />
            <House lastSid={page.last?.sid} still={still} onExpired={onExpired} />
          </div>
          <section className="txp-card" aria-label="Soi cầu">
            <Scores rounds={page.road} onPick={setDrawer} />
          </section>
          <Bettors page={page} after="Ván MD5 không cân cửa: cược giữ nguyên tới lúc trả thưởng." />
          <Today page={page} jackpot={false} />
          <History page={page} jackpot={false} onOpen={setDrawer} />
        </>
      )}

      {drawer !== null ? (
        <RoundDrawer key={drawer} gid={GID} sid={drawer} still={still} more={(r) => <StringLines round={r} />} onClose={() => setDrawer(null)} onExpired={onExpired} />
      ) : null}
      <Toasts list={page.toasts} />
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The stage
// ---------------------------------------------------------------------------------------------------------------------------------

function Stage({ page }: { page: TaiXiuPage }): ReactNode {
  const { shown, phase, dice, winner, still, leftMs } = page
  const strings = page.round ? page.live : page.last
  const closing = phase === 'bet' && leftMs <= CLOSING_MS
  return (
    <section className={`tm-stage ${phase}${closing ? ' closing' : ''}${winner !== null ? ` ${gateClass(winner)}` : ''}`} aria-label="Ván trên bàn">
      <div className="tm-strings">
        <div className="tm-line"><b className="tm-sid num">{shown ? `#${shown.sid}` : '—'}</b><span>md5, người chơi thấy trước khi cược</span></div>
        <Hash md5={strings?.md5 ?? null} page={page} />
        {strings?.rs ? <Decoded key={shown?.sid} rs={strings.rs} matches={strings.matches ?? null} still={still} /> : (
          <p className="tm-sealed">{phase === 'bet' ? 'Chuỗi rs và xúc xắc mở khi ván đóng cược.' : phase === 'void' ? 'Ván huỷ không mở chuỗi rs.' : ' '}</p>
        )}
      </div>
      <GateCard side={1} page={page} />
      <div className="tm-centre">
        <Lock page={page} />
        {phase === 'result' ? <ThreeDice key={shown?.sid} dice={dice} /> : null}
        <div className="tm-verdict">
          {winner !== null && dice ? <b className={gateClass(winner)}>{SIDE_NAMES[winner]} <span className="num">{dice.join('-')}</span></b> : null}
          <em>{statusWords(page)}</em>
        </div>
      </div>
      <GateCard side={2} page={page} />
      <Ratio gates={page.gates} />
    </section>
  )
}

// The md5's 32 characters: while bets are taken, as many are lit as there is time left, and a few of them flicker at every second.
function Hash({ md5, page }: { md5: string | null; page: TaiXiuPage }): ReactNode {
  const { phase, leftMs, part, still } = page
  const chars = (md5 ?? '').padEnd(32, '·').slice(0, 32).split('')
  const lit = phase === 'bet' ? Math.ceil(part * 32) : md5 === null ? 0 : 32
  const second = Math.ceil(leftMs / 1000)
  const flickers = (i: number): boolean => phase === 'bet' && !still && i < lit && (i * 7 + second * 11) % 32 < 7
  return (
    <div className="tm-hash" data-md5={md5 ?? undefined} role="img" aria-label={md5 === null ? 'Chưa có md5' : `md5 ${md5}`}>
      {[0, 8, 16, 24].map((from) => (
        <span key={from} className="tm-eight">
          {chars.slice(from, from + 8).map((c, i) => (
            <i key={i} className={`${from + i < lit ? 'lit' : ''}${flickers(from + i) ? ` flick${second % 2}` : ''}`}>{c}</i>
          ))}
        </span>
      ))}
    </div>
  )
}

const GLYPHS = 'abcdefghijklmnopqrstuvwxyz0123456789'

function noise(length: number): string {
  let s = ''
  for (let i = 0; i < length; i += 1) s += GLYPHS[Math.floor(Math.random() * GLYPHS.length)]
  return s
}

// The text found out from left to right, the rest of it still running.
function useDecode(text: string, still: boolean): string {
  const [shown, setShown] = useState(() => (still ? text : noise(text.length)))
  useEffect(() => {
    if (still) {
      setShown(text)
      return
    }
    const start = performance.now()
    let drawn = 0
    let frame = 0
    const step = (t: number): void => {
      const found = Math.floor(clamp((t - start - 200) / 1500, 0, 1) * text.length)
      if (found >= text.length) {
        setShown(text)
        return
      }
      if (t - drawn > 45) {
        drawn = t
        setShown(text.slice(0, found) + noise(text.length - found))
      }
      frame = requestAnimationFrame(step)
    }
    frame = requestAnimationFrame(step)
    return () => cancelAnimationFrame(frame)
  }, [text, still])
  return shown
}

// rs, '#<sid>{d1-d2-d3}<key>', and whether the md5 above is of it.
function Decoded({ rs, matches, still }: { rs: string; matches: boolean | null; still: boolean }): ReactNode {
  const text = useDecode(rs, still)
  const dice = rs.indexOf('{')
  const key = rs.indexOf('}') + 1
  return (
    <div className="tm-rs">
      <p role="img" aria-label={`rs ${rs}`}>
        <span className="who">{text.slice(0, dice)}<b>{text.slice(dice, key)}</b></span><span>{text.slice(key)}</span>
      </p>
      {matches === null ? null : <Match matches={matches} />}
    </div>
  )
}

function Match({ matches }: { matches: boolean }): ReactNode {
  return (
    <strong className={`tm-match ${matches ? 'yes' : 'no'}`}>
      <svg viewBox="0 0 16 16" aria-hidden="true"><path d={matches ? 'M3 8.5l3.2 3.2L13 5' : 'M4 4l8 8M12 4l-8 8'} /></svg>
      {matches ? 'md5 khớp rs' : 'md5 không khớp: xúc xắc đã bị đổi'}
    </strong>
  )
}

const RING = 2 * Math.PI * 56

// Shut over the seconds left while bets are taken, its shackle up over the total once the round has closed.
function Lock({ page }: { page: TaiXiuPage }): ReactNode {
  const { phase, dice, leftMs, part } = page
  const seconds = Math.ceil(leftMs / 1000)
  return (
    <svg className={`tm-lock${phase === 'result' ? ' opened' : ''}`} viewBox="0 0 120 120" role={phase === 'bet' ? 'timer' : 'img'}
      aria-label={phase === 'bet' ? `Còn ${seconds} giây` : dice ? `Tổng ${sum(dice)}` : 'Ổ khoá'}>
      <circle className="track" cx="60" cy="60" r="56" />
      {phase === 'bet' ? <circle className="left" cx="60" cy="60" r="56" strokeDasharray={RING} strokeDashoffset={RING * (1 - part)} transform="rotate(-90 60 60)" /> : null}
      <path className="shackle" d="M42 54V40a18 18 0 0 1 36 0v14" />
      <rect className="body" x="30" y="52" width="60" height="44" rx="8" />
      <text x="60" y="75" className="num">{phase === 'bet' ? seconds : phase === 'result' && dice ? sum(dice) : '·'}</text>
    </svg>
  )
}

function GateCard({ side, page }: { side: Side; page: TaiXiuPage }): ReactNode {
  return (
    <article className={`txp-gate ${gateClass(side)}${page.winner === side ? ' won' : ''}`} aria-label={`Cửa ${SIDE_NAMES[side]}`}>
      <b className="tm-word">{SIDE_NAMES[side].toLocaleUpperCase('vi-VN')}</b>
      <GateFigures side={side} page={page} />
    </article>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The house
// ---------------------------------------------------------------------------------------------------------------------------------

// What the house's capital won or lost, and stands to on the live round: every bet the game's book holds, not the real players' alone.
function House({ lastSid, still, onExpired }: { lastSid: number | undefined; still: boolean; onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<Md5Board | null>(null)
  const read = useCallback(async (): Promise<void> => {
    const r = await api.getTaiXiuMd5Board(GID).catch(() => null)
    if (r === null) return
    if (r.ok) setBoard(r.value)
    else if (r.status === 401) onExpired()
  }, [onExpired])
  useEffect(() => {
    void read()
    const h = window.setInterval(() => void read(), HOUSE_POLL_MS)
    return () => window.clearInterval(h)
  }, [read, lastSid])
  const book = board?.round ?? null
  return (
    <section className="txp-card" aria-label="Vốn nhà cái">
      <CardHead title="Vốn nhà cái" sub="mọi cược trong sổ của game" />
      <dl className="tm-kpis">
        <Totals label="Hôm nay" totals={board?.day ?? null} still={still} />
        <Totals label="7 ngày" totals={board?.week ?? null} still={still} />
        {([1, 2] as const).map((side) => {
          const pays = book ? (side === 1 ? book.returnTai : book.returnXiu) : 0
          return (
            <div key={side}>
              <dt>{SIDE_NAMES[side]} thắng</dt>
              <dd className="num">{book ? <Net value={book.staked - pays} still={still} /> : '—'}</dd>
              <dd className="tm-small">{book ? <>ván #{book.sid}: trả {fmt(pays)} trên {fmt(book.staked)} cược</> : 'không có ván đang chạy'}</dd>
            </div>
          )
        })}
      </dl>
      <p className="txp-hint">
        Phần thưởng vượt tiền cược ({book ? fmt(book.reserve) : '—'}) đã chuyển từ vốn nhà cái vào ký quỹ của ván; ván huỷ thì trả lại.
      </p>
    </section>
  )
}

function Totals({ label, totals, still }: { label: string; totals: Md5Totals | null; still: boolean }): ReactNode {
  return (
    <div>
      <dt>{label}</dt>
      <dd className="num">{totals ? <Net value={totals.net} still={still} /> : '—'}</dd>
      <dd className="tm-small">{totals ? `${fmt(totals.rounds)} ván · cược ${fmt(totals.staked)} · trả ${fmt(totals.paid)}` : '—'}</dd>
    </div>
  )
}

// ---------------------------------------------------------------------------------------------------------------------------------
// The scores
// ---------------------------------------------------------------------------------------------------------------------------------

const STEP = 20
const ROW = 11
const PAD = 16
const yOf = (total: number): number => PAD + (18 - total) * ROW
const HEIGHT = yOf(3) + PAD
const HALF = yOf(10.5)

// Every round's total, oldest first, joined by a line: above the dashed line Tài, under it Xỉu. The nearest round to the pointer is read
// out above the chart; a tap opens it. The rounds are in the list below for the keyboard and the reader.
const Scores = memo(function Scores({ rounds, onPick }: { rounds: RoadRound[]; onPick: (sid: number) => void }): ReactNode {
  const box = useRef<HTMLDivElement>(null)
  const [at, setAt] = useState<number | null>(null)
  const newest = rounds[rounds.length - 1]?.sid
  useEffect(() => {
    if (box.current) box.current.scrollLeft = box.current.scrollWidth
  }, [newest, rounds.length])

  const tai = rounds.filter((r) => sideOf(sum(r.dice)) === 1).length
  const streak = streakOf(rounds)
  const read = rounds.find((r) => r.sid === at) ?? rounds[rounds.length - 1]
  const xOf = (i: number): number => PAD + i * STEP
  const width = xOf(rounds.length - 1) + PAD + 14
  const nearest = (e: ReactMouseEvent<SVGSVGElement>): RoadRound | undefined => {
    const x = e.clientX - e.currentTarget.getBoundingClientRect().left
    return rounds[clamp(Math.round((x - PAD) / STEP), 0, rounds.length - 1)]
  }
  return (
    <>
      <CardHead
        title="Soi cầu theo điểm"
        sub={rounds.length > 0 ? <>{rounds.length} ván · Tài {tai} · Xỉu {rounds.length - tai}{streak ? <> · đang <b>{SIDE_NAMES[streak.side]} {streak.length}</b></> : null}</> : null}
      />
      {read === undefined ? <p className="txp-empty">Chưa có.</p> : (
        <>
          <p className="tm-read num">
            #{read.sid}<b>{sum(read.dice)} {SIDE_NAMES[sideOf(sum(read.dice))]}</b>{read.dice.join('-')}{read.mark === 'm-set' ? <em>đặt kết quả</em> : null}
          </p>
          <div className="tm-chart">
            <svg className="tm-axis" width="42" height={HEIGHT} aria-hidden="true">
              <text x="34" y={yOf(18)}>18</text><text x="34" y={yOf(3)}>3</text>
              <text x="34" y={yOf(14)}>Tài</text><text x="34" y={HALF}>10,5</text><text x="34" y={yOf(7)}>Xỉu</text>
            </svg>
            <div className="tm-scroll" ref={box} tabIndex={0} role="group" aria-label={`Điểm của ${rounds.length} ván gần nhất`}>
              <svg width={width} height={HEIGHT} onMouseMove={(e) => setAt(nearest(e)?.sid ?? null)} onMouseLeave={() => setAt(null)}
                onClick={(e) => { const r = nearest(e); if (r) onPick(r.sid) }}>
                <line className="edge" x1="0" x2={width} y1={yOf(18)} y2={yOf(18)} />
                <line className="edge" x1="0" x2={width} y1={yOf(3)} y2={yOf(3)} />
                <line className="half" x1="0" x2={width} y1={HALF} y2={HALF} />
                {at !== null && read.sid === at ? <line className="cross" x1={xOf(rounds.indexOf(read))} x2={xOf(rounds.indexOf(read))} y1={PAD / 2} y2={HEIGHT - PAD / 2} /> : null}
                <polyline points={rounds.map((r, i) => `${xOf(i)},${yOf(sum(r.dice))}`).join(' ')} />
                {rounds.map((r, i) => {
                  const total = sum(r.dice)
                  const y = yOf(total)
                  return (
                    <g key={r.sid} className={`tm-dot ${gateClass(sideOf(total))}${r.sid === read.sid ? ' on' : ''}`} data-sid={r.sid} data-dice={r.dice.join('-')}>
                      {r.mark === 'm-set' ? <circle className="set" cx={xOf(i)} cy={y} r="9" /> : null}
                      <circle cx={xOf(i)} cy={y} r="5.5" />
                      {r.sid === newest ? <text x={xOf(i) + 10} y={y}>{total}</text> : null}
                    </g>
                  )
                })}
              </svg>
            </div>
          </div>
        </>
      )}
      <p className="tm-legend"><span><i className="tai" />Tài (11–18)</span><span><i className="xiu" />Xỉu (3–10)</span><span><i className="set" />Đặt kết quả</span></p>
    </>
  )
})

// What a round of this game has beside the others': its strings.
function StringLines({ round }: { round: TaiXiuRound }): ReactNode {
  return (
    <>
      <div><dt>md5</dt><dd className="tm-mono">{round.md5 ?? '—'}</dd></div>
      <div><dt>rs</dt><dd className="tm-mono">{round.rs ?? (round.status === 4 ? 'Ván huỷ, không mở' : 'Mở khi ván khoá cược')}</dd></div>
      {round.matches == null ? null : <div><dt>So khớp</dt><dd><Match matches={round.matches} /></dd></div>}
    </>
  )
}

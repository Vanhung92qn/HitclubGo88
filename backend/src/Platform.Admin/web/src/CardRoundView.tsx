import { Fragment, useEffect, useMemo, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { CardReplay, CardRound, CardRoundSeat, ReplayStep } from './api'
import {
  ago,
  cardFace,
  cardRed,
  cardSuit,
  clock,
  gameName,
  money,
  NATURALS,
  POKER_BOARD_SHOWN,
  POKER_STREETS,
  ROUND_STATUS,
  signed,
  stepName,
  VOID_REASON,
  who,
} from './cardGames'
import './cards.css'

const AUTO_MS = 1100

export function Card({ code, small, dim, hole, hit }: { code: number; small?: boolean; dim?: boolean; hole?: boolean; hit?: boolean }): ReactNode {
  const cls = ['pcard', cardRed(code) ? 'red' : '', small ? 'sm' : '', dim ? 'dim' : '', hole ? 'hole' : '', hit ? 'hit' : ''].filter(Boolean).join(' ')
  return (
    <span className={cls} title={`${cardFace(code)}${cardSuit(code)}`}>
      <span>{cardFace(code)}</span>
      <span className="s">{cardSuit(code)}</span>
    </span>
  )
}

export function Cards({ codes, small, hit }: { codes: readonly number[]; small?: boolean; hit?: readonly number[] }): ReactNode {
  return (
    <span className="phand">
      {codes.map((c) => <Card key={c} code={c} small={small} hit={hit?.includes(c)} />)}
      {codes.length === 0 ? <span className="muted-sm">—</span> : null}
    </span>
  )
}

// One seat as the record has it after some steps: its hand, and what it put on the table.
type SeatAt = {
  hand: number[]
  folded: boolean
  shown: number[]
  discards: number[]
  melds: number[][]
  sent: number[]
  revealed: number | null
}

type TableAt = {
  seats: Map<number, SeatAt>
  lastPlay: { seat: number; cards: number[] } | null
  street: number | null
  drawn: number
}

// The table after the first `count` steps of the record, played forward from the deal. The server's rules played the whole
// record again (replay.replayed); this only moves the cards the steps name, so the page can step through them.
function tableAt(replay: CardReplay, count: number): TableAt {
  const seats = new Map<number, SeatAt>()
  for (const s of replay.deal) {
    seats.set(s.seat, { hand: [...s.cards], folded: false, shown: [], discards: [], melds: [], sent: [], revealed: null })
  }
  let lastPlay: TableAt['lastPlay'] = null
  let lastDiscarder: number | null = null
  let street: number | null = null
  let drawn = 0
  const without = (hand: number[], cards: readonly number[]): number[] => hand.filter((c) => !cards.includes(c))
  for (const step of replay.steps.slice(0, count)) {
    if (step.street !== null) {
      street = step.street
    }
    const seat = step.seat === null ? undefined : seats.get(step.seat)
    if (!seat) {
      continue
    }
    switch (step.kind) {
      case 'play':
        seat.hand = without(seat.hand, step.cards)
        lastPlay = { seat: step.seat as number, cards: step.cards }
        break
      case 'draw':
        drawn++
        seat.hand = [...seat.hand, ...step.cards].sort((a, b) => a - b)
        break
      case 'eat': {
        const from = lastDiscarder === null ? undefined : seats.get(lastDiscarder)
        if (from) {
          from.discards = without(from.discards, step.cards)
        }
        seat.hand = [...seat.hand, ...step.cards].sort((a, b) => a - b)
        break
      }
      case 'discard':
        seat.hand = without(seat.hand, step.cards)
        seat.discards = [...seat.discards, ...step.cards]
        lastDiscarder = step.seat
        break
      case 'lay':
        seat.hand = without(seat.hand, step.cards)
        seat.melds = [...seat.melds, step.cards]
        break
      case 'send':
        seat.hand = without(seat.hand, step.cards)
        seat.sent = [...seat.sent, ...step.cards]
        break
      case 'fold':
        seat.folded = true
        break
      case 'show':
        seat.shown = step.cards
        break
      case 'reveal':
        seat.revealed = step.cards[0] ?? null
        break
    }
  }
  return { seats, lastPlay, street, drawn }
}

function StepLine({ gameId, step, names }: { gameId: number; step: ReplayStep; names: Map<number, string> }): ReactNode {
  return (
    <>
      <span className="nm" style={{ minWidth: '5.5rem' }}>{step.seat === null ? 'Bàn' : names.get(step.seat) ?? `Ghế ${step.seat + 1}`}</span>
      <span>{stepName(gameId, step.kind)}{step.kind === 'raise' ? ` +${money(step.amount)}` : ''}</span>
      {step.cards.length > 0 ? <Cards codes={step.cards} small /> : null}
      {step.machine ? <span className="tag test" title="Hết giờ: server đánh hộ">máy</span> : null}
    </>
  )
}

function SeatHand({ gameId, cards, at, street }: { gameId: number; cards: readonly number[]; at: SeatAt; street: number | null }): ReactNode {
  if (gameId === 7) {
    // Xì Tố: two cards at the deal, one more each street (street = the cards face up); the one of the first two not revealed is the hole.
    const dealt = Math.min(cards.length, (street ?? 1) + 1)
    return (
      <span className="phand">
        {cards.map((c, i) => (
          <Card key={c} code={c} dim={i >= dealt} hole={i < 2 && at.revealed !== null && c !== at.revealed} hit={c === at.revealed} />
        ))}
      </span>
    )
  }
  return <Cards codes={at.hand} hit={at.shown} />
}

export default function CardRoundView({ roundId, onClose, onExpired }: { roundId: number; onClose: () => void; onExpired: () => void }): ReactNode {
  const [round, setRound] = useState<CardRound | null>(null)
  const [error, setError] = useState('')
  const [step, setStep] = useState(0)
  const [auto, setAuto] = useState(false)

  useEffect(() => {
    let alive = true
    setRound(null)
    setError('')
    setStep(0)
    setAuto(false)
    api.getCardRound(roundId).then((r) => {
      if (!alive) {
        return
      }
      if (r.ok) {
        setRound(r.value)
      } else if (r.status === 401) {
        onExpired()
      } else {
        setError(r.status === 404 ? `Không có ván #${roundId}.` : 'Không tải được ván.')
      }
    })
    return () => {
      alive = false
    }
  }, [roundId, onExpired])

  const replay = round?.replay ?? null
  const total = replay?.steps.length ?? 0

  useEffect(() => {
    if (!auto) {
      return
    }
    if (step >= total) {
      setAuto(false)
      return
    }
    const timer = setTimeout(() => setStep((s) => Math.min(total, s + 1)), AUTO_MS)
    return () => clearTimeout(timer)
  }, [auto, step, total])

  const at = useMemo(() => (replay ? tableAt(replay, step) : null), [replay, step])

  if (error) {
    return (
      <div className="card card-pad reveal" style={{ marginBottom: '1rem' }}>
        <div style={{ color: 'var(--danger)' }} role="alert">{error}</div>
        <button type="button" className="btn sm" style={{ marginTop: '.5rem' }} onClick={onClose}>Đóng</button>
      </div>
    )
  }
  if (!round) {
    return <div className="card card-pad reveal" style={{ marginBottom: '1rem' }}>Đang tải ván #{roundId}…</div>
  }

  const line = round.round
  const gameId = line.gameId
  const seatsBy = new Map<number, CardRoundSeat>(line.seats.map((s) => [s.seat, s]))
  const names = new Map<number, string>(line.seats.map((s) => [s.seat, s.displayName]))
  const status = ROUND_STATUS[line.status] ?? { text: `Trạng thái ${line.status}`, cls: 'wait' }
  const current = replay && step > 0 ? replay.steps[step - 1] : null
  const next = replay && step < total ? replay.steps[step] : null
  const tableStack = line.moneyModel === 2

  return (
    <div className="card card-pad reveal" style={{ marginBottom: '1rem' }}>
      <div style={{ display: 'flex', gap: '.75rem', alignItems: 'baseline', flexWrap: 'wrap', marginBottom: '.5rem' }}>
        <div className="t-h">Ván #{line.roundId} · {gameName(gameId)}</div>
        <span className={`pill ${status.cls}`}>{status.text}</span>
        <span className="muted-sm">
          bàn #{line.tableId} · mức cược {money(line.stake)} · {line.dealt} ghế được chia · chia lúc {clock(line.heldAt)}
          {line.endedAt ? ` · chơi ${ago(line.heldAt, line.endedAt)}` : ''}
        </span>
        <button type="button" className="btn sm" style={{ marginLeft: 'auto' }} onClick={onClose}>Đóng</button>
      </div>

      <div className="muted-sm" style={{ marginBottom: '.75rem' }}>
        {line.status === 2 ? (
          <>
            Phế {money(line.rake ?? 0)} (tỉ lệ {(round.rakeBasisPoints / 100).toLocaleString('vi-VN')}% trên gốc {money(round.collected ?? 0)}) ·{' '}
          </>
        ) : null}
        {line.status === 3 ? <>Huỷ-hoàn: {VOID_REASON[line.voidReason ?? 0] ?? `lý do ${line.voidReason}`}{round.voidedBy ? ` — ${round.voidedBy}: “${round.voidNote}”` : ''} · </> : null}
        {line.status === 4 && round.quarantinedAt ? <>Cách ly từ {clock(round.quarantinedAt)} · </> : null}
        {tableStack ? 'Ví bàn (mua chip)' : `Giữ ${money(round.hold)} mỗi ghế`} · luật bản {round.rulesVersion} · tham số {round.parameters}
      </div>

      <div className="table-wrap" style={{ marginBottom: '1rem' }}>
        <table className="tbl">
          <thead>
            <tr>
              <th>Ghế</th>
              <th>Người chơi</th>
              <th>Loại</th>
              <th style={{ textAlign: 'right' }}>{tableStack ? 'Chip lúc chia' : 'Tiền giữ'}</th>
              <th style={{ textAlign: 'right' }}>Thắng / thua</th>
              <th style={{ textAlign: 'right' }}>Phế</th>
              <th style={{ textAlign: 'right' }}>Lượt (máy đánh hộ)</th>
              <th style={{ textAlign: 'right' }}>{tableStack ? 'Chip sau ván' : 'Ví sau ván'}</th>
            </tr>
          </thead>
          <tbody>
            {line.seats.map((s) => {
              const tag = who(s.kind, s.label)
              const chips = replay?.deal.find((d) => d.seat === s.seat)?.chips
              return (
                <tr key={s.seat}>
                  <td className="num">{s.seat + 1}</td>
                  <td>
                    <div className="nm">{s.displayName}</div>
                    <div className="id">{s.username} · #{s.playerId}</div>
                  </td>
                  <td><span className={`tag ${tag.cls}`}>{tag.text}</span></td>
                  <td style={{ textAlign: 'right' }} className="num">{money(tableStack && chips != null ? chips : s.hold)}</td>
                  <td style={{ textAlign: 'right', color: s.net === null ? undefined : s.net > 0 ? 'var(--success)' : s.net < 0 ? 'var(--danger)' : undefined }} className="num">
                    {s.net === null ? '—' : signed(s.net)}
                  </td>
                  <td style={{ textAlign: 'right' }} className="num">{s.rake === null ? '—' : money(s.rake)}</td>
                  <td style={{ textAlign: 'right' }} className="num">{s.turns === null ? '—' : `${s.turns} (${s.machineTurns ?? 0})`}</td>
                  <td style={{ textAlign: 'right' }} className="num">
                    {tableStack ? (s.chipsAfter === null ? '—' : money(s.chipsAfter)) : s.balanceAfter === null ? '—' : money(s.balanceAfter)}
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>

      {!replay ? (
        <div className="muted-sm">
          {line.status === 2 ? 'Ván này không có bản chép.' : 'Ván chưa quyết toán nên chưa có bản chép (bài chia và từng nước được ghi lúc quyết toán).'}
        </div>
      ) : (
        <>
          <div className="muted-sm" style={{ marginBottom: '.5rem', color: replay.replayed ? undefined : 'var(--danger)' }}>
            {replay.replayed
              ? replay.layouts.length > 0
                ? 'Bản chép đọc được: bài chia và cách xếp cuối của từng ghế.'
                : `Bản chép đọc được, luật của game chơi lại đủ ${total} bước không bị từ chối.`
              : replay.problem}
          </div>

          {replay.layouts.length > 0 ? (
            <MauBinhLayouts replay={replay} seatsBy={seatsBy} />
          ) : at ? (
            <>
              <div className="replay-controls">
                <button type="button" className="btn sm" onClick={() => { setAuto(false); setStep(0) }} disabled={step === 0}>⏮ Bài chia</button>
                <button type="button" className="btn sm" onClick={() => { setAuto(false); setStep((s) => Math.max(0, s - 1)) }} disabled={step === 0}>◀ Lùi</button>
                <button type="button" className="btn sm primary" onClick={() => { if (step >= total) { setStep(0) } setAuto((a) => !a) }} disabled={total === 0}>
                  {auto ? '⏸ Dừng' : '▶ Tự chạy'}
                </button>
                <button type="button" className="btn sm" onClick={() => { setAuto(false); setStep((s) => Math.min(total, s + 1)) }} disabled={step >= total}>Tới ▶</button>
                <button type="button" className="btn sm" onClick={() => { setAuto(false); setStep(total) }} disabled={step >= total}>Cuối ⏭</button>
                <input type="range" min={0} max={total} value={step} onChange={(e) => { setAuto(false); setStep(Number(e.target.value)) }} aria-label="Bước" />
                <span className="muted-sm num">Bước {step}/{total}</span>
              </div>

              <div className="replay-grid">
                <div>
                  <TableNow gameId={gameId} replay={replay} at={at} current={current} names={names} />
                  {replay.deal.map((d) => {
                    const seatAt = at.seats.get(d.seat)
                    const person = seatsBy.get(d.seat)
                    if (!seatAt) {
                      return null
                    }
                    const tag = person ? who(person.kind, person.label) : null
                    const marks = [
                      replay.firstSeat === d.seat ? (gameId === 5 ? 'cược trước' : 'đi đầu') : '',
                      replay.button === d.seat ? 'nút' : '',
                      replay.smallBlind === d.seat ? 'mù nhỏ' : '',
                      replay.bigBlind === d.seat ? 'mù lớn' : '',
                    ].filter(Boolean)
                    return (
                      <div key={d.seat} className={`replay-seat${next?.seat === d.seat ? ' turn' : ''}${seatAt.folded ? ' out' : ''}`}>
                        <div className="who">
                          <span className="nm">Ghế {d.seat + 1} · {person?.displayName ?? '?'}</span>
                          {tag ? <span className={`tag ${tag.cls}`}>{tag.text}</span> : null}
                          {marks.map((m) => <span key={m} className="pill wait">{m}</span>)}
                          {seatAt.folded ? <span className="pill fail">đã úp bỏ</span> : null}
                          {gameId === 1 || gameId === 2 || gameId === 8 ? <span className="muted-sm">{seatAt.hand.length} lá</span> : null}
                          {person?.net != null && step === total ? (
                            <span className="num" style={{ marginLeft: 'auto', color: person.net > 0 ? 'var(--success)' : person.net < 0 ? 'var(--danger)' : undefined }}>
                              {signed(person.net)}
                            </span>
                          ) : null}
                        </div>
                        <SeatHand gameId={gameId} cards={d.cards} at={seatAt} street={at.street} />
                        {seatAt.melds.length > 0 || seatAt.sent.length > 0 ? (
                          <div className="phand gap" style={{ marginTop: '.35rem' }}>
                            <span className="muted-sm">Đã hạ:</span>
                            {seatAt.melds.map((m) => <span key={m.join('-')} className="grp"><Cards codes={m} small /></span>)}
                            {seatAt.sent.length > 0 ? <><span className="muted-sm">Đã gửi:</span><Cards codes={seatAt.sent} small /></> : null}
                          </div>
                        ) : null}
                        {seatAt.discards.length > 0 ? (
                          <div className="phand" style={{ marginTop: '.35rem' }}>
                            <span className="muted-sm">Đã đánh:</span>
                            <Cards codes={seatAt.discards} small />
                          </div>
                        ) : null}
                      </div>
                    )
                  })}
                </div>
                <div className="replay-steps" role="list">
                  <button type="button" className={step === 0 ? 'on' : ''} onClick={() => { setAuto(false); setStep(0) }}>
                    <span className="n">0</span><span>Chia bài</span>
                  </button>
                  {replay.steps.map((s, i) => {
                    // A step whose street differs from the one before it ended a street: Poker turns board cards, Xì Tố deals a card.
                    const before = i === 0 ? (gameId === 7 ? 1 : 0) : replay.steps[i - 1].street
                    const turned = s.street !== null && before !== null && s.street !== before
                    return (
                      <Fragment key={i}>
                        <button type="button" className={i + 1 === step ? 'on' : i + 1 > step ? 'later' : ''} onClick={() => { setAuto(false); setStep(i + 1) }}>
                          <span className="n">{i + 1}</span>
                          <StepLine gameId={gameId} step={s} names={names} />
                        </button>
                        {turned ? (
                          <div className="muted-sm" style={{ padding: '.2rem .6rem', background: 'var(--surface-2)' }}>
                            {gameId === 6 ? `— ${POKER_STREETS[s.street ?? 0]} —` : `— Vòng ${s.street} —`}
                          </div>
                        ) : null}
                      </Fragment>
                    )
                  })}
                </div>
              </div>
            </>
          ) : null}
        </>
      )}
    </div>
  )
}

// What lies in the middle of the table at this step: the last play (Tiến Lên, Sâm), the board (Poker), the stock (Phỏm).
function TableNow({ gameId, replay, at, current, names }: { gameId: number; replay: CardReplay; at: TableAt; current: ReplayStep | null; names: Map<number, string> }): ReactNode {
  return (
    <div className="replay-table">
      <div className="lbl">{current ? 'Bước vừa rồi' : 'Bài vừa chia — chưa ai đi'}</div>
      {current ? <div className="phand gap" style={{ marginBottom: '.4rem' }}><StepLine gameId={gameId} step={current} names={names} /></div> : null}
      {gameId === 6 ? (
        <>
          <div className="lbl">Lá chung · {POKER_STREETS[at.street ?? 0]}</div>
          <span className="phand">
            {replay.board.map((c, i) => <Card key={c} code={c} dim={i >= POKER_BOARD_SHOWN[at.street ?? 0]} />)}
          </span>
        </>
      ) : null}
      {gameId === 7 ? <div className="lbl">Vòng {at.street ?? 1} · lá chưa chia hiện mờ, viền vàng đứt là lá tẩy</div> : null}
      {(gameId === 1 || gameId === 2) && at.lastPlay ? (
        <>
          <div className="lbl">Trên bàn: {names.get(at.lastPlay.seat) ?? `Ghế ${at.lastPlay.seat + 1}`} đánh</div>
          <Cards codes={at.lastPlay.cards} />
        </>
      ) : null}
      {gameId === 8 ? <div className="lbl">Nọc còn {Math.max(0, replay.board.length - at.drawn)} lá</div> : null}
    </div>
  )
}

function MauBinhLayouts({ replay, seatsBy }: { replay: CardReplay; seatsBy: Map<number, CardRoundSeat> }): ReactNode {
  return (
    <div>
      {replay.layouts.map((l) => {
        const person = seatsBy.get(l.seat)
        const tag = person ? who(person.kind, person.label) : null
        const dealt = replay.deal.find((d) => d.seat === l.seat)?.cards ?? []
        return (
          <div key={l.seat} className="replay-seat">
            <div className="who">
              <span className="nm">Ghế {l.seat + 1} · {person?.displayName ?? '?'}</span>
              {tag ? <span className={`tag ${tag.cls}`}>{tag.text}</span> : null}
              {l.natural !== null ? <span className="pill ok">Mậu Binh: {NATURALS[l.natural] ?? l.natural}</span> : null}
              {l.laidOutByServer ? <span className="pill wait">hết giờ, máy xếp</span> : null}
              {person?.net != null ? (
                <span className="num" style={{ marginLeft: 'auto', color: person.net > 0 ? 'var(--success)' : person.net < 0 ? 'var(--danger)' : undefined }}>{signed(person.net)}</span>
              ) : null}
            </div>
            <div className="phand gap">
              <span className="muted-sm" style={{ minWidth: '3.2rem' }}>Chi 1</span><Cards codes={l.back} />
            </div>
            <div className="phand gap">
              <span className="muted-sm" style={{ minWidth: '3.2rem' }}>Chi 2</span><Cards codes={l.middle} />
            </div>
            <div className="phand gap">
              <span className="muted-sm" style={{ minWidth: '3.2rem' }}>Chi 3</span><Cards codes={l.front} />
            </div>
            <div className="phand gap" style={{ marginTop: '.3rem' }}>
              <span className="muted-sm" style={{ minWidth: '3.2rem' }}>Bài chia</span><Cards codes={dealt} small />
            </div>
          </div>
        )
      })}
    </div>
  )
}

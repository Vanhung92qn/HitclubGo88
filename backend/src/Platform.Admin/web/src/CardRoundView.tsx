import { Fragment, useEffect, useMemo, useState } from 'react'
import type { ReactNode } from 'react'
import * as api from './api'
import type { CardReplay, CardRound, ReplayStep } from './api'
import {
  ago,
  cardFace,
  cardFamily,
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

/** Who sits at a seat of a replay: a settled round's seat, or an open table's (no net yet). */
export type ReplayPerson = { seat: number; displayName: string; kind: number; label: number | null; net: number | null }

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

function MauBinhLayouts({ replay, people, live }: { replay: CardReplay; people: Map<number, ReplayPerson>; live: boolean }): ReactNode {
  return (
    <div>
      {replay.layouts.map((l) => {
        const person = people.get(l.seat)
        const tag = person ? who(person.kind, person.label) : null
        const dealt = replay.deal.find((d) => d.seat === l.seat)?.cards ?? []
        return (
          <div key={l.seat} className="replay-seat">
            <div className="who">
              <span className="nm">Ghế {l.seat + 1} · {person?.displayName ?? '?'}</span>
              {tag ? <span className={`tag ${tag.cls}`}>{tag.text}</span> : null}
              {l.natural !== null ? <span className="pill ok">Mậu Binh: {NATURALS[l.natural] ?? l.natural}</span> : null}
              {l.laidOutByServer ? (
                <span className="pill wait">{live ? 'đang xếp — máy sẽ xếp thế này nếu hết giờ' : 'hết giờ, máy xếp'}</span>
              ) : live ? (
                <span className="pill ok">đã xếp xong</span>
              ) : null}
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

/**
 * A round's record, step by step: the deal of every seat, then every step, with controls, a slider and a clickable list.
 * `live`: the record of a round still playing, which grows — the player follows its newest step until the viewer steps back.
 */
export function ReplayPlayer({ gameId: version, replay, people, live = false }: { gameId: number; replay: CardReplay; people: readonly ReplayPerson[]; live?: boolean }): ReactNode {
  // Every version of a game is drawn alike: from here on the game is its family.
  const gameId = cardFamily(version)
  const total = replay.steps.length
  const [step, setStep] = useState(live ? total : 0)
  const [auto, setAuto] = useState(false)
  const [follow, setFollow] = useState(live)

  // A live record that grew: the viewer who was on its newest step stays on it.
  useEffect(() => {
    if (follow) {
      setStep(total)
    } else {
      setStep((s) => Math.min(s, total))
    }
  }, [total, follow])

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

  const at = useMemo(() => tableAt(replay, step), [replay, step])
  const peopleBy = new Map<number, ReplayPerson>(people.map((p) => [p.seat, p]))
  const names = new Map<number, string>(people.map((p) => [p.seat, p.displayName]))
  const current = step > 0 ? replay.steps[step - 1] : null
  const next = step < total ? replay.steps[step] : null

  function go(to: number): void {
    setAuto(false)
    setFollow(live && to >= total)
    setStep(Math.max(0, Math.min(total, to)))
  }

  if (replay.layouts.length > 0) {
    return <MauBinhLayouts replay={replay} people={peopleBy} live={live} />
  }

  return (
    <>
      <div className="replay-controls">
        <button type="button" className="btn sm" onClick={() => go(0)} disabled={step === 0}>⏮ Bài chia</button>
        <button type="button" className="btn sm" onClick={() => go(step - 1)} disabled={step === 0}>◀ Lùi</button>
        {!live ? (
          <button type="button" className="btn sm primary" onClick={() => { if (step >= total) { setStep(0) } setAuto((a) => !a) }} disabled={total === 0}>
            {auto ? '⏸ Dừng' : '▶ Tự chạy'}
          </button>
        ) : null}
        <button type="button" className="btn sm" onClick={() => go(step + 1)} disabled={step >= total}>Tới ▶</button>
        <button type="button" className={`btn sm${live && follow ? ' primary' : ''}`} onClick={() => go(total)} disabled={!live && step >= total}>
          {live ? (follow ? '● Đang bám nước mới' : 'Về nước mới nhất ⏭') : 'Cuối ⏭'}
        </button>
        <input type="range" min={0} max={total} value={step} onChange={(e) => go(Number(e.target.value))} aria-label="Bước" />
        <span className="muted-sm num">Bước {step}/{total}</span>
      </div>

      <div className="replay-grid">
        <div>
          <TableNow gameId={gameId} replay={replay} at={at} current={current} names={names} />
          {replay.deal.map((d) => {
            const seatAt = at.seats.get(d.seat)
            const person = peopleBy.get(d.seat)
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
                  {d.chips !== null ? <span className="muted-sm">chip lúc chia {money(d.chips)}</span> : null}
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
          <button type="button" className={step === 0 ? 'on' : ''} onClick={() => go(0)}>
            <span className="n">0</span><span>Chia bài</span>
          </button>
          {replay.steps.map((s, i) => {
            // A step whose street differs from the one before it ended a street: Poker turns board cards, Xì Tố deals a card.
            const before = i === 0 ? (gameId === 7 ? 1 : 0) : replay.steps[i - 1].street
            const turned = s.street !== null && before !== null && s.street !== before
            return (
              <Fragment key={i}>
                <button type="button" className={i + 1 === step ? 'on' : i + 1 > step ? 'later' : ''} onClick={() => go(i + 1)}>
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
  )
}

// An operator's void of a round still playing or quarantined, ordered for the worker (docs/THIET-KE-ADMIN-GAME-BAI.md §7).
function VoidOrder({ roundId, status, onExpired }: { roundId: number; status: number; onExpired: () => void }): ReactNode {
  const [note, setNote] = useState('')
  const [said, setSaid] = useState('')
  const [busy, setBusy] = useState(false)

  const WORDS: Readonly<Record<string, string>> = {
    ordered: 'Đã đặt lệnh. Worker thực hiện trong vài giây — xem kết quả ở "Lệnh huỷ ván" trên trang Lịch sử ván.',
    waiting: 'Đã có một lệnh đang chờ cho ván này.',
    settled: 'Ván đã quyết toán: không huỷ được.',
    voided: 'Ván đã bị huỷ-hoàn từ trước.',
  }

  function order(): void {
    if (!note.trim()) {
      setSaid('Cần ghi lý do (lưu trên ván).')
      return
    }
    if (!window.confirm(`Huỷ ván #${roundId} và hoàn tiền giữ cho mọi ghế?`)) {
      return
    }
    setBusy(true)
    api.orderCardVoid(roundId, note).then((r) => {
      setBusy(false)
      if (r.ok) {
        setSaid(WORDS[r.value] ?? r.value)
      } else if (r.status === 401) {
        onExpired()
      } else {
        setSaid(r.status === 403 ? 'Cần quyền superadmin.' : `Không đặt được lệnh (${r.error}).`)
      }
    })
  }

  return (
    <div className="card card-pad" style={{ marginBottom: '1rem', borderColor: 'var(--warning)' }}>
      <div className="t-h" style={{ marginBottom: '.35rem' }}>Huỷ ván &amp; hoàn tiền</div>
      <div className="muted-sm" style={{ marginBottom: '.5rem' }}>
        {status === 4
          ? 'Ván bị cách ly: không bên nào quyết toán hay huỷ được nó tự động.'
          : 'Ván đang chơi. Nếu máy chủ bàn của nó còn sống, lệnh sẽ bị từ chối — khi đó dùng "Đóng bàn" ở trang Bàn & ván dở (bàn tự huỷ-hoàn ván rồi đóng).'}{' '}
        Lệnh đi qua đúng đường huỷ của người vận hành (như <code>tables-void</code>): một giao dịch sổ cái, hoàn tiền giữ cho mọi ghế.
      </div>
      <div style={{ display: 'flex', gap: '.5rem', flexWrap: 'wrap', alignItems: 'center' }}>
        <input className="input" style={{ flex: '1 1 16rem' }} maxLength={500} placeholder="Lý do (bắt buộc, lưu trên ván)" value={note} onChange={(e) => setNote(e.target.value)} />
        <button type="button" className="btn sm" disabled={busy} onClick={order}>Đặt lệnh huỷ-hoàn</button>
      </div>
      {said ? <div className="muted-sm" style={{ marginTop: '.4rem' }} role="status">{said}</div> : null}
    </div>
  )
}

export default function CardRoundView({ roundId, onClose, onExpired }: { roundId: number; onClose: () => void; onExpired: () => void }): ReactNode {
  const [round, setRound] = useState<CardRound | null>(null)
  const [error, setError] = useState('')

  useEffect(() => {
    let alive = true
    setRound(null)
    setError('')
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
  const replay = round.replay
  const status = ROUND_STATUS[line.status] ?? { text: `Trạng thái ${line.status}`, cls: 'wait' }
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
            {round.housePaid > 0 ? <>Nhà trả vào ván {money(round.housePaid)} (nằm trong cột Thắng / thua của ghế nhận) · </> : null}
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

      {line.status === 1 || line.status === 4 ? <VoidOrder roundId={line.roundId} status={line.status} onExpired={onExpired} /> : null}

      {!replay ? (
        <div className="muted-sm">
          {line.status === 2
            ? 'Ván này không có bản chép.'
            : 'Ván chưa quyết toán nên chưa có bản chép (bài chia và từng nước được ghi lúc quyết toán). Ván đang chơi xem ở "Bàn & ván dở" → "Xem trực tiếp".'}
        </div>
      ) : (
        <>
          <div className="muted-sm" style={{ marginBottom: '.5rem', color: replay.replayed ? undefined : 'var(--danger)' }}>
            {replay.replayed
              ? replay.layouts.length > 0
                ? 'Bản chép đọc được: bài chia và cách xếp cuối của từng ghế.'
                : `Bản chép đọc được, luật của game chơi lại đủ ${replay.steps.length} bước không bị từ chối.`
              : replay.problem}
          </div>
          <ReplayPlayer key={line.roundId} gameId={gameId} replay={replay} people={line.seats} />
        </>
      )}
    </div>
  )
}

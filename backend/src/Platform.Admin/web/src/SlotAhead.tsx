import type { ReactNode } from 'react'
import { slotGame } from './SlotParts'

// What an open cc30 session drew ahead and the player has not seen (docs/THIET-KE-ADMIN-SLOT.md §7.1, S3), read from its state — the version's
// own JSON (§4.1: PascalCase names, enums as numbers) — which the server hands the admin for open sessions alone (game.slot_admin_ahead, V474).
// Na Tra, Lân Sinh and Tây Du reveal a board in the ORDER cells are opened, whatever cell: the page says what the next openings show, not
// what a cell holds. The others draw nothing ahead: only an order's flag or target waits in their state.

type Json = Record<string, unknown>
const obj = (v: unknown): Json | null => (v && typeof v === 'object' && !Array.isArray(v) ? (v as Json) : null)
const arr = (v: unknown): unknown[] => (Array.isArray(v) ? v : [])

// Na Tra's pick values (NaTraLevel.cs:87-107).
export function naTraValue(value: number): string {
  const named: Record<number, string> = {
    1: 'Xích Hỏa (MINI)', 2: 'Tử Hỏa (MINOR)', 3: 'Thanh Hỏa (MAJOR)', 4: 'Lam Hỏa (GRAND)',
    5: '+25%', 6: '+50%', 7: '+100%', 33: 'Thanh Hỏa (khoá)', 44: 'Lam Hỏa (khoá)', 55: '+25% (khoá)', 66: '+50% (khoá)', 77: '+100% (khoá)',
  }
  return named[value] ?? String(value)
}

const NA_TRA_PHASE: Record<number, string> = { 0: 'xong', 1: 'chờ chọn kiểu miễn phí', 2: 'Đại Chiến', 3: 'Luyện Công', 4: 'Thiên Kiếp' }

export interface Ahead {
  // The session's place in words.
  phase: string
  // What is drawn and not yet seen, one fact a line; empty when the version drew nothing ahead.
  secrets: string[]
  // What the session holds that the player sees too (counters), for context.
  seen: string[]
}

function tierName(gameId: number, tier: unknown): string {
  return slotGame(gameId)?.version?.tiers.find((t) => t.tier === Number(tier))?.name ?? `tầng ${String(tier)}`
}

function board(gameId: number, held: Json | null, opened: number, value: (v: unknown) => string): string[] {
  const b = obj(held?.Board)
  if (!b) return []
  const reveals = arr(b.Reveals).slice(opened)
  return [
    `Hũ sẽ trúng: ${tierName(gameId, b.Winner)}`,
    reveals.length > 0 ? `Các lần mở kế, theo thứ tự (ô nào cũng vậy): ${reveals.map(value).join(' → ')}` : 'Bàn đã lật hết phần rút sẵn',
  ]
}

export function aheadOf(gameId: number, state: unknown): Ahead {
  const s = obj(state) ?? {}
  const free = obj(s.Free)
  const out: Ahead = { phase: '', secrets: [], seen: [] }
  const counters = (f: Json | null, name: string): void => {
    if (f && f.Left !== undefined) out.seen.push(`${name}: còn ${String(f.Left)}/${String(f.Total ?? '?')} lượt`)
  }

  switch (gameId) {
    case 421: {
      out.phase = NA_TRA_PHASE[Number(s.Phase)] ?? String(s.Phase)
      const pick = obj(s.Pick)
      out.secrets.push(...board(gameId, pick, Number(pick?.Opened ?? 0), (v) => naTraValue(Number(v))))
      if (pick) out.seen.push(`Đã mở ${String(pick.Opened)} ô · thưởng +${String(pick.BonusPercent ?? 0)}%`)
      counters(free, 'Đại Chiến')
      counters(obj(s.TopUp), 'Luyện Công')
      break
    }
    case 418: {
      out.phase = Number(s.Phase) === 1 ? 'vòng miễn phí' : 'lượt thường'
      const plan = obj(free?.Plan)
      if (plan) {
        out.secrets.push(
          `Lệnh hũ ${tierName(gameId, plan.Tier)} nổ ở lượt miễn phí thứ ${String(plan.Spin)} (cột ${arr(plan.Reels).map((r) => Number(r) + 1).join(', ')})`,
          `Chữ sẽ vào dải: ${arr(plan.Entering).map((e) => `lượt ${String(obj(e)?.Spin)}: ${String(obj(e)?.Cell)}`).join(' · ') || '—'}`,
        )
      }
      const sixth = (roll: unknown): string | undefined => (typeof roll === 'string' ? roll.split(';')[5] : undefined)
      const rolls = arr(s.Rolls)
      const mine = sixth(rolls[Number(s.BetLevel) - 1])
      if (mine) out.secrets.push(`Ô 6 của dải mức này (lên cột 5 ở lượt kế): ${mine}`)
      const freeSixth = sixth(free?.Roll)
      if (freeSixth) out.secrets.push(`Ô 6 của dải vòng miễn phí: ${freeSixth}`)
      counters(free, 'Vòng miễn phí')
      break
    }
    case 429:
    case 431: {
      out.phase = gameId === 429 ? ['xong', 'respin', 'vòng miễn phí'][Number(s.Phase)] ?? String(s.Phase) : ['xong', 'lượt trả tiền (rơi tầng)', 'vòng miễn phí'][Number(s.Phase)] ?? String(s.Phase)
      if (s.JackpotOrdered === true) out.secrets.push('Lệnh GRAND đang chờ vào vòng miễn phí')
      if (free && free.JackpotAt !== null && free.JackpotAt !== undefined) {
        out.secrets.push(gameId === 429 ? `Lượt miễn phí thứ ${String(free.JackpotAt)} sẽ phủ Wild kín lưới và nổ GRAND` : `Lượt miễn phí thứ ${String(free.JackpotAt)} thả xe trượt tuyết có Tuần Lộc Mũi Đỏ (GRAND)`)
      }
      if (gameId === 429 && s.Moon !== undefined) out.seen.push(`Trăng mức này: ${String(s.Moon)}/4`)
      counters(free, 'Vòng miễn phí')
      break
    }
    case 433: {
      out.phase = ({ 0: 'xong', 2: 'vòng miễn phí', 8: 'respin "Tiếp Năng Lượng"' } as Record<number, string>)[Number(s.Phase)] ?? String(s.Phase)
      if (free && free.JackpotAt !== null && free.JackpotAt !== undefined) out.secrets.push(`Lượt miễn phí thứ ${String(free.JackpotAt)} đặt 5–8 Pin (dẫn tới GRAND)`)
      if (s.JackpotChain === true) out.secrets.push('Mỗi respin sẽ thêm 1–4 Pin tới kín lưới (GRAND)')
      counters(free, 'Vòng miễn phí')
      break
    }
    case 432: {
      out.phase = ['xong', 'respin của Chó', 'vòng miễn phí'][Number(s.Phase)] ?? String(s.Phase)
      if (s.JackpotOrdered === true || free?.Jackpot === true) out.secrets.push('Lệnh GRAND: mỗi lượt miễn phí đánh Quỷ Vương tới khi nó gục')
      if (s.Progress !== undefined) out.seen.push(`Thanh quỷ: ${String(s.Progress)}/10`)
      if (free) out.seen.push(`Quỷ Vương còn ${String(free.Hearts ?? '?')} máu`)
      counters(free, 'Vòng miễn phí')
      break
    }
    case 330:
    case 412: {
      const held = obj(gameId === 330 ? s.Envelopes : s.Peaches)
      out.phase = gameId === 330 ? ['xong', 'vòng miễn phí', 'Lì Xì Phát Lộc'][Number(s.Phase)] ?? String(s.Phase) : ['xong', 'Đại Náo Thiên Cung', 'Tiệc Bàn Đào'][Number(s.Phase)] ?? String(s.Phase)
      const opened = arr(held?.Opened).length
      out.secrets.push(...board(gameId, held, opened, (v) => tierName(gameId, v)))
      if (held) out.seen.push(`Đã mở ${opened} ${gameId === 330 ? 'phong bao' : 'quả đào'}`)
      counters(free, gameId === 330 ? 'Vòng miễn phí' : 'Đại Náo Thiên Cung')
      break
    }
    case 411: {
      out.phase = `bước ${String(s.Steps ?? '?')} của chuỗi`
      if (s.Target !== null && s.Target !== undefined) out.secrets.push(`Đích thanh của lệnh: ${String(s.Target)} (chuỗi được rút tới đó)`)
      out.seen.push(`Thanh thu thập: ${String(s.Collected ?? 0)} · thần thú đã ra tay: ${String(s.Ran ?? 0)}`)
      break
    }
    case 333: {
      out.phase = Number(s.Phase) === 2 ? 'vòng miễn phí' : 'lượt thường'
      if (free?.JackpotOrdered === true) out.secrets.push('Lệnh GRAND: mỗi lượt miễn phí đặt Trống + Đồng Mã tới điểm thứ 8')
      if (free) out.seen.push(`Thanh hũ: ${String(free.Points ?? 0)}/8`)
      counters(free, 'Vòng miễn phí')
      break
    }
    default:
      out.phase = '—'
  }

  return out
}

export function AheadView({ gameId, state }: { gameId: number; state: unknown }): ReactNode {
  const a = aheadOf(gameId, state)
  return (
    <div className="sl-ahead">
      <span className="sl-kicker">Server đã rút sẵn · người chơi chưa thấy</span>
      <b>Đang ở: {a.phase}</b>
      {a.secrets.length > 0 ? (
        <ul>
          {a.secrets.map((line, i) => (
            <li key={i}>{line}</li>
          ))}
        </ul>
      ) : (
        <span className="sl-sub">Bản này không rút trước gì ở bước này.</span>
      )}
      {a.seen.length > 0 ? <span className="sl-sub">{a.seen.join(' · ')}</span> : null}
    </div>
  )
}

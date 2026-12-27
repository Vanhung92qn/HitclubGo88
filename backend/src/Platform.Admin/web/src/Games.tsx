import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { AdminGame } from './api'

// gid -> name, from the switch-insert migrations (game.game_switch carries no name).
const GAMES: Record<number, string> = {
  1: 'Tiến Lên Miền Nam',
  2: 'Sâm Lốc',
  4: 'Mậu Binh',
  5: 'Liêng',
  6: 'Poker',
  7: 'Xì Tố',
  8: 'Phỏm',
  100: 'Tài Xỉu',
  199: 'Mini Poker',
  407: 'Sicbo',
  420: 'Baccarat Kim Tài',
  206: 'Trên Dưới',
  302: 'Lô Đề',
  320: 'Rồng Hổ Live',
  321: 'Xóc Đĩa Techplay (Live)',
  322: 'Sicbo Live',
  323: 'Bầu Cua Live',
  324: 'Baccarat Live',
  327: 'Tài Xỉu Jackpot (Live)',
  400: 'Bắn Cá',
  601: 'Bát Môn (Hitclub/Go88)',
  602: 'Tam Hoa (Hitclub/Go88)',
  612: 'Long Tu (Hitclub/Go88)',
  2012: 'Bầu Cua 4 ô (Hitclub/Go88)',
  2100: 'Tài Xỉu MD5 (Hitclub/Go88)',
  2303: 'Lô Đề Siêu Tốc MD5 (Hitclub/Go88)',
  2305: 'Tài Xỉu Live (Hitclub/Go88)',
  2306: 'Xóc Đĩa Live (Hitclub/Go88)',
  2422: 'Xì Dách (Hitclub/Go88)',
  2506: 'Aviator (Hitclub/Go88)',
  3012: 'Bầu Cua Bonus (Hitclub/Go88)',
}

// The two whose rounds come from HITCLUB: its login lapses after about two days, and only the owner can log in again.
const HIT_GAMES = [2305, 2306]
const SILENT_AFTER_MS = 10 * 60 * 1000

/** Why an open Live game has no round to bet on: its source has told none for a while. Empty when it has, and for any other game. */
function sourceSilence(game: AdminGame): string {
  const hit = HIT_GAMES.includes(game.id)
  if (!game.open || (!hit && !game.lastDealerRoundAt)) {
    return ''
  }
  const last = game.lastDealerRoundAt ? new Date(game.lastDealerRoundAt) : null
  if (last && Date.now() - last.getTime() < SILENT_AFTER_MS) {
    return ''
  }
  const since = last ? `Nguồn không có ván mới từ ${last.toLocaleString('vi-VN')}` : 'Nguồn chưa có ván nào'
  return hit ? `${since} · cần đăng nhập lại HITCLUB` : since
}

export default function Games({ onExpired }: { onExpired: () => void }): ReactNode {
  const [games, setGames] = useState<AdminGame[] | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState('')
  const [editing, setEditing] = useState<number | null>(null)
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [reload, setReload] = useState(0)

  useEffect(() => {
    let alive = true
    setLoading(true)
    setError('')
    api.listGames().then((result) => {
      if (!alive) {
        return
      }
      if (result.ok) {
        setGames(result.value)
      } else if (result.status === 401) {
        onExpired()
      } else {
        setError('Không tải được danh sách game.')
        setGames(null)
      }
      setLoading(false)
    })
    return () => {
      alive = false
    }
  }, [reload, onExpired])

  async function flip(game: AdminGame, open: boolean): Promise<void> {
    setBusy(true)
    const result = await api.setGameSwitch(game.id, open, note.trim() || null)
    setBusy(false)
    if (result.ok) {
      setEditing(null)
      setNote('')
      setReload((x) => x + 1)
    } else if (result.status === 401) {
      onExpired()
    } else if (result.error === api.STEP_UP_REQUIRED) {
      setError(api.STEP_UP_WORDS)
    } else if (result.error === 'not_openable') {
      setError('Game này chưa mở được từ admin (chưa có host chạy, hoặc là bàn bài).')
    } else {
      setError('Không đổi được trạng thái game.')
    }
  }

  function startEdit(id: number): void {
    setEditing(id)
    setNote('')
    setError('')
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Đóng / mở game</h1>
          <p className="page-sub reveal d1">Đóng chặn mở ván MỚI; ván đang chạy vẫn chơi hết. Mở lại từ ván kế.</p>
        </div>
      </div>

      {error ? (
        <div className="card card-pad reveal" style={{ color: 'var(--danger)', marginBottom: '1rem' }} role="alert">{error}</div>
      ) : null}

      <div className="table-wrap reveal d2">
        <table className="tbl">
          <thead>
            <tr>
              <th>Game</th>
              <th>Trạng thái</th>
              <th>Host</th>
              <th>Đổi lần cuối</th>
              <th style={{ textAlign: 'right' }}>Thao tác</th>
            </tr>
          </thead>
          <tbody>
            {games?.map((game) => {
              const canOpen = !game.tableHosted && game.driven
              return (
                <tr key={game.id}>
                  <td>
                    <div className="acct">
                      <span className="av"><Icon name="dice" /></span>
                      <div>
                        <div className="nm">{GAMES[game.id] ?? `Game ${game.id}`}</div>
                        <div className="id">#{game.id}</div>
                        {sourceSilence(game) ? <div className="muted-sm" style={{ color: 'var(--danger)' }}>{sourceSilence(game)}</div> : null}
                      </div>
                    </div>
                  </td>
                  <td><span className={`pill ${game.open ? 'ok' : 'fail'}`}>{game.open ? 'Đang mở' : 'Đã đóng'}</span></td>
                  <td><span className="muted-sm">{game.tableHosted ? 'Bàn bài' : game.driven ? 'Có host' : 'Chưa có host'}</span></td>
                  <td><span className="muted-sm">{game.changedBy} · {new Date(game.changedAt).toLocaleString('vi-VN')}{game.note ? ` · ${game.note}` : ''}</span></td>
                  <td style={{ textAlign: 'right' }}>
                    {editing === game.id ? (
                      <span className="row-confirm">
                        <input className="input" style={{ maxWidth: '12rem' }} placeholder="Ghi chú (tuỳ chọn)" value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} />
                        <button type="button" className={`btn sm ${game.open ? 'danger' : 'primary'}`} disabled={busy} onClick={() => flip(game, !game.open)}>
                          {game.open ? 'Đóng' : 'Mở'}
                        </button>
                        <button type="button" className="btn sm" disabled={busy} onClick={() => { setEditing(null); setNote('') }}>Huỷ</button>
                      </span>
                    ) : game.open ? (
                      <button type="button" className="btn sm danger" onClick={() => startEdit(game.id)}>Đóng</button>
                    ) : canOpen ? (
                      <button type="button" className="btn sm primary" onClick={() => startEdit(game.id)}>Mở</button>
                    ) : (
                      <button type="button" className="btn sm" disabled title={game.tableHosted ? 'Bàn bài — mở ở nơi khác' : 'Chưa có host chạy game này'}>Mở</button>
                    )}
                  </td>
                </tr>
              )
            })}
            {loading ? <tr><td colSpan={5} className="tbl-empty">Đang tải…</td></tr> : null}
            {!loading && games && games.length === 0 ? <tr><td colSpan={5} className="tbl-empty">Chưa có game nào.</td></tr> : null}
          </tbody>
        </table>
      </div>
    </>
  )
}

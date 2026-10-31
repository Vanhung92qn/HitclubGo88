import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { CardBotSettings, CardBotsPage } from './api'

// The card games the tables host: gid -> name (game.card_game carries no name).
const GAMES: Record<number, string> = {
  1: 'Tiến Lên',
  2: 'Sâm Lốc',
  4: 'Mậu Binh',
  5: 'Liêng',
  6: 'Poker',
  7: 'Xì Tố',
  8: 'Phỏm',
}

// The games whose bots play today (docs/THIET-KE-BOT-GAME-BAI.md §9): all five card games since 2026-10-28.
const PLAYING = new Set([1, 2, 4, 5, 8])

const SKILLS: ReadonlyArray<{ value: number; label: string }> = [
  { value: 3, label: 'Cao thủ' },
  { value: 2, label: 'Mốc' },
  { value: 1, label: 'Mới tập' },
]

// recoveryMode (V094; docs/THIET-KE-BOT-GAME-BAI.md §12): 1 light (the bias) · 2 strong (the strongest of many deals) · 0 off.
const RECOVERY: ReadonlyArray<{ value: number; label: string }> = [
  { value: 1, label: 'Nhẹ: bài đẹp nhất bàn' },
  { value: 2, label: 'Mạnh: bài mạnh nhất' },
  { value: 0, label: 'Tắt' },
]

const REFRESH_MS = 5000

function money(n: number): string {
  return n.toLocaleString('vi-VN')
}

function seconds(ms: number): string {
  return String(Math.round(ms / 100) / 10)
}

function millions(n: number): string {
  return `${(n / 1_000_000).toLocaleString('vi-VN')} tr`
}

function clock(at: string): string {
  return new Date(at).toLocaleString('vi-VN')
}

export default function CardBots({ onExpired }: { onExpired: () => void }): ReactNode {
  const [page, setPage] = useState<CardBotsPage | null>(null)
  const [draft, setDraft] = useState<Record<number, CardBotSettings>>({})
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const [stopArmed, setStopArmed] = useState(false)
  const [reload, setReload] = useState(0)

  useEffect(() => {
    let alive = true
    function load(first: boolean): void {
      api.getCardBots().then((r) => {
        if (!alive) {
          return
        }
        if (r.ok) {
          setPage(r.value)
          if (first) {
            setDraft(Object.fromEntries(r.value.settings.map((s) => [s.gameId, s])))
          }
        } else if (r.status === 401) {
          onExpired()
        } else {
          setError('Không tải được trang bot game bài.')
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

  function edit(gameId: number, change: Partial<CardBotSettings>): void {
    setDraft((d) => ({ ...d, [gameId]: { ...d[gameId], ...change } }))
  }

  // A number typed in seconds, kept in milliseconds.
  function ms(text: string): number {
    const n = Number(text)
    return Number.isFinite(n) ? Math.round(n * 1000) : 0
  }

  async function save(gameId: number): Promise<void> {
    const row = draft[gameId]
    if (!row) {
      return
    }
    setBusy(true)
    setError('')
    const r = await api.setCardBots(row)
    setBusy(false)
    if (r.ok) {
      setReload((x) => x + 1)
    } else if (r.status === 401) {
      onExpired()
    } else if (r.error === 'forbidden') {
      setError('Cần quyền Super Admin.')
    } else if (r.error === 'out_of_bounds') {
      setError('Có giá trị ngoài giới hạn (vd. nghĩ ít nhất 0,2 giây; số bot 0–8; khoảng "từ" không lớn hơn "đến"; "gỡ tới" phải trên −trần lỗ).')
    } else {
      setError('Không lưu được.')
    }
  }

  // Two presses: the first arms the button, the second switches every game's bots off.
  async function stopAll(): Promise<void> {
    if (!stopArmed) {
      setStopArmed(true)
      return
    }
    setStopArmed(false)
    setBusy(true)
    setError('')
    setNotice('')
    const r = await api.stopCardBots()
    setBusy(false)
    if (r.ok) {
      setNotice(r.value > 0 ? `Đã tắt bot ở ${r.value} game: mỗi bot rời bàn sau ván đang chơi, không bot nào vào thêm.` : 'Không game nào đang bật bot.')
      setReload((x) => x + 1)
    } else if (r.status === 401) {
      onExpired()
    } else if (r.error === 'forbidden') {
      setError('Cần quyền Super Admin.')
    } else {
      setError('Không gọi được bot rời.')
    }
  }

  return (
    <>
      <div className="page-head">
        <div>
          <h1 className="page-title reveal">Bot game bài</h1>
          <p className="page-sub reveal d1">
            Bot là người chơi không có trình duyệt: vào bàn có người đang chờ, sẵn sàng, đánh, rời — qua đúng các cửa của trình duyệt,
            tiền đi đúng đường của người chơi, chỉ thấy đúng bài của ghế mình. Đổi cài đặt có hiệu lực trong khoảng 2 giây.
          </p>
        </div>
        <div className="page-actions reveal d2">
          {page ? (
            <span className={`pill ${page.reserve.bots > 0 ? 'ok' : 'fail'}`}>
              Kho bot: {money(page.reserve.bots)} tài khoản · {money(page.reserve.coins)} xu
            </span>
          ) : null}
          <button type="button" className="btn danger" disabled={busy} onClick={() => void stopAll()} onBlur={() => setStopArmed(false)}
            title="Tắt bot ở mọi game: mỗi bot rời bàn sau ván đang chơi">
            {stopArmed ? 'Bấm lần nữa để tắt bot mọi game' : 'Gọi bot rời hết'}
          </button>
        </div>
      </div>

      {error ? (
        <div className="card card-pad reveal" style={{ color: 'var(--danger)', marginBottom: '1rem' }} role="alert">{error}</div>
      ) : null}
      {notice ? (
        <div className="card card-pad reveal" style={{ marginBottom: '1rem' }} role="status">{notice}</div>
      ) : null}

      <div className="table-wrap reveal d1">
        <table className="tbl">
          <thead>
            <tr>
              <th>Game</th>
              <th>Bật</th>
              <th>Bot mỗi bàn</th>
              <th>Vào sau (giây)</th>
              <th>Ngồi bao nhiêu ván</th>
              <th>Nghĩ (giây)</th>
              <th>Sức chơi</th>
              <th>Bot ngồi chờ (cao điểm)</th>
              <th style={{ textAlign: 'right' }}>Lưu</th>
            </tr>
          </thead>
          <tbody>
            {(page?.settings ?? []).map((saved) => {
              const s = draft[saved.gameId] ?? saved
              const playing = PLAYING.has(s.gameId)
              return (
                <tr key={s.gameId}>
                  <td>
                    <div className="acct">
                      <span className="av"><Icon name="bot" /></span>
                      <div>
                        <div className="nm">{GAMES[s.gameId] ?? `Game ${s.gameId}`}</div>
                        <div className="id">#{s.gameId}{playing ? '' : ' · bot chưa chơi game này'}</div>
                      </div>
                    </div>
                  </td>
                  <td>
                    <label className="row-confirm">
                      <input type="checkbox" checked={s.enabled} disabled={busy} onChange={(e) => edit(s.gameId, { enabled: e.target.checked })} />
                      <span className={`pill ${saved.enabled ? 'ok' : 'wait'}`}>{saved.enabled ? 'Đang bật' : 'Tắt'}</span>
                    </label>
                  </td>
                  <td>
                    <input className="input" style={{ maxWidth: '4.5rem' }} type="number" min={0} max={8} value={s.botsPerTable} disabled={busy}
                      onChange={(e) => edit(s.gameId, { botsPerTable: Math.round(Number(e.target.value)) })} />
                  </td>
                  <td>
                    <span className="row-confirm">
                      <input className="input" style={{ maxWidth: '4.5rem' }} type="number" min={0} step={0.5} value={seconds(s.joinMinMs)} disabled={busy}
                        onChange={(e) => edit(s.gameId, { joinMinMs: ms(e.target.value) })} />
                      –
                      <input className="input" style={{ maxWidth: '4.5rem' }} type="number" min={0} step={0.5} value={seconds(s.joinMaxMs)} disabled={busy}
                        onChange={(e) => edit(s.gameId, { joinMaxMs: ms(e.target.value) })} />
                    </span>
                  </td>
                  <td>
                    <span className="row-confirm">
                      <input className="input" style={{ maxWidth: '4.5rem' }} type="number" min={1} value={s.roundsMin} disabled={busy}
                        onChange={(e) => edit(s.gameId, { roundsMin: Math.round(Number(e.target.value)) })} />
                      –
                      <input className="input" style={{ maxWidth: '4.5rem' }} type="number" min={1} value={s.roundsMax} disabled={busy}
                        onChange={(e) => edit(s.gameId, { roundsMax: Math.round(Number(e.target.value)) })} />
                    </span>
                  </td>
                  <td>
                    <span className="row-confirm">
                      <input className="input" style={{ maxWidth: '4.5rem' }} type="number" min={0.2} step={0.1} value={seconds(s.thinkMinMs)} disabled={busy}
                        onChange={(e) => edit(s.gameId, { thinkMinMs: ms(e.target.value) })} />
                      –
                      <input className="input" style={{ maxWidth: '4.5rem' }} type="number" min={0.2} step={0.1} value={seconds(s.thinkMaxMs)} disabled={busy}
                        onChange={(e) => edit(s.gameId, { thinkMaxMs: ms(e.target.value) })} />
                    </span>
                  </td>
                  <td>
                    <select className="input" value={s.skill} disabled={busy} onChange={(e) => edit(s.gameId, { skill: Number(e.target.value) })}>
                      {SKILLS.map((k) => (
                        <option key={k.value} value={k.value}>{k.label}</option>
                      ))}
                    </select>
                  </td>
                  <td>
                    <input className="input" style={{ maxWidth: '5rem' }} type="number" min={0} max={500} value={s.listPeak} disabled={busy}
                      title="Số bot ngồi sẵn ở mức cược đông nhất lúc đông nhất (21–22 giờ); kho bot không đủ thì tự thu nhỏ; 0 = tắt"
                      onChange={(e) => edit(s.gameId, { listPeak: Math.round(Number(e.target.value)) })} />
                  </td>
                  <td style={{ textAlign: 'right' }}>
                    <button className="btn btn-primary" type="button" disabled={busy} onClick={() => void save(s.gameId)}>Lưu</button>
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
      <p className="page-sub" style={{ marginTop: '.75rem' }}>
        "Bot ngồi chờ": bot ngồi thật ở bàn của từng mức cược, mỗi bàn từ 1 tới số ghế − 1 bot (luôn chừa chỗ cho người), và
        danh sách bàn hiện đúng số người đang ngồi — không còn số ảo. Con số là lúc đông nhất ở mức cược đông nhất; ít hơn ở mức
        cao và lúc vắng (rạng sáng); kho bot không đủ thì cả đường cong thu nhỏ theo kho. Bàn chưa có người thật thì không bao
        giờ chia ván; người vào thì bot chơi cùng. Mỗi bot chờ ngồi 20–90 phút rồi nhường chỗ cho bot khác.
        "Bot mỗi bàn": số bot tối đa lấp thêm vào bàn có người (8 = lấp đầy). Bot chủ bàn đợi 4–9 giây cho đủ người rồi mới bắt
        đầu (bàn đủ người thì bắt đầu ngay). Bot nghĩ trong khoảng đã đặt, không bao giờ quá thanh lượt của game. "Cao thủ": cả
        năm game đều có não riêng — Tiến Lên, Sâm Lốc, Phỏm thử từng nước trên nhiều cách chia lá chưa thấy, Mậu Binh thử từng
        cách xếp, Liêng đọc lần tố của từng người.
      </p>

      <h2 className="t-h reveal" style={{ margin: '1.5rem 0 .5rem' }}>Nhả cho người</h2>
      <p className="page-sub" style={{ marginTop: 0 }}>
        Mọi bot là một não Siêu cao thủ nhìn thấy bài của cả bàn; ván thường bot đánh để thắng. "Mức nhả" là phần ván có người được
        bốc làm ván nhả: người được chia bài đẹp nhất bàn, bot vẫn đánh như người giỏi nhưng chọn đường để người thắng và mất ít
        nhất có thể. "Tự động": mức đó dành cho người chưa thắng chưa thua trong ngày; người càng lỗ, hoặc thua nhiều ván liền, thì
        nhả càng nhiều (tối đa 90%); người lãi tới 40 lần mức cược thì không nhả nữa. Tắt tự động thì giữ đúng mức đã đặt. 0 = không
        bao giờ nhả. "Ván thường, bài mạnh nhất về bot": ở các ván không nhả, bộ bài chia sao cho tay mạnh nhất bàn là của bot — Liêng và
        Mậu Binh do bài quyết định nên không có nó bot không thể "bất bại"; có nó thì tỉ lệ người thắng gần bằng mức nhả. Mỗi ván hiện
        ở bảng "Ván đã can thiệp" của trang Can thiệp game bài.
      </p>
      <div className="table-wrap reveal d1">
        <table className="tbl">
          <thead>
            <tr>
              <th>Game</th>
              <th>Mức nhả (%)</th>
              <th>Tự động theo ngày của người</th>
              <th>Ván thường, bài mạnh nhất về bot</th>
              <th style={{ textAlign: 'right' }}>Lưu</th>
            </tr>
          </thead>
          <tbody>
            {(page?.settings ?? []).map((saved) => {
              const s = draft[saved.gameId] ?? saved
              return (
                <tr key={s.gameId}>
                  <td>
                    <div className="nm">{GAMES[s.gameId] ?? `Game ${s.gameId}`}</div>
                    <div className="id">đang lưu: {saved.givePercent}%{saved.giveAuto ? ', tự động' : ''}{saved.winDeals ? ', bài về bot' : ''}</div>
                  </td>
                  <td>
                    <input className="input" style={{ maxWidth: '5rem' }} type="number" min={0} max={100} value={s.givePercent} disabled={busy}
                      onChange={(e) => edit(s.gameId, { givePercent: Math.round(Number(e.target.value)) })} />
                  </td>
                  <td>
                    <input type="checkbox" checked={s.giveAuto} disabled={busy}
                      onChange={(e) => edit(s.gameId, { giveAuto: e.target.checked })} />
                  </td>
                  <td>
                    <input type="checkbox" checked={s.winDeals} disabled={busy}
                      onChange={(e) => edit(s.gameId, { winDeals: e.target.checked })} />
                  </td>
                  <td style={{ textAlign: 'right' }}>
                    <button className="btn btn-primary" type="button" disabled={busy} onClick={() => void save(s.gameId)}>Lưu</button>
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>

      <h2 className="t-h reveal" style={{ margin: '1.5rem 0 .5rem' }}>Trần lỗ ngày và gỡ lỗ</h2>
      <p className="page-sub" style={{ marginTop: 0 }}>
        Một bot lỗ trong ngày (giờ Việt Nam, tính từ sổ: các ván đã quyết toán) chạm trần thì từ ván sau nó được chia bài tốt
        hơn, tới khi net ngày của nó lên lại ngưỡng "gỡ tới". Nhẹ: bài của nó đẹp nhất bàn nhưng vẫn phải đánh để thắng — gỡ từ
        từ. Mạnh: bài mạnh nhất trong 200 bộ chia — gỡ nhanh. Set bài tay ở trang Can thiệp game bài luôn được ưu tiên; mỗi ván gỡ
        hiện ở bảng "Ván đã can thiệp" của trang đó. Trần 0 = không bao giờ gỡ.
      </p>
      <div className="table-wrap reveal d1">
        <table className="tbl">
          <thead>
            <tr>
              <th>Game</th>
              <th>Trần lỗ ngày (xu)</th>
              <th>Chế độ gỡ</th>
              <th>Gỡ tới: net ngày ≥ (xu)</th>
              <th>Chỉ ở bàn có người</th>
              <th style={{ textAlign: 'right' }}>Lưu</th>
            </tr>
          </thead>
          <tbody>
            {(page?.settings ?? []).map((saved) => {
              const s = draft[saved.gameId] ?? saved
              return (
                <tr key={s.gameId}>
                  <td>
                    <div className="nm">{GAMES[s.gameId] ?? `Game ${s.gameId}`}</div>
                    <div className="id">đang lưu: trần {money(saved.lossCap)} · {RECOVERY.find((k) => k.value === saved.recoveryMode)?.label ?? saved.recoveryMode}</div>
                  </td>
                  <td>
                    <input className="input" style={{ maxWidth: '9rem' }} type="number" min={0} step={50000} value={s.lossCap} disabled={busy}
                      onChange={(e) => edit(s.gameId, { lossCap: Math.round(Number(e.target.value)) })} />
                  </td>
                  <td>
                    <select className="input" value={s.recoveryMode} disabled={busy} onChange={(e) => edit(s.gameId, { recoveryMode: Number(e.target.value) })}>
                      {RECOVERY.map((k) => (
                        <option key={k.value} value={k.value}>{k.label}</option>
                      ))}
                    </select>
                  </td>
                  <td>
                    <input className="input" style={{ maxWidth: '9rem' }} type="number" step={50000} value={s.recoveryExit} disabled={busy}
                      title="0 = gỡ tới hoà; −100000 = gỡ tới còn lỗ 100.000"
                      onChange={(e) => edit(s.gameId, { recoveryExit: Math.round(Number(e.target.value)) })} />
                  </td>
                  <td>
                    <input type="checkbox" checked={s.recoverWithPeopleOnly} disabled={busy}
                      title="Bàn toàn bot thì gỡ là lấy của bot khác — vô ích"
                      onChange={(e) => edit(s.gameId, { recoverWithPeopleOnly: e.target.checked })} />
                  </td>
                  <td style={{ textAlign: 'right' }}>
                    <button className="btn btn-primary" type="button" disabled={busy} onClick={() => void save(s.gameId)}>Lưu</button>
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>

      <h2 className="t-h reveal" style={{ margin: '1.5rem 0 .5rem' }}>Hôm nay</h2>
      <p className="page-sub" style={{ marginTop: 0 }}>
        Từ 00:00 giờ Việt Nam{page ? ` (${clock(page.today.since)})` : ''}, các ván đã quyết toán có bot ngồi và có người chơi được
        chia. Lãi/lỗ là số của sổ cái: dương là bot thắng, âm là người chơi thắng bot. Ván chỉ có bot (dàn sẵn chờ người) không tính
        ở đây: xem bảng dưới. Cập nhật mỗi 5 giây.
      </p>
      <div className="table-wrap reveal d1">
        <table className="tbl">
          <thead>
            <tr>
              <th>Game</th>
              <th>Ván</th>
              <th>Bot đã chơi</th>
              <th>Lãi/lỗ của bot (xu)</th>
              <th>Phế bot trả (xu)</th>
            </tr>
          </thead>
          <tbody>
            {page && page.today.games.length === 0 ? (
              <tr><td colSpan={5} className="muted-sm">Chưa có ván nào có bot hôm nay.</td></tr>
            ) : null}
            {(page?.today.games ?? []).map((g) => (
              <tr key={g.gameId}>
                <td>{GAMES[g.gameId] ?? `Game ${g.gameId}`}</td>
                <td>{money(g.rounds)}</td>
                <td>{money(g.bots)}</td>
                <td><span className={`pill ${g.net >= 0 ? 'ok' : 'fail'}`}>{money(g.net)}</span></td>
                <td>{money(g.rake)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <h2 className="t-h reveal" style={{ margin: '1.5rem 0 .5rem' }}>Ván dàn sẵn hôm nay</h2>
      <p className="page-sub" style={{ marginTop: 0 }}>
        Ván chỉ có bot, đánh tới gần cuối rồi đứng chờ người vào xem (khoảng 30% lần bấm ô). Không tính vào bảng trên và không tính
        vào gỡ lỗ; phế các ván này đi từ ví bot sang nhà cái. Chỉ đọc.
      </p>
      <div className="table-wrap reveal d1">
        <table className="tbl">
          <thead>
            <tr>
              <th>Game</th>
              <th>Ván dàn sẵn</th>
              <th>Phế bot trả (xu)</th>
            </tr>
          </thead>
          <tbody>
            {page && page.today.staged.length === 0 ? (
              <tr><td colSpan={3} className="muted-sm">Chưa có ván dàn sẵn nào quyết toán hôm nay.</td></tr>
            ) : null}
            {(page?.today.staged ?? []).map((g) => (
              <tr key={g.gameId}>
                <td>{GAMES[g.gameId] ?? `Game ${g.gameId}`}</td>
                <td>{money(g.rounds)}</td>
                <td>{money(g.rake)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <h2 className="t-h reveal" style={{ margin: '1.5rem 0 .5rem' }}>Bot đang ngồi{page ? ` (${page.sittings.length})` : ''}</h2>
      <p className="page-sub" style={{ marginTop: 0 }}>
        "Đang": chờ người — bàn chỉ có bot (có thể đang giữ một ván dàn sẵn cho người); chơi — có người thật ở bàn. "Ván" và "Lãi/lỗ": các ván đã quyết toán ở
        bàn đó từ lúc bot ngồi xuống. "Ví": số dư ví chính lúc này (Liêng: chưa tính chip đang trên bàn).
      </p>
      <div className="table-wrap reveal d1">
        <table className="tbl">
          <thead>
            <tr>
              <th>Game</th>
              <th>Bàn</th>
              <th>Mức cược</th>
              <th>Ghế</th>
              <th>Bot</th>
              <th>Đang</th>
              <th>Ngồi từ</th>
              <th>Ván</th>
              <th>Lãi/lỗ (xu)</th>
              <th>Ví (xu)</th>
            </tr>
          </thead>
          <tbody>
            {page && page.sittings.length === 0 ? (
              <tr><td colSpan={10} className="muted-sm">Không bot nào đang ngồi.</td></tr>
            ) : null}
            {(page?.sittings ?? []).map((b) => (
              <tr key={b.playerId}>
                <td>{GAMES[b.gameId] ?? `Game ${b.gameId}`}</td>
                <td>#{b.tableId} · {b.seats} ghế</td>
                <td>{money(b.stake)}</td>
                <td>{b.seat}</td>
                <td>{b.username}</td>
                <td><span className={`pill ${b.waiting ? 'wait' : 'ok'}`}>{b.waiting ? 'Chờ người' : 'Chơi'}</span></td>
                <td>{clock(b.seatedAt)}</td>
                <td>{money(b.rounds)}</td>
                <td><span className={`pill ${b.net >= 0 ? 'ok' : 'fail'}`}>{money(b.net)}</span></td>
                <td>{money(b.balance)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <h2 className="t-h reveal" style={{ margin: '1.5rem 0 .5rem' }}>Kho bot theo số dư ví</h2>
      <div className="table-wrap reveal d1">
        <table className="tbl">
          <thead>
            <tr>
              <th>Số dư ví chính</th>
              <th>Số bot</th>
              <th>Tổng xu</th>
            </tr>
          </thead>
          <tbody>
            {(page?.bands ?? []).map((band) => (
              <tr key={band.least}>
                <td>{band.most === null ? `từ ${millions(band.least)}` : `${millions(band.least)} – dưới ${millions(band.most)}`}</td>
                <td>{money(band.bots)}</td>
                <td>{money(band.coins)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </>
  )
}

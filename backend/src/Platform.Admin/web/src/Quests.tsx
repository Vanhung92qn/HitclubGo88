import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { Icon } from './icons'
import * as api from './api'
import type { AdminGame, AdminQuest, AdminQuestBoard, AdminQuestClaim, AdminQuestFields, AdminQuestRules } from './api'
import { GAME_NAMES } from './gameNames'
import './quests.css'

// "Nhiệm vụ" (V775, V841; ticket 06 item 2): the quests of the lobby's popup — what each asks, what it pays, whether it is on, in what
// order, and who has been paid. The Api reads the catalog at every board, so a change here is on the players' screens at their next read;
// no client build. Every word a player sees is the quest's own title and content, written here.

const MEASURES: { value: number; label: string; short: string; unit: string }[] = [
  { value: 1, label: 'Số ván đã chơi', short: 'Chơi', unit: 'ván' },
  { value: 2, label: 'Tiền cược (phần thật sự được chơi)', short: 'Cược', unit: 'xu' },
  { value: 3, label: 'Số ván thắng', short: 'Thắng', unit: 'ván' },
]

const ERRORS: Record<string, string> = {
  bad_code: 'Mã chỉ gồm chữ HOA và số, bắt đầu bằng chữ, tối đa 16 ký tự — và không được là KDG01.',
  code_taken: 'Mã này đã có nhiệm vụ khác dùng.',
  bad_title: 'Tiêu đề từ 1 đến 60 ký tự.',
  bad_content: 'Nội dung từ 1 đến 200 ký tự.',
  top_up_word: 'Nội dung có từ mà client đọc thành "nạp tiền": nút sẽ mở popup nạp. Bỏ từ đó, hoặc chọn một ô sảnh cho nút "Đi tới".',
  bad_measure: 'Chưa chọn cách đếm.',
  bad_games: 'Chọn từ 1 đến 50 game, hoặc bật "mọi game".',
  bad_target: 'Đích phải từ 1 trở lên.',
  bad_reward: 'Thưởng phải từ 1 đến 1.000.000.000 xu.',
  bad_lobby_game: 'Ô sảnh chỉ gồm chữ thường, số và gạch dưới (vgmn_100), tối đa 32 ký tự.',
  refused: 'Cơ sở dữ liệu từ chối giá trị này.',
  claimed: 'Đã có người nhận thưởng nhiệm vụ này nên không xoá được — hãy tắt nó.',
  full: 'Danh mục đã đầy. Xoá hoặc tắt bớt một nhiệm vụ.',
  not_found: 'Nhiệm vụ không còn nữa (có thể vừa bị xoá).',
  forbidden: 'Chỉ tài khoản superadmin được sửa.',
  csrf: 'Phiên đã cũ, tải lại trang rồi thử lại.',
  bad_request: 'Dữ liệu gửi lên không hợp lệ.',
}

const errorText = (code: string): string => ERRORS[code] ?? `Lỗi: ${code}`

const money = (n: number): string => n.toLocaleString('vi-VN')
const clock = (at: string): string => new Date(at).toLocaleString('vi-VN')

const EMPTY: AdminQuestFields = {
  code: '',
  daily: true,
  title: '',
  content: '',
  measure: 1,
  games: null,
  cardTables: false,
  target: 10,
  reward: 10000,
  lobbyGameId: null,
  enabled: false,
}

const fieldsOf = (quest: AdminQuest): AdminQuestFields => ({
  code: quest.code,
  daily: quest.daily,
  title: quest.title,
  content: quest.content,
  measure: quest.measure,
  games: quest.games,
  cardTables: quest.cardTables,
  target: quest.target,
  reward: quest.reward,
  lobbyGameId: quest.lobbyGameId,
  enabled: quest.enabled,
})

type Say = (tone: 'ok' | 'fail', text: string) => void
type Act = (run: () => Promise<api.Result<{ id: number }>>, done: string) => Promise<boolean>

export default function Quests({ onExpired }: { onExpired: () => void }): ReactNode {
  const [board, setBoard] = useState<AdminQuestBoard | null>(null)
  const [games, setGames] = useState<AdminGame[]>([])
  const [toast, setToast] = useState<{ tone: 'ok' | 'fail'; text: string } | null>(null)
  const [busy, setBusy] = useState(false)
  const [adding, setAdding] = useState<boolean | null>(null)
  const [editing, setEditing] = useState<number | null>(null)
  // One change at a time, held at once: `busy` disables the buttons only after React renders, so a double click could send twice.
  const inFlight = useRef(false)

  const load = useCallback(async () => {
    const r = await api.getQuests()
    if (r.ok) setBoard(r.value)
    else if (r.status === 401) onExpired()
  }, [onExpired])

  useEffect(() => {
    void load()
    void api.listGames().then((r) => {
      if (r.ok) setGames(r.value)
    })
  }, [load])

  useEffect(() => {
    if (!toast) return
    const t = window.setTimeout(() => setToast(null), 4000)
    return () => window.clearTimeout(t)
  }, [toast])

  const say: Say = (tone, text) => setToast({ tone, text })

  const act: Act = async (run, done) => {
    if (inFlight.current) return false
    inFlight.current = true
    setBusy(true)
    try {
      const r = await run()
      if (!r.ok) {
        if (r.status === 401) onExpired()
        say('fail', errorText(r.error))
        return false
      }

      say('ok', done)
      return true
    } finally {
      inFlight.current = false
      setBusy(false)
      await load()
    }
  }

  if (!board) {
    return (
      <div className="qs">
        <section className="qs-card"><p className="qs-empty">Đang tải…</p></section>
      </div>
    )
  }

  const on = board.quests.filter((q) => q.enabled)
  const claimsToday = board.quests.reduce((sum, q) => sum + q.claimsToday, 0)
  const paidToday = board.quests.reduce((sum, q) => sum + q.paidToday, 0)
  const groups: { daily: boolean; title: string; note: string }[] = [
    { daily: true, title: 'Nhiệm vụ ngày', note: 'Đếm lại từ 00:00 giờ Việt Nam; chưa nhận trong ngày là mất.' },
    { daily: false, title: 'Nhiệm vụ chung', note: 'Đếm từ ngày danh mục ra đời; mỗi tài khoản nhận một lần.' },
  ]

  return (
    <div className="qs">
      <header className="qs-hero">
        <div>
          <span className="qs-kicker">Sảnh game</span>
          <h1>Nhiệm vụ</h1>
          <p className="qs-hint">
            Danh mục nhiệm vụ của popup "Nhiệm vụ". Sửa ở đây là có hiệu lực ở lần người chơi mở popup kế tiếp — không cần build lại
            client. Thưởng trả bằng <strong>quỹ khuyến mãi</strong>; quỹ hết thì nút nhận báo "quỹ tạm hết".
          </p>
        </div>
        <div className="qs-kpis">
          <div className="qs-kpi good"><strong>{on.length}</strong><span>đang bật</span></div>
          <div className="qs-kpi"><strong>{board.quests.length}/{board.rules.mostQuests}</strong><span>nhiệm vụ</span></div>
          <div className="qs-kpi"><strong>{claimsToday}</strong><span>lượt nhận hôm nay</span></div>
          <div className="qs-kpi"><strong>{money(paidToday)}</strong><span>xu đã trả hôm nay</span></div>
        </div>
      </header>

      {groups.map((group) => {
        const list = board.quests.filter((q) => q.daily === group.daily)
        return (
          <section className="qs-card" key={String(group.daily)}>
            <div className="qs-ctitle">
              <div>
                <span className="qs-kicker">{group.note}</span>
                <h2>{group.title} ({list.length})</h2>
              </div>
              <button
                type="button"
                className="qs-btn primary"
                disabled={busy || board.quests.length >= board.rules.mostQuests}
                onClick={() => { setEditing(null); setAdding(adding === group.daily ? null : group.daily) }}
              >
                <Icon name="target" /> Thêm nhiệm vụ
              </button>
            </div>

            {adding === group.daily && (
              <QuestEditor
                rules={board.rules}
                games={games}
                initial={{ ...EMPTY, daily: group.daily }}
                groupFixed={false}
                busy={busy}
                onCancel={() => setAdding(null)}
                submit={async (fields) => {
                  if (await act(() => api.addQuest(fields), `Đã thêm nhiệm vụ ${fields.code}.`)) setAdding(null)
                }}
              />
            )}

            {list.length === 0 ? (
              <div className="qs-void">
                <span className="qs-void-orb"><Icon name="target" /></span>
                <strong>Chưa có nhiệm vụ nào ở nhóm này</strong>
                <span>Người chơi mở popup sẽ thấy nhóm này trống.</span>
              </div>
            ) : (
              <ol className="qs-list">
                {list.map((quest, i) => (
                  <QuestRow
                    key={quest.id}
                    quest={quest}
                    first={i === 0}
                    last={i === list.length - 1}
                    rules={board.rules}
                    games={games}
                    busy={busy}
                    editing={editing === quest.id}
                    onEdit={() => { setAdding(null); setEditing(editing === quest.id ? null : quest.id) }}
                    act={act}
                    onEdited={() => setEditing(null)}
                  />
                ))}
              </ol>
            )}
          </section>
        )
      })}

      <ClaimsCard quests={board.quests} onExpired={onExpired} />

      {toast && <div className={`qs-toast ${toast.tone}`} role="status">{toast.text}</div>}
    </div>
  )
}

// What a quest asks, in one line: the measure, its target and the games counted.
function asks(quest: AdminQuest): string {
  const measure = MEASURES.find((m) => m.value === quest.measure)
  const where = quest.games === null ? 'mọi game' : quest.games.map((id) => GAME_NAMES[id] ?? `Game ${id}`).join(', ')
  return `${measure?.short ?? `Cách đếm ${quest.measure}`} ${money(quest.target)} ${measure?.unit ?? ''} · ${where}${quest.cardTables ? '' : ' · không tính bàn bài'}`
}

function QuestRow({
  quest, first, last, rules, games, busy, editing, onEdit, act, onEdited,
}: {
  quest: AdminQuest
  first: boolean
  last: boolean
  rules: AdminQuestRules
  games: AdminGame[]
  busy: boolean
  editing: boolean
  onEdit: () => void
  act: Act
  onEdited: () => void
}): ReactNode {
  const [confirming, setConfirming] = useState(false)

  return (
    <li className={`qs-row${quest.enabled ? '' : ' off'}`}>
      <div className="qs-rhead">
        <div className="qs-rwho">
          <span className="qs-code">{quest.code}</span>
          <div className="qs-rtitle">
            <strong>{quest.title}</strong>
            <span className="qs-meta">{quest.content}</span>
          </div>
        </div>
        <div className="qs-rpay">
          <strong>{money(quest.reward)}</strong>
          <span>xu thưởng</span>
        </div>
      </div>

      <p className="qs-asks">{asks(quest)}</p>
      <p className="qs-meta">
        {quest.lobbyGameId ? <>Nút "Đi tới" mở <code>{quest.lobbyGameId}</code> · </> : <>Không có nút "Đi tới" · </>}
        Đã trả {quest.claims} lượt ({money(quest.paid)} xu){quest.claimsToday > 0 ? ` · hôm nay ${quest.claimsToday} lượt` : ''}
      </p>

      <div className="qs-ractions">
        <button
          type="button"
          className={`qs-btn${quest.enabled ? '' : ' primary'}`}
          disabled={busy}
          onClick={() => void act(() => api.setQuestEnabled(quest.id, !quest.enabled), quest.enabled ? `Đã tắt ${quest.code}.` : `Đã bật ${quest.code}.`)}
        >
          <Icon name={quest.enabled ? 'lock' : 'check'} /> {quest.enabled ? 'Tắt' : 'Bật'}
        </button>
        <button type="button" className="qs-btn" disabled={busy} onClick={onEdit}>
          <Icon name="pencil" /> {editing ? 'Đóng' : 'Sửa'}
        </button>
        <button type="button" className="qs-btn" disabled={busy || first} onClick={() => void act(() => api.moveQuest(quest.id, true), 'Đã đổi thứ tự.')}>
          ↑
        </button>
        <button type="button" className="qs-btn" disabled={busy || last} onClick={() => void act(() => api.moveQuest(quest.id, false), 'Đã đổi thứ tự.')}>
          ↓
        </button>
        {confirming ? (
          <>
            <button
              type="button"
              className="qs-btn danger"
              disabled={busy}
              onClick={() => { setConfirming(false); void act(() => api.deleteQuest(quest.id), `Đã xoá ${quest.code}.`) }}
            >
              Xoá hẳn
            </button>
            <button type="button" className="qs-btn" disabled={busy} onClick={() => setConfirming(false)}>Thôi</button>
          </>
        ) : (
          <button type="button" className="qs-btn" disabled={busy || quest.claims > 0} onClick={() => setConfirming(true)}>
            <Icon name="bug" /> Xoá
          </button>
        )}
        {quest.claims > 0 && !confirming && <span className="qs-note">đã có người nhận · chỉ tắt được</span>}
      </div>

      {editing && (
        <QuestEditor
          rules={rules}
          games={games}
          initial={fieldsOf(quest)}
          groupFixed
          busy={busy}
          onCancel={onEdited}
          submit={async (fields) => {
            if (await act(() => api.updateQuest(quest.id, fields), `Đã lưu ${fields.code}.`)) onEdited()
          }}
        />
      )}
    </li>
  )
}

function QuestEditor({
  rules, games, initial, groupFixed, busy, onCancel, submit,
}: {
  rules: AdminQuestRules
  games: AdminGame[]
  initial: AdminQuestFields
  groupFixed: boolean
  busy: boolean
  onCancel: () => void
  submit: (fields: AdminQuestFields) => Promise<void>
}): ReactNode {
  const [fields, setFields] = useState<AdminQuestFields>(initial)
  const set = <K extends keyof AdminQuestFields>(key: K, value: AdminQuestFields[K]): void => setFields((was) => ({ ...was, [key]: value }))
  const everyGame = fields.games === null
  const chosen = useMemo(() => new Set(fields.games ?? []), [fields.games])
  const lowered = fields.content.toLowerCase()
  const topUp = fields.lobbyGameId === null && rules.topUpWords.find((word) => lowered.includes(word))

  const toggleGame = (id: number): void => {
    const next = new Set(chosen)
    if (next.has(id)) next.delete(id)
    else next.add(id)
    set('games', [...next].sort((a, b) => a - b))
  }

  return (
    <form
      className="qs-form"
      onSubmit={(e) => { e.preventDefault(); void submit({ ...fields, code: fields.code.trim().toUpperCase() }) }}
    >
      <div className="qs-fgrid">
        <label className="qs-field">
          <span>Mã nhiệm vụ</span>
          <input value={fields.code} maxLength={16} placeholder="D6" onChange={(e) => set('code', e.target.value.toUpperCase())} required />
        </label>
        <label className="qs-field">
          <span>Nhóm</span>
          <select
            value={fields.daily ? 'daily' : 'normal'}
            disabled={groupFixed}
            onChange={(e) => set('daily', e.target.value === 'daily')}
          >
            <option value="daily">Nhiệm vụ ngày</option>
            <option value="normal">Nhiệm vụ chung</option>
          </select>
        </label>
        <label className="qs-field qs-wide">
          <span>Tiêu đề ({fields.title.trim().length}/{rules.mostTitle})</span>
          <input value={fields.title} maxLength={rules.mostTitle} onChange={(e) => set('title', e.target.value)} required />
        </label>
        <label className="qs-field qs-wide">
          <span>Nội dung ({fields.content.trim().length}/{rules.mostContent})</span>
          <input value={fields.content} maxLength={rules.mostContent} onChange={(e) => set('content', e.target.value)} required />
        </label>
        <label className="qs-field">
          <span>Cách đếm</span>
          <select value={fields.measure} onChange={(e) => set('measure', Number(e.target.value))}>
            {MEASURES.map((m) => <option key={m.value} value={m.value}>{m.label}</option>)}
          </select>
        </label>
        <label className="qs-field">
          <span>Đích ({MEASURES.find((m) => m.value === fields.measure)?.unit})</span>
          <input type="number" min={1} step={1} value={fields.target} onChange={(e) => set('target', Number(e.target.value))} required />
        </label>
        <label className="qs-field">
          <span>Thưởng (xu)</span>
          <input type="number" min={1} max={rules.mostReward} step={1} value={fields.reward} onChange={(e) => set('reward', Number(e.target.value))} required />
        </label>
        <label className="qs-field">
          <span>Ô sảnh cho nút "Đi tới"</span>
          <input
            value={fields.lobbyGameId ?? ''}
            maxLength={32}
            placeholder="vgmn_100 (để trống: không có nút)"
            onChange={(e) => set('lobbyGameId', e.target.value.trim() === '' ? null : e.target.value.trim().toLowerCase())}
          />
        </label>
      </div>

      <div className="qs-fgames">
        <div className="qs-frow">
          <label className="qs-check">
            <input type="checkbox" checked={everyGame} onChange={(e) => set('games', e.target.checked ? null : [])} />
            <span>Mọi game</span>
          </label>
          <label className="qs-check">
            <input type="checkbox" checked={fields.cardTables} onChange={(e) => set('cardTables', e.target.checked)} />
            <span>Tính cả ván bàn bài</span>
          </label>
        </div>
        {!everyGame && (
          <div className="qs-chips">
            {games.map((game) => (
              <button
                key={game.id}
                type="button"
                className={`qs-chip${chosen.has(game.id) ? ' on' : ''}`}
                onClick={() => toggleGame(game.id)}
              >
                {GAME_NAMES[game.id] ?? `Game ${game.id}`} <span className="qs-chip-id">#{game.id}</span>
              </button>
            ))}
            {games.length === 0 && <span className="qs-meta">Chưa đọc được danh sách game.</span>}
          </div>
        )}
        {!everyGame && <p className="qs-meta">Đã chọn {chosen.size}/{rules.mostGames} game.</p>}
      </div>

      <label className="qs-check">
        <input type="checkbox" checked={fields.enabled} onChange={(e) => set('enabled', e.target.checked)} />
        <span>Bật cho người chơi thấy</span>
      </label>

      {topUp && <p className="qs-warn">Nội dung có chữ "{topUp}": client sẽ biến nút thành nút nạp tiền. Đổi chữ, hoặc điền ô sảnh ở trên.</p>}

      <div className="qs-ractions">
        <button type="submit" className="qs-btn primary" disabled={busy}><Icon name="check" /> Lưu</button>
        <button type="button" className="qs-btn" disabled={busy} onClick={onCancel}>Huỷ</button>
      </div>
    </form>
  )
}

function ClaimsCard({ quests, onExpired }: { quests: AdminQuest[]; onExpired: () => void }): ReactNode {
  const [quest, setQuest] = useState<number | null>(null)
  const [claims, setClaims] = useState<AdminQuestClaim[]>([])
  const [more, setMore] = useState(false)
  const [loading, setLoading] = useState(false)

  const read = useCallback(async (before: string | null) => {
    setLoading(true)
    const r = await api.getQuestClaims(quest, before, 50)
    setLoading(false)
    if (!r.ok) {
      if (r.status === 401) onExpired()
      return
    }

    setClaims((was) => (before === null ? r.value : [...was, ...r.value]))
    setMore(r.value.length === 50)
  }, [onExpired, quest])

  useEffect(() => {
    void read(null)
  }, [read])

  return (
    <section className="qs-card">
      <div className="qs-ctitle">
        <div>
          <span className="qs-kicker">Mỗi lượt là một bút toán từ quỹ khuyến mãi</span>
          <h2>Ai đã nhận</h2>
        </div>
        <label className="qs-field">
          <span>Nhiệm vụ</span>
          <select value={quest ?? ''} onChange={(e) => setQuest(e.target.value === '' ? null : Number(e.target.value))}>
            <option value="">Tất cả</option>
            {quests.map((q) => <option key={q.id} value={q.id}>{q.code} · {q.title}</option>)}
          </select>
        </label>
      </div>

      {claims.length === 0 ? (
        <p className="qs-empty">{loading ? 'Đang tải…' : 'Chưa ai nhận thưởng nhiệm vụ nào.'}</p>
      ) : (
        <div className="qs-table">
          <table>
            <thead>
              <tr><th>Người chơi</th><th>Nhiệm vụ</th><th>Kỳ</th><th className="qs-num">Xu</th><th>Lúc</th></tr>
            </thead>
            <tbody>
              {claims.map((claim) => (
                <tr key={`${claim.playerId}-${claim.questId}-${claim.period}`}>
                  <td data-label="Người chơi">{claim.username} <span className="qs-meta">#{claim.playerId}</span></td>
                  <td data-label="Nhiệm vụ">{claim.code}</td>
                  <td data-label="Kỳ">{claim.period === 'once' ? 'một lần' : claim.period}</td>
                  <td data-label="Xu" className="qs-num">{money(claim.amount)}</td>
                  <td data-label="Lúc">{clock(claim.claimedAt)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {more && (
        <button
          type="button"
          className="qs-btn"
          disabled={loading}
          onClick={() => void read(claims[claims.length - 1]?.claimedAt ?? null)}
        >
          Xem thêm
        </button>
      )}
    </section>
  )
}

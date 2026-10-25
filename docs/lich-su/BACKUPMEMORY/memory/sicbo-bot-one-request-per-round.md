---
name: sicbo-bot-one-request-per-round
description: Sicbo bots gửi ĐÚNG 1 request/bot/ván (Index=1); nếu tách nhiều request phải gửi TỔNG dồn + Index khác
metadata:
  node_type: memory
  type: project
  originSessionId: 1ce5c3e6-e75e-40e0-9509-8d220117ec87
  modified: 2026-10-12T18:24:43.590Z
---

🔴 Sicbo (gid 407, hệ mới C:\SourceCode) — giao thức cược: `bettingDetails` mang **TỔNG dồn mỗi cửa**, server lấy `(total − held)` mỗi cửa (fix prod `75bc035`, 2026-10-13; trước đó server CỘNG mỗi request ⇒ test chủ nạp 26M bị tính 49M). Idempotency key `sb:bet:{round}:{batch}`, `batch` = `BetRequest.Index`.

`SicboBotDirector.RunRoundAsync` + `SicboBotPlan.ForRound` đảm bảo **mỗi bot gửi đúng 1 request/ván**: `for (bettor = 0..bettors-1)` mỗi placement một `Bettor` riêng, `bettors ≤ rosterSize = here.Count`, director map `pick[placement.Bettor]` ⇒ bot phân biệt. Lúc đó held=0 ⇒ amount mỗi cửa = total ⇒ server lấy đúng. **Không cần sửa gì sau 75bc035** (đã verify). `.Delay` chỉ rải các BOT KHÁC NHAU trong cửa sổ cược, KHÔNG phải nhiều request/1 bot.

🔴 Nếu sau này cho bot "cược thêm giữa ván" (nhiều request/bot/ván) sẽ dính 2 bẫy IM LẶNG cùng lúc: (1) phải gửi **tổng dồn mới** mỗi cửa, không phải phần tăng — gửi phần tăng thì server tính `total − held ≤ 0` ⇒ trả `AlreadyTaken`, bot cược hụt (không leak tiền, nhưng sai hành vi); (2) phải đổi `Index` (batch) mỗi request — để Index=1 cả hai ⇒ trùng idempotency key `sb:bet:{round}:1` ⇒ request 2 bị coi là trùng, bỏ. Liên quan [[bot-architecture-multigame-vip]], [[sicbo-cc30-trinh-sat]].

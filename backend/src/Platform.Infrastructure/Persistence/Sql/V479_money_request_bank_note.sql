-- V479 — the player reads "tiền", never "xu", and nothing of an approval (docs/THIET-KE-NAP-RUT.md §9; the owner, 2026-11-23: "thay hết
-- tất cả từ xu thành từ tiền … bỏ hết chỗ nào có chữ duyệt").
--
-- V477 gave its one bank a default note — the slip's note under the account on the client's deposit screen (TopupPopup.ts:386-388,
-- NganHangTaoPhieuTopupView.ts:422) — that speaks of "xu" and of an admin's approval, and V478 copied it into that bank's row. A row that
-- still holds those exact words, never changed by the admin, gets an empty note (the client then shows none); a note the admin typed is
-- theirs and stays. Data only: no table, constraint, grant or function changes. Production's rows were saved by the admin with empty
-- notes before this ran: it changes nothing there (a database built from the migrations is where the words remained).

UPDATE game.money_request_bank
   SET bank_note = '', changed_by = 'migration V479', changed_at = clock_timestamp()
 WHERE bank_note = 'Nhập số xu muốn nạp. Ô người gửi và ghi chú điền gì cũng được. Admin duyệt xong, xu vào ví.';

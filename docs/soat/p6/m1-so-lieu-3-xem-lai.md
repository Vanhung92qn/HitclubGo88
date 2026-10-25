M1 — ba lần xem lại một điểm sau khi phế ghi vào mười sáu ngăn (`CARD_BENCH_LOOK=tốc độ:cửa`; 400 bàn, 20 s sau 3 s; không quyết định gì).

## 100 quyết toán/s, cửa 6, năm cặp lượt

| pass | rate /s | load | door | run | scheduled | starved | achieved /s | p50 ms | p95 ms | p99 ms | max ms | call p50 ms | call p99 ms | hold call p50 ms | hold call p99 ms | sent again | server waits (share of busy-backend samples) | valid |
|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|---|
| 1 | 100 | rake | 6 | 1 | 2000 | 0 | 100.0 | 16.6 | 553.7 | 892.1 | 921 | 15.4 | 127.2 | 14.9 | 50.5 | 0 | CPU 64%, Client:waiting for the client inside a transaction 22%, IO:WalWrite 7%, Client:ClientRead 5%, LWLock:WALWrite 1%, IO:DataFileExtend 0% | yes |
| 1 | 100 | control | 6 | 1 | 2000 | 0 | 100.1 | 10.5 | 15.8 | 25.6 | 62 | 10.5 | 22.8 | 11.0 | 20.6 | 0 | CPU 75%, Client:waiting for the client inside a transaction 15%, IO:WalWrite 5%, Client:ClientRead 4%, LWLock:WALWrite 0%, IO:DataFileExtend 0% | yes |
| 1 | 100 | rake | 6 | 2 | 2000 | 0 | 100.0 | 11.9 | 17.9 | 50.0 | 120 | 11.9 | 29.6 | 12.5 | 23.0 | 0 | CPU 71%, Client:waiting for the client inside a transaction 17%, Client:ClientRead 6%, IO:WalWrite 5%, LWLock:WALWrite 0%, IO:DataFileExtend 0% | yes |
| 1 | 100 | control | 6 | 2 | 2000 | 0 | 100.0 | 12.2 | 465.8 | 767.5 | 813 | 12.0 | 83.4 | 13.8 | 81.6 | 0 | CPU 68%, Client:waiting for the client inside a transaction 19%, IO:WalWrite 6%, Client:ClientRead 5%, LWLock:WALWrite 1%, LWLock:BufferContent 0% | yes |
| 1 | 100 | rake | 6 | 3 | 2000 | 0 | 100.0 | 13.0 | 26.3 | 50.3 | 93 | 12.8 | 34.2 | 14.8 | 32.2 | 0 | CPU 71%, Client:waiting for the client inside a transaction 17%, IO:WalWrite 5%, Client:ClientRead 5%, LWLock:WALWrite 1%, IO:DataFileExtend 0% | yes |
| 1 | 100 | control | 6 | 3 | 2000 | 0 | 100.0 | 11.8 | 131.1 | 368.1 | 430 | 11.7 | 47.7 | 14.8 | 38.1 | 0 | CPU 71%, Client:waiting for the client inside a transaction 17%, IO:WalWrite 6%, Client:ClientRead 6%, LWLock:WALWrite 0%, IO:DataFileExtend 0% | yes |
| 1 | 100 | rake | 6 | 4 | 2000 | 0 | 100.1 | 12.1 | 18.1 | 32.9 | 79 | 12.0 | 23.7 | 15.3 | 27.6 | 0 | CPU 77%, Client:waiting for the client inside a transaction 14%, Client:ClientRead 5%, IO:WalWrite 4%, LWLock:WALWrite 0%, IO:DataFileRead 0% | yes |
| 1 | 100 | control | 6 | 4 | 2000 | 0 | 100.0 | 11.8 | 17.6 | 32.8 | 65 | 11.7 | 26.6 | 16.1 | 28.7 | 0 | CPU 76%, Client:waiting for the client inside a transaction 13%, Client:ClientRead 6%, IO:WalWrite 5%, LWLock:WALWrite 1% | yes |
| 1 | 100 | rake | 6 | 5 | 2000 | 0 | 100.0 | 12.2 | 15.8 | 22.5 | 49 | 12.1 | 20.6 | 16.5 | 24.5 | 0 | CPU 78%, Client:waiting for the client inside a transaction 12%, Client:ClientRead 5%, IO:WalWrite 4%, IO:DataFileExtend 0%, LWLock:WALWrite 0% | yes |
| 1 | 100 | control | 6 | 5 | 2000 | 0 | 97.7 | 14.0 | 690.6 | 855.0 | 945 | 12.6 | 113.8 | 18.2 | 160.3 | 0 | CPU 72%, Client:waiting for the client inside a transaction 17%, IO:WalWrite 6%, Client:ClientRead 4%, LWLock:WALWrite 1%, LWLock:BufferContent 0% | yes |

## 100 quyết toán/s, cửa 24, năm cặp lượt

| pass | rate /s | load | door | run | scheduled | starved | achieved /s | p50 ms | p95 ms | p99 ms | max ms | call p50 ms | call p99 ms | hold call p50 ms | hold call p99 ms | sent again | server waits (share of busy-backend samples) | valid |
|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|---|
| 1 | 100 | rake | 24 | 1 | 2000 | 0 | 100.9 | 47.9 | 121.5 | 194.6 | 274 | 37.2 | 176.7 | 33.2 | 137.6 | 0 | CPU 44%, Client:waiting for the client inside a transaction 38%, LWLock:WALWrite 7%, Client:ClientRead 5%, IO:WalWrite 5%, LWLock:BufferContent 0% | yes |
| 1 | 100 | control | 24 | 1 | 2000 | 0 | 100.0 | 48.9 | 123.5 | 203.4 | 420 | 39.2 | 140.2 | 34.8 | 134.4 | 0 | CPU 51%, Client:waiting for the client inside a transaction 34%, Client:ClientRead 7%, LWLock:WALWrite 3%, IO:WalWrite 3%, LWLock:BufferContent 1% | yes |
| 1 | 100 | rake | 24 | 2 | 2000 | 0 | 100.2 | 54.9 | 113.0 | 159.0 | 344 | 43.0 | 142.9 | 38.7 | 124.6 | 0 | CPU 48%, Client:waiting for the client inside a transaction 36%, Client:ClientRead 5%, LWLock:WALWrite 4%, IO:WalWrite 3%, IO:DataFileExtend 1% | yes |
| 1 | 100 | control | 24 | 2 | 2000 | 0 | 98.8 | 29.8 | 81.6 | 212.4 | 354 | 26.4 | 212.3 | 26.7 | 100.6 | 0 | CPU 47%, Client:waiting for the client inside a transaction 26%, Client:ClientRead 6%, LWLock:WALWrite 5%, Lock:extend 4%, LWLock:BufferContent 4% | yes |
| 1 | 100 | rake | 24 | 3 | 2000 | 0 | 100.1 | 28.5 | 69.9 | 183.3 | 286 | 26.0 | 183.3 | 26.6 | 73.2 | 0 | CPU 53%, Client:waiting for the client inside a transaction 27%, Client:ClientRead 5%, LWLock:BufferContent 4%, LWLock:WALWrite 3%, IO:WalWrite 3% | yes |
| 1 | 100 | control | 24 | 3 | 2000 | 0 | 100.1 | 28.3 | 63.2 | 313.1 | 437 | 25.6 | 249.8 | 28.1 | 69.7 | 0 | CPU 52%, Client:waiting for the client inside a transaction 24%, LWLock:BufferContent 7%, Client:ClientRead 6%, IO:WalWrite 4%, LWLock:WALWrite 3% | yes |
| 1 | 100 | rake | 24 | 4 | 2000 | 0 | 100.0 | 28.6 | 80.2 | 240.6 | 365 | 26.1 | 240.4 | 29.1 | 216.6 | 0 | CPU 51%, Client:waiting for the client inside a transaction 24%, Lock:extend 7%, Client:ClientRead 5%, IO:WalWrite 4%, IO:DataFileExtend 3% | yes |
| 1 | 100 | control | 24 | 4 | 2000 | 0 | 100.0 | 25.5 | 179.1 | 254.7 | 633 | 23.9 | 213.3 | 28.1 | 242.9 | 0 | CPU 61%, Client:waiting for the client inside a transaction 22%, LWLock:WALWrite 5%, Client:ClientRead 5%, IO:WalWrite 4%, Lock:extend 1% | yes |
| 1 | 100 | rake | 24 | 5 | 2000 | 0 | 100.0 | 21.5 | 46.8 | 110.8 | 278 | 20.9 | 109.8 | 25.8 | 62.3 | 0 | CPU 64%, Client:waiting for the client inside a transaction 19%, Client:ClientRead 6%, LWLock:WALWrite 4%, IO:WalWrite 4%, IO:DataFileExtend 2% | yes |
| 1 | 100 | control | 24 | 5 | 2000 | 0 | 100.0 | 23.5 | 69.1 | 165.0 | 328 | 21.7 | 102.3 | 28.2 | 78.0 | 0 | CPU 69%, Client:waiting for the client inside a transaction 18%, Client:ClientRead 5%, IO:WalWrite 4%, LWLock:BufferContent 1%, LWLock:WALWrite 1% | yes |

## 200 quyết toán/s, cửa 6, ba cặp lượt (lúc máy bớt tải: CPU 40–70 %)

| pass | rate /s | load | door | run | scheduled | starved | achieved /s | p50 ms | p95 ms | p99 ms | max ms | call p50 ms | call p99 ms | hold call p50 ms | hold call p99 ms | sent again | server waits (share of busy-backend samples) | valid |
|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|---|
| 1 | 200 | rake | 6 | 1 | 4000 | 3109 | 136.6 OVERLOADED | 3676.5 | 12895.2 | 13672.3 | 13914 | 22.6 | 62.9 | 22.6 | 78.2 | 0 | CPU 61%, Client:waiting for the client inside a transaction 25%, Client:ClientRead 6%, IO:WalWrite 5%, LWLock:WALWrite 3%, IO:DataFileExtend 0% | yes |
| 1 | 200 | control | 6 | 1 | 4000 | 3564 | 107.5 OVERLOADED | 10505.4 | 17484.8 | 17537.8 | 17561 | 22.8 | 60.5 | 25.2 | 63.7 | 0 | CPU 61%, Client:waiting for the client inside a transaction 23%, Client:ClientRead 7%, IO:WalWrite 5%, LWLock:WALWrite 3%, IO:DataFileExtend 0% | yes |
| 1 | 200 | rake | 6 | 2 | 4000 | 2299 | 181.0 OVERLOADED | 1212.2 | 2301.7 | 2343.0 | 2366 | 14.7 | 28.7 | 17.0 | 30.5 | 0 | CPU 67%, Client:waiting for the client inside a transaction 18%, Client:ClientRead 7%, IO:WalWrite 5%, LWLock:WALWrite 3%, IO:DataFileExtend 0% | yes |
| 1 | 200 | control | 6 | 2 | 4000 | 2502 | 179.7 OVERLOADED | 1354.0 | 2640.4 | 2662.5 | 2676 | 14.1 | 27.3 | 18.2 | 31.2 | 0 | CPU 68%, Client:waiting for the client inside a transaction 17%, Client:ClientRead 7%, IO:WalWrite 5%, LWLock:WALWrite 3%, IO:DataFileExtend 0% | yes |
| 1 | 200 | rake | 6 | 3 | 4000 | 2791 | 163.0 OVERLOADED | 3055.5 | 5386.7 | 5437.2 | 5463 | 15.0 | 37.3 | 19.6 | 46.9 | 0 | CPU 70%, Client:waiting for the client inside a transaction 15%, Client:ClientRead 6%, IO:WalWrite 5%, LWLock:WALWrite 3%, IO:DataFileExtend 0% | yes |
| 1 | 200 | control | 6 | 3 | 4000 | 3056 | 172.8 OVERLOADED | 1750.0 | 3213.1 | 3396.7 | 3431 | 13.0 | 32.0 | 19.8 | 45.5 | 0 | CPU 73%, Client:waiting for the client inside a transaction 14%, Client:ClientRead 6%, IO:WalWrite 4%, LWLock:WALWrite 2%, IO:DataFileExtend 0% | yes |

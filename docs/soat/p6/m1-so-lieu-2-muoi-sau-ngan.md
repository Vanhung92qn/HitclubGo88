M1: 400 tables of 2 seats (stake 1000, hold 100000, rake 200 bp, base 7000), 20 s a point after 3 s, 3 runs a point, 12 processors; PostgreSQL: server_version = 18.6, fsync = on, synchronous_commit = on, wal_sync_method = open_datasync, shared_buffers = 128MB, max_wal_size = 1GB, commit_delay = 0.

| pass | rate /s | load | door | run | scheduled | starved | achieved /s | p50 ms | p95 ms | p99 ms | max ms | call p50 ms | call p99 ms | hold call p50 ms | hold call p99 ms | sent again | server waits (share of busy-backend samples) | valid |
|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|---|
| 1 | 100 | rake | 6 | 1 | 2000 | 0 | 99.9 | 13.7 | 636.7 | 975.4 | 1014 | 13.5 | 110.4 | 13.4 | 67.0 | 0 | CPU 66%, Client:waiting for the client inside a transaction 16%, IO:WalWrite 7%, Client:ClientRead 7% | yes |
| 1 | 100 | control | 6 | 1 | 2000 | 0 | 99.3 | 133.4 | 291.4 | 326.6 | 344 | 21.2 | 63.7 | 22.5 | 67.4 | 0 | CPU 53%, Client:waiting for the client inside a transaction 30%, Client:ClientRead 7%, IO:WalWrite 6% | yes |
| 1 | 100 | rake | 6 | 2 | 2000 | 0 | 101.7 | 30.9 | 725.1 | 786.6 | 820 | 16.4 | 67.5 | 16.9 | 65.6 | 0 | CPU 58%, Client:waiting for the client inside a transaction 28%, IO:WalWrite 5%, Client:ClientRead 5% | yes |
| 1 | 100 | control | 6 | 2 | 2000 | 0 | 100.0 | 10.9 | 14.1 | 21.5 | 35 | 10.8 | 20.0 | 12.6 | 21.5 | 0 | CPU 77%, Client:waiting for the client inside a transaction 14%, Client:ClientRead 5%, IO:WalWrite 3% | yes |
| 1 | 100 | rake | 6 | 3 | 2000 | 0 | 101.9 | 11.7 | 429.4 | 732.1 | 842 | 11.6 | 25.6 | 13.8 | 23.6 | 0 | CPU 76%, Client:waiting for the client inside a transaction 14%, Client:ClientRead 5%, IO:WalWrite 4% | yes |
| 1 | 100 | control | 6 | 3 | 2000 | 0 | 100.0 | 10.0 | 11.9 | 13.8 | 34 | 9.9 | 13.6 | 12.7 | 16.8 | 0 | CPU 79%, Client:waiting for the client inside a transaction 13%, Client:ClientRead 7%, IO:WalWrite 2% | yes |
| 1 | 200 | rake | 6 | 1 | 4000 | 1448 | 170.1 OVERLOADED | 786.7 | 3613.4 | 3686.6 | 3708 | 13.9 | 44.0 | 17.8 | 60.6 | 0 | CPU 71%, Client:waiting for the client inside a transaction 17%, IO:WalWrite 6%, Client:ClientRead 4% | yes |
| 1 | 200 | control | 6 | 1 | 4000 | 0 | 193.6 | 423.1 | 724.9 | 747.2 | 759 | 12.6 | 21.0 | 17.9 | 27.2 | 0 | CPU 74%, Client:waiting for the client inside a transaction 15%, IO:WalWrite 6%, Client:ClientRead 5% | yes |
| 1 | 200 | rake | 6 | 2 | 4000 | 2656 | 141.9 OVERLOADED | 4050.7 | 9670.8 | 9792.7 | 9896 | 16.3 | 79.3 | 22.4 | 83.1 | 0 | CPU 69%, Client:waiting for the client inside a transaction 18%, IO:WalWrite 6%, Client:ClientRead 4% | yes |
| 1 | 200 | control | 6 | 2 | 4000 | 3433 | 150.9 OVERLOADED | 3052.2 | 8523.3 | 9384.4 | 9639 | 15.9 | 48.7 | 23.9 | 64.2 | 0 | CPU 68%, Client:waiting for the client inside a transaction 19%, IO:WalWrite 6%, Client:ClientRead 4% | yes |
| 1 | 200 | rake | 6 | 3 | 4000 | 3708 | 72.7 OVERLOADED | 21335.6 | 32252.4 | 33451.0 | 33959 | 31.0 | 62.7 | 38.4 | 73.4 | 0 | CPU 67%, Client:waiting for the client inside a transaction 24%, IO:WalWrite 5%, Client:ClientRead 2% | yes |
| 1 | 200 | control | 6 | 3 | 4000 | 3470 | 144.3 OVERLOADED | 4418.1 | 8867.0 | 9008.3 | 9057 | 14.8 | 33.4 | 25.4 | 47.0 | 0 | CPU 72%, Client:waiting for the client inside a transaction 19%, IO:WalWrite 5%, LWLock:WALWrite 2% | yes |
| 1 | 200 | rake | 24 | 1 | 4000 | 0 | 200.0 | 21.5 | 41.7 | 55.6 | 77 | 19.4 | 46.6 | 30.5 | 61.0 | 0 | CPU 63%, Client:waiting for the client inside a transaction 26%, IO:WalWrite 4%, LWLock:WALWrite 4% | yes |
| 1 | 200 | control | 24 | 1 | 4000 | 0 | 200.1 | 25.9 | 58.8 | 107.0 | 173 | 22.2 | 59.7 | 35.1 | 74.8 | 0 | CPU 56%, Client:waiting for the client inside a transaction 33%, LWLock:WALWrite 5%, IO:WalWrite 4% | yes |

| condition | run | batches | batches /s | p50 ms | p95 ms | p99 ms | max ms | valid |
|---|---:|---:|---:|---:|---:|---:|---:|---|
| (i) no table | 1 | 720 | 36.0 | 24.4 | 35.8 | 73.5 | 445 | yes |
| (ii) tables at 200/s, rake | 1 | 565 | 28.3 | 31.0 | 63.0 | 107.8 | 170 | yes |  <!-- tables: | 1 | 200 | rake | 6 | 1 | 4000 | 3508 | 128.7 OVERLOADED | 6573.1 | 10762.8 | 10943.4 | 10966 | 14.7 | 34.7 | 28.0 | 56.9 | 0 | CPU 72%, Client:waiting for the client inside a transaction 15%, IO:WalWrite 6%, Lock:transactionid 3% | yes | -->
| (iii) tables at 200/s, control | 1 | 598 | 29.9 | 29.2 | 60.8 | 112.7 | 171 | yes |  <!-- tables: | 1 | 200 | control | 6 | 1 | 4000 | 3509 | 134.3 OVERLOADED | 5607.5 | 10212.8 | 10352.5 | 10394 | 13.7 | 31.7 | 28.9 | 58.0 | 0 | CPU 76%, Client:waiting for the client inside a transaction 13%, IO:WalWrite 4%, Lock:transactionid 3% | yes | -->
| (i) no table | 2 | 919 | 46.0 | 21.5 | 24.2 | 28.3 | 46 | yes |
| (ii) tables at 200/s, rake | 2 | 681 | 34.1 | 26.6 | 45.2 | 91.0 | 132 | yes |  <!-- tables: | 1 | 200 | rake | 6 | 2 | 4000 | 3510 | 143.1 OVERLOADED | 4667.5 | 8848.3 | 9018.3 | 9038 | 13.2 | 29.1 | 27.9 | 51.6 | 0 | CPU 78%, Client:waiting for the client inside a transaction 12%, IO:WalWrite 4%, Lock:transactionid 3% | yes | -->
| (iii) tables at 200/s, control | 2 | 459 | 23.0 | 38.3 | 76.4 | 119.1 | 198 | yes |  <!-- tables: | 1 | 200 | control | 6 | 2 | 4000 | 3723 | 97.9 OVERLOADED | 11897.5 | 14943.7 | 15582.2 | 15615 | 13.6 | 52.1 | 29.9 | 72.8 | 0 | CPU 75%, Client:waiting for the client inside a transaction 17%, IO:WalWrite 4%, Lock:transactionid 2% | yes | -->
| (i) no table | 3 | 978 | 48.9 | 20.1 | 22.6 | 31.0 | 85 | yes |
| (ii) tables at 200/s, rake | 3 | 698 | 34.9 | 24.8 | 55.3 | 92.2 | 134 | yes |  <!-- tables: | 1 | 200 | rake | 6 | 3 | 4000 | 3378 | 145.3 OVERLOADED | 4476.7 | 7550.2 | 7905.2 | 7941 | 11.7 | 28.8 | 27.8 | 50.8 | 0 | CPU 82%, Client:waiting for the client inside a transaction 10%, Lock:transactionid 3%, IO:WalWrite 3% | yes | -->
| (iii) tables at 200/s, control | 3 | 699 | 35.0 | 24.4 | 57.9 | 101.1 | 121 | yes |  <!-- tables: | 1 | 200 | control | 6 | 3 | 4000 | 3370 | 147.5 OVERLOADED | 4263.0 | 7141.9 | 7561.6 | 7621 | 11.0 | 22.8 | 28.5 | 55.3 | 0 | CPU 81%, Client:waiting for the client inside a transaction 10%, Lock:transactionid 4%, IO:WalWrite 3% | yes | -->

| point | median of the runs' p50 ms | median of the runs' p99 ms | runs | valid | overloaded |
|---|---:|---:|---:|---:|---:|
| settlements 100/s, door 6, rake | 13.7 | 786.6 | 3 | 3 | 0 |
| settlements 100/s, door 6, control (rake 0) | 10.9 | 21.5 | 3 | 3 | 0 |
| settlements 200/s, door 6, rake | 4050.7 | 9792.7 | 3 | 3 | 3 |
| settlements 200/s, door 6, control (rake 0) | 3052.2 | 9008.3 | 3 | 3 | 2 |
| settlements 200/s, door 24, rake | 21.5 | 55.6 | 1 | 1 | 0 |
| settlements 200/s, door 24, control (rake 0) | 25.9 | 107.0 | 1 | 1 | 0 |
| bet batches, (i) no table | 21.5 | 31.0 | 3 | 3 | - |
| bet batches, (ii) tables at 200/s, rake | 26.6 | 92.2 | 3 | 3 | - |
| bet batches, (iii) tables at 200/s, control | 29.2 | 112.7 | 3 | 3 | - |

N1 (settlement p99 <= 100 ms at 200/s, door 6): 9792.7 ms with the rake -> MISSED; control 9008.3 ms -> missed; ratio 1.09.
N2 (bet batch p50 and p99 <= 1.2 x alone): alone 21.5 / 31.0 ms; with the tables 26.6 / 92.2 ms -> MISSED; with the control tables 29.2 / 112.7 ms -> missed.
Decision by the rule: do NOT add an account kind.

M1: 100 tables of 2 seats (stake 1000, hold 100000, rake 200 bp, base 7000), 3 s a point after 3 s, 1 runs a point, 12 processors; PostgreSQL: server_version = 18.6, fsync = on, synchronous_commit = on, wal_sync_method = open_datasync, shared_buffers = 128MB, max_wal_size = 1GB, commit_delay = 0.

| pass | rate /s | load | door | run | scheduled | starved | achieved /s | p50 ms | p95 ms | p99 ms | max ms | call p50 ms | call p99 ms | hold call p50 ms | hold call p99 ms | sent again | server waits (share of busy-backend samples) | valid |
|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|---|
| 1 | 100 | rake | 6 | 1 | 300 | 0 | 100.0 | 8.7 | 10.0 | 10.7 | 12 | 8.6 | 10.7 | 9.1 | 10.9 | 0 | CPU 76%, Client:waiting for the client inside a transaction 17%, Client:ClientRead 5%, IO:WalWrite 3% | yes |
| 1 | 100 | control | 6 | 1 | 300 | 0 | 100.0 | 8.3 | 11.5 | 21.6 | 28 | 8.3 | 20.0 | 9.2 | 18.7 | 0 | CPU 68%, Client:waiting for the client inside a transaction 21%, Client:ClientRead 6%, IO:WalWrite 4% | yes |
| 1 | 200 | rake | 6 | 1 | 600 | 600 | 161.7 OVERLOADED | 1078.2 | 1377.5 | 1389.1 | 1403 | 27.1 | 45.1 | 9.5 | 12.0 | 0 | CPU 38%, Lock:tuple 30%, Lock:transactionid 20%, Client:waiting for the client inside a transaction 7% | NO: the schedule starved 600 times of 600: what was measured is the holds |
| 1 | 200 | control | 6 | 1 | 600 | 0 | 200.0 | 9.3 | 77.4 | 101.5 | 115 | 9.2 | 31.5 | 10.0 | 33.7 | 0 | CPU 73%, Client:waiting for the client inside a transaction 16%, Client:ClientRead 5%, IO:WalWrite 4% | yes |
| 1 | 400 | rake | 6 | 1 | 1200 | 1200 | 163.0 OVERLOADED | 6447.9 | 8398.9 | 8581.8 | 8621 | 28.1 | 41.6 | 9.2 | 12.7 | 0 | CPU 38%, Lock:tuple 31%, Lock:transactionid 18%, Client:waiting for the client inside a transaction 8% | NO: the schedule starved 1200 times of 1200: what was measured is the holds |
| 1 | 400 | control | 6 | 1 | 1200 | 1188 | 304.7 OVERLOADED | 1377.4 | 1791.0 | 1824.3 | 1834 | 9.3 | 12.8 | 10.2 | 13.2 | 0 | CPU 75%, Client:waiting for the client inside a transaction 13%, Client:ClientRead 6%, IO:WalWrite 4% | NO: the schedule starved 1188 times of 1200: what was measured is the holds |
| 1 | 200 | rake | 24 | 1 | 600 | 600 | 161.0 OVERLOADED | 1061.6 | 1433.9 | 1474.7 | 1583 | 183.6 | 277.2 | 9.1 | 17.0 | 0 | Lock:tuple 82%, CPU 10%, Lock:transactionid 5%, Client:waiting for the client inside a transaction 1% | NO: the schedule starved 600 times of 600: what was measured is the holds |
| 1 | 200 | control | 24 | 1 | 600 | 0 | 199.7 | 11.4 | 22.2 | 30.6 | 41 | 11.2 | 26.7 | 12.2 | 28.8 | 0 | CPU 66%, Client:waiting for the client inside a transaction 20%, Client:ClientRead 6%, IO:WalWrite 5% | yes |

| condition | run | batches | batches /s | p50 ms | p95 ms | p99 ms | max ms | valid |
|---|---:|---:|---:|---:|---:|---:|---:|---|
| (i) no table | 1 | 99 | 33.0 | 22.1 | 75.1 | 164.1 | 164 | yes |
| (ii) tables at 200/s, rake | 1 | 37 | 12.3 | 55.2 | 307.1 | 353.8 | 354 | yes |  <!-- tables: | 1 | 200 | rake | 6 | 1 | 600 | 556 | 86.7 OVERLOADED | 12035.7 | 20361.3 | 20704.2 | 20762 | 96.0 | 455.8 | 34.2 | 151.7 | 0 | Lock:tuple 30%, CPU 27%, Lock:transactionid 23%, Client:waiting for the client inside a transaction 13% | NO: the schedule starved 556 times of 600: what was measured is the holds | -->
| (iii) tables at 200/s, control | 1 | 38 | 12.7 | 69.4 | 141.5 | 220.2 | 220 | yes |  <!-- tables: | 1 | 200 | control | 6 | 1 | 600 | 531 | 67.3 OVERLOADED | 6648.9 | 8635.7 | 8741.3 | 8754 | 30.2 | 79.5 | 31.3 | 84.9 | 0 | CPU 46%, Client:waiting for the client inside a transaction 26%, LWLock:WALWrite 8%, Client:ClientRead 8% | NO: the schedule starved 531 times of 600: what was measured is the holds | -->

| point | median of the runs' p50 ms | median of the runs' p99 ms | runs | valid | overloaded |
|---|---:|---:|---:|---:|---:|
| settlements 100/s, door 6, rake | 8.7 | 10.7 | 1 | 1 | 0 |
| settlements 100/s, door 6, control (rake 0) | 8.3 | 21.6 | 1 | 1 | 0 |
| settlements 200/s, door 6, rake | 1078.2 | 1389.1 | 1 | 0 | 1 |
| settlements 200/s, door 6, control (rake 0) | 9.3 | 101.5 | 1 | 1 | 0 |
| settlements 400/s, door 6, rake | 6447.9 | 8581.8 | 1 | 0 | 1 |
| settlements 400/s, door 6, control (rake 0) | 1377.4 | 1824.3 | 1 | 0 | 1 |
| settlements 200/s, door 24, rake | 1061.6 | 1474.7 | 1 | 0 | 1 |
| settlements 200/s, door 24, control (rake 0) | 11.4 | 30.6 | 1 | 1 | 0 |
| bet batches, (i) no table | 22.1 | 164.1 | 1 | 1 | - |
| bet batches, (ii) tables at 200/s, rake | 55.2 | 353.8 | 1 | 1 | - |
| bet batches, (iii) tables at 200/s, control | 69.4 | 220.2 | 1 | 1 | - |

N1 (settlement p99 <= 100 ms at 200/s, door 6): 1389.1 ms with the rake -> MISSED; control 101.5 ms -> missed; ratio 13.69.
N2 (bet batch p50 and p99 <= 1.2 x alone): alone 22.1 / 164.1 ms; with the tables 55.2 / 353.8 ms -> MISSED; with the control tables 69.4 / 220.2 ms -> missed.
Decision by the rule: ADD the 'rake pending collection' account kind.

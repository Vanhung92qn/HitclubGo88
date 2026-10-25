M1: 400 tables of 2 seats (stake 1000, hold 100000, rake 200 bp, base 7000), 20 s a point after 3 s, 3 runs a point, 12 processors; PostgreSQL: server_version = 18.6, fsync = on, synchronous_commit = on, wal_sync_method = open_datasync, shared_buffers = 128MB, max_wal_size = 1GB, commit_delay = 0.

| pass | rate /s | load | door | run | scheduled | starved | achieved /s | p50 ms | p95 ms | p99 ms | max ms | call p50 ms | call p99 ms | hold call p50 ms | hold call p99 ms | sent again | server waits (share of busy-backend samples) | valid |
|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|---|
| 1 | 100 | rake | 6 | 1 | 2000 | 1392 | 84.6 OVERLOADED | 3489.8 | 4283.9 | 4405.8 | 4458 | 49.6 | 127.0 | 16.3 | 32.8 | 0 | CPU 30%, Lock:tuple 30%, Lock:transactionid 22%, Client:waiting for the client inside a transaction 8% | yes |
| 1 | 100 | control | 6 | 1 | 2000 | 0 | 97.9 | 45.3 | 545.9 | 806.4 | 870 | 21.8 | 109.2 | 22.4 | 100.9 | 0 | CPU 57%, Client:waiting for the client inside a transaction 23%, IO:WalWrite 7%, Client:ClientRead 6% | yes |
| 1 | 100 | rake | 6 | 2 | 2000 | 1637 | 84.2 OVERLOADED | 3486.6 | 5551.1 | 6130.2 | 6168 | 48.7 | 135.3 | 18.8 | 45.7 | 0 | CPU 34%, Lock:tuple 28%, Lock:transactionid 20%, Client:waiting for the client inside a transaction 9% | yes |
| 1 | 100 | control | 6 | 2 | 2000 | 0 | 100.1 | 14.7 | 26.0 | 38.4 | 100 | 14.6 | 30.3 | 17.6 | 33.8 | 0 | CPU 69%, Client:waiting for the client inside a transaction 16%, IO:WalWrite 7%, Client:ClientRead 6% | yes |
| 1 | 100 | rake | 6 | 3 | 2000 | 1324 | 44.3 OVERLOADED | 12564.6 | 18151.2 | 18237.3 | 18280 | 59.4 | 321.2 | 22.3 | 108.8 | 0 | Lock:tuple 30%, CPU 27%, Lock:transactionid 21%, Client:waiting for the client inside a transaction 14% | yes |
| 1 | 100 | control | 6 | 3 | 2000 | 0 | 100.0 | 10.7 | 15.4 | 24.4 | 39 | 10.6 | 21.7 | 14.7 | 25.9 | 0 | CPU 80%, Client:waiting for the client inside a transaction 12%, Client:ClientRead 4%, IO:WalWrite 3% | yes |
| 1 | 200 | rake | 6 | 1 | 4000 | 3976 | 118.2 OVERLOADED | 9084.6 | 16701.0 | 17708.7 | 17995 | 33.8 | 78.2 | 18.0 | 42.7 | 0 | CPU 46%, Lock:tuple 22%, Lock:transactionid 18%, Client:waiting for the client inside a transaction 9% | yes |
| 1 | 200 | control | 6 | 1 | 4000 | 3366 | 93.3 OVERLOADED | 11227.1 | 19533.4 | 19583.4 | 19597 | 22.8 | 70.7 | 30.3 | 78.7 | 0 | CPU 67%, Client:waiting for the client inside a transaction 21%, IO:WalWrite 5%, Client:ClientRead 4% | yes |
| 1 | 200 | rake | 6 | 2 | 4000 | 3980 | 113.7 OVERLOADED | 10229.3 | 16362.0 | 16818.6 | 16996 | 30.6 | 63.0 | 19.6 | 28.6 | 0 | CPU 51%, Lock:tuple 20%, Lock:transactionid 17%, Client:waiting for the client inside a transaction 8% | yes |
| 1 | 200 | control | 6 | 2 | 4000 | 1000 | 188.6 OVERLOADED | 559.2 | 1375.3 | 1433.1 | 1521 | 11.8 | 19.4 | 20.2 | 31.2 | 0 | CPU 83%, Client:waiting for the client inside a transaction 12%, IO:WalWrite 4%, LWLock:WALWrite 1% | yes |
| 1 | 200 | rake | 6 | 3 | 4000 | 3912 | 97.4 OVERLOADED | 12356.8 | 24178.0 | 24888.3 | 25046 | 33.3 | 124.0 | 23.5 | 70.5 | 0 | CPU 52%, Lock:tuple 18%, Lock:transactionid 17%, Client:waiting for the client inside a transaction 9% | yes |
| 1 | 200 | control | 6 | 3 | 4000 | 3497 | 122.6 OVERLOADED | 7138.8 | 13031.1 | 13197.8 | 13288 | 16.3 | 53.0 | 28.5 | 81.3 | 0 | CPU 73%, Client:waiting for the client inside a transaction 17%, IO:WalWrite 6%, LWLock:WALWrite 3% | yes |
| 1 | 400 | rake | 6 | 1 | 8000 | 7634 | 48.9 OVERLOADED | 68730.5 | 119547.5 | 128209.5 | 129952 | 47.9 | 286.3 | 30.5 | 98.2 | 0 | CPU 44%, Lock:tuple 27%, Lock:transactionid 15%, Client:waiting for the client inside a transaction 10% | yes |
| 1 | 400 | control | 6 | 1 | 8000 | 7544 | 65.5 OVERLOADED | 48297.3 | 72990.7 | 75731.4 | 75946 | 18.5 | 66.0 | 36.4 | 96.2 | 0 | CPU 71%, Client:waiting for the client inside a transaction 18%, IO:WalWrite 5%, LWLock:WALWrite 4% | yes |
| 1 | 400 | rake | 6 | 2 | 8000 | 7868 | 65.6 OVERLOADED | 57715.6 | 87924.6 | 90337.0 | 90773 | 38.4 | 86.2 | 31.9 | 56.2 | 0 | CPU 54%, Lock:tuple 22%, Lock:transactionid 12%, Client:waiting for the client inside a transaction 7% | yes |
| 1 | 400 | control | 6 | 2 | 8000 | 7858 | 130.0 OVERLOADED | 27586.8 | 49103.2 | 51204.6 | 51231 | 14.1 | 23.2 | 34.0 | 52.4 | 0 | CPU 82%, Client:waiting for the client inside a transaction 11%, IO:WalWrite 5%, LWLock:WALWrite 2% | yes |
| 1 | 400 | rake | 6 | 3 | 8000 | 7957 | 86.1 OVERLOADED | 43757.0 | 77346.1 | 80686.2 | 81128 | 34.7 | 74.8 | 33.5 | 53.8 | 0 | CPU 61%, Lock:tuple 18%, Lock:transactionid 11%, Client:waiting for the client inside a transaction 7% | yes |
| 1 | 400 | control | 6 | 3 | 8000 | 7932 | 108.7 OVERLOADED | 31873.8 | 53428.0 | 55390.5 | 55571 | 14.2 | 25.2 | 36.5 | 51.9 | 0 | CPU 83%, Client:waiting for the client inside a transaction 11%, IO:WalWrite 4%, LWLock:WALWrite 1% | yes |
| 1 | 200 | rake | 24 | 1 | 4000 | 3972 | 112.5 OVERLOADED | 10023.6 | 17473.1 | 18104.1 | 18722 | 193.8 | 374.1 | 35.2 | 101.8 | 0 | Lock:tuple 73%, CPU 19%, Lock:transactionid 5%, Client:waiting for the client inside a transaction 2% | yes |
| 1 | 200 | control | 24 | 1 | 4000 | 16 | 192.3 | 609.4 | 1034.5 | 1093.3 | 1178 | 41.8 | 112.4 | 76.3 | 170.4 | 0 | Client:waiting for the client inside a transaction 47%, CPU 42%, LWLock:WALWrite 7%, IO:WalWrite 3% | yes |

| condition | run | batches | batches /s | p50 ms | p95 ms | p99 ms | max ms | valid |
|---|---:|---:|---:|---:|---:|---:|---:|---|
| (i) no table | 1 | 824 | 41.2 | 22.1 | 26.2 | 90.6 | 220 | yes |
| (ii) tables at 200/s, rake | 1 | 522 | 26.1 | 27.6 | 118.1 | 144.9 | 182 | yes |  <!-- tables: | 1 | 200 | rake | 6 | 1 | 4000 | 3984 | 90.2 OVERLOADED | 15232.0 | 25549.9 | 25955.4 | 26064 | 25.4 | 55.5 | 37.6 | 58.3 | 0 | CPU 69%, Lock:transactionid 14%, Lock:tuple 8%, Client:waiting for the client inside a transaction 6% | yes | -->
| (iii) tables at 200/s, control | 1 | 385 | 19.3 | 30.0 | 149.1 | 190.5 | 203 | yes |  <!-- tables: | 1 | 200 | control | 6 | 1 | 4000 | 3856 | 111.1 OVERLOADED | 9834.2 | 18163.2 | 18707.0 | 18791 | 14.1 | 28.6 | 39.5 | 66.8 | 0 | CPU 80%, Client:waiting for the client inside a transaction 9%, Lock:transactionid 6%, IO:WalWrite 3% | yes | -->
| (i) no table | 2 | 781 | 39.1 | 22.6 | 34.8 | 104.5 | 213 | yes |
| (ii) tables at 200/s, rake | 2 | 519 | 26.0 | 28.0 | 110.8 | 152.3 | 191 | yes |  <!-- tables: | 1 | 200 | rake | 6 | 2 | 4000 | 3982 | 84.9 OVERLOADED | 15958.0 | 26679.8 | 27161.6 | 27364 | 24.9 | 54.4 | 39.2 | 61.0 | 0 | CPU 69%, Lock:transactionid 13%, Lock:tuple 8%, Client:waiting for the client inside a transaction 7% | yes | -->
| (iii) tables at 200/s, control | 2 | 389 | 19.5 | 28.9 | 153.6 | 180.4 | 200 | yes |  <!-- tables: | 1 | 200 | control | 6 | 2 | 4000 | 3784 | 109.4 OVERLOADED | 9953.1 | 16223.5 | 16927.5 | 17042 | 12.8 | 22.5 | 38.9 | 62.7 | 0 | CPU 82%, Client:waiting for the client inside a transaction 8%, Lock:transactionid 6%, IO:WalWrite 3% | yes | -->
| (i) no table | 3 | 939 | 47.0 | 20.8 | 24.0 | 38.0 | 72 | yes |
| (ii) tables at 200/s, rake | 3 | 625 | 31.3 | 24.7 | 78.0 | 141.9 | 174 | yes |  <!-- tables: | 1 | 200 | rake | 6 | 3 | 4000 | 3970 | 97.8 OVERLOADED | 12449.4 | 20592.7 | 20928.1 | 21081 | 19.1 | 47.0 | 36.7 | 69.0 | 0 | CPU 76%, Lock:transactionid 11%, Client:waiting for the client inside a transaction 6%, Lock:tuple 4% | yes | -->
| (iii) tables at 200/s, control | 3 | 584 | 29.2 | 24.8 | 105.9 | 158.3 | 177 | yes |  <!-- tables: | 1 | 200 | control | 6 | 3 | 4000 | 3669 | 115.5 OVERLOADED | 8989.2 | 30118.9 | 34366.8 | 34873 | 13.5 | 103.5 | 47.0 | 193.0 | 0 | CPU 78%, Client:waiting for the client inside a transaction 13%, Lock:transactionid 4%, IO:WalWrite 3% | yes | -->

| point | median of the runs' p50 ms | median of the runs' p99 ms | runs | valid | overloaded |
|---|---:|---:|---:|---:|---:|
| settlements 100/s, door 6, rake | 3489.8 | 6130.2 | 3 | 3 | 3 |
| settlements 100/s, door 6, control (rake 0) | 14.7 | 38.4 | 3 | 3 | 0 |
| settlements 200/s, door 6, rake | 10229.3 | 17708.7 | 3 | 3 | 3 |
| settlements 200/s, door 6, control (rake 0) | 7138.8 | 13197.8 | 3 | 3 | 3 |
| settlements 400/s, door 6, rake | 57715.6 | 90337.0 | 3 | 3 | 3 |
| settlements 400/s, door 6, control (rake 0) | 31873.8 | 55390.5 | 3 | 3 | 3 |
| settlements 200/s, door 24, rake | 10023.6 | 18104.1 | 1 | 1 | 1 |
| settlements 200/s, door 24, control (rake 0) | 609.4 | 1093.3 | 1 | 1 | 0 |
| bet batches, (i) no table | 22.1 | 90.6 | 3 | 3 | - |
| bet batches, (ii) tables at 200/s, rake | 27.6 | 144.9 | 3 | 3 | - |
| bet batches, (iii) tables at 200/s, control | 28.9 | 180.4 | 3 | 3 | - |

N1 (settlement p99 <= 100 ms at 200/s, door 6): 17708.7 ms with the rake -> MISSED; control 13197.8 ms -> missed; ratio 1.34.
N2 (bet batch p50 and p99 <= 1.2 x alone): alone 22.1 / 90.6 ms; with the tables 27.6 / 144.9 ms -> MISSED; with the control tables 28.9 / 180.4 ms -> missed.
Decision by the rule: do NOT add an account kind.

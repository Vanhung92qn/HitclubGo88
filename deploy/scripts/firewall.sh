#!/usr/bin/env bash
# Host firewall: only SSH and HTTP(S) (443/udp is HTTP/3).
# WARNING: ports published by Docker go through Docker's own iptables chains and BYPASS ufw.
# Never publish a database or internal port in compose; the P0 external port scan exists to catch that.
set -euo pipefail

ufw default deny incoming
ufw default allow outgoing
ufw allow 22/tcp
ufw allow 80/tcp
ufw allow 443/tcp
ufw allow 443/udp
ufw --force enable
ufw status verbose

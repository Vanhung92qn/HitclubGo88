#!/usr/bin/env bash
# Idempotent bootstrap of the Ubuntu 24.04 VPS: Docker, deploy user, swap, git remote, log rotation.
# SSH hardening and the firewall live in separate scripts so each step can be verified on its own.
# Usage (as root): bootstrap-vps.sh <path-to-deploy-public-key>
set -euo pipefail

DEPLOY_USER="deploy"
PUBKEY_FILE="${1:?usage: bootstrap-vps.sh <path-to-deploy-public-key>}"

export DEBIAN_FRONTEND=noninteractive

apt-get update -y
apt-get install -y --no-install-recommends ca-certificates curl gnupg git jq ufw

# Docker Engine + Compose plugin from Docker's official apt repository.
if ! command -v docker >/dev/null 2>&1; then
  install -m 0755 -d /etc/apt/keyrings
  curl -fsSL https://download.docker.com/linux/ubuntu/gpg -o /etc/apt/keyrings/docker.asc
  chmod a+r /etc/apt/keyrings/docker.asc
  # shellcheck disable=SC1091
  . /etc/os-release
  echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/ubuntu ${VERSION_CODENAME} stable" \
    > /etc/apt/sources.list.d/docker.list
  apt-get update -y
  apt-get install -y docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin
fi

# Bounded container logs; containers keep running while the daemon restarts.
cat > /etc/docker/daemon.json <<'JSON'
{
  "log-driver": "json-file",
  "log-opts": { "max-size": "50m", "max-file": "5" },
  "live-restore": true
}
JSON
systemctl enable docker
systemctl restart docker

# Deploy user: runs docker compose, owns the git remote and the working copies. No sudo.
if ! id "$DEPLOY_USER" >/dev/null 2>&1; then
  useradd --create-home --shell /bin/bash "$DEPLOY_USER"
fi
usermod -aG docker "$DEPLOY_USER"
install -d -m 700 -o "$DEPLOY_USER" -g "$DEPLOY_USER" "/home/$DEPLOY_USER/.ssh"
install -m 600 -o "$DEPLOY_USER" -g "$DEPLOY_USER" "$PUBKEY_FILE" "/home/$DEPLOY_USER/.ssh/authorized_keys"

# Swap: the host ships with none, so a memory spike would become an OOM kill of PostgreSQL.
if ! swapon --show=NAME --noheadings | grep -qx /swapfile; then
  fallocate -l 4G /swapfile
  chmod 600 /swapfile
  mkswap /swapfile
  swapon /swapfile
fi
grep -q '^/swapfile ' /etc/fstab || echo '/swapfile none swap sw 0 0' >> /etc/fstab
echo 'vm.swappiness=10' > /etc/sysctl.d/99-platform-swappiness.conf
sysctl --system >/dev/null

# Git: a bare repository the workstation pushes to, plus separate working copies for deploy and CI.
install -d -o "$DEPLOY_USER" -g "$DEPLOY_USER" /srv/git /opt/platform /opt/platform-ci
install -d -m 700 -o "$DEPLOY_USER" -g "$DEPLOY_USER" /opt/platform-env
if [ ! -d /srv/git/platform.git ]; then
  sudo -u "$DEPLOY_USER" git init --bare --initial-branch=main /srv/git/platform.git
fi

echo "bootstrap done"

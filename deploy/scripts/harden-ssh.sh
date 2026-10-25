#!/usr/bin/env bash
# Key-only SSH. Run ONLY after key login has been verified for every account that needs access,
# and keep an existing session open until a fresh key login succeeds.
set -euo pipefail

CONFIG=/etc/ssh/sshd_config
DROPIN=/etc/ssh/sshd_config.d/00-platform-hardening.conf

cat > "$DROPIN" <<'EOF'
PasswordAuthentication no
KbdInteractiveAuthentication no
PermitRootLogin prohibit-password
EOF

# This provider's sshd_config ships WITHOUT the stock Include line, so every drop-in was silently
# ignored; and sshd keeps the FIRST value it reads for each option. Restore the Include at the top
# AND harden the main file in place, so the result does not depend on either mechanism alone.
grep -qE '^Include /etc/ssh/sshd_config\.d/\*\.conf' "$CONFIG" \
  || sed -i '1i Include /etc/ssh/sshd_config.d/*.conf' "$CONFIG"
sed -i -E 's/^[[:space:]]*PermitRootLogin[[:space:]].*/PermitRootLogin prohibit-password/' "$CONFIG"
sed -i -E 's/^[[:space:]]*PasswordAuthentication[[:space:]].*/PasswordAuthentication no/' "$CONFIG"

sshd -t
systemctl restart ssh

# Assert the EFFECTIVE configuration. Printing it is not a check — the first version of this
# script printed "passwordauthentication yes" and carried on.
effective="$(sshd -T)"
grep -qx 'passwordauthentication no' <<<"$effective" \
  || { echo "FAIL: password authentication is still enabled" >&2; exit 1; }
grep -qx 'kbdinteractiveauthentication no' <<<"$effective" \
  || { echo "FAIL: keyboard-interactive authentication is still enabled" >&2; exit 1; }
grep -qxE 'permitrootlogin (without-password|prohibit-password)' <<<"$effective" \
  || { echo "FAIL: root login is not key-only" >&2; exit 1; }
echo "ssh hardened"

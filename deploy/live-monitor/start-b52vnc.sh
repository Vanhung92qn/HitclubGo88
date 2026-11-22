#!/usr/bin/env bash
# noVNC wrapper for the one-time B52 manual login: Xvfb -> x11vnc -> noVNC + the headful b52-login-keeper.
set -e
cd /work
export DISPLAY=:99
rm -f /tmp/.X99-lock /tmp/.X11-unix/X99
# Chrome's profile lock names the host it was taken on; a re-created container is a new host, so a stale lock would make
# Chrome refuse the profile. This container is the profile's only user. (hit-vnc runs this script with its own PROFILE_DIR.)
rm -f "${PROFILE_DIR:-/work/b52-profile}"/Singleton* 2>/dev/null || true
# Sized to the keeper's 960x600 page plus the browser's own bar: every pixel is drawn in software (no GPU).
Xvfb :99 -screen 0 1024x720x24 -nolisten tcp &
sleep 1
mkdir -p /tmp/vnc
x11vnc -storepasswd "${VNC_PASS:-changeme}" /tmp/vnc/pass >/dev/null 2>&1
x11vnc -display :99 -rfbauth /tmp/vnc/pass -forever -shared -rfbport 5900 -bg -noxdamage -o /tmp/x11vnc.log
websockify --web /usr/share/novnc 8701 localhost:5900 >/tmp/websockify.log 2>&1 &
exec node b52-login-keeper.js

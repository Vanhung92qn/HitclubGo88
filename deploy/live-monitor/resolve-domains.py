#!/usr/bin/env python3
# Keep each live operator's VIDEO 302 pointed at its CURRENT domain, and self-heal the livestream Caddy block
# if a deploy drops it. Operators rotate their web domain when network-blocked but keep an HTTP redirect
# old->new; this follows that redirect SERVER-SIDE (via the VN proxy, from a container that can reach it) and
# makes Caddy rewrite the 302 Location to the live domain, so a viewer whose ISP blocks the old domain lands on
# the live one. Idempotent; re-applied each run (cron */5), so it also heals a platform/dev deploy that drops
# the whole livestream block (why the dashboard went blank once).
import subprocess, re

CADDY = "/opt/platform/deploy/caddy/Caddyfile"
SEEDS = ["v.hitclub.dealer", "play.b52r.club"]
LIVESTREAM_BLOCK = (
    "\nlivestream.varder4.online {\n"
    "\theader {\n"
    "\t\tStrict-Transport-Security \"max-age=31536000\"\n"
    "\t\tX-Content-Type-Options \"nosniff\"\n"
    "\t\tReferrer-Policy \"strict-origin-when-cross-origin\"\n"
    "\t}\n"
    "\theader -Server\n"
    "\treverse_proxy live-monitor:8899 {\n"
    "\t\theader_down Location \"v.hitclub.dealer\" \"v.hitclub.one\"\n"
    "\t}\n"
    "}\n"
)


def resolve(seed):
    try:
        out = subprocess.run(
            ["docker", "exec", "live-monitor", "sh", "-c",
             "curl --socks5-hostname live-gost:1080 -sL -o /dev/null -w %{url_effective} --max-time 15 https://" + seed + "/"],
            capture_output=True, text=True, timeout=45).stdout.strip()
        m = re.match(r"^https?://([^/:]+)", out)
        host = m.group(1) if m else ""
        if re.fullmatch(r"[a-zA-Z0-9.-]+", host or "") and host != seed:
            return host
    except Exception:
        pass
    return None


s = open(CADDY).read()
orig = s
# The block is recognised by its upstream, not by its address: the repo writes it as livestream.{$PLATFORM_SITE_HOST}
# (the address is never hard-coded there), and matching only "livestream.varder4.online {" would append a SECOND block
# for the same host -> caddy validate fails -> every run reverts, and the Location rewrites below never apply again.
if "reverse_proxy live-monitor:8899" not in s:
    s = s + LIVESTREAM_BLOCK   # self-heal: a deploy dropped the whole block
report = {}
for seed in SEEDS:
    cur = resolve(seed)
    report[seed] = cur
    if not cur:
        continue
    line = "\t\theader_down Location \"" + seed + "\" \"" + cur + "\"\n"
    pat = re.compile(r"\t\theader_down Location \"" + re.escape(seed) + r"\" \"[^\"]*\"\n")
    if pat.search(s):
        s = pat.sub(line, s)
    else:
        ns = s.replace("\treverse_proxy live-monitor:8899\n", "\treverse_proxy live-monitor:8899 {\n" + line + "\t}\n", 1)
        s = ns if ns != s else re.sub(r"(\treverse_proxy live-monitor:8899 \{\n)", r"\1" + line, s, count=1)
if s != orig:
    open(CADDY, "w").write(s)
    if subprocess.run(["docker", "exec", "platform-caddy-1", "caddy", "validate", "--config", "/etc/caddy/Caddyfile"], capture_output=True).returncode == 0:
        subprocess.run(["docker", "exec", "platform-caddy-1", "caddy", "reload", "--config", "/etc/caddy/Caddyfile"], capture_output=True)
        print("CHANGED+reloaded", report)
    else:
        open(CADDY, "w").write(orig)
        print("validate FAILED, reverted", report)
else:
    print("no change", report)

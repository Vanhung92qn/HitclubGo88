#!/usr/bin/env bash
# Self-test of the Caddyfile against a real Caddy (the image deploy/compose.yml runs): a public static client,
# routing, stripping of Basic credentials, the bundle rewrite, cache headers, CSP on every response, content
# types and compression. Production is never touched: a synthetic client store in a temp dir is served by scratch
# containers (--network none, label platform.scratch=1, removed on exit). A second site of the same Caddy stands in
# for the upstreams (api -> 127.0.0.1, gamehost -> 127.0.0.2) and echoes what reached it; curl runs in a container
# that shares the network namespace.
# Usage (on the VPS, as deploy; ci.sh runs it): bash deploy/scripts/caddy-selftest.sh [Caddyfile]
# Exit 0 = every check passed. A mutated Caddyfile passed as the argument must make it fail.
set -euo pipefail
cd "$(dirname "$0")/../.."

caddyfile="$(realpath "${1:-deploy/caddy/Caddyfile}")"
caddy_image="$(awk '$1 == "caddy:" {in_caddy = 1} in_caddy && $1 == "image:" {print $2; exit}' deploy/compose.yml)"
curl_image="mcr.microsoft.com/dotnet/sdk:10.0"   # has curl and bash; the CI image, already on the VPS
[ -n "$caddy_image" ] || { echo "FAIL: no caddy image in deploy/compose.yml" >&2; exit 1; }

# Golden CSP, written out independently of the Caddyfile under test.
csp="default-src 'self'; script-src 'self' 'unsafe-eval' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; media-src 'self'; connect-src 'self' wss://varder4.online; worker-src 'none'; frame-src 'self' https:; manifest-src 'self'; object-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'self'"

work="$(mktemp -d)"
suffix="$(od -An -N4 -tx1 /dev/urandom | tr -d ' \n')"
server="caddy-selftest-$suffix"
client="caddy-selftest-client-$suffix"
cleanup() {
  docker rm -f -v "$server" "$client" >/dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT

# --- a synthetic store laid out like /srv/client --------------------------------------------------------------
release="$work/store/releases/0123456789abcdef"
mkdir -p "$release/lib" "$release/cau-hinh" "$release/rs/bundles" "$release/rs/static/sun_default_banner" \
         "$release/assets/base/import/0f" "$release/assets/base/native/ab" "$release/cocos-js" "$release/src"
printf '<!doctype html><title>caddy selftest</title>\n' > "$release/index.html"
printf '{"web_config_1":"cau-hinh/swebv363.json","api100":"/api100"}\n' > "$release/endpoints.json"
printf '{"rs_domain":"./rs/"}\n' > "$release/cau-hinh/swebv363.json"
printf '{"base":{"md5":"0123456789abcdef0123456789abcdef","version":"31f1f"}}\n' > "$release/rs/bundles/bundle_config.json"
printf '/* not content-hashed */\n' > "$release/lib/howler.min.js"
printf 'System.register([], 0);\n' > "$release/index.ba5de.js"
printf '/* overwritten by vo-trang-goc after naming */\n' > "$release/application.75c3f.js"
printf 'body {}\n' > "$release/style.3c663.css"
printf '/* engine */\n' > "$release/cocos-js/cc.2012a.js"
printf '{"assets":{}}\n' > "$release/src/settings.69b1d.json"
printf '{"name":"base","deps":[]}\n' > "$release/assets/base/config.31f1f.json"
printf '[1,2,3]\n' > "$release/assets/base/import/0f/0fb6bc546.f22e0.json"
# Large and compressible: below 512 bytes Caddy never compresses, which would prove nothing.
head -c 4096 /dev/zero > "$release/assets/base/native/ab/a.12345.cconb"
head -c 4096 /dev/zero > "$release/assets/base/native/ab/b.12345.bin"
for line in $(seq 1 300); do echo "region atlas line $line"; done > "$release/assets/base/native/ab/c.12345.atlas"
python3 -c 'import sys; sys.path.insert(0, "tools"); import client_release as c; sys.stdout.buffer.write(c.placeholder_png(512, 512))' \
  > "$release/assets/base/native/ab/d.12345.png"
# A decoy: the default banner is the Api's (V530), so this file must never be what answers its path.
cp "$release/assets/base/native/ab/d.12345.png" "$release/rs/static/sun_default_banner/banner0.png"
ln -s releases/0123456789abcdef "$work/store/current"
chmod -R a+rX "$work"

# --- the Caddyfile under test and the stand-in upstreams. Its environment as production sets it (deploy/compose.yml),
# except the certificates: from Caddy's own CA through the Caddyfile's global options slot, as the staging stack does --
{
  cat "$caddyfile"
  printf '\n:8080 {\n\trespond "upstream={http.request.local.host} path={path} authorization=[{header.Authorization}]"\n}\n'
  # A portal door's admin port (the portals' sites): its stand-in says the port it was reached on.
  printf '\n:8081 {\n\trespond "upstream={http.request.local.host}:8081 path={path}"\n}\n'
  # The live dashboard's stand-in: a redirect to each of the hosts its block rewrites in Location.
  printf '\n:8899 {\n\thandle /hit {\n\t\theader Location "https://v.hitclub.dealer/x"\n\t\trespond 302\n\t}\n\thandle {\n\t\theader Location "https://play.b52r.club/p"\n\t\trespond "upstream={http.request.local.host} path={path}" 302\n\t}\n}\n'
} > "$work/Caddyfile"

docker run -d --name "$server" --label platform.scratch=1 --network none \
  --add-host api:127.0.0.1 --add-host gamehost:127.0.0.2 --add-host gamehost-blue:127.0.0.3 --add-host gamehost-green:127.0.0.4 \
  --add-host live-monitor:127.0.0.5 --add-host hitclub-door:127.0.0.6 --add-host go88-door:127.0.0.7 \
  -e PLATFORM_SITE_HOST=varder4.online -e $'PLATFORM_CADDY_GLOBAL=local_certs\nskip_install_trust' \
  -v "$work/Caddyfile:/etc/caddy/Caddyfile:ro" -v "$(realpath deploy/caddy/rules):/etc/caddy/rules:ro" -v "$(realpath deploy/caddy/rs):/etc/caddy/rs:ro" -v "$work/store:/srv/client:ro" \
  --tmpfs /data --tmpfs /config "$caddy_image" >/dev/null
docker run -d --name "$client" --label platform.scratch=1 --network "container:$server" \
  -v "$work/store:/store:ro" "$curl_image" sleep infinity >/dev/null

# --- the checks, run inside the client container -------------------------------------------------------------
cat > "$work/checks.sh" <<'CHECKS'
set -u
base="https://varder4.online"
md5="0123456789abcdef0123456789abcdef"
immutable="public, max-age=31536000, immutable"
checks=0
fails=0

for _ in $(seq 1 50); do
  curl -sk --resolve varder4.online:443:127.0.0.1 -o /dev/null "$base/health/live" && break
  sleep 0.2
done

fetch() {
  rm -f /tmp/h /tmp/b
  status="$(curl -sk --path-as-is --resolve varder4.online:443:127.0.0.1 --resolve livestream.varder4.online:443:127.0.0.1 \
    --resolve hitclub.varder4.online:443:127.0.0.1 --resolve adminhitclub.varder4.online:443:127.0.0.1 \
    --resolve go88.varder4.online:443:127.0.0.1 --resolve admingo88.varder4.online:443:127.0.0.1 \
    -o /tmp/b -D /tmp/h -w '%{http_code}' "$@")"
}
header() {
  grep -i "^$1:" /tmp/h | tail -n 1 | cut -d' ' -f2- | tr -d '\r'
}
expect() {
  checks=$((checks + 1))
  if [ "$2" = "$3" ]; then
    echo "ok   $1"
  else
    echo "FAIL $1: expected [$3], got [$2]"
    fails=$((fails + 1))
  fi
}
upstream() {
  grep -o 'upstream=[^ ]*' /tmp/b
}
authorization() {
  grep -o 'authorization=\[[^]]*\]' /tmp/b
}
upstream_path() {
  grep -o 'path=[^ ]*' /tmp/b
}
same_as() {
  cmp -s /tmp/b "/store/current/$1" && echo same || echo different
}

# The static client is public: the owner removed the lab gate on 2026-10-05.
fetch "$base/"
expect "static without credentials: 200" "$status" 200
expect "/ serves index.html" "$(same_as index.html)" same
expect "no Basic challenge" "$(header www-authenticate)" ""
expect "static carries the CSP" "$(header content-security-policy)" "$CSP"
expect "static carries HSTS" "$(header strict-transport-security)" "max-age=31536000"
expect "static carries nosniff" "$(header x-content-type-options)" nosniff

for path in "/gw/acs?command=get-bid" "/gw/distributor?command=regdis" "/api100/gameapi/public/jackpot/all" \
            "/id" "/id/?command=getTime" "/health/live"; do
  fetch "$base$path"
  expect "$path: 200" "$status" 200
  expect "$path: routed to api" "$(upstream)" "upstream=127.0.0.1"
  expect "$path: carries the CSP" "$(header content-security-policy)" "$CSP"
  expect "$path: no Server header" "$(header server)" ""
done
fetch "$base/ws/cardgame"
expect "/ws/cardgame: 200" "$status" 200
expect "/ws/cardgame: routed to gamehost" "$(upstream)" "upstream=127.0.0.2"
# The Dual socket (docs/HOP-DONG-DUAL.md): under /ws/*, as the minigame's — whichever colours run.
fetch "$base/ws/dual"
expect "/ws/dual: 200" "$status" 200
expect "/ws/dual: routed to gamehost" "$(upstream)" "upstream=127.0.0.2"
# The C5 pages' win ranking (live-core-7): this one path of /api100 is the game host's; its neighbours stay the Api's.
fetch "$base/api100/gameapi/public/ranking?gameId=323"
expect "/api100/gameapi/public/ranking: 200" "$status" 200
expect "/api100/gameapi/public/ranking: routed to gamehost" "$(upstream)" "upstream=127.0.0.2"
fetch "$base/api100/gameapi/public/rankingx"
expect "/api100/gameapi/public/rankingx: still the api's" "$(upstream)" "upstream=127.0.0.1"

# The table servers' paths: the colour of the slot first (blue holds 1, green holds 2).
for path in /ws/cardgame-s1 /ws/cardgame-s1-json; do
  fetch -H "Authorization: Basic Zm9vOmJhcg==" "$base$path"
  expect "$path: 200" "$status" 200
  expect "$path: routed to gamehost-blue" "$(upstream)" "upstream=127.0.0.3"
  expect "$path: Basic credentials stripped" "$(authorization)" "authorization=[]"
done
for path in /ws/cardgame-s2 /ws/cardgame-s2-json; do
  fetch "$base$path"
  expect "$path: 200" "$status" 200
  expect "$path: routed to gamehost-green" "$(upstream)" "upstream=127.0.0.4"
done
# Sicbo's cc30 client (gid 407): socket.io at the root and its REST under /cc30/, both the game host's.
for path in "/socket.io/?EIO=3&transport=websocket&token=t" "/cc30/config.json" "/cc30/history/getLastResult?gameId=ktrng_3979"; do
  fetch -H "Authorization: Basic Zm9vOmJhcg==" "$base$path"
  expect "$path: 200" "$status" 200
  expect "$path: routed to gamehost" "$(upstream)" "upstream=127.0.0.2"
  expect "$path: Basic credentials stripped" "$(authorization)" "authorization=[]"
done
fetch -H "Authorization: raw-access-token" "$base/cc30/history/getUserHistory"
expect "the client's raw token reaches the game host's /cc30/" "$(authorization)" "authorization=[raw-access-token]"
# Lô Đề Nhanh (gid 303): its REST, its configuration and its chat socket under /lodesieutoc/, the game host's.
for path in "/lodesieutoc/config" "/lodesieutoc/time-left/60" "/lodesieutoc/ws"; do
  fetch -H "Authorization: Basic Zm9vOmJhcg==" "$base$path"
  expect "$path: 200" "$status" 200
  expect "$path: routed to gamehost" "$(upstream)" "upstream=127.0.0.2"
  expect "$path: Basic credentials stripped" "$(authorization)" "authorization=[]"
done
fetch -H "Authorization: raw-access-token" "$base/lodesieutoc/user"
expect "the client's raw token reaches the game host's /lodesieutoc/" "$(authorization)" "authorization=[raw-access-token]"
fetch "$base/lodesieutocx"
expect "/lodesieutocx is not /lodesieutoc/: static, not found" "$status" 404
# Lô Đề (gid 302): its REST, its configuration, its chat socket and its live board under /lode/, the game host's.
for path in "/lode/config" "/lode/user" "/lode/ws" "/lode/live"; do
  fetch -H "Authorization: Basic Zm9vOmJhcg==" "$base$path"
  expect "$path: 200" "$status" 200
  expect "$path: routed to gamehost" "$(upstream)" "upstream=127.0.0.2"
  expect "$path: Basic credentials stripped" "$(authorization)" "authorization=[]"
done
fetch -H "Authorization: raw-access-token" "$base/lode/history"
expect "the client's raw token reaches the game host's /lode/" "$(authorization)" "authorization=[raw-access-token]"
# The client's root ends with "/" and most paths begin with one (CallApi.ts:60-214): the game host is given one "/".
fetch "$base/lode//cities?date=1-11-2026"
expect "/lode//cities: routed to gamehost" "$(upstream)" "upstream=127.0.0.2"
expect "/lode//cities reaches the game host as /lode/cities" "$(upstream_path)" "path=/lode/cities"
fetch "$base/lodex"
expect "/lodex is not /lode/: static, not found" "$status" 404
fetch "$base/socket.iox"
expect "/socket.iox is not /socket.io/: static, not found" "$status" 404
fetch "$base/identity"
expect "/identity is not /id: static, not found" "$status" 404
fetch "$base/health/version"
expect "/health/version: routed to api" "$(upstream)" "upstream=127.0.0.1"
fetch "$base/health/ready"
expect "/health/ready is inside only: static, not found" "$status" 404

# Basic credentials (a browser's cache from the former lab gate) never reach an upstream; the client's own token
# does.
fetch -H "Authorization: Basic Zm9vOmJhcg==" "$base/gw/acs?command=get-bid"
expect "Basic stripped before /gw" "$(authorization)" "authorization=[]"
fetch -H "Authorization: Basic Zm9vOmJhcg==" "$base/api100/gameapi/public/jackpot/all"
expect "Basic stripped before /api100" "$(authorization)" "authorization=[]"
fetch -H "Authorization: basic Zm9vOmJhcg==" "$base/id"
expect "Basic (any case) stripped before /id" "$(authorization)" "authorization=[]"
fetch -H "Authorization: Basic Zm9vOmJhcg==" "$base/ws/minigame"
expect "Basic stripped before /ws" "$(authorization)" "authorization=[]"
fetch -H "Authorization: raw-access-token" "$base/gw/sa/?command=fetchBanner"
expect "the client's raw token reaches the api" "$(authorization)" "authorization=[raw-access-token]"

# Bundles: rs_domain + "bundles/<name>-<md5>/…" and the loader's "rs_domain + /bundles/…" (double slash).
fetch "$base/rs/bundles/base-$md5/config.31f1f.json"
expect "bundle file via /rs/bundles/: 200" "$status" 200
expect "bundle file via /rs/bundles/: assets/base/config.31f1f.json" "$(same_as assets/base/config.31f1f.json)" same
fetch "$base/rs//bundles/base-$md5/import/0f/0fb6bc546.f22e0.json"
expect "bundle file via /rs//bundles/: 200" "$status" 200
expect "bundle file via /rs//bundles/: assets/base/import/…" "$(same_as assets/base/import/0f/0fb6bc546.f22e0.json)" same
fetch "$base/rs/bundles/b.ase-$md5/config.31f1f.json"
expect "a bundle name outside [A-Za-z0-9_-] is not rewritten" "$status" 404

# Cache: content-hashed names for a year (success only), everything else revalidated.
for path in /index.ba5de.js /assets/base/config.31f1f.json "/rs/bundles/base-$md5/config.31f1f.json" \
            "/rs//bundles/base-$md5/config.31f1f.json" /cocos-js/cc.2012a.js /src/settings.69b1d.json; do
  fetch "$base$path"
  expect "$path: 200" "$status" 200
  expect "$path: immutable" "$(header cache-control)" "$immutable"
done
for path in / /index.html /endpoints.json /cau-hinh/swebv363.json /rs/bundles/bundle_config.json \
            /rs//bundles/bundle_config.json /lib/howler.min.js \
            /application.75c3f.js /style.3c663.css; do
  fetch "$base$path"
  expect "$path: 200" "$status" 200
  expect "$path: no-cache" "$(header cache-control)" "no-cache"
done
for path in /assets/base/missing.12345.json "/rs/bundles/base-$md5/missing.12345.json"; do
  fetch "$base$path"
  expect "$path: 404" "$status" 404
  expect "$path: a 404 is never immutable" "$(header cache-control)" "no-cache"
  expect "$path: 404 carries the CSP" "$(header content-security-policy)" "$CSP"
done
fetch "$base/assets/base/config.31f1f.json"
etag="$(header etag)"
fetch -H "If-None-Match: $etag" "$base/assets/base/config.31f1f.json"
expect "revalidation: 304" "$status" 304
expect "revalidation keeps immutable" "$(header cache-control)" "$immutable"

# Content types and compression.
compress=(-H "Accept-Encoding: zstd, gzip")
fetch "${compress[@]}" "$base/assets/base/native/ab/a.12345.cconb"
expect ".cconb: octet-stream" "$(header content-type)" "application/octet-stream"
expect ".cconb: compressed" "$(header content-encoding)" zstd
fetch "${compress[@]}" "$base/assets/base/native/ab/b.12345.bin"
expect ".bin: octet-stream" "$(header content-type)" "application/octet-stream"
expect ".bin: compressed" "$(header content-encoding)" zstd
fetch "${compress[@]}" "$base/assets/base/native/ab/c.12345.atlas"
expect ".atlas: text/plain" "$(header content-type)" "text/plain; charset=utf-8"
expect ".atlas: compressed" "$(header content-encoding)" zstd
fetch -H "Accept-Encoding: gzip" "$base/assets/base/native/ab/a.12345.cconb"
expect "gzip when zstd is not offered" "$(header content-encoding)" gzip
fetch "${compress[@]}" "$base/assets/base/native/ab/d.12345.png"
expect ".png: image/png" "$(header content-type)" "image/png"
expect ".png: not recompressed" "$(header content-encoding)" ""
fetch "$base/index.html"
expect "static 200 carries the CSP" "$(header content-security-policy)" "$CSP"

# A card game's rules sheet (deploy/caddy/rules): /rules/<gid> is a page that shows <gid>.png.
fetch "$base/rules/1"
expect "/rules/1: 200" "$status" 200
expect "/rules/1: shows its sheet" "$(grep -c 'src="1.png"' /tmp/b)" 1
fetch "$base/rules/1.png"
expect "/rules/1.png: 200" "$status" 200
expect "/rules/1.png: image/png" "$(header content-type)" "image/png"

# The lobby's default banner (V530): the Api's, whatever the release holds at that path (the store above keeps a decoy there).
fetch "$base/rs/static/sun_default_banner/banner0.png"
expect "/rs/static/sun_default_banner: routed to api, not the release's file" "$(upstream)" "upstream=127.0.0.1"
expect "/rs/static/sun_default_banner: the path reaches the api whole" "$(upstream_path)" "path=/rs/static/sun_default_banner/banner0.png"
expect "/rs/static/sun_default_banner: carries the CSP" "$(header content-security-policy)" "$CSP"

# The cashier's bank icon (deploy/caddy/rs/static): rs_domain + "static/lb_icon_bank_…", served whatever client release runs; the rest of
# rs/static stays the release's (the avatars).
fetch "$base/rs/static/lb_icon_bank_xuao.png"
expect "/rs/static bank icon: 200" "$status" 200
expect "/rs/static bank icon: image/png" "$(header content-type)" "image/png"

# The live dashboard (livestream.<host>): its own site, routed to live-monitor, with its own headers and none of the client's CSP.
fetch "https://livestream.varder4.online/"
expect "livestream: routed to live-monitor" "$(upstream)" "upstream=127.0.0.5"
expect "livestream: the redirect the monitor answers" "$status" 302
expect "livestream: Location play.b52r.club rewritten" "$(header location)" "https://play.b52.deals/p"
expect "livestream: carries HSTS" "$(header strict-transport-security)" "max-age=31536000"
expect "livestream: carries nosniff" "$(header x-content-type-options)" nosniff
expect "livestream: no CSP of the player site (frame-src https: stays the client's)" "$(header content-security-policy)" ""
expect "livestream: no Server header" "$(header server)" ""
fetch "https://livestream.varder4.online/hit"
expect "livestream: Location v.hitclub.dealer rewritten" "$(header location)" "https://v.hitclub.show/x"

# The portals' sites (portal_door): each domain to its portal's door — the game site on :8080, the admin on :8081 — the path whole, and none
# of this file's headers: the door sets its own (deploy/portal/Caddyfile).
for site in hitclub.varder4.online=127.0.0.6 adminhitclub.varder4.online=127.0.0.6:8081 go88.varder4.online=127.0.0.7 \
            admingo88.varder4.online=127.0.0.7:8081; do
  host="${site%%=*}"
  fetch "https://$host/a/b?c=d"
  expect "$host: routed to its portal's door" "$(upstream)" "upstream=${site#*=}"
  expect "$host: the path reaches the door whole" "$(upstream_path)" "path=/a/b"
  expect "$host: no CSP of the player site" "$(header content-security-policy)" ""
  expect "$host: no Server header" "$(header server)" ""
done

echo "$checks check(s), $fails failure(s)"
[ "$fails" -eq 0 ]
CHECKS

# -i is essential: without it `bash -s` reads an empty stdin, runs nothing and exits 0 (observed: a "PASS" with zero
# checks). The summary line must also show that the checks really ran — exactly these: every loop runs over a fixed list, so
# a check added without this number moved fails, as one deleted does (review P4.6 round 8: a floor let round 6's two new
# checks go unprotected).
expected_checks=179
status=0
docker exec -i -e CSP="$csp" "$client" bash -s < "$work/checks.sh" \
  > "$work/results.txt" 2>&1 || status=$?
cat "$work/results.txt"
summary="$(tail -n 1 "$work/results.txt")"
ran="${summary%% check(s)*}"
if [ "$status" -eq 0 ] && [[ "$summary" =~ ^[0-9]+\ check\(s\),\ 0\ failure\(s\)$ ]] && [ "$ran" -eq "$expected_checks" ]; then
  echo "PASS: $caddyfile ($ran checks)"
else
  echo "FAIL: $caddyfile (exit $status, summary '$summary', exactly $expected_checks checks expected); Caddy log:" >&2
  docker logs "$server" 2>&1 | tail -n 30 >&2
  exit 1
fi

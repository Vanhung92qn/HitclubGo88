#!/usr/bin/env python3
"""A portal's stack as Compose renders it (deploy/compose.portal.yml over deploy/compose.yml), checked before deploy/scripts/portal.sh
changes anything — what must hold for it to run beside Sunwin's on one machine and never reach into it:

  - its project is the portal's own (never platform, Sunwin's);
  - no service publishes a port: Sunwin's Caddy holds 80/443, and a port Docker publishes passes by the host's firewall;
  - platform-edge, the external network Sunwin's stack declares, carries ONE service of the portal — its door, caddy — and that service is
    known there by <portal>-door and its own name alone. Docker's DNS answers a container on two networks from either of them; Sunwin's
    Caddy is on its own network and on platform-edge, and a Compose container on both resolves from platform-edge first (its name sorts
    first; measured 12/12, docs/NHAT-KY.md): any other service of a portal there — its api, its admin — would take Sunwin's traffic;
  - every process names the portal (Platform__Portal), and every host its own origin (Platform__PublicOrigin https://<PORTAL_SITE_HOST>);
  - no service mounts a path of Sunwin's — /opt (Sunwin's .env, its checkout, the live monitor's seed of the operators' accounts),
    /srv/client (Sunwin's client releases) — and every bind is read-only;
  - every container is bounded (mem_limit), and the worker opens no operator's socket (Live__Enabled false; Relay mode for a receiver).

And Sunwin's side of platform-edge, as the same checkout declares Sunwin's stack (compose config of deploy/compose.yml, nothing
interpolated): its caddy alone there, known by no name but its own — a door, on platform-edge too, resolves its own api and admin, and
would reach any other of Sunwin's there for them; and the door's name there is none of Sunwin's (a service or an alias, gamehost among
them), which Sunwin's Caddy would resolve to the door. The door's own service name, caddy, is Sunwin's Caddy's too: both are `caddy` on
platform-edge, and no Caddyfile proxies to `caddy`.

Usage: portal-guard.py <portal's rendered JSON (compose config --format json, both colour profiles)> <Sunwin's rendered JSON (the same,
--no-interpolate)> <portal> <site host>
Exit 0 and one line when it holds; 1 and every breach found, one a line, when it does not. Standard library only."""
import json
import sys

DOOR = "caddy"
EDGE_NAME = "platform-edge"
SUNWIN_PROJECT = "platform"
# The one service of Sunwin's stack on platform-edge: the Caddy that holds 80/443.
SUNWIN_CADDY = "caddy"
# The processes of the app: each names the portal it serves (PortalGuard: a database stamped with another portal stops it).
APP = ("migrator", "api", "admin", "worker", "gamehost-blue", "gamehost-green")
# The hosts that build URLs from the public origin.
HOSTS = ("api", "admin", "worker", "gamehost-blue", "gamehost-green")
# What a portal's stack is made of: a service more or less is a stack this guard was not written for.
SERVICES = {"postgres", DOOR, *APP}
# Host paths of Sunwin's that no portal service mounts.
SUNWIN_PATHS = ("/opt", "/srv/client")
# Operator switches a portal's worker keeps off, by name.
OPERATOR_SWITCHES = ("Live__Enabled", "Live__Sunwin__Enabled", "Live__Video__Enabled", "Live__Volta__Classic__Enabled",
                     "Live__Volta__Balance__Enabled")


def names_of(config):
    """Every name a stack's services are known by on its networks: their own, and their aliases."""
    services = config.get("services") or {}
    names = set(services)
    for service in services.values():
        for network in (service.get("networks") or {}).values():
            names.update((network or {}).get("aliases") or [])
    return names


def sunwin_breaches(sunwin):
    """Sunwin's side of platform-edge: its caddy alone there, known by no other name."""
    found = []
    if sunwin.get("name") != SUNWIN_PROJECT:
        found.append("Sunwin's render is project %r, not Sunwin's (%s)" % (sunwin.get("name"), SUNWIN_PROJECT))
    edge_keys = {key for key, network in (sunwin.get("networks") or {}).items() if (network or {}).get("name") == EDGE_NAME}
    for name, service in sorted((sunwin.get("services") or {}).items()):
        joined = service.get("networks") or {}
        for key in sorted(edge_keys & set(joined)):
            if name != SUNWIN_CADDY:
                found.append("Sunwin's %s is on platform-edge: only its caddy may be — a door would reach it for its own %s" % (name, name))
            aliases = (joined[key] or {}).get("aliases") or []
            if aliases:
                found.append("Sunwin's %s is known on platform-edge as %s too: a door resolves its own names there" % (name, aliases))
    return found


def breaches(config, sunwin, portal, site_host):
    found = sunwin_breaches(sunwin)
    if config.get("name") != portal:
        found.append("the project is %r, not the portal's own %r" % (config.get("name"), portal))
    if config.get("name") == SUNWIN_PROJECT:
        found.append("the project is Sunwin's (%s)" % SUNWIN_PROJECT)

    services = config.get("services") or {}
    if set(services) != SERVICES:
        found.append("the services are %s, not a portal's stack (%s)" % (sorted(services), sorted(SERVICES)))

    networks = config.get("networks") or {}
    edge_keys = [key for key, network in networks.items() if (network or {}).get("name") == EDGE_NAME]
    if edge_keys != ["edge"] or not (networks["edge"] or {}).get("external"):
        found.append("platform-edge is not the stack's external network `edge` (networks: %s)" % json.dumps(networks, sort_keys=True))
    for key, network in networks.items():
        if key != "edge" and (network or {}).get("external"):
            found.append("network %s is external: a portal's own networks are its project's" % key)
    for key, volume in (config.get("volumes") or {}).items():
        if (volume or {}).get("external"):
            found.append("volume %s is external: a portal's volumes are its project's" % key)

    for name, service in sorted(services.items()):
        if service.get("ports"):
            found.append("%s publishes ports %s" % (name, json.dumps(service["ports"])))
        if not service.get("mem_limit"):
            found.append("%s has no mem_limit" % name)
        joined = service.get("networks") or {}
        if "edge" in joined:
            if name != DOOR:
                found.append("%s is on platform-edge: only the door (%s) may be — Sunwin's Caddy would reach it for its own %s" % (name, DOOR, name))
            aliases = (joined["edge"] or {}).get("aliases") or []
            if aliases != ["%s-door" % portal]:
                found.append("the door is known on platform-edge as %s, not as %s-door alone" % (aliases, portal))
            for alias in sorted(set(aliases) & names_of(sunwin)):
                found.append("%s on platform-edge is a name of Sunwin's stack too: Sunwin's Caddy would reach the door for it" % alias)
        elif name == DOOR:
            found.append("the door is not on platform-edge: Sunwin's Caddy cannot reach the portal")
        for mount in service.get("volumes") or []:
            source = str(mount.get("source") or "")
            if mount.get("type") == "bind":
                if any(source == path or source.startswith(path + "/") for path in SUNWIN_PATHS):
                    found.append("%s mounts %s, a path of Sunwin's" % (name, source))
                if not mount.get("read_only"):
                    found.append("%s mounts %s writable" % (name, source))

        env = service.get("environment") or {}
        if name in APP and env.get("Platform__Portal") != portal:
            found.append("%s serves portal %r, not %r" % (name, env.get("Platform__Portal"), portal))
        if name in HOSTS and env.get("Platform__PublicOrigin") != "https://" + site_host:
            found.append("%s's public origin is %r, not https://%s" % (name, env.get("Platform__PublicOrigin"), site_host))

    worker = (services.get("worker") or {}).get("environment") or {}
    for switch in OPERATOR_SWITCHES:
        if str(worker.get(switch, "")).lower() != "false":
            found.append("the worker's %s is %r: a portal opens no operator's socket" % (switch, worker.get(switch)))
    if worker.get("Live__Mode") not in (None, "Relay"):
        found.append("the worker's Live__Mode is %r: a portal is Off or a relay's receiver" % worker.get("Live__Mode"))
    return found


def main(arguments):
    if len(arguments) != 4:
        print("usage: portal-guard.py <portal's rendered JSON> <Sunwin's rendered JSON> <portal> <site host>", file=sys.stderr)
        return 2
    path, sunwin_path, portal, site_host = arguments
    with open(path, encoding="utf-8") as rendered:
        config = json.load(rendered)
    with open(sunwin_path, encoding="utf-8") as rendered:
        sunwin = json.load(rendered)
    found = breaches(config, sunwin, portal, site_host)
    if found:
        print("portal-guard: refused: the stack of portal %s breaks what a portal's stack must hold; nothing was changed:" % portal, file=sys.stderr)
        for line in found:
            print("  - " + line, file=sys.stderr)
        return 1
    print("portal-guard: ok: project %s, its door alone on platform-edge beside Sunwin's caddy, no port, no path of Sunwin's, every process "
          "for %s" % (portal, portal))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

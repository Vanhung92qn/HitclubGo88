// The dealer's picture of Live Tài Xỉu and Live Xóc Đĩa (tv.js frames it, without an origin): HITCLUB's two tables as an outside server sends
// them on, open to anyone. LiveTv/SOURCES.md: whose server it is, how it was found, what is known of it. Nothing of this portal is here.
(function () {
  "use strict";

  const PLAYER = "https://demo.nanocosmos.de/nanoplayer/api/release/nanoplayer.4.min.js"; // the player's maker's own copy
  const SERVER = "wss://plz4.naconsmwms.site/wslive/";
  const query = new URLSearchParams(location.search);
  const picture = query.get("picture");
  if (!["txhit", "xdhit"].includes(picture)) return;

  const say = (word) => parent.postMessage(word, "*");
  const button = document.getElementById("sound");
  let muted = query.get("sound") !== "1", wanted = !muted, player = null;

  function draw(on) {
    muted = !on;
    button.classList.toggle("muted", muted);
  }

  function start() {
    player = new NanoPlayer("player");
    player.setup({
      source: {
        entries: [{
          h5live: {
            server: { websocket: SERVER + picture },
            rtmp: { url: "rtmp://bintu-splay.nanocosmos.de/splay", streamname: picture },
            security: { jwtoken: "" },
          },
        }],
      },
      playback: { autoplay: true, automute: true, muted, faststart: true },
      style: { width: "100%", height: "100%", aspectratio: "none", scaling: "letterbox", controls: false, interactive: false, displayMutedAutoplay: false },
      events: {
        onPlay() {
          button.hidden = false;
          say("playing");
        },
        onMute: () => draw(false),
        onUnmute: () => draw(true),
        onPause(event) {
          const reason = event && event.data && event.data.reason;
          if (wanted && (reason === "interactionrequired" || reason === "playbacksuspended")) {
            // The browser would not play it with its sound: silent, the button gives it back.
            wanted = false;
            player.mute();
            player.play();
          } else {
            say("stopped");
          }
        },
        onError: () => say("stopped"),
      },
    }).catch(() => say("stopped"));
  }

  button.addEventListener("click", () => {
    wanted = muted;
    if (muted) player.unmute();
    else player.mute();
  });
  draw(!muted);

  // A page without an origin has no cookies and no storage: the browser throws at whoever asks for them, and the player asks as it loads.
  Object.defineProperty(document, "cookie", { get: () => "", set() {} });
  for (const store of ["localStorage", "sessionStorage"]) {
    const kept = new Map();
    Object.defineProperty(window, store, {
      value: {
        getItem: (key) => kept.get(String(key)) ?? null,
        setItem: (key, value) => void kept.set(String(key), String(value)),
        removeItem: (key) => void kept.delete(String(key)),
      },
    });
  }

  const script = document.createElement("script");
  script.src = PLAYER;
  script.addEventListener("load", start);
  script.addEventListener("error", () => say("stopped"));
  document.head.append(script);
})();

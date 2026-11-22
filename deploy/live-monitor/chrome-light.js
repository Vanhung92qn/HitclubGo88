// Keeps the 24/7 browsers on the VPS (sxx-collector, the B52/HIT keepers) from eating the machine. Nobody watches these
// pages: the data comes off their sockets, the keepers only hold a session. Yet a game page asks for a frame 60 times a
// second and, with no GPU, Chrome draws every one in software — measured 2026-11-22: the gpu-process alone took 2.4 cores in
// b52-vnc, 1.4 in hit-vnc and 0.8 in sxx-collector, and handing those frames between processes through /tmp wrote
// ~1.3 MB/s to the disk per keeper.
const fs = require('fs');

// Init script (runs in every frame, before the page's own scripts). Every engine draws on requestAnimationFrame, so pacing
// that paces the drawing. window.__frameCap (frames a second) is read on each call: unset or 0 = the browser's own pace, so
// a page runs full speed until capFrames sets it (a login, scene loads and a human on noVNC are never slowed). setTimeout
// ids are positive, so a paced request hands back the id negated and cancelAnimationFrame can tell the two apart.
function paceFrames() {
  const ask = window.requestAnimationFrame && window.requestAnimationFrame.bind(window);
  const drop = window.cancelAnimationFrame && window.cancelAnimationFrame.bind(window);
  if (!ask || !drop) return;
  window.requestAnimationFrame = (callback) => {
    const cap = window.__frameCap;
    return cap > 0 ? -setTimeout(() => callback(performance.now()), 1000 / cap) : ask(callback);
  };
  window.cancelAnimationFrame = (id) => (id < 0 ? clearTimeout(-id) : drop(id));
}

// Sets the cap in every frame the page has now (cross-origin iframes too). Idempotent: call it again after a navigation or
// on a timer so frames opened since get it. fps 0 lifts the cap. hide: paint nothing at all (for a page no one ever looks at).
async function capFrames(page, fps, { hide = false } = {}) {
  for (const frame of page.frames()) await frame.evaluate(quietFrame, { fps, hide }).catch(() => {});
}

// Runs in the page. Besides the requestAnimationFrame cap it pauses the page's CSS and Web animations: those run in Chrome's
// compositor with no script at all, so the cap does not touch them — measured 2026-11-22 on the AllBet page sxx-collector sits
// on: 0–2 animation frames asked per 10 s once capped, yet 1–3 running CSS animations kept its gpu-process at a full core.
// hide also makes the page invisible: ~3 minutes in, that page puts up a modal over the still-updating table and the
// container went back to ~75–90% with every animation paused; an invisible page has nothing to paint, while its scripts and
// sockets run on. Lifting the cap removes the rule and plays again only what this paused.
function quietFrame({ fps, hide }) {
  window.__frameCap = fps;
  const id = '__chrome-light-quiet';
  const paused = window.__chromeLightPaused || (window.__chromeLightPaused = new Set());
  let rule = document.getElementById(id);
  if (fps > 0) {
    const text = '*,*::before,*::after{animation-play-state:paused!important;transition:none!important}'
      + (hide ? 'html,html *{visibility:hidden!important}' : '');
    if (!rule && document.head) {
      rule = document.createElement('style');
      rule.id = id;
      document.head.appendChild(rule);
    }
    if (rule && rule.textContent !== text) rule.textContent = text;
    if (document.getAnimations) for (const a of document.getAnimations()) if (a.playState === 'running') { a.pause(); paused.add(a); }
  } else {
    if (rule) rule.remove();
    for (const a of paused) { try { a.play(); } catch (e) {} }
    paused.clear();
  }
}

// Chrome passes those frames through shared memory. Docker's default /dev/shm (64 MB) is too small, which is why the old
// launch flag --disable-dev-shm-usage moved it to /tmp — onto the disk. The containers now run with --shm-size=512m; the
// flag stays only as the fallback for a container started without it (a 64 MB /dev/shm crashes tabs).
function shmArgs() {
  try {
    const s = fs.statfsSync('/dev/shm');
    return s.blocks * s.bsize >= 256 * 1024 * 1024 ? [] : ['--disable-dev-shm-usage'];
  } catch (e) {
    return ['--disable-dev-shm-usage'];
  }
}

module.exports = { paceFrames, capFrames, shmArgs };

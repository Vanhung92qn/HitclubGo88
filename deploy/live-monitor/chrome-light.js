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
// on a timer so frames opened since get it. fps 0 lifts the cap.
async function capFrames(page, fps) {
  for (const frame of page.frames()) await frame.evaluate((n) => { window.__frameCap = n; }, fps).catch(() => {});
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

// Golden durations of fish paths, computed by the client's own code (Bắn Cá, bundle cc30-fish4-1993): the functions below are
// copied verbatim, minified names and all, from Client/assets/cc-common/_restored_scripts/:
//   r057/gfUtilities.ts:46-48            v2Distance
//   r048/gfMoveByTwoPoints.ts:18-25      a two-point path's duration
//   r048/gfMoveByPoints.ts:26-27         totalPoints = 100, fragment = 1 / totalPoints
//   r048/gfMoveByThreePoints.ts:17-31    the sampled durations; :87-95 the quadratic Bézier
//   r048/gfMoveByFourPoints.ts:14-23     the cubic Bézier
// The server's Games.BanCa.FishPath must give the same numbers (backend/tests/Games.BanCa.Tests/FishPathTests.cs).
//
// Usage: node tools/banca/path-golden.mjs > backend/tests/Games.BanCa.Tests/PathGolden.jsonl
// Deterministic: a fixed linear congruential generator draws the paths, so a rerun writes the same file.

const v2Distance = function (t, e) {
  return null == t || null == e ? 0 : Math.sqrt(Math.pow(e.x - t.x, 2) + Math.pow(e.y - t.y, 2));
};

const totalPoints = 100;
const fragment = 1 / totalPoints;

function bezierThree(t, i, s, e) {
  return (1 - t) * (1 - t) * i + 2 * (1 - t) * t * s + t * t * e;
}

function bezierFour(i, t, o, n, s = 0) {
  var e = i * i;
  return t + (3 * -t + i * (3 * t - t * i)) * i + (3 * o + i * (-6 * o + 3 * o * i)) * i + (3 * n - 3 * n * i) * e + s * (e * i);
}

function positionInPath(points, u) {
  if (points.length === 3) {
    return { x: bezierThree(u, points[0].x, points[1].x, points[2].x), y: bezierThree(u, points[0].y, points[1].y, points[2].y) };
  }
  return { x: bezierFour(u, points[0].x, points[1].x, points[2].x, points[3].x), y: bezierFour(u, points[0].y, points[1].y, points[2].y, points[3].y) };
}

function duration(points, speed) {
  if (points.length === 2) {
    return v2Distance(points[0], points[1]) / speed;
  }
  const sampled = [points[0]];
  const durations = [0];
  for (let l = 1; l <= totalPoints; l += 1) {
    sampled.push(positionInPath(points, l * fragment));
    const u = v2Distance(sampled[l - 1], sampled[l]);
    durations[l] = durations[l - 1] + u / speed;
  }
  return durations[totalPoints];
}

// Numerical Recipes' LCG on 32 bits: enough to spread test paths.
let state = 0x1993;
function next() {
  state = (Math.imul(state, 1664525) + 1013904223) >>> 0;
  return state / 4294967296;
}

function between(lowest, highest) {
  return lowest + Math.floor(next() * (highest - lowest + 1));
}

const speeds = [100.5, 80.4, 60.3, 40.2, 20.1];
const lines = [];
for (let count = 2; count <= 4; count++) {
  for (let n = 0; n < 200; n++) {
    const points = [];
    for (let p = 0; p < count; p++) {
      // Whole pixels, as the server draws them, and a few half pixels: the copy must hold for any number on the wire.
      const half = n % 10 === 0 ? 0.5 : 0;
      points.push({ x: between(-500, 1800) + half, y: between(-400, 1100) + half });
    }
    const speed = speeds[n % speeds.length];
    lines.push(JSON.stringify({ speed, points: points.map((p) => [p.x, p.y]), duration: duration(points, speed) }));
  }
}

process.stdout.write(lines.join("\n") + "\n");

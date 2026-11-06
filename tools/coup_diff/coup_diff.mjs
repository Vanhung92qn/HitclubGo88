// The oracle of Cờ Úp's move generation: the client's own XiangqiBoard.ts, loaded verbatim (only its `import ... from 'cc'` line
// is replaced). It plays random games with the client's moves and writes sampled positions with the client's legal moves and
// check flags; Games.CoUp.Tests compares the server's generator with every line (docs/THIET-KE-CO-UP.md §13.2).
//
//   node tools/coup_diff/coup_diff.mjs <XiangqiBoard.ts> <out.txt> <games> <seed> <every>
//
// Line format: <90 cells>|<side to move 1|2>|<moves "ffttfftt…" sorted>|<red in check 0|1><black in check 0|1>
// Cells: '.' empty, '*' face down (side and kind are the starting square's), "PAEHCRG" Red face up, "paehcrg" Black face up.
import { readFileSync, writeFileSync } from 'node:fs';

const [source, out, gamesArg = '200', seedArg = '7993', everyArg = '10'] = process.argv.slice(2);
if (!source || !out) {
  console.error('usage: coup_diff.mjs <XiangqiBoard.ts> <out.txt> [games] [seed] [every]');
  process.exit(2);
}

const text = readFileSync(source, 'utf8');
const importLine = /^import \{[^}]*\} from 'cc';$/m;
if (!importLine.test(text) || !text.includes('export class XiangqiBoard')) {
  console.error('XiangqiBoard.ts does not look as expected; refusing to guess.');
  process.exit(3);
}
const body = text.replace(importLine, 'const t = undefined; const e = () => {};').replace('export class XiangqiBoard', 'class XiangqiBoard');
const XiangqiBoard = new Function(`${body}\nreturn XiangqiBoard;`)();

// mulberry32: a small seeded generator — the oracle needs repeatable games, not secrecy.
function rng(seed) {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const layout = [6, 4, 3, 2, 7, 2, 3, 4, 6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 5, 0, 0, 0, 0, 0, 5, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1,
  0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 1, 0, 1, 0, 1, 0, 1, 0, 5, 0, 0, 0, 0, 0, 5, 0,
  0, 0, 0, 0, 0, 0, 0, 0, 0, 6, 4, 3, 2, 7, 2, 3, 4, 6];
const set = [2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 1, 1, 1, 1, 1];
const letters = 'PAEHCRG';

const random = rng(Number(seedArg));
const lines = [];
let positions = 0;
const games = Number(gamesArg);
const every = Number(everyArg);

for (let game = 0; game < games; game++) {
  // Shuffle each side's face-down set over its starting squares.
  const truth = new Array(90).fill(0);
  for (const team of [1, 2]) {
    const pool = set.slice();
    for (let i = pool.length - 1; i > 0; i--) {
      const j = Math.floor(random() * (i + 1));
      [pool[i], pool[j]] = [pool[j], pool[i]];
    }
    let k = 0;
    for (let sq = 0; sq < 90; sq++) {
      const mine = team === 1 ? sq < 45 : sq >= 45;
      if (mine && layout[sq] && layout[sq] !== 7) truth[sq] = pool[k++];
    }
  }

  const board = new XiangqiBoard();
  const datas = [];
  const hidden = new Array(90).fill(false);
  for (let sq = 0; sq < 90; sq++) {
    if (!layout[sq]) continue;
    const team = sq < 45 ? 1 : 2;
    const general = layout[sq] === 7;
    datas.push({ chessId: general ? 7 : 8, teamId: team, indexPos: sq });
    hidden[sq] = !general;
  }
  board.setupByDatas(datas);

  // Pick a different flavour per game: some games capture greedily, some wander.
  const greed = random();
  let team = 1;
  for (let ply = 0; ply < 300; ply++) {
    const moves = [];
    for (let sq = 0; sq < 90; sq++) {
      if (board._teamMatrix[sq] !== team) continue;
      const targets = board.getMoveGeneration(sq, true, hidden[sq]) || [];
      for (const mail of targets) moves.push([sq, board.convertMail90PosToIndexPos(mail)]);
    }

    if (ply % every === 0 || moves.length === 0) {
      let cells = '';
      for (let sq = 0; sq < 90; sq++) {
        const kind = board._chessMatrix[sq];
        const owner = board._teamMatrix[sq];
        if (!kind || !owner) cells += '.';
        else if (hidden[sq]) cells += '*';
        else cells += owner === 1 ? letters[kind - 1] : letters[kind - 1].toLowerCase();
      }
      const listed = moves.map(([f, t]) => String(f).padStart(2, '0') + String(t).padStart(2, '0')).sort().join('');
      const checks = (board.isCheckTheKing(1) ? '1' : '0') + (board.isCheckTheKing(2) ? '1' : '0');
      lines.push(`${cells}|${team}|${listed}|${checks}`);
      positions++;
    }

    if (moves.length === 0) break;
    const captures = moves.filter(([, t]) => board._teamMatrix[t] && board._teamMatrix[t] !== team);
    const pool = captures.length && random() < greed ? captures : moves;
    const [from, to] = pool[Math.floor(random() * pool.length)];
    board.makeAMove(from, to, false);
    if (hidden[from]) {
      board.openChess(to, truth[from], team);
    }
    hidden[to] = false;
    hidden[from] = false;
    team = team === 1 ? 2 : 1;
  }
}

writeFileSync(out, lines.join('\n') + '\n');
console.log(`${games} games, ${positions} positions -> ${out}`);

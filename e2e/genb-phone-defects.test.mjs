// node --test e2e/genb-phone-defects.test.mjs — the phone flow's excuse list against the page errors three runs of 27/12 really saw
// (their text copied from the runs' output), and against errors it must never excuse.
import test from 'node:test';
import assert from 'node:assert/strict';
import { KNOWN_DEFECTS, excuseOf } from './genb-phone-defects.mjs';

const HITCLUB_2612 = ['5ae4efb7b8da40632ed9662b429c95f28407ade8', '423e43711caa82ca9402e00b7c53ccf2f2210a6a6cef9e7c8024339db183ad4b'];
const GO88_2712 = ['e0ac4b3df1abd5f66628291b976a16190ae50cf5', '36dc8171192731f35c8a65d9a2c6daa6d5fc646ced960e0315ce35a8e3289d0b'];
const HITCLUB_2712Z = ['e8e90d79ebc2db06a4d14e8309bfe79921e28f19', 'b8977a4caefb511cbb838d1a1fcaa9b122833e9e14e67111637610ea1292846f'];
const GO88_2712Z = ['dfe04d110b9a71b6e2391b8d5ea5737453032d9a', 'f4365153303acca3fd15d367c4484a94b6a7ad1d1bc93d91000819164cd26bc2'];

// As Playwright's pageerror gave them (the first four stack lines, joined by " | "), with the site's own origin.
const SEEN = {
  LY1: "TypeError: Cannot read properties of null (reading 'length') |     at e.clearMilestoneItems (https://genb.test:18710/assets/main/index.5bec0.js:1:5568884) |     at e.bindMilestones (https://genb.test:18710/assets/main/index.5bec0.js:1:5569120)",
  HT1safe: "TypeError: Cannot set properties of null (setting 'string') |     at https://genb.test:18710/assets/main/index.5bec0.js:1:7598064 |     at t.onreadystatechange (https://genb.test:18710/assets/main/index.5bec0.js:1:4358809)",
  // The lead's run on hitclub-2712z, 27/12: the QR picture finished loading after the popup was gone.
  HT1qrLate: "TypeError: Cannot set properties of null (setting 'spriteFrame') |     at n.onload (https://genb.test:18710/assets/main/index.0e397.js:1:5585111)",
  HT1qr: "TypeError: Cannot read properties of null (reading 'node') |     at e.showQRCode (https://genb.test:18710/assets/main/index.5bec0.js:1:5584212) |     at e.<anonymous> (https://genb.test:18710/assets/main/index.5bec0.js:1:5583894) |     at i.onreadystatechange (https://genb.test:18710/assets/main/index.5bec0.js:1:4357761)",
};

test('every error the runs saw is excused on a build the lead named, by its own key', () => {
  assert.equal(excuseOf(...HITCLUB_2612, SEEN.LY1), 'LY1');
  assert.equal(excuseOf(...HITCLUB_2612, SEEN.HT1safe), 'HT1');
  assert.equal(excuseOf(...HITCLUB_2612, SEEN.HT1qr), 'HT1');
  assert.equal(excuseOf(...HITCLUB_2612, SEEN.HT1qrLate), 'HT1');
  for (const text of Object.values(SEEN)) {
    assert.notEqual(excuseOf(...GO88_2712, text), null);
  }
});

test('a build that carries a patch loses that excuse: package Z has LY1 patched, so the loyalty error fails the phase', () => {
  assert.equal(excuseOf(...HITCLUB_2712Z, SEEN.LY1), null);
  assert.equal(excuseOf(...HITCLUB_2712Z, SEEN.HT1safe), 'HT1');
  assert.equal(excuseOf(...HITCLUB_2712Z, SEEN.HT1qr), 'HT1');
  assert.equal(excuseOf(...HITCLUB_2712Z, SEEN.HT1qrLate), 'HT1');
  assert.equal(excuseOf(...GO88_2712Z, SEEN.LY1), null);
  assert.equal(excuseOf(...GO88_2712Z, SEEN.HT1qrLate), 'HT1');
});

test('nothing is excused on a build nobody has looked at: another commit, or the same commit built again', () => {
  const [commit, table] = HITCLUB_2612;
  for (const text of Object.values(SEEN)) {
    assert.equal(excuseOf('0000000000000000000000000000000000000000', table, text), null);
    assert.equal(excuseOf(commit, '0'.repeat(64), text), null);
    assert.equal(excuseOf('', '', text), null);
  }
});

test('an error of another shape fails the phase, however much it looks like one of these', () => {
  const others = [
    // The phone popup's own code, which no entry covers.
    "TypeError: Cannot set properties of null (setting 'string') |     at e.onClickXacNhan (https://genb.test:18710/assets/main/index.5bec0.js:1:7600000)",
    // The late QR write without its callback frame, and a sprite write from somewhere else entirely.
    "TypeError: Cannot set properties of null (setting 'spriteFrame') |     at e.bindAvatar (https://genb.test:18710/assets/main/index.0e397.js:1:5585111)",
    "TypeError: Cannot set properties of null (setting 'opacity') |     at n.onload (https://genb.test:18710/assets/main/index.0e397.js:1:5585111)",
    // The loyalty signature without its function, and the function without its error.
    "TypeError: Cannot read properties of null (reading 'length') |     at e.bindMilestones (https://genb.test:18710/assets/main/index.5bec0.js:1:5569120)",
    "TypeError: Cannot read properties of undefined (reading 'length') |     at e.clearMilestoneItems (https://genb.test:18710/assets/main/index.5bec0.js:1:5568884)",
    'Error: WebSocket closed before the connection was established',
    '',
  ];
  for (const text of others) {
    assert.equal(excuseOf(...HITCLUB_2612, text), null);
  }
});

test('every build named carries its commit and its table, and every key has a signature', () => {
  assert.equal(KNOWN_DEFECTS.size, 6);
  for (const [build, keys] of KNOWN_DEFECTS) {
    const [commit, table, ...rest] = build.split(' ');
    assert.deepEqual(rest, []);
    assert.match(commit, /^[0-9a-f]{40}$/);
    assert.match(table, /^[0-9a-f]{64}$/);
    assert.ok(keys.length > 0);
    for (const key of keys) {
      for (const text of Object.entries(SEEN).filter(([name]) => name.startsWith(key)).map(([, text]) => text)) {
        assert.equal(excuseOf(commit, table, text), key);
      }
    }
  }
});

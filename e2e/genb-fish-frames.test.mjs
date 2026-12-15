// node --test e2e/genb-fish-frames.test.mjs — the reader of fishFrames on bytes built here by hand.
import assert from 'node:assert/strict';
import test from 'node:test';
import { fishFrames } from './genb-fish-frames.mjs';

const { decode } = fishFrames();
const str = (s) => [0xa0 | s.length, ...Buffer.from(s, 'utf8')];

test('a frame of 1006: {requestId, content: {url}}', () => {
  const url = 'wss://hitclub.test:18443/ws/banca';
  const bytes = Uint8Array.from([0x82, ...str('requestId'), 0xcd, 0x03, 0xee, ...str('content'), 0x81, ...str('url'), 0xd9, url.length, ...Buffer.from(url)]);
  assert.deepEqual(decode(bytes.buffer), { requestId: 1006, content: { url } });
});

test('every integer width, signed and not, a float, nil and the booleans, in an array', () => {
  const bytes = Uint8Array.from([0x9d, 0x05, 0xff, 0xcc, 0xc8, 0xcd, 0x01, 0x00, 0xce, 0x00, 0x01, 0x00, 0x00, 0xcf, 0, 0, 0, 1, 0, 0, 0, 0,
    0xd0, 0x80, 0xd1, 0xff, 0x00, 0xd2, 0xff, 0xff, 0xff, 0xff, 0xcb, 0x3f, 0xf8, 0, 0, 0, 0, 0, 0, 0xc0, 0xc2, 0xc3]);
  assert.deepEqual(decode(bytes), [5, -1, 200, 256, 65536, 4294967296, -128, -256, -1, 1.5, null, false, true]);
});

test('a text message, a message cut short and one with bytes after its value are no frame', () => {
  assert.equal(decode('{"requestId":1006}'), null);
  assert.equal(decode(Uint8Array.from([0x82, ...str('requestId')])), null);
  assert.equal(decode(Uint8Array.from([0x05, 0x06])), null);
  assert.equal(decode(Uint8Array.from([0xc7, 0x01, 0x00, 0x00])), null);
});

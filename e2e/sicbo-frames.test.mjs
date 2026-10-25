// node --test e2e/sicbo-frames.test.mjs — the decoder against frames built here the way the server builds them
// (backend/src/Platform.Protocol/Cc30: Cc30Envelope.EncodeXor / EncodePlusOne, SocketIoEncoder.BinaryEvent) and the way
// the client builds a request (game-network.ts _sendPacket, _encrypt_5_2: q52, placeholder {"p":1,"n":0}).
import test from 'node:test';
import assert from 'node:assert/strict';
import { createCc30Decoder, keyOf, parsePacket } from './sicbo-frames.mjs';

const SESSION = '0123456789abcdef0123456789abcdef';
const encode = (value) => new TextEncoder().encode(JSON.stringify(value));
const xor = (bytes, key) => bytes.map((b, i) => b ^ key[i % key.length]);
const binary = (bytes) => Buffer.from([4, ...bytes]);
const serverMessage = (ev, data) => ({ id: 'm-1', da: { ev, ch: 'presence', svt: 1_791_732_051_549, sid: '3979', eid: 'e-1', da: data }, v: '1' });
const opened = () => {
  const decoder = createCc30Decoder();
  assert.deepEqual(decoder.push('in', '0{"sid":"x","upgrades":[],"pingInterval":10000,"pingTimeout":3000}'), []);
  assert.deepEqual(decoder.push('in', '40'), [{ kind: 'connect', direction: 'in', namespace: '/' }]);
  assert.deepEqual(decoder.push('in', `42["socket-info",{"server":"v5","client":"v5","sId":"${SESSION}"}]`), [{ kind: 'socket-info', sessionId: SESSION }]);
  return decoder;
};

test('the key is the sId characters 9 to 12, each code % 128, "abcd" without an sId', () => {
  assert.deepEqual([...keyOf(SESSION)], [...'9abc'].map((c) => c.charCodeAt(0)));
  assert.deepEqual([...keyOf('')], [...'abcd'].map((c) => c.charCodeAt(0)));
  assert.deepEqual([...keyOf('0123456789a')], ['9'.charCodeAt(0), 'a'.charCodeAt(0), 0, 0]);
});

test('a packet reads as both encoders write it: type, attachments, namespace, ack id, JSON', () => {
  assert.deepEqual(parsePacket('51-/p-3979000001,["2",{"_placeholder":true,"num":0}]'),
    { type: 5, attachments: 1, namespace: '/p-3979000001', id: null, data: ['2', { _placeholder: true, num: 0 }] });
  assert.deepEqual(parsePacket('51-12["q52",{"p":1,"n":0}]'), { type: 5, attachments: 1, namespace: '/', id: 12, data: ['q52', { p: 1, n: 0 }] });
  assert.deepEqual(parsePacket('3/p-3979000001,7[]'), { type: 3, attachments: 0, namespace: '/p-3979000001', id: 7, data: [] });
  assert.equal(parsePacket('9junk'), null);
});

test('a table message XOR the key and a private one + 1 decode to the game\'s event and data', () => {
  const decoder = opened();
  const tsu = serverMessage('tsu', { tId: '3979000001', v: 7, gn: '#120', cp: 2, ps: '', cs: '1:1:2', tbd: '', st: 't' });
  assert.deepEqual(decoder.push('in', '451-/p-3979000001,["2",{"_placeholder":true,"num":0}]'), []);
  const [table] = decoder.push('in', binary(xor(encode(tsu), keyOf(SESSION))));
  assert.equal(table.kind, 'message');
  assert.equal(table.ev, 'tsu');
  assert.equal(table.namespace, '/p-3979000001');
  assert.deepEqual(table.data, tsu.da.da);

  const cbr = serverMessage('cbr', { v: 3, gn: '#120', pbd: '3:100' });
  decoder.push('in', '451-["1",{"_placeholder":true,"num":0}]');
  const [own] = decoder.push('in', binary(encode(cbr).map((b) => (b + 1) % 256)));
  assert.equal(own.ev, 'cbr');
  assert.equal(own.namespace, '/');
  assert.deepEqual(own.data, cbr.da.da);
});

test('a request in q52 decodes to its command and data, with the packet\'s ack id', () => {
  const decoder = opened();
  const request = { id: 'f'.repeat(32), da: { ev: 'client-betting-request', da: { bettingDetails: [{ type: '3', betAmount: 10_000 }], gn: '#120', idx: 1 }, v: 1 } };
  assert.deepEqual(decoder.push('out', '451-12["q52",{"p":1,"n":0}]'), []);
  const [sent] = decoder.push('out', binary(xor(encode(request), keyOf(SESSION))));
  assert.equal(sent.kind, 'message');
  assert.equal(sent.direction, 'out');
  assert.equal(sent.ev, 'client-betting-request');
  assert.equal(sent.ackId, 12);
  assert.deepEqual(sent.data, request.da.da);
});

test('a renewed token is a plain event on "/": update-token, its token as it came (SicboSession.RenewTokenAsync)', () => {
  const decoder = opened();
  assert.deepEqual(decoder.push('in', '42["update-token",{"token":"at_renewed"}]'),
    [{ kind: 'event', direction: 'in', ev: 'update-token', data: { token: 'at_renewed' }, namespace: '/' }]);
  assert.equal(decoder.push('in', '42["update-token",{}]')[0].reason, 'a text event named "update-token"', 'no token: not one');
  assert.equal(decoder.push('out', '42["update-token",{"token":"at_x"}]')[0].kind, 'error', 'the client never sends one');
});

test('nothing is dropped silently: a binary frame nobody waits for, an XOR message before the key, another event', () => {
  const decoder = createCc30Decoder();
  assert.equal(decoder.push('in', binary([1, 2, 3]))[0].reason, 'a binary frame nobody waits for');
  decoder.push('in', '451-/p-1,["2",{"_placeholder":true,"num":0}]');
  assert.equal(decoder.push('in', binary([1, 2, 3]))[0].reason, 'an XOR message before socket-info');
  assert.equal(decoder.push('in', '42["hello",{}]')[0].reason, 'a text event named "hello"');
  assert.deepEqual(decoder.push('in', '3'), [], 'a pong is engine.io\'s own');
});

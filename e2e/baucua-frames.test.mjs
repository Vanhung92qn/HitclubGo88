// node --test e2e/baucua-frames.test.mjs — both sockets' frames as the clients and the server spell them, and a LogIn whose
// credentials never reach a message.
import test from 'node:test';
import assert from 'node:assert/strict';
import { decodeFrame } from './baucua-frames.mjs';

test('the server\'s extension frames: Lộc Thú\'s with its gid, the classic\'s without', () => {
  assert.deepEqual(decodeFrame('in', '[5,{"cmd":900,"eid":0,"b":10000,"m":9990000,"teb":0,"gid":16}]'),
    { kind: 'extension', direction: 'in', type: 5, cmd: 900, gid: 16, data: { cmd: 900, eid: 0, b: 10000, m: 9990000, teb: 0, gid: 16 } });
  const finish = decodeFrame('in', '[5,{"cmd":1104,"rt":{"d1":4,"d2":4,"d3":1,"d4":1},"ps":[],"ew":[]}]');
  assert.equal(finish.cmd, 1104);
  assert.equal(finish.gid, null);
  assert.deepEqual(finish.data.rt, { d1: 4, d2: 4, d3: 1, d4: 1 });
});

test('the server\'s other frames as they are: a join, a leave, a pong', () => {
  assert.deepEqual(decodeFrame('in', '[3,true,0,2100120000,""]'), { kind: 'frame', direction: 'in', type: 3, items: [true, 0, 2100120000, ''] });
  assert.deepEqual(decodeFrame('in', '[4,true,0,0,0,""]'), { kind: 'frame', direction: 'in', type: 4, items: [true, 0, 0, 0, ''] });
  assert.deepEqual(decodeFrame('in', '[6,3]').items, [3]);
});

test('the client\'s requests: a zone\'s (Lộc Thú, quick play) and a room\'s (the classic\'s bets)', () => {
  assert.deepEqual(decodeFrame('out', '[6,"ShakeDisk","BauCuaPlugin",{"cmd":900,"eid":4,"v":5000}]'),
    { kind: 'zone', direction: 'out', type: 6, zone: 'ShakeDisk', target: 'BauCuaPlugin', cmd: 900, data: { cmd: 900, eid: 4, v: 5000 } });
  assert.deepEqual(decodeFrame('out', '[5,"Simms",2100120000,{"cmd":1101,"eid":1,"v":10000}]'),
    { kind: 'room', direction: 'out', type: 5, zone: 'Simms', target: 2100120000, cmd: 1101, data: { cmd: 1101, eid: 1, v: 10000 } });
  assert.deepEqual(decodeFrame('out', '[4,"Simms",-1]'), { kind: 'frame', direction: 'out', type: 4, items: ['Simms', -1] });
});

test('🔴 a LogIn keeps its zone and nothing else: no username, password or signature in any message', () => {
  const login = decodeFrame('out', '[1,"Simms","e2e000000001","Pw0123456789",{"info":"{}","signature":"sg_abcdefghijkl","pid":4,"subi":true}]');
  assert.deepEqual(login, { kind: 'login', direction: 'out', type: 1, zone: 'Simms' });
  assert.doesNotMatch(JSON.stringify(login), /Pw0|e2e0|sg_/);
});

test('🔴 a client frame the harness cannot read keeps nothing of its text: the password of a broken LogIn reaches no error', () => {
  const password = 'Pw0123456789';
  for (const broken of [
    `[1,"Simms","e2e000000001","${password}",{"signature":"sg_abcdefghijkl"`,
    `{"login":["Simms","e2e000000001","${password}"]}`,
    `[]${password}`,
    Buffer.from(`[1,"Simms","e2e000000001","${password}"]`),
  ]) {
    const error = decodeFrame('out', broken);
    assert.equal(error.kind, 'error');
    assert.doesNotMatch(JSON.stringify(error), /Pw0|e2e0|sg_/, JSON.stringify(error));
    assert.equal(typeof error.length, 'number');
  }
  // The server's frames carry no credential: their errors keep a preview to read.
  assert.equal(decodeFrame('in', 'hello').text, 'hello');
});

test('what is no frame is an error, never dropped in silence', () => {
  assert.equal(decodeFrame('in', 'hello').kind, 'error');
  assert.equal(decodeFrame('in', '{"cmd":1}').kind, 'error');
  assert.equal(decodeFrame('in', '[]').kind, 'error');
  assert.equal(decodeFrame('in', Buffer.from('[5,{}]')).reason, 'a binary frame');
});

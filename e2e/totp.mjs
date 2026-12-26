import crypto from 'node:crypto';

// The code an authenticator shows now (RFC 6238) for an otpauth:// URI, by the URI's own parameters (SHA1, 6 digits, 30 s unless it says otherwise).
export function totp(uri, at = Date.now()) {
  const query = new URL(uri).searchParams;
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  let bits = '';
  for (const c of query.get('secret').replace(/=+$/, '').toUpperCase()) bits += alphabet.indexOf(c).toString(2).padStart(5, '0');
  const key = Buffer.from(bits.match(/.{8}/g).map((byte) => parseInt(byte, 2)));
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(at / 1000 / Number(query.get('period') ?? 30))));
  const mac = crypto.createHmac((query.get('algorithm') ?? 'SHA1').toLowerCase(), key).update(counter).digest();
  const digits = Number(query.get('digits') ?? 6);
  return String((mac.readUInt32BE(mac[mac.length - 1] & 15) & 0x7fffffff) % 10 ** digits).padStart(digits, '0');
}

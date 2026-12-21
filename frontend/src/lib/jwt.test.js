import test from 'node:test';
import assert from 'node:assert/strict';
import { claimsFromToken, decodeJwtPayload } from './jwt.js';

const b64 = (o) => Buffer.from(JSON.stringify(o)).toString('base64url');
const token = (payload) => `${b64({ alg: 'HS256', typ: 'JWT' })}.${b64(payload)}.chu-ky`;
const NS = 'http://schemas.xmlsoap.org/ws/2005/05/identity/claims/';
const MS = 'http://schemas.microsoft.com/ws/2008/06/identity/claims/';

test('đọc id/role/tên từ claim dạng URI dài mà backend ký', () => {
  const c = claimsFromToken(token({ [`${NS}nameidentifier`]: 'u-1', [`${MS}role`]: 'SELLER', [`${NS}emailaddress`]: 'a@b.c', [`${NS}name`]: 'Nguyễn Văn Á', exp: 2000000000 }));
  assert.deepEqual(c, { userId: 'u-1', role: 'SELLER', email: 'a@b.c', fullName: 'Nguyễn Văn Á', expiresAt: 2000000000000 });
});

test('đọc được cả claim dạng ngắn', () => {
  const c = claimsFromToken(token({ nameid: 'u-2', role: 'ADMIN' }));
  assert.equal(c.userId, 'u-2'); assert.equal(c.role, 'ADMIN');
});

test('token hỏng hoặc thiếu id/role thì trả null', () => {
  assert.equal(claimsFromToken('khong-phai-token'), null);
  assert.equal(claimsFromToken(token({ nameid: 'u-3' })), null);
  assert.equal(claimsFromToken(null), null);
  assert.equal(decodeJwtPayload('a.%%%.c'), null);
});

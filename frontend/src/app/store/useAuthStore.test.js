import test from 'node:test';
import assert from 'node:assert/strict';

const b64 = (o) => Buffer.from(JSON.stringify(o)).toString('base64url');
const token = (role) => `${b64({ alg: 'HS256' })}.${b64({ nameid: 'u-9', role })}.sig`;

function fakeStorage() {
  const writes = [];
  return { writes, setItem: (...a) => writes.push(a), getItem: () => null, removeItem() {} };
}

test('đăng nhập chỉ giữ token trong RAM, không ghi localStorage/sessionStorage', async () => {
  const local = fakeStorage(); const session = fakeStorage();
  globalThis.localStorage = local; globalThis.sessionStorage = session;
  const calls = [];
  globalThis.fetch = (...a) => { calls.push(a); return Promise.resolve({}); };
  const { useAuthStore } = await import('./useAuthStore.js');

  useAuthStore.getState().login(token('DEPOT_OWNER'), { email: 'o@x.vn', fullName: 'Chủ kho' });
  const s = useAuthStore.getState();
  assert.equal(s.isAuthenticated, true);
  assert.deepEqual(s.user, { userId: 'u-9', role: 'DEPOT_OWNER', email: 'o@x.vn', fullName: 'Chủ kho' });
  assert.equal(local.writes.length + session.writes.length, 0);

  // role/id do client tự truyền vào sẽ bị bỏ qua: chỉ tin claim trong token
  useAuthStore.getState().login(token('SELLER'), { role: 'ADMIN', userId: 'giả' });
  assert.equal(useAuthStore.getState().user.role, 'SELLER');
  assert.equal(useAuthStore.getState().user.userId, 'u-9');

  useAuthStore.getState().logout();
  assert.equal(useAuthStore.getState().token, null);
  assert.equal(useAuthStore.getState().isAuthenticated, false);
  assert.equal(calls.length, 1); assert.equal(calls[0][0], '/api/auth/logout'); assert.equal(calls[0][1].method, 'POST');
});

test('token không đọc được thì không coi là đã đăng nhập', async () => {
  const { useAuthStore } = await import('./useAuthStore.js');
  useAuthStore.getState().login('rac', {});
  assert.equal(useAuthStore.getState().isAuthenticated, false);
  assert.equal(useAuthStore.getState().initialized, true);
});

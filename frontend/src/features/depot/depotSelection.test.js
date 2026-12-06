import test from 'node:test';
import assert from 'node:assert/strict';
import {
  depotIdFromSearch, loadRememberedDepot, readDepotSelection, reconcileDepotSelection, rememberDepot, saveDepotSelection,
  withoutDepotParam,
} from './depotSelection.js';

const A = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';
const B = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb';
const C = 'cccccccc-cccc-cccc-cccc-cccccccccccc';
const depots = [{ id: A, name: 'Kho A' }, { id: B, name: 'Kho B' }];
const memory = () => { const values = new Map(); return { getItem: (k) => values.get(k), setItem: (k, v) => values.set(k, v) }; };
const fresh = (userId = 'owner', id = '') => ({ userId, id, appliedUrl: '' });
const resolve = (state, extra = {}) => reconcileDepotSelection(state, { userId: 'owner', urlDepotId: '', depots, remember: () => '', ...extra });

test('ghi nhớ kho riêng cho từng chủ kho', () => {
  const storage = memory();
  saveDepotSelection('owner-a', 'depot-a', storage); saveDepotSelection('owner-b', 'depot-b', storage);
  assert.equal(readDepotSelection('owner-a', storage), 'depot-a'); assert.equal(readDepotSelection('owner-b', storage), 'depot-b');
  assert.equal(readDepotSelection('owner-c', storage), '');
});
test('chưa đăng nhập không dùng lựa chọn chung giữa các tài khoản', () => {
  const storage = { getItem: () => { throw Error('Không được đọc'); }, setItem: () => { throw Error('Không được ghi'); } };
  assert.equal(readDepotSelection(undefined, storage), ''); assert.doesNotThrow(() => saveDepotSelection(undefined, 'x', storage));
  assert.doesNotThrow(() => rememberDepot(undefined, 'x', { tab: storage, local: storage }));
});
test('storage bị chặn không làm ứng dụng lỗi', () => {
  const storage = { getItem: () => { throw Error('Bị chặn'); }, setItem: () => { throw Error('Hết dung lượng'); } };
  assert.equal(readDepotSelection('a', storage), ''); assert.doesNotThrow(() => saveDepotSelection('a', 'b', storage));
  assert.equal(loadRememberedDepot('a', { tab: storage, local: storage }), '');
  assert.doesNotThrow(() => rememberDepot('a', 'b', { tab: storage, local: storage }));
});

test('kho của tab này thắng kho chọn gần nhất; tab mới dùng kho chọn gần nhất', () => {
  const tab = memory(); const local = memory();
  rememberDepot('owner', A, { tab, local });
  local.setItem('retrack:depot:owner', B); // tab khác vừa chọn kho B
  assert.equal(loadRememberedDepot('owner', { tab, local }), A, 'tải lại tab này không bị tab khác đổi hộ');
  assert.equal(loadRememberedDepot('owner', { tab: memory(), local }), B, 'tab mới theo lần chọn gần nhất');
});

test('depotIdFromSearch chỉ nhận GUID hợp lệ', () => {
  assert.equal(depotIdFromSearch(`?tab=requests&depotId=${B}&esign=return`), B);
  assert.equal(depotIdFromSearch(`?depotId=${B.toUpperCase()}`), B);
  for (const search of ['', undefined, '?tab=requests', '?depotId=', '?depotId=abc', `?depotId=${B}x`, '?depotId=<script>', '?depotId=../../x']) {
    assert.equal(depotIdFromSearch(search), '', String(search));
  }
});
test('withoutDepotParam giữ các tham số khác', () => {
  assert.equal(withoutDepotParam(`?tab=requests&depotId=${B}&esign=return`), '?tab=requests&esign=return');
  assert.equal(withoutDepotParam(`?depotId=${B}`), '');
  assert.equal(withoutDepotParam(''), '');
});

test('tải lại trang: giữ kho đã chọn dù không phải kho đầu danh sách', () => {
  const { depotId, state } = resolve(fresh('owner', B));
  assert.equal(depotId, B); assert.equal(state.id, B);
});
test('kho đã nhớ không còn trong danh sách thì rơi về kho đầu; danh sách chưa tải thì chưa chọn gì', () => {
  assert.equal(resolve(fresh('owner', C)).depotId, A);
  assert.equal(resolve(fresh('owner', ''), {}).depotId, A);
  assert.equal(resolve(fresh('owner', B), { depots: [] }).depotId, undefined);
});
test('kho đã ghim không đổi khi danh sách đổi thứ tự hoặc có kho mới đứng đầu', () => {
  const storage = memory();
  rememberDepot('owner', B, { tab: storage, local: storage });
  const reordered = [{ id: C, name: 'Kho 0' }, ...depots];
  const state = fresh('owner', loadRememberedDepot('owner', { tab: storage, local: storage }));
  assert.equal(resolve(state, { depots: reordered }).depotId, B);
});

test('?depotId= hợp lệ thắng kho đã nhớ và được ghi vào trạng thái', () => {
  const { depotId, state } = resolve(fresh('owner', A), { urlDepotId: B });
  assert.equal(depotId, B); assert.equal(state.id, B); assert.equal(state.appliedUrl, B);
});
test('quay về từ DocuSign trên trình duyệt chưa có gì lưu: dùng depotId trên URL, bỏ URL vẫn giữ kho đó', () => {
  const first = resolve(fresh('owner', ''), { urlDepotId: B });
  assert.equal(first.depotId, B);
  const afterStrip = resolve(first.state, { urlDepotId: '' }); // hook ký đã xóa các tham số khỏi URL
  assert.equal(afterStrip.depotId, B); assert.equal(afterStrip.state.id, B);
});
test('?depotId= không thuộc chủ kho hoặc chưa tải xong danh sách thì bỏ qua và chưa coi là đã áp dụng', () => {
  assert.equal(resolve(fresh('owner', A), { urlDepotId: C }).depotId, A);
  const loading = resolve(fresh('owner', A), { urlDepotId: B, depots: [] });
  assert.equal(loading.state.appliedUrl, '');
  assert.equal(resolve(loading.state, { urlDepotId: B }).depotId, B, 'danh sách tải xong thì áp dụng');
});
test('chủ kho tự đổi kho khi URL còn depotId thì không bị ép về kho trên URL', () => {
  const applied = resolve(fresh('owner', A), { urlDepotId: B }).state;
  const picked = { ...applied, id: A }; // chọn kho A trong ô chọn kho, URL chưa kịp bỏ depotId
  assert.equal(resolve(picked, { urlDepotId: B }).depotId, A);
});
test('URL bỏ depotId rồi lại có depotId mới thì áp dụng lại', () => {
  const first = resolve(fresh('owner', A), { urlDepotId: B }).state;
  const cleared = resolve({ ...first, id: A }, { urlDepotId: '' }).state;
  assert.equal(cleared.appliedUrl, '');
  assert.equal(resolve(cleared, { urlDepotId: B }).depotId, B);
});
test('đổi tài khoản thì đọc kho đã nhớ của tài khoản mới, không dùng kho của tài khoản cũ', () => {
  const state = fresh('owner-cu', A);
  const result = resolve(state, { userId: 'owner-moi', remember: () => B });
  assert.equal(result.depotId, B); assert.equal(result.state.userId, 'owner-moi');
});
test('trạng thái không đổi thì giữ nguyên tham chiếu để không render lại vô hạn', () => {
  const state = fresh('owner', B);
  assert.equal(resolve(state).state, state);
  const applied = resolve(fresh('owner', A), { urlDepotId: B }).state;
  assert.equal(resolve(applied, { urlDepotId: B }).state, applied);
});
test('tình huống báo lỗi: lưu STK, Admin duyệt, tải lại vẫn đúng kho đang làm việc', () => {
  const tab = memory(); const local = memory();
  // Chủ kho có hai kho, chọn kho B để làm việc (kho A là kho đầu danh sách).
  let session = resolve(fresh('owner', loadRememberedDepot('owner', { tab, local })));
  assert.equal(session.depotId, A);
  rememberDepot('owner', session.depotId, { tab, local }); // kho mặc định cũng được ghim
  session = resolve({ ...session.state, id: B });
  rememberDepot('owner', session.depotId, { tab, local });
  // Nhập STK, Admin duyệt rồi chủ kho tải lại trang: dựng lại trạng thái từ storage.
  const reloaded = resolve(fresh('owner', loadRememberedDepot('owner', { tab, local })));
  assert.equal(reloaded.depotId, B);
});

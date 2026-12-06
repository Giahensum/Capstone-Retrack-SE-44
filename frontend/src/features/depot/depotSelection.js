// Chọn kho đang làm việc của chủ kho (một chủ kho có thể có nhiều kho).
// Thứ tự ưu tiên: ?depotId= trên URL (khi thuộc danh sách kho server trả về) > kho của tab này > kho chọn gần nhất > kho đầu danh sách.
// Chỉ lưu lựa chọn giao diện; quyền kho vẫn do server kiểm tra trên từng API và danh sách kho lấy từ server.
const UUID = /^[\da-f]{8}(-[\da-f]{4}){3}-[\da-f]{12}$/i;
const keyOf = (userId) => 'retrack:depot:' + userId;

function browserStorage(kind) {
  try { return window[kind]; } catch { return undefined; }
}
function read(userId, storage) {
  if (!userId || !storage) return '';
  try { return storage.getItem(keyOf(userId)) ?? ''; } catch { return ''; }
}
function write(userId, depotId, storage) {
  if (!userId || !depotId || !storage) return;
  try { storage.setItem(keyOf(userId), depotId); }
  catch { /* Storage bị chặn vẫn cho phép chọn kho trong phiên hiện tại. */ }
}

/** Kho chọn gần nhất của tài khoản, dùng chung mọi tab (localStorage). */
export function readDepotSelection(userId, storage) {
  return read(userId, storage ?? browserStorage('localStorage'));
}
export function saveDepotSelection(userId, depotId, storage) {
  write(userId, depotId, storage ?? browserStorage('localStorage'));
}
/** Kho của riêng tab này (sessionStorage): tải lại trang hoặc quay về từ DocuSign trong cùng tab vẫn giữ đúng kho, không bị tab khác đổi hộ. */
export function readTabDepotSelection(userId, storage) {
  return read(userId, storage ?? browserStorage('sessionStorage'));
}
export function saveTabDepotSelection(userId, depotId, storage) {
  write(userId, depotId, storage ?? browserStorage('sessionStorage'));
}
/** Kho nhớ cho tài khoản khi mở trang: ưu tiên kho của tab này, rồi tới kho chọn gần nhất. */
export function loadRememberedDepot(userId, { tab, local } = {}) {
  return readTabDepotSelection(userId, tab) || readDepotSelection(userId, local);
}
export function rememberDepot(userId, depotId, { tab, local } = {}) {
  saveTabDepotSelection(userId, depotId, tab);
  saveDepotSelection(userId, depotId, local);
}

/** Lấy depotId từ query string; chỉ nhận đúng định dạng GUID, giá trị lạ coi như không có. */
export function depotIdFromSearch(search) {
  const value = new URLSearchParams(search ?? '').get('depotId')?.trim() ?? '';
  return UUID.test(value) ? value.toLowerCase() : '';
}
/** Bỏ tham số depotId khỏi query string, giữ nguyên các tham số khác. */
export function withoutDepotParam(search) {
  const params = new URLSearchParams(search ?? '');
  params.delete('depotId');
  const text = params.toString();
  return text ? '?' + text : '';
}

const same = (a, b) => a?.toLowerCase() === b?.toLowerCase();
const find = (depots, id) => (id ? depots.find((d) => same(d.id, id))?.id : undefined);

/**
 * Tính kho đang chọn từ trạng thái hiện tại; hàm thuần để dùng ngay khi render (không có lượt render nào hiện nhầm kho).
 * `state` = { userId, id, appliedUrl }: `appliedUrl` ghi nhớ depotId trên URL đã áp dụng để không ép lại sau khi chủ kho tự đổi kho.
 * Trả về `state` mới (cùng tham chiếu nếu không đổi) và `depotId` đang hiệu lực.
 */
export function reconcileDepotSelection(state, { userId, urlDepotId, depots, remember }) {
  let next = state.userId === userId ? state : { userId, id: remember?.() ?? '', appliedUrl: '' };
  if (!urlDepotId && next.appliedUrl) next = { ...next, appliedUrl: '' };
  else if (urlDepotId && !same(urlDepotId, next.appliedUrl)) {
    const owned = find(depots, urlDepotId); // chưa tải xong danh sách kho hoặc không thuộc chủ kho: bỏ qua, chưa coi là đã áp dụng
    if (owned) next = { ...next, id: owned, appliedUrl: urlDepotId };
  }
  return { state: next, depotId: find(depots, next.id) ?? depots[0]?.id };
}

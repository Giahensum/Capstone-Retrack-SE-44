import { createContext, useContext, useEffect, useState } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useAuthStore } from '@/app/store/useAuthStore';
import api from '@/lib/axios';
import { depotIdFromSearch, loadRememberedDepot, reconcileDepotSelection, rememberDepot, withoutDepotParam } from './depotSelection';

const DepotContext = createContext(null);
export const useDepot = () => useContext(DepotContext);
export { depotError } from './depotError';
import { depotError } from './depotError';

export function DepotProvider({ children }) {
  const userId = useAuthStore((s) => s.user?.userId);
  const client = useQueryClient();
  const { search } = useLocation();
  const [selection, setSelection] = useState(() => ({ userId, id: loadRememberedDepot(userId), appliedUrl: '' }));
  const query = useQuery({
    queryKey: ['depot', userId, 'owned'],
    queryFn: async () => (await api.get('/depot/owned')).data.data,
  });
  const capacity = useQuery({
    queryKey: ['depot', userId, 'capacity'], enabled: !!userId,
    queryFn: async ({ signal }) => (await api.get('/depot/owned/capacity', { signal })).data.data,
  });
  const depots = query.data ?? [];
  // Kho hiệu lực tính ngay trong lúc render: ?depotId= hợp lệ (vd. quay về từ DocuSign) > kho đã nhớ > kho đầu danh sách,
  // nên trang con luôn mở đúng kho ngay từ lần dựng đầu, không dựng nhầm kho rồi mới nhảy.
  const { state: resolved, depotId } = reconcileDepotSelection(selection, {
    userId, urlDepotId: depotIdFromSearch(search), depots, remember: () => loadRememberedDepot(userId),
  });
  if (resolved !== selection) setSelection(resolved);
  // Ghim cả kho mặc định để lần tải sau (tải lại trang, quay về từ DocuSign, Admin duyệt xong) không nhảy sang kho khác khi danh sách đổi.
  useEffect(() => { if (userId && depotId) rememberDepot(userId, depotId); }, [userId, depotId]);
  const setSelected = id => {
    const currentDepots = client.getQueryData(['depot', userId, 'owned']) ?? depots;
    if (!currentDepots.some(d => d.id === id)) return;
    setSelection((prev) => ({ userId, id, appliedUrl: prev.userId === userId ? prev.appliedUrl : '' }));
    rememberDepot(userId, id);
  };
  return <DepotContext.Provider value={{ depotId, depots, setSelected, userId, query, capacity }}>{children}</DepotContext.Provider>;
}

export function DepotSelector() {
  const { depots, depotId, setSelected, query } = useDepot();
  const location = useLocation();
  const navigate = useNavigate();
  // Chủ kho tự đổi kho thì bỏ ?depotId= còn sót trên URL, tránh tải lại trang bị ép về kho cũ.
  const choose = (id) => {
    setSelected(id);
    if (new URLSearchParams(window.location.search).has('depotId')) navigate({ pathname: location.pathname, search: withoutDepotParam(window.location.search), hash: location.hash }, { replace: true });
  };
  if (query.isPending) return <span role="status">Đang tải kho…</span>;
  if (query.isError) return <button onClick={() => query.refetch()} role="alert">{depotError(query.error)} Thử lại</button>;
  if (!depots.length) return <span role="status">Tài khoản chưa có kho.</span>;
  return <select aria-label="Kho đang quản lý" className="min-w-0 max-w-36 sm:max-w-64 rounded-full border border-d-border-subtle bg-white px-3 py-2"
    value={depotId} onChange={(e) => choose(e.target.value)}>
    {depots.map((d) => <option value={d.id} key={d.id}>{d.name}</option>)}
  </select>;
}

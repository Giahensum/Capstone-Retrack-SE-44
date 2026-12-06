import { useEffect, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import api from '@/lib/axios';
import { useDepot, depotError } from '../DepotContext';
import { amount, money } from '../depotApi';

// Xem trước dùng cùng công thức backend với thao tác ghi; không lấy đơn giá hiển thị nhân ngược.
export default function MoneyPreview({ path, input, valid, valueKey, emptyText = 'Chưa đủ dữ liệu', format = money }) {
  const { depotId, userId } = useDepot();
  const body = JSON.stringify(input);
  const [debounced, setDebounced] = useState(null);
  useEffect(() => { const timer = setTimeout(() => setDebounced(body), 350); return () => clearTimeout(timer); }, [body]);
  const query = useQuery({ queryKey: ['depot', userId, depotId, path, debounced],
    enabled: !!depotId && valid && debounced === body,
    queryFn: async ({ signal }) => (await api.post(`/depot/stock/${path}`, JSON.parse(debounced), { params: { depotId }, signal })).data.data,
    retry: false });
  if (!valid) return <span>{emptyText}</span>;
  if (debounced !== body || query.isPending || query.isFetching) return <span role="status">Đang tính…</span>;
  if (query.isError) return <span role="alert" className="text-d-error">{depotError(query.error)}</span>;
  const value = amount(query.data, valueKey);
  return <span aria-live="polite">{value == null ? emptyText : format(value)}</span>;
}

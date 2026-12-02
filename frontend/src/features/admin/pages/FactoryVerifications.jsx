import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ShieldCheck } from 'lucide-react';
import AdminLayout from '@/components/layout/AdminLayout';
import { PageHeader } from '../components/AdminUI';
import { adminApi } from '../api';
import { downloadFactoryAttachment } from '@/features/factory/workspace/data/factoryApi';

const labels = { SUBMITTED: 'Chờ duyệt', APPROVED: 'Đã duyệt', REJECTED: 'Cần bổ sung' };

export default function FactoryVerifications() {
  const [page, setPage] = useState(1);
  const [status, setStatus] = useState('SUBMITTED');
  const [decision, setDecision] = useState(null);
  const [reason, setReason] = useState('');
  const client = useQueryClient();
  const query = useQuery({ queryKey: ['admin', 'factory-verifications', page, status], queryFn: () => adminApi.getFactoryVerifications({ page, pageSize: 20, status: status || undefined }) });
  const review = useMutation({ mutationFn: ({ id, value, note }) => adminApi.reviewFactoryVerification(id, { decision: value, reason: note }), onSuccess: () => { setDecision(null); setReason(''); client.invalidateQueries({ queryKey: ['admin', 'factory-verifications'] }); } });
  const openFile = async (url, name) => { try { await downloadFactoryAttachment(url, name); } catch { window.alert('Không mở được tệp hồ sơ.'); } };
  return <AdminLayout crumb="Hồ sơ nhà máy"><div className="flex flex-col gap-5 p-4 md:p-6">
    <PageHeader icon={ShieldCheck} title="Xác minh nhà máy" description="Đối chiếu hồ sơ pháp lý trước khi mở quyền nhận lô và đăng nhu cầu thu mua." />
    <label className="flex items-center gap-3">Trạng thái <select className="rounded-xl border p-2" value={status} onChange={e => { setStatus(e.target.value); setPage(1); }}><option value="SUBMITTED">Chờ duyệt</option><option value="APPROVED">Đã duyệt</option><option value="REJECTED">Cần bổ sung</option><option value="">Tất cả</option></select></label>
    {query.isPending && <p role="status">Đang tải hồ sơ…</p>}
    {query.error && <p role="alert">Không tải được hồ sơ. <button onClick={() => query.refetch()}>Thử lại</button></p>}
    {query.data && <div className="space-y-4">{query.data.items.map(item => <article key={item.id} className="rounded-2xl border bg-white p-5 shadow-sm">
      <div className="flex flex-wrap items-start justify-between gap-3"><div><h2 className="font-bold">{item.companyName}</h2><p>{item.address}</p><p>Mã số thuế: {item.taxCode || 'Chưa cung cấp'} · Điện thoại: {item.contactPhone || 'Chưa cung cấp'}</p><p>Trạng thái: {labels[item.status] || item.status}</p>{item.reviewReason && <p>Lý do: {item.reviewReason}</p>}</div><div className="flex flex-wrap gap-2">{item.businessLicenseUrl && <button className="rounded-xl border px-4 py-2" onClick={() => openFile(item.businessLicenseUrl, 'giay-phep-kinh-doanh')}>Xem giấy phép kinh doanh</button>}{item.environmentalLicenseUrl && <button className="rounded-xl border px-4 py-2" onClick={() => openFile(item.environmentalLicenseUrl, 'giay-phep-moi-truong')}>Xem giấy phép môi trường</button>}</div></div>
      {item.status === 'SUBMITTED' && <div className="mt-4 flex gap-2"><button className="rounded-xl bg-emerald-700 px-4 py-2 text-white" onClick={() => { setDecision({ id: item.id, value: 'APPROVED', name: item.companyName }); setReason(''); }}>Duyệt hồ sơ</button><button className="rounded-xl border border-red-300 px-4 py-2 text-red-700" onClick={() => { setDecision({ id: item.id, value: 'REJECTED', name: item.companyName }); setReason(''); }}>Yêu cầu bổ sung</button></div>}
    </article>)}{!query.data.items.length && <p>Không có hồ sơ trong trạng thái này.</p>}<div className="flex gap-3"><button disabled={page === 1} onClick={() => setPage(page - 1)}>Trước</button><span>Trang {page}</span><button disabled={page * 20 >= query.data.totalCount} onClick={() => setPage(page + 1)}>Sau</button></div></div>}
    {decision && <div role="dialog" aria-modal="true" aria-label="Duyệt hồ sơ nhà máy" className="rounded-2xl border bg-white p-5"><h2 className="font-bold">{decision.value === 'APPROVED' ? 'Duyệt' : 'Từ chối'} hồ sơ {decision.name}</h2>{decision.value === 'REJECTED' && <label className="mt-3 block">Lý do cần bổ sung<textarea className="mt-2 block w-full rounded-xl border p-3" minLength={10} maxLength={1000} value={reason} onChange={e => setReason(e.target.value)} /></label>}{review.error && <p role="alert">{review.error.response?.data?.message || 'Không lưu được kết quả.'}</p>}<div className="mt-4 flex gap-2"><button disabled={review.isPending} onClick={() => setDecision(null)}>Hủy</button><button className="rounded-xl bg-emerald-700 px-4 py-2 text-white disabled:opacity-50" disabled={review.isPending || decision.value === 'REJECTED' && reason.trim().length < 10} onClick={() => review.mutate({ id: decision.id, value: decision.value, note: reason.trim() })}>{review.isPending ? 'Đang lưu…' : 'Xác nhận'}</button></div></div>}
  </div></AdminLayout>;
}

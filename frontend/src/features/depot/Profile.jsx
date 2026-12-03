import { useState } from 'react';
import { dispatchPoint } from './dispatch/dispatchPresentation';
import { MaterialIcon } from './components/DepotIcon';
import { useDepotQuery } from './depotApi';
import { QueryState, buttonClass } from './components/DepotUI';
import EditProfileModal from './components/EditProfileModal';
import VerificationPanel from './components/VerificationPanel';
import DepotReviewsPanel from './components/DepotReviewsPanel';
export default function Profile() {
  const query=useDepotQuery('profile'); const [edit,setEdit]=useState(false); const p=query.data;
  const reviews = useDepotQuery('profile/reviews', { source: 'ALL', page: 1, pageSize: 10 }, !!p);
  const summary = reviews.data?.summary;
  return <div className="min-h-full bg-d-surface"><div className="hidden md:block h-60 d-pattern-overlay"/><div className="max-w-7xl mx-auto px-4 md:px-6 pt-4 md:pt-0 md:-mt-24 relative pb-12"><QueryState query={query}>
    {p && <><section className="d-profile-glass rounded-2xl p-6 md:p-8 mb-8 flex flex-wrap items-center justify-between gap-6"><div className="flex items-center gap-4 min-w-0 w-full md:w-auto"><span className="inline-flex shrink-0 bg-white p-4 rounded-2xl"><MaterialIcon name="warehouse" className="text-3xl text-d-primary"/></span><div className="min-w-0 [overflow-wrap:anywhere]"><h1 className="text-2xl sm:text-3xl font-bold">{p.name}</h1><p className="text-d-on-surface-variant mt-2">{p.address}</p><p className="mt-2 text-sm">{summary ? summary.totalCount > 0 ? `★ ${summary.averageRating} / 5 · ${summary.totalCount} lượt đánh giá` : 'Chưa có đánh giá' : reviews.isError ? 'Chưa tải được điểm đánh giá' : 'Đang tải đánh giá…'}</p></div></div><button className={buttonClass} onClick={()=>setEdit(true)}>Chỉnh sửa hồ sơ</button></section>
    <section className="rounded-2xl border border-d-border-subtle bg-white p-5 md:p-8"><h2 className="text-xl font-bold mb-6">Thông tin kho vựa</h2><dl className="grid grid-cols-1 md:grid-cols-2 gap-6 min-w-0">{[['Mã số thuế',p.taxCode],['Điện thoại',p.contactPhone],['Email chủ kho',p.email],['Vị trí kho',dispatchPoint(p.latitude, p.longitude) ? <a className="font-semibold text-d-primary underline underline-offset-4" href={`https://www.openstreetmap.org/?mlat=${p.latitude}&mlon=${p.longitude}#map=17/${p.latitude}/${p.longitude}`} target="_blank" rel="noopener noreferrer">Xem vị trí trên bản đồ</a> : null]].map(([label,value])=><div className="min-w-0" key={label}><dt className="text-d-on-surface-variant">{label}</dt><dd className="mt-2 font-medium [overflow-wrap:anywhere]">{value || 'Chưa cập nhật'}</dd></div>)}</dl><p className="mt-8 whitespace-pre-wrap [overflow-wrap:anywhere]">{p.description}</p></section>
    <VerificationPanel status={p.verificationStatus} />
    <DepotReviewsPanel />
    {edit && <EditProfileModal profile={p} onClose={()=>setEdit(false)}/>}</>}
  </QueryState></div></div>;
}

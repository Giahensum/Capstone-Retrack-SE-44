import { demandDeadlineLabel } from '@/lib/demandDeadline';
import { useState } from 'react';
import ProvinceSelect from '@/components/ui/ProvinceSelect';
import { useDepotQuery, number, unitMoney } from '../depotApi';
import { materialLabel } from '../materialLabels';
import { QueryState, Pager, inputClass, buttonClass } from './DepotUI';
import { MaterialIcon } from './DepotIcon';

export default function FactoryDemandList({ profile, onCreate }) {
  const [page, setPage] = useState(1), [search, setSearch] = useState('');
  const [province, setProvince] = useState(''), [radius, setRadius] = useState(''), [sort, setSort] = useState('nearest');
  const hasCoordinates = profile?.latitude != null && profile?.longitude != null &&
    Number.isFinite(Number(profile.latitude)) && Number.isFinite(Number(profile.longitude)) &&
    Math.abs(Number(profile.latitude)) <= 90 && Math.abs(Number(profile.longitude)) <= 180;
  const invalidRadius = radius !== '' && (!Number.isFinite(Number(radius)) || Number(radius) < 1 || Number(radius) > 2000);
  const query = useDepotQuery('partners/demands', { page, search, provinceCode: province === '' ? undefined : Number(province),
    maxDistanceKm: hasCoordinates && radius !== '' && !invalidRadius ? Number(radius) : undefined,
    nearestFirst: hasCoordinates && sort === 'nearest' }, !invalidRadius);
  const change = (set, value) => { set(value); setPage(1); };
  return <section className="space-y-4" aria-label="Nhu cầu thu mua của nhà máy">
    <div className="grid gap-3 rounded-2xl border border-d-border-subtle bg-white p-4 sm:grid-cols-2 lg:grid-cols-4">
      <label className="block">Tìm vật liệu / nhà máy<input aria-label="Tìm nhu cầu theo loại phế liệu" type="search" maxLength={255} className={inputClass} placeholder="Sắt, PET, tên nhà máy…" value={search} onChange={e => change(setSearch, e.target.value)} /></label>
      <ProvinceSelect label="Tỉnh/thành của nhà máy" className={inputClass} value={province} onChange={value => change(setProvince, value)} />
      <label>Bán kính từ kho (km)<input aria-label="Bán kính nhu cầu từ kho" type="number" min="1" max="2000" disabled={!hasCoordinates} className={inputClass} placeholder="Không giới hạn" value={radius} onChange={e => change(setRadius, e.target.value)} /></label>
      <label>Sắp xếp nhu cầu<select aria-label="Sắp xếp nhu cầu" className={inputClass} value={hasCoordinates ? sort : 'deadline'} onChange={e => change(setSort, e.target.value)}><option value="nearest" disabled={!hasCoordinates}>Gần kho trước</option><option value="deadline">Hạn chót gần nhất</option></select></label>
    </div>
    <p className="text-sm text-d-on-surface-variant">{hasCoordinates ? 'Khoảng cách đường chim bay, chỉ để tham khảo; không giới hạn giao dịch khác tỉnh.' : 'Kho chưa có tọa độ: xếp theo hạn chót. Cập nhật hồ sơ kho để lọc bán kính.'}</p>
    {invalidRadius ? <p role="alert" className="text-d-error">Bán kính phải từ 1 đến 2.000 km.</p> : <QueryState query={query}>
      <div className="grid gap-4 md:grid-cols-2">{query.data?.items.map(d => <article key={d.id} className="flex flex-col gap-4 rounded-2xl border border-d-border-subtle bg-white p-5 shadow-sm">
        <div><h3 className="text-lg font-semibold text-d-on-surface">{d.factoryName}</h3><p className="mt-1 text-sm text-d-on-surface-variant break-words">{d.factoryAddress || 'Chưa cập nhật địa chỉ'}</p>
          <div className="mt-2 flex flex-wrap gap-2 text-xs"><span className="rounded-full bg-d-surface-container px-3 py-1">{d.provinceName || 'Chưa cập nhật tỉnh/thành'}</span><span className="rounded-full bg-d-surface-accent px-3 py-1">{d.distanceKm == null ? 'Chưa có khoảng cách' : `Khoảng ${number(Math.round(d.distanceKm * 10) / 10)} km`}</span></div></div>
        <p className="font-semibold text-d-primary">Thu mua {number(d.requiredWeightKg)} kg {materialLabel(d.materialType)}</p>
        <dl className="space-y-2 rounded-xl bg-d-surface-container-low p-3 text-sm"><div className="flex flex-wrap justify-between gap-2"><dt>Đơn giá đề xuất</dt><dd className="font-semibold">{d.minPricePerKg != null ? unitMoney(d.minPricePerKg) : 'Thỏa thuận'} — {d.maxPricePerKg != null ? unitMoney(d.maxPricePerKg) : 'Thỏa thuận'} / kg</dd></div><div className="flex justify-between gap-2"><dt>Hạn chót</dt><dd>{demandDeadlineLabel(d.deadline)}</dd></div></dl>
        {d.isBlocked && <p role="status" className="text-sm text-d-error">Quan hệ đang bị chặn; chưa thể tạo lô.</p>}
        <button type="button" disabled={d.isBlocked} className={`${buttonClass} mt-auto w-full`} onClick={() => onCreate(d)}>Tạo lô bán ngay<MaterialIcon name="arrow_forward" /></button>
      </article>)}</div>
      {query.data?.totalCount === 0 && <p role="status" className="rounded-2xl border border-d-border-subtle bg-white p-6 text-center">Không có nhu cầu phù hợp. Thử tăng bán kính hoặc chọn Toàn quốc.</p>}
      <Pager page={page} setPage={setPage} total={query.data?.totalCount} />
    </QueryState>}
  </section>;
}

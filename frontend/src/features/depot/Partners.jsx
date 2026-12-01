import { Form, Input, Select, Textarea } from '@/components/forms/ValidatedForm';
import { useEffect, useRef, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { useQueryClient } from '@tanstack/react-query';
import { useDepotQuery, useDepotMutation, number, money, date } from './depotApi';
import { useDepot } from './DepotContext';
import { QueryState, Pager, Dialog, MutationError, inputClass } from './components/DepotUI';
import { MaterialIcon } from './components/DepotIcon';
import { materialLabel } from './materialLabels';
import CreateBatchModal from './components/CreateBatchModal';
import ContractDocument from '../../components/ui/ContractDocument';
import { PartnershipEsignPanel, isPartnershipEsignActive, usePartnershipEsign, usePartnershipEsignReturn } from '../esign/PartnershipEsign';
import { PageHeader, StatCard, buttonClass as kitButton } from '@/components/ui/kit';

const labels = { APPROVED: 'Đang hợp tác', PENDING: 'Chưa hợp tác', DECLINED: 'Không hợp tác', BLOCKED: 'Đã chặn' };
const contractLabels = { PENDING_DEPOT: 'Chờ chủ vựa ký', ACTIVE: 'Đang hiệu lực', REJECTED: 'Đã từ chối', TERMINATED: 'Đã chấm dứt' };
const contractExpired = (p) => p?.contractStatus === 'ACTIVE' && p.contractExpiresAt && new Date(p.contractExpiresAt) <= new Date();

export default function Partners() {
  const { depotId, setSelected } = useDepot();
  const client = useQueryClient();
  const [searchParams] = useSearchParams();
  // DocuSign đưa chủ vựa quay lại với ?tab=requests&esign=return: mở thẳng tab hợp đồng để thấy kết quả ký.
  const [activeTab, setActiveTab] = useState(() => (searchParams.get('tab') === 'requests' || searchParams.get('esign') === 'return' ? 'requests' : 'list'));
  const [page, setPage] = useState(1);
  const [search, setSearch] = useState('');
  const [status, setStatus] = useState('');
  const [contractStatus, setContractStatus] = useState('');
  const [maxDistanceKm, setMaxDistanceKm] = useState('');
  const [nearestFirst, setNearestFirst] = useState(false);
  const [createFor, setCreateFor] = useState(null);
  const [decision, setDecision] = useState(null);
  const [contractDecision, setContractDecision] = useState(null);
  const [termination, setTermination] = useState(null);
  const searchRef = useRef(null);
  useEffect(() => { setMaxDistanceKm(''); setNearestFirst(false); setPage(1); }, [depotId]);

  const profile = useDepotQuery('profile');
  const hasCoordinates = profile.data?.latitude != null && profile.data?.longitude != null;
  const radius = Number(maxDistanceKm);
  const validRadius = maxDistanceKm !== '' && Number.isFinite(radius) && radius >= 1 && radius <= 2000;
  const query = useDepotQuery('partners', { page, search, status,
    maxDistanceKm: hasCoordinates && validRadius ? radius : undefined,
    nearestFirst: hasCoordinates && nearestFirst }, activeTab === 'list');
  const demands = useDepotQuery('partners/demands', { page, search }, activeTab === 'demand');
  const requests = useDepotQuery('partnerships', { page, search: activeTab === 'requests' ? search : '', status: activeTab === 'requests' ? contractStatus : '' }, activeTab === 'requests');
  const pending = useDepotQuery('partnerships', { pageSize: 1, status: 'PENDING_DEPOT' });
  const [returnedId, setReturnedId] = useState(null);
  usePartnershipEsignReturn((_, id) => { setActiveTab('requests'); setReturnedId(id); requests.refetch(); }, { onDepot: setSelected });
  // Sau khi quay lại từ DocuSign, mở lại hộp thoại hợp đồng vừa ký nếu nó có trong trang danh sách hiện tại.
  useEffect(() => {
    if (!returnedId) return;
    const item = requests.data?.items?.find((x) => x.id === returnedId);
    if (item) { setContractDecision(item); setReturnedId(null); }
  }, [returnedId, requests.data]);
  const esign = usePartnershipEsign(contractDecision?.id, depotId, { enabled: !!contractDecision?.contractTerms });
  // Đã bật DocuSign: đề nghị chỉ có hiệu lực khi hai bên ký trên DocuSign, nút "Ký chấp thuận" cũ bị máy chủ chặn nên ẩn đi.
  const acceptAllowed = esign.isSuccess ? !isPartnershipEsignActive(esign.data) : esign.isError;
  const refreshDecision = async () => {
    const result = await requests.refetch();
    const fresh = result.data?.items?.find((x) => x.id === contractDecision?.id);
    if (fresh) setContractDecision((current) => (current ? { ...fresh, confirmed: current.confirmed } : current));
  };
  const pendingCount = pending.data?.totalCount ?? 0;
  const update = useDepotMutation('put', (id) => `partnerships/${id}/status`, () => setDecision(null));
  const decideContract = useDepotMutation('post', (id) => `partnerships/${id}/contract/decision`, () => {
    setContractDecision(null);
    client.invalidateQueries({ queryKey: ['partnership-esign'] });
  });
  const requestTermination = useDepotMutation('post', (id) => `partnerships/${id}/contract/termination`, () => { setTermination(null); setContractDecision(null); });
  const decideTermination = useDepotMutation('post', (id) => `partnerships/${id}/contract/termination/decision`, () => { setTermination(null); setContractDecision(null); });

  return (
    <div className="flex flex-col p-4 md:p-6 w-full max-w-7xl mx-auto min-h-full gap-6 bg-d-surface">
      <CreateBatchModal isOpen={!!createFor} onClose={() => setCreateFor(null)} initialMaterial={createFor?.materialType} initialFactoryId={createFor?.factoryId} initialDemand={createFor?.id ? createFor : null} />
      {decision && <Dialog title={decision.status === 'BLOCKED' ? 'Chặn giao dịch với nhà máy' : 'Bỏ chặn phía kho'} onClose={() => setDecision(null)} busy={update.isPending}>
        <p className="mb-4">{decision.status === 'BLOCKED' ? 'Chặn' : 'Bỏ chặn phía kho đối với'} <strong>{decision.factoryName}</strong>? {decision.status === 'UNBLOCKED' && 'Nếu nhà máy cũng đang chặn, quan hệ vẫn bị chặn.'}</p>
        <MutationError mutation={update} />
        <div className="flex justify-end gap-3"><button onClick={() => setDecision(null)} disabled={update.isPending}>Đóng</button>
          <button className="inline-flex items-center justify-center gap-2 rounded-full font-semibold transition active:scale-[.98] disabled:pointer-events-none disabled:opacity-50 outline-none focus-visible:ring-2 focus-visible:ring-d-primary/30 focus-visible:ring-offset-1 min-h-11 px-5 py-2 text-sm bg-d-primary text-white hover:bg-[#385500]" disabled={update.isPending} onClick={() => update.mutate({ id: decision.factoryId, body: { status: decision.status } })}>{update.isPending ? 'Đang lưu…' : 'Xác nhận'}</button></div>
      </Dialog>}
      {contractDecision && <Dialog title={`Hợp đồng ${contractDecision.contractCode || ''}`} onClose={() => setContractDecision(null)} busy={decideContract.isPending}>
        <ContractDocument contract={contractDecision} factoryName={contractDecision.factoryName} depotName={profile.data?.name || profile.data?.depotName} />
        {esign.isPending && esign.fetchStatus !== 'idle' && <p role="status" className="mt-4 text-sm text-d-on-surface-variant">Đang tải trạng thái ký điện tử…</p>}
        {esign.isError && <p role="alert" className="mt-4 text-sm text-red-700">Không tải được trạng thái ký điện tử. Đóng hộp thoại rồi mở lại để thử lại.</p>}
        <PartnershipEsignPanel partnershipId={contractDecision.id} depotId={depotId} status={esign.data} onChanged={refreshDecision} />
        {contractDecision.contractStatus === 'PENDING_DEPOT' && !acceptAllowed && <MutationError mutation={decideContract} />}
        {contractDecision.contractStatus === 'PENDING_DEPOT' && acceptAllowed && <><label className="mt-4 flex items-start gap-2 text-sm"><Input type="checkbox" checked={contractDecision.confirmed || false} onChange={(e) => setContractDecision({ ...contractDecision, confirmed: e.target.checked })} />Tôi đã đọc, đồng ý nội dung và xác nhận ký điện tử với tư cách chủ vựa.</label><MutationError mutation={decideContract} /></>}
        <div className="mt-5 flex flex-wrap justify-end gap-3"><button className="border border-d-primary text-d-primary px-4 py-2 rounded-full" type="button" onClick={() => window.print()}>In / Lưu PDF</button><button onClick={() => setContractDecision(null)} disabled={decideContract.isPending}>Đóng</button>
          {contractDecision.contractStatus === 'PENDING_DEPOT' && <><button className="inline-flex items-center justify-center gap-2 rounded-full font-semibold transition active:scale-[.98] disabled:pointer-events-none disabled:opacity-50 outline-none focus-visible:ring-2 focus-visible:ring-d-primary/30 focus-visible:ring-offset-1 min-h-11 px-5 py-2 text-sm border border-d-error/40 bg-white text-d-error hover:bg-d-error-container/50" disabled={decideContract.isPending} onClick={() => decideContract.mutate({ id: contractDecision.factoryId, body: { decision: 'REJECT', confirmElectronicSignature: false } })}>Từ chối</button>
          {acceptAllowed && <button className="inline-flex items-center justify-center gap-2 rounded-full font-semibold transition active:scale-[.98] disabled:pointer-events-none disabled:opacity-50 outline-none focus-visible:ring-2 focus-visible:ring-d-primary/30 focus-visible:ring-offset-1 min-h-11 px-5 py-2 text-sm bg-d-primary text-white hover:bg-[#385500]" disabled={decideContract.isPending || !contractDecision.confirmed} onClick={() => decideContract.mutate({ id: contractDecision.factoryId, body: { decision: 'ACCEPT', confirmElectronicSignature: true } })}>{decideContract.isPending ? 'Đang lưu…' : 'Ký chấp thuận'}</button>}</>}
          {contractDecision.contractStatus === 'ACTIVE' && !contractExpired(contractDecision) && !['PENDING_DEPOT', 'PENDING_FACTORY'].includes(contractDecision.terminationStatus) && <button className="inline-flex items-center justify-center gap-2 rounded-full font-semibold transition active:scale-[.98] disabled:pointer-events-none disabled:opacity-50 outline-none focus-visible:ring-2 focus-visible:ring-d-primary/30 focus-visible:ring-offset-1 min-h-11 px-5 py-2 text-sm border border-d-error/40 bg-white text-d-error hover:bg-d-error-container/50" onClick={() => setTermination({ ...contractDecision, mode: 'request', reason: '' })}>Đề nghị chấm dứt</button>}
          {contractDecision.terminationStatus === 'PENDING_DEPOT' && <button className="inline-flex items-center justify-center gap-2 rounded-full font-semibold transition active:scale-[.98] disabled:pointer-events-none disabled:opacity-50 outline-none focus-visible:ring-2 focus-visible:ring-d-primary/30 focus-visible:ring-offset-1 min-h-11 px-5 py-2 text-sm bg-d-error text-white hover:bg-[#93000a]" onClick={() => setTermination({ ...contractDecision, mode: 'decision' })}>Xử lý đề nghị chấm dứt</button>}</div>
      </Dialog>}
      {termination && <Dialog title={termination.mode === 'request' ? 'Đề nghị chấm dứt hợp đồng' : 'Xử lý đề nghị chấm dứt'} onClose={() => setTermination(null)} busy={requestTermination.isPending || decideTermination.isPending}>
        {termination.mode === 'request' ? <Form onSubmit={(e) => { e.preventDefault(); requestTermination.mutate({ id: termination.factoryId, body: { reason: termination.reason } }); }}><p className="mb-3 text-sm text-d-on-surface-variant">Chỉ có thể chấm dứt khi các lô đang xử lý đã hoàn tất.</p><label className="block text-sm">Lý do<Textarea className={`${inputClass} mt-1`} required minLength={10} maxLength={2000} value={termination.reason} onChange={(e) => setTermination({ ...termination, reason: e.target.value })} /></label><MutationError mutation={requestTermination} /><div className="mt-5 flex justify-end gap-3"><button type="button" onClick={() => setTermination(null)}>Đóng</button><button className="inline-flex items-center justify-center gap-2 rounded-full font-semibold transition active:scale-[.98] disabled:pointer-events-none disabled:opacity-50 outline-none focus-visible:ring-2 focus-visible:ring-d-primary/30 focus-visible:ring-offset-1 min-h-11 px-5 py-2 text-sm bg-d-error text-white hover:bg-[#93000a]" type="submit">Gửi đề nghị</button></div></Form> : <div><p className="rounded-xl bg-d-surface-container-low p-3">Nhà máy đề nghị chấm dứt: <strong>{termination.terminationReason}</strong></p><MutationError mutation={decideTermination} /><div className="mt-5 flex justify-end gap-3"><button onClick={() => decideTermination.mutate({ id: termination.factoryId, body: { decision: 'REJECT' } })}>Từ chối</button><button className="inline-flex items-center justify-center gap-2 rounded-full font-semibold transition active:scale-[.98] disabled:pointer-events-none disabled:opacity-50 outline-none focus-visible:ring-2 focus-visible:ring-d-primary/30 focus-visible:ring-offset-1 min-h-11 px-5 py-2 text-sm bg-d-error text-white hover:bg-[#93000a]" onClick={() => decideTermination.mutate({ id: termination.factoryId, body: { decision: 'ACCEPT' } })}>Chấp thuận chấm dứt</button></div></div>}
      </Dialog>}

      <PageHeader title="Đối tác nhà máy" description="Tìm nhà máy tái chế và theo dõi quan hệ hợp tác.">
        <button type="button" onClick={() => { setActiveTab('list'); setPage(1); setSearch(''); requestAnimationFrame(() => searchRef.current?.focus()); }} className={kitButton({ variant: 'secondary' })}><MaterialIcon name="search" className="text-[18px]" />Tìm đối tác mới</button>
      </PageHeader>

      {/* Tabs */}
      <div className="flex border-b border-d-border-subtle overflow-x-auto no-scrollbar space-x-6 shrink-0">
        <button
          onClick={() => { setActiveTab('list'); setPage(1); setSearch(''); }}
          className={`pb-3 px-1 font-d-body-md text-d-body-md font-bold whitespace-nowrap transition-colors ${
            activeTab === 'list' ? 'text-d-primary border-b-2 border-d-primary' : 'text-d-on-surface-variant hover:text-d-primary'
          }`}
        >
          Danh sách nhà máy
        </button>
        <button
          onClick={() => { setActiveTab('demand'); setPage(1); setSearch(''); }}
          className={`pb-3 px-1 font-d-body-md text-d-body-md font-bold whitespace-nowrap transition-colors ${
            activeTab === 'demand' ? 'text-d-primary border-b-2 border-d-primary' : 'text-d-on-surface-variant hover:text-d-primary'
          }`}
        >
          Nhu cầu thu mua
        </button>
        <button onClick={() => { setActiveTab('requests'); setPage(1); setSearch(''); }} className={`pb-3 px-1 font-d-body-md text-d-body-md font-bold whitespace-nowrap transition-colors ${activeTab === 'requests' ? 'text-d-primary border-b-2 border-d-primary' : 'text-d-on-surface-variant hover:text-d-primary'}`}>Hợp đồng & yêu cầu{pendingCount ? ` (${pendingCount})` : ''}</button>
      </div>

      {pendingCount > 0 && activeTab !== 'requests' && (
        <button
          type="button"
          onClick={() => { setActiveTab('requests'); setPage(1); setSearch(''); setContractStatus('PENDING_DEPOT'); }}
          className="flex w-full items-center justify-between gap-4 rounded-2xl border border-d-primary bg-d-surface-accent px-5 py-4 text-left text-d-on-surface shadow-sm transition hover:shadow-md"
        >
          <span className="flex items-center gap-3">
            <MaterialIcon name="contract" className="text-2xl text-d-primary" />
            <span><strong className="block text-d-primary">Có {pendingCount} hợp đồng đang chờ bạn ký</strong><span className="text-sm text-d-on-surface-variant">Mở danh sách để xem nội dung và xác nhận hợp đồng điện tử.</span></span>
          </span>
          <span className="shrink-0 font-bold text-d-primary">Xem hợp đồng →</span>
        </button>
      )}

      {/* Scrollable Content */}
      <div className="flex flex-col gap-6">
        {activeTab === 'list' ? (
          <>
            <div className="grid grid-cols-1 gap-4 md:grid-cols-3">
              <StatCard label="Nhà máy trong danh sách" value={query.data?.totalCount ?? 0} icon={<MaterialIcon name="domain" className="text-xl" />} />
              <StatCard label="Đang hợp tác" value={query.data?.items.filter((f) => f.partnershipStatus === 'APPROVED' && f.canDirectDelivery).length ?? 0} hint="Trong trang này" icon={<MaterialIcon name="handshake" className="text-xl" />} />
              <StatCard label="Chưa hợp tác" value={query.data?.items.filter((f) => f.partnershipStatus == null || f.partnershipStatus === 'PENDING').length ?? 0} hint="Trong trang này" tone="slate" icon={<MaterialIcon name="hourglass_empty" className="text-xl" />} />
            </div>

            {/* Data Table Section */}
            <p className="text-sm text-d-on-surface-variant">Điểm hồ sơ chỉ để tham khảo; hiện chưa có luồng chủ kho đánh giá nhà máy sau giao dịch.</p>
            <div className="bg-d-surface-container-lowest border border-d-border-subtle rounded-2xl overflow-hidden flex flex-col shadow-sm">
              {/* Table Toolbar */}
              <div className="p-6 border-b border-d-border-subtle flex flex-col sm:flex-row justify-between items-center gap-4 bg-d-surface-container-lowest shrink-0">
                <div className="relative w-full sm:w-80">
                  <MaterialIcon name="search" className="absolute left-3 top-1/2 -translate-y-1/2 text-d-outline text-[20px]" />
                  <Input
                    ref={searchRef}
                    aria-label="Tìm tên nhà máy"
                    className="w-full bg-white border border-d-border-subtle rounded-full py-2 pl-10 pr-4 font-d-body-sm text-d-body-sm focus:border-d-primary focus:ring-1 focus:ring-d-primary transition-all text-d-on-surface outline-none"
                    placeholder="Tìm tên nhà máy..."
                    type="text"
                    value={search}
                    onChange={(e) => { setSearch(e.target.value); setPage(1); }}
                  />
                </div>
                <div className="flex gap-3 w-full sm:w-auto">
                  <Select aria-label="Lọc quan hệ đối tác" value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }} className={inputClass}><option value="">Tất cả quan hệ</option>{Object.entries(labels).map(([key, label]) => <option key={key} value={key}>{label}</option>)}</Select>
                </div>
              </div>

              <div className="px-6 pb-5 flex flex-wrap items-end gap-4 border-b border-d-border-subtle">
                <label className="text-sm text-d-on-surface-variant">Trong bán kính ước tính (km)
                  <Input aria-label="Bán kính ước tính theo đường chim bay" type="number" min="1" max="2000" step="1" value={maxDistanceKm}
                    disabled={!hasCoordinates} onChange={(e) => { setMaxDistanceKm(e.target.value); setPage(1); }}
                    placeholder="Không giới hạn" className={`${inputClass} mt-1 w-44`} /></label>
                <label className="flex items-center gap-2 min-h-11 text-sm text-d-on-surface"><Input type="checkbox" checked={nearestFirst}
                  disabled={!hasCoordinates} onChange={(e) => { setNearestFirst(e.target.checked); setPage(1); }} />Gần trước</label>
                <p className="text-sm text-d-on-surface-variant">Khoảng cách đường chim bay để tham khảo, không phải quãng đường xe chạy. {hasCoordinates ? 'Nhà máy thiếu tọa độ sẽ không xuất hiện khi lọc bán kính.' : 'Cập nhật GPS trong hồ sơ kho để dùng bộ lọc.'}</p>
                {maxDistanceKm !== '' && !validRadius && <p role="alert" className="text-sm text-d-error">Nhập bán kính từ 1 đến 2.000 km; bộ lọc chưa được áp dụng.</p>}
              </div>

              {/* Table Container */}
              <QueryState query={query}>
                <div className="overflow-x-auto flex-1">
                  <table className="w-full text-left border-collapse min-w-[1120px]">
                    <thead className="sticky top-0 bg-d-surface-container-low z-10">
                      <tr className="border-b border-d-border-subtle shadow-sm">
                        <th className="py-4 px-6 font-d-label-sm text-d-label-sm text-d-on-surface-variant uppercase tracking-wider w-[35%]">Nhà máy</th>
                        <th className="py-4 px-6 font-d-label-sm text-d-label-sm text-d-on-surface-variant uppercase tracking-wider w-[25%]">Vật liệu thu mua</th>
                        <th className="py-4 px-6 font-d-label-sm text-d-label-sm text-d-on-surface-variant uppercase tracking-wider">Khoảng cách ước tính</th>
                        <th className="py-4 px-6 font-d-label-sm text-d-label-sm text-d-on-surface-variant uppercase tracking-wider text-center w-[15%]" title="Điểm lưu trong hồ sơ nhà máy; chưa tổng hợp từ đánh giá của chủ kho">Điểm hồ sơ</th>
                        <th className="py-4 px-6 font-d-label-sm text-d-label-sm text-d-on-surface-variant uppercase tracking-wider w-[15%]">Trạng thái</th>
                        <th className="py-4 px-6 font-d-label-sm text-d-label-sm text-d-on-surface-variant uppercase tracking-wider text-center w-[10%]">Hành động</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-d-border-subtle font-d-body-sm text-d-body-sm text-d-on-surface bg-white/50">
                      {query.data?.items.map(f => (
                        <tr key={f.id} className="hover:bg-d-surface transition-colors group">
                          <td className="py-4 px-6">
                            <div className="flex items-center gap-3">
                              <div className="w-10 h-10 rounded-lg bg-d-surface-variant flex items-center justify-center shrink-0">
                                <MaterialIcon name="factory" className="text-d-on-surface-variant" />
                              </div>
                              <div>
                                <p className="font-d-label-md text-d-label-md text-d-on-surface font-medium mb-0.5">{f.name}</p>
                                <p className="font-d-label-sm text-d-label-sm text-d-on-surface-variant opacity-70">{f.address || 'Đang cập nhật địa chỉ'}</p>
                              </div>
                            </div>
                          </td>
                          <td className="py-4 px-6">
                            <div className="flex flex-wrap gap-1">
                              {f.acceptedMaterialsCsv?.split(',').map((code) => code.trim()).filter(Boolean).map((code) => <span key={code} className="rounded-full bg-d-surface-accent px-2.5 py-1 text-sm text-d-on-surface">{materialLabel(code)}</span>)}
                              {!f.acceptedMaterialsCsv?.trim() && <span className="text-d-on-surface-variant italic text-sm">Chưa công bố</span>}
                            </div>
                          </td>
                          <td className="py-4 px-6 whitespace-nowrap text-sm text-d-on-surface-variant">{f.distanceKm == null ? 'Chưa có tọa độ' : `${number(Math.round(f.distanceKm * 10) / 10)} km`}</td>
                          <td className="py-4 px-6">
                            <div className="flex items-center justify-center gap-1 text-d-secondary" title="Điểm tham khảo trong hồ sơ nhà máy; chưa có luồng chủ kho đánh giá nhà máy">
                              <MaterialIcon name="star" className="text-[16px]" />
                              <span className="font-medium">{f.rating > 0 ? number(f.rating) : 'Chưa có'}</span>
                            </div>
                          </td>
                          <td className="py-4 px-6">
                            {f.partnershipStatus === 'APPROVED' && f.canDirectDelivery ? (
                              <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full bg-d-surface-accent text-d-secondary font-d-label-sm text-d-label-sm">
                                <span className="w-1.5 h-1.5 rounded-full bg-d-secondary"></span> Đang hợp tác
                              </span>
                            ) : (
                              <span className="inline-flex items-center gap-1.5 px-2.5 py-1 rounded-full bg-d-surface-container-high text-d-on-surface-variant font-d-label-sm text-d-label-sm border border-d-border-subtle">
                                <MaterialIcon name="hourglass_empty" className="text-[14px]" /> {f.partnershipStatus === 'APPROVED' ? 'Chờ gia hạn / duyệt lại' : labels[f.partnershipStatus] ?? 'Chưa hợp tác'}
                              </span>
                            )}
                          </td>
                          <td className="py-4 px-6 text-center">
                            <button aria-label={`Tạo lô chỉ định cho ${f.name}`} disabled={f.partnershipStatus === 'BLOCKED'}
                              title={f.partnershipStatus === 'BLOCKED' ? 'Quan hệ đang bị chặn' : 'Tạo lô chỉ định'}
                              onClick={() => setCreateFor({ factoryId: f.id })} className="text-d-primary underline disabled:text-d-on-surface-variant disabled:no-underline">Tạo lô</button>
                          </td>
                        </tr>
                      ))}
                      {!query.data?.items.length && (
                        <tr><td colSpan="6" className="py-8 text-center text-d-on-surface-variant">Không tìm thấy nhà máy phù hợp.</td></tr>
                      )}
                    </tbody>
                  </table>
                </div>

                {/* Pagination */}
                <div className="p-4 border-t border-d-border-subtle bg-d-surface-container-lowest shrink-0">
                  <Pager page={page} setPage={setPage} total={query.data?.totalCount} />
                </div>
              </QueryState>
            </div>
          </>
        ) : activeTab === 'requests' ? (
          <><div className="grid gap-3 sm:grid-cols-2"><label>Tìm nhà máy / mã hợp đồng<Input type="search" maxLength={255} className={inputClass} value={search} onChange={e => { setSearch(e.target.value); setPage(1); }} /></label><label>Trạng thái hợp đồng<Select aria-label="Trạng thái hợp đồng" className={inputClass} value={contractStatus} onChange={e => { setContractStatus(e.target.value); setPage(1); }}><option value="">Tất cả</option>{Object.entries(contractLabels).map(([key, label]) => <option key={key} value={key}>{key === 'ACTIVE' ? 'Đã ký / kích hoạt' : label}</option>)}</Select></label></div>
          <QueryState query={requests}><div className="bg-white rounded-2xl border border-d-border-subtle overflow-x-auto"><table className="w-full min-w-[650px] text-left"><thead><tr className="border-b border-d-border-subtle"><th className="p-4">Nhà máy</th><th className="p-4">Liên hệ</th><th className="p-4">Ngày gửi</th><th className="p-4">Trạng thái</th><th className="p-4">Thao tác</th></tr></thead><tbody>
            {requests.data?.items.map((p) => <tr key={p.id} className="border-b border-d-border-subtle"><td className="p-4">{p.factoryName}</td><td className="p-4">{p.contactPhone || 'Chưa cập nhật'}</td><td className="p-4">{date(p.createdAt)}</td><td className="p-4">{contractExpired(p) && p.status === 'APPROVED' ? 'Chờ gia hạn / duyệt lại' : labels[p.status] ?? p.status}{p.contractStatus && <span className="block text-sm text-d-primary">Hợp đồng: {contractExpired(p) ? 'Đã hết hạn' : contractLabels[p.contractStatus] || p.contractStatus}</span>}{p.blockedByFactory && <span className="block text-sm text-d-on-surface-variant">Nhà máy đã chặn</span>}{p.legacyBlocked && <span className="block text-sm text-d-on-surface-variant">Trạng thái chặn cũ cần đối chiếu</span>}</td><td className="p-4"><div className="flex flex-col items-start gap-2">{p.contractTerms && <button className="text-d-primary underline" onClick={() => setContractDecision(p)}>{p.contractStatus === 'PENDING_DEPOT' ? 'Xem và ký hợp đồng' : 'Xem hợp đồng'}</button>}{p.blockedByDepot ? <button className="text-d-primary underline" onClick={() => setDecision({ factoryId: p.factoryId, factoryName: p.factoryName, status: 'UNBLOCKED' })}>Bỏ chặn phía kho</button> : !p.blockedByFactory && !p.legacyBlocked ? <button className="text-d-error underline" onClick={() => setDecision({ factoryId: p.factoryId, factoryName: p.factoryName, status: 'BLOCKED' })}>Chặn</button> : <span className="text-sm text-d-on-surface-variant">—</span>}</div></td></tr>)}
            {!requests.data?.items.length && <tr><td colSpan="5" className="p-6 text-center">Chưa có yêu cầu hợp tác.</td></tr>}
          </tbody></table><Pager page={page} setPage={setPage} total={requests.data?.totalCount} /></div></QueryState></>
        ) : (
          <div className="flex flex-col gap-6">
            {/* Filter Bar */}
            <div className="flex flex-col md:flex-row gap-4 mb-2">
              <div className="flex-1 flex items-center bg-white rounded-full px-4 py-3 border border-d-border-subtle focus-within:border-d-secondary transition-colors shadow-sm">
                <MaterialIcon name="search" className="text-d-outline mr-3" />
                <Input
                  className="bg-transparent border-none outline-none w-full font-d-body-md text-d-body-md text-d-on-surface placeholder-d-on-surface-variant/50 focus:ring-0"
                  placeholder="Tìm kiếm theo loại phế liệu..."
                  aria-label="Tìm nhu cầu theo loại phế liệu"
                  type="text"
                  value={search}
                  onChange={(e) => { setSearch(e.target.value); setPage(1); }}
                />
              </div>
            </div>

            {/* Demand Grid */}
            <QueryState query={demands}>
              <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
                {demands.data?.items.map(d => {
                  const urgent = new Date(d.deadline) < new Date(Date.now() + 7 * 86400000);
                  return (
                    <div key={d.id} className="bg-white border border-d-border-subtle rounded-2xl p-6 hover:shadow-xl transition-shadow duration-300 flex flex-col group relative overflow-hidden">
                      {urgent ? (
                        <div className="absolute top-0 left-0 w-full h-1 bg-gradient-to-r from-d-error to-d-tertiary"></div>
                      ) : (
                        <div className="absolute top-0 left-0 w-full h-1 bg-d-surface-variant"></div>
                      )}

                      <div className="flex justify-between items-start mb-4">
                        <h3 className="font-d-headline-md text-d-headline-md text-d-on-surface">{d.factoryName}</h3>
                        {urgent ? (
                          <span className="bg-d-error-container/30 text-d-error font-d-label-sm text-d-label-sm px-3 py-1 rounded-full flex items-center">
                            🔥 Cần gấp
                          </span>
                        ) : (
                          <span className="bg-d-surface-container-high text-d-on-surface font-d-label-sm text-d-label-sm px-3 py-1 rounded-full">
                            Nhu cầu thường xuyên
                          </span>
                        )}
                      </div>

                      <p className="font-d-body-lg text-d-body-lg font-medium text-d-secondary mb-4 flex-grow">
                        Thu mua {number(d.requiredWeightKg)} kg {materialLabel(d.materialType)}
                      </p>

                      <div className={urgent ? "bg-d-surface-accent rounded-lg p-4 mb-6" : "bg-d-surface-container-low rounded-lg p-4 mb-6"}>
                        <div className="flex justify-between items-center mb-2">
                          <span className="font-d-body-sm text-d-body-sm text-d-on-surface-variant">Đơn giá đề xuất:</span>
                          <span className="font-d-label-md text-d-label-md font-bold text-d-on-surface">{d.minPricePerKg != null ? money(d.minPricePerKg) : 'Thỏa thuận'} — {d.maxPricePerKg != null ? money(d.maxPricePerKg) : 'Thỏa thuận'} / kg</span>
                        </div>
                        <div className="flex justify-between items-center">
                          <span className="font-d-body-sm text-d-body-sm text-d-on-surface-variant">Hạn chót:</span>
                          <span className={`font-d-label-md text-d-label-md font-medium ${urgent ? 'text-d-error' : 'text-d-on-surface-variant'}`}>{date(d.deadline)}</span>
                        </div>
                      </div>

                      {d.isBlocked && <p className="mb-3 text-sm text-d-error" role="status">Quan hệ với nhà máy đang bị chặn; chưa thể tạo lô.</p>}
                      <button disabled={d.isBlocked} title={d.isBlocked ? 'Quan hệ đang bị chặn' : 'Tạo lô cho nhu cầu này'}
                        onClick={() => setCreateFor(d)} className={`${urgent ?
                        "w-full bg-d-on-surface text-d-surface py-3 rounded-full font-d-body-md text-d-body-md font-bold hover:bg-d-secondary transition-colors flex justify-center items-center gap-2 group-hover:bg-d-primary" :
                        "w-full bg-transparent border border-d-on-surface text-d-on-surface py-3 rounded-full font-d-body-md text-d-body-md font-bold hover:bg-d-surface-container transition-colors flex justify-center items-center gap-2 group-hover:bg-d-surface-variant"
                      } disabled:cursor-not-allowed disabled:opacity-50`}>
                        Tạo lô bán ngay
                        <MaterialIcon name="arrow_forward" className="text-[20px] group-hover:translate-x-1 transition-transform" />
                      </button>
                    </div>
                  );
                })}
                {!demands.data?.items.length && (
                  <div className="col-span-full py-8 text-center text-d-on-surface-variant bg-white rounded-2xl">Không có nhu cầu nào đang mở.</div>
                )}
              </div>
              <div className="mt-4"><Pager page={page} setPage={setPage} total={demands.data?.totalCount} /></div>
            </QueryState>
          </div>
        )}
      </div>
    </div>
  );
}

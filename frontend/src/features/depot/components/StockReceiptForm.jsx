import { Form, Input, Select } from '@/components/forms/ValidatedForm';
import { useId, useState } from 'react';
import { Warehouse } from 'lucide-react';
import StockReceiptCosts from './StockReceiptCosts';
import { linesFromIntakeSource } from './stockIntake';
import { useDepotMutation, money } from '../depotApi';
import { formatHandoverNote, materialLabel } from '../materialLabels';
import { Dialog, MutationError, inputClass, buttonClass } from './DepotUI';

const materials = ['PET', 'HDPE', 'PVC', 'PAPER', 'CARDBOARD', 'ALUMINUM', 'IRON', 'STEEL', 'COPPER', 'ELECTRONIC_WASTE'];
const emptyLine = (kind = 'MATERIAL') => ({ key: crypto.randomUUID(), kind, materialType: 'IRON', name: kind === 'MATERIAL' ? 'Sắt' : '', unit: kind === 'MATERIAL' ? 'kg' : 'cái', quantity: '', referencePrice: '', directCost: '', conditionNote: '' });
export default function StockReceiptForm({ onClose, agreement, receipt, intakeSource, confirmBulkReceived = false }) {
  const formId = useId();
  const [operationId] = useState(() => crypto.randomUUID());
  const [receivedAt] = useState(() => receipt?.receivedAt ?? new Date().toISOString());
  const linkedAgreement = !!(agreement || receipt?.bulkAgreementId);
  const [form, setForm] = useState({ sourceType: receipt?.sourceType ?? (agreement ? 'BULK_PURCHASE' : 'EXTERNAL_PURCHASE'), reference: receipt?.reference ?? (agreement ? `Lô trúng: ${agreement.title}`.slice(0, 255) : ''), purchaseCost: receipt?.purchaseCost ?? agreement?.amount ?? '', costsConfirmed: receipt?.costsConfirmed ?? true });
  const [lines, setLines] = useState(() => receipt ? receipt.lines.map(x => ({ ...x, key: x.id, materialType: x.materialType ?? 'IRON', conditionNote: x.conditionNote ?? '' })) : intakeSource ? linesFromIntakeSource(intakeSource) : [emptyLine()]);
  const [expenses, setExpenses] = useState(() => receipt?.expenses.map(x => ({ ...x, key: crypto.randomUUID() })) ?? []);
  const sourceRevision = receipt?.sourceRevision ?? intakeSource?.revision ?? null;
  const bulkAgreementId = receipt?.bulkAgreementId ?? agreement?.id;
  const itemLinked = lines.some(x => x.agreementItemId);
  const addSplit = (source, kind) => { const at = lines.findLastIndex(x => x.agreementItemId === source.agreementItemId); const next = { ...emptyLine(kind), agreementItemId: source.agreementItemId, sourceHint: source.sourceHint, sourceName: source.sourceName, sourceAmount: source.sourceAmount }; setLines([...lines.slice(0, at + 1), next, ...lines.slice(at + 1)]); };
  const isShiftHandover = Boolean(receipt?.sourceRevision?.startsWith('EMPLOYEE_SHIFT_HANDOVER:'));
  const [stockConfirmed, setStockConfirmed] = useState(false);
  const save = useDepotMutation(receipt ? 'put' : 'post', receipt ? `stock/receipts/${receipt.id}/draft` : 'stock/receipts');
  const postDraft = useDepotMutation('patch', receipt ? `stock/receipts/${receipt.id}/post` : 'stock/receipts', onClose);
  const busy = save.isPending || postDraft.isPending;
  const update = (key, value) => setForm({ ...form, [key]: value });
  const lineField = (key, patch) => setLines(lines.map(x => x.key === key ? { ...x, ...patch } : x));
  const footer = (
    <div className="flex flex-wrap justify-end gap-3">
      <button type="button" disabled={busy} className="inline-flex items-center justify-center gap-2 rounded-full font-semibold transition active:scale-[.98] disabled:pointer-events-none disabled:opacity-50 outline-none focus-visible:ring-2 focus-visible:ring-d-primary/30 focus-visible:ring-offset-1 min-h-11 px-5 py-2 text-sm border border-d-border-subtle bg-white text-d-on-surface hover:bg-d-surface-container" onClick={onClose}>Hủy bỏ</button>
      {!confirmBulkReceived && <button type="submit" form={formId} value="draft" className="rounded-full border border-d-border-subtle px-5 py-2.5 text-sm font-semibold" disabled={busy}>{save.isPending ? 'Đang lưu…' : receipt ? 'Lưu phiếu nháp' : 'Lưu phiếu nháp'}</button>}
      <button type="submit" form={formId} value="post" className={buttonClass} disabled={busy || !stockConfirmed}>
        {busy ? 'Đang lưu…' : confirmBulkReceived ? 'Xác nhận nhận đủ và nhập kho' : receipt ? 'Xác nhận khối lượng & nhập kho' : 'Ghi nhận vào kho'}
      </button>
    </div>
  );
  return <Dialog icon={Warehouse} footer={footer} title={isShiftHandover ? 'Kiểm đếm & nhập kho từ ca thu gom' : receipt ? 'Sửa phiếu nhập nháp' : confirmBulkReceived ? 'Nhận hàng và nhập kho từ lô trúng' : 'Nhập hàng vào kho'} wide busy={busy} onClose={onClose}>
    <p className="text-sm text-d-on-surface-variant mb-4">{isShiftHandover ? 'Thông tin bên dưới được tự động điền từ các đơn nhân viên vừa chở về. Vui lòng cân kiểm tra thực tế và sửa lại số kg nếu có chênh lệch trước khi ghi sổ vào kho — sau khi ghi sổ, các đơn thu gom trong đợt bàn giao này sẽ được mở khóa thanh toán cho người bán.' : confirmBulkReceived ? 'Nhập lượng phế liệu và đồ cũ thực tế sau phân loại.' : 'Chỉ ghi hàng đã thực nhận; không nhập lại đơn thu gom đã hoàn tất.'} {receipt && !isShiftHandover && 'Phiếu nháp cho phép sửa hàng và chi phí trước khi ghi sổ.'}</p>
    <Form id={formId} className="space-y-5" onSubmit={async e => {
      e.preventDefault();
      const postImmediately = e.nativeEvent.submitter?.value === 'post';
      if (postImmediately && !stockConfirmed) return;
      const body = { ...form, operationId, receivedAt, postImmediately: !receipt && postImmediately, confirmBulkReceived, expectedRevision: receipt?.revision, bulkAgreementId, sourceRevision, purchaseCost: Number(form.purchaseCost || 0),
        expenses: expenses.map(({ key: _key, ...x }) => ({ ...x, amount: Number(x.amount || 0) })),
        lines: lines.map(({ key: _key, sourceHint: _sourceHint, sourceName: _sourceName, sourceAmount: _sourceAmount, ...x }) => ({ ...x, materialType: x.kind === 'MATERIAL' ? x.materialType : null,
          quantity: Number(x.quantity), referencePrice: Number(x.referencePrice || 0), directCost: Number(x.directCost || 0) })) };
      try {
        await save.mutateAsync({ body });
        if (receipt && postImmediately) {
          await postDraft.mutateAsync();
        } else {
          onClose?.();
        }
      } catch {
        // Lỗi đã hiển thị qua MutationError.
      }
    }}>
      <fieldset disabled={busy} className="space-y-5">
        {linkedAgreement && !receipt ? <details className="rounded-xl border border-d-border-subtle bg-white p-3"><summary className="min-h-11 cursor-pointer font-medium text-d-primary">Nguồn: {form.reference}</summary><p className="text-sm">Mua lô trúng giá · nguồn liên kết tự động. Ngày nhận ghi theo thời điểm lập phiếu.</p></details> : <div className="grid sm:grid-cols-2 gap-4">
          <label>Nguồn hàng<Select className={inputClass} disabled={linkedAgreement || !!receipt} value={form.sourceType} onChange={e => update('sourceType', e.target.value)}>
            <option value="EXTERNAL_PURCHASE">Mua ngoài hệ thống</option><option value="OPENING_BALANCE">Tồn đầu kỳ</option><option value="BULK_PURCHASE">{linkedAgreement ? 'Mua lô trúng giá — liên kết thỏa thuận' : 'Mua lô thanh lý ngoài phiên giá'}</option>
          </Select></label>
          <label>Chứng từ / tham chiếu nguồn<Input required maxLength={255} className={inputClass} value={form.reference} onChange={e => update('reference', e.target.value)} placeholder="Ví dụ: Phiếu mua khách sạn, ngày nhận" /></label>
        </div>}
        {!linkedAgreement && <p className="text-sm text-d-on-surface-variant">Nguồn ngoài do kho khai báo; ngày nhận theo thời điểm lập phiếu.</p>}
        <div className="flex flex-wrap items-center justify-between gap-3"><h3 className="font-semibold">Hàng thực nhận</h3>{!itemLinked && <div className="flex flex-wrap gap-2"><button type="button" className={buttonClass} disabled={lines.length >= 50} onClick={() => setLines([...lines, emptyLine()])}>Thêm phế liệu</button><button type="button" className="inline-flex items-center justify-center gap-2 rounded-full font-semibold transition active:scale-[.98] disabled:pointer-events-none disabled:opacity-50 outline-none focus-visible:ring-2 focus-visible:ring-d-primary/30 focus-visible:ring-offset-1 min-h-11 px-5 py-2 text-sm border border-d-border-subtle bg-white text-d-on-surface hover:bg-d-surface-container" disabled={lines.length >= 50} onClick={() => setLines([...lines, emptyLine('REUSABLE')])} >Thêm đồ cũ</button></div>}</div>
        {lines.map((line, index) => <section key={line.key} className="rounded-2xl border border-d-border-subtle bg-white p-4 space-y-3">
          <div className="flex justify-between items-center gap-2"><h4 className="font-semibold">{line.kind === 'MATERIAL' ? 'Phế liệu' : 'Đồ cũ'} · {index + 1}</h4><button type="button" className="inline-flex items-center justify-center gap-2 rounded-full font-semibold transition active:scale-[.98] disabled:pointer-events-none disabled:opacity-50 outline-none focus-visible:ring-2 focus-visible:ring-d-primary/30 focus-visible:ring-offset-1 min-h-11 px-5 py-2 text-sm border border-d-border-subtle bg-white text-d-on-surface hover:bg-d-surface-container" disabled={line.agreementItemId ? lines.filter(x => x.agreementItemId === line.agreementItemId).length === 1 : lines.length === 1} onClick={() => setLines(lines.filter(x => x.key !== line.key))}>Bỏ dòng</button></div>
          {line.agreementItemId && (index === 0 || lines[index-1].agreementItemId !== line.agreementItemId) && <div className="flex flex-wrap items-center justify-between gap-2">
            <p className="text-sm font-semibold text-d-primary">Nguồn: {line.sourceName || line.name}{line.sourceAmount != null ? ' · Tiền mua riêng: ' + Number(line.sourceAmount).toLocaleString('vi-VN') + ' đ' : ''}</p>
            <details className="text-sm"><summary className="min-h-11 cursor-pointer font-semibold text-d-primary">Tách thêm loại hàng</summary><div className="flex flex-wrap gap-2 py-2"><button type="button" className="rounded-full border px-3 py-2" disabled={lines.length >= 50} onClick={() => addSplit(line, 'MATERIAL')}>Thêm phế liệu từ nguồn này</button><button type="button" className="rounded-full border px-3 py-2" disabled={lines.length >= 50} onClick={() => addSplit(line, 'REUSABLE')}>Thêm đồ cũ từ nguồn này</button></div></details>
          </div>}
          {line.sourceHint && <p className="text-sm text-d-on-surface-variant">{line.sourceHint} · Sửa lượng bên dưới nếu có thay đổi sau phân loại.</p>}
          {line.kind === 'MATERIAL' && line.conditionNote && (
            <div className="rounded-lg bg-amber-50 border border-amber-200 px-3 py-2 text-xs text-amber-900 space-y-1">
              <p className="whitespace-pre-line leading-relaxed">{formatHandoverNote(line.conditionNote)}</p>
              <p className="text-amber-800/80">Chủ kho có thể sửa lại số kg thực cân bên dưới.</p>
            </div>
          )}
          <div className="grid sm:grid-cols-2 gap-3">
            {line.kind === 'MATERIAL' ? <label>Vật liệu<Select required data-field-label={`Vật liệu — dòng ${index + 1}`} className={inputClass} value={line.materialType} onChange={e => lineField(line.key, { materialType: e.target.value, name: materialLabel(e.target.value) })}><option value="">Chọn vật liệu sau phân loại</option>{materials.map(m => <option key={m} value={m}>{materialLabel(m)}</option>)}</Select></label>
              : <label>Tên đồ / hãng / model<Input data-field-label={`Tên đồ / hãng / model — dòng ${index + 1}`} required maxLength={255} className={inputClass} value={line.name} onChange={e => lineField(line.key, { name: e.target.value })} placeholder="Tivi, tủ lạnh, điều hòa, bàn ghế…" /></label>}
            <label>Số lượng ({line.unit})<Input data-field-label={`Số lượng (${line.unit}) — dòng ${index + 1}`} required type="number" min={line.kind === 'MATERIAL' ? '0.001' : '1'} step={line.kind === 'MATERIAL' ? '0.001' : '1'} max="1000000000" className={inputClass} value={line.quantity} onChange={e => lineField(line.key, { quantity: e.target.value })} /></label>
            {line.kind === 'REUSABLE' && <label>Đơn vị<Select className={inputClass} value={line.unit} onChange={e => lineField(line.key, { unit: e.target.value })}><option>cái</option><option>bộ</option></Select></label>}
            {line.kind === 'REUSABLE' && <label className="sm:col-span-2">Tình trạng / lỗi đã biết (tùy chọn)<Input maxLength={1000} className={inputClass} value={line.conditionNote} onChange={e => lineField(line.key, { conditionNote: e.target.value })} /></label>}
          </div>
        </section>)}
        {isShiftHandover ? (
          <div className="flex items-center justify-between rounded-xl border border-d-border-subtle bg-white px-4 py-3 text-sm">
            <span className="text-d-on-surface-variant">Tổng tiền thu mua đã ghi nhận</span>
            <strong className="text-base text-d-primary">{money(form.purchaseCost)}</strong>
          </div>
        ) : (
          <StockReceiptCosts bulkAgreementId={bulkAgreementId} sourceRevision={sourceRevision} purchaseCost={form.purchaseCost} setPurchaseCost={value => update('purchaseCost', value)} linked={linkedAgreement}
            confirmed={form.costsConfirmed} setConfirmed={value => update('costsConfirmed', value)} lines={lines} setLines={setLines} expenses={expenses} setExpenses={setExpenses} />
        )}
        <p className="text-sm text-d-on-surface-variant">Đồ còn dùng được ghi cái/bộ; phế liệu ghi kg. Không nhập trùng cùng một món đồ vào cả hai nhóm.</p>
        <label className="flex gap-3 items-start rounded-2xl border border-d-border-subtle bg-white p-4"><Input type="checkbox" className="mt-1" checked={stockConfirmed} onChange={e => setStockConfirmed(e.target.checked)} /><span>{confirmBulkReceived ? 'Tôi đã nhận đủ lô và xác nhận số hàng thực tế nhập kho.' : isShiftHandover ? 'Tôi đã cân kiểm tra thực tế hàng nhân viên chở về và đồng ý nhập vào kho.' : 'Tôi đã kiểm tra hàng thực nhận và đồng ý ghi nhận vào kho.'}<span className="block text-sm text-d-on-surface-variant">{confirmBulkReceived ? 'Nhập kho một lần cho lô đã nhận đủ.' : 'Ghi nhận sẽ tăng tồn ngay theo số lượng đã kiểm tra. Nếu chưa muốn cộng tồn, chọn Lưu phiếu nháp.'}</span></span></label>
      </fieldset>
      <MutationError mutation={save} />
      <MutationError mutation={postDraft} />

    </Form>
  </Dialog>;
}

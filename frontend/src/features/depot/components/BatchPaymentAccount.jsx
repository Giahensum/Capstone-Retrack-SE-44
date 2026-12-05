import { Input, Select, Textarea, Form } from '@/components/forms/ValidatedForm';
import { inputClass, buttonClass, secondaryButtonClass, MutationError, QueryState } from './DepotUI';
import { useDepotMutation } from '../depotApi';
import { useState } from 'react';

export const defaultPaymentAccount = options => options?.verifiedProfile ? { ...options.verifiedProfile } : { mode: 'DIRECT' };
export function paymentAccountProblems(value) {
  if (value?.mode !== 'MANUAL') return {};
  return {
    ...((value.bankName?.trim().length ?? 0) < 2 ? { receivingBank: 'Nhập tên ngân hàng.' } : {}),
    ...(!/^\d{6,20}$/.test(value.accountNumber?.trim() ?? '') ? { receivingNumber: 'Số tài khoản gồm 6–20 chữ số.' } : {}),
    ...((value.accountName?.trim().length ?? 0) < 2 ? { receivingName: 'Nhập tên chủ tài khoản đúng như trên ngân hàng.' } : {}),
  };
}

export function BatchPaymentAccountFields({ options, value, onChange }) {
  const update = (key, field) => onChange({ ...value, [key]: field });
  return <div className="space-y-3 rounded-xl border border-d-border-subtle p-3">
    <label className="block text-sm">Cách nhận tiền cho lô<Select aria-label="Cách nhận tiền cho lô" className={inputClass} value={value.mode} onChange={e => onChange(e.target.value === 'VERIFIED_PROFILE' ? { ...options.verifiedProfile } : { mode: e.target.value })}>
      {options?.verifiedProfile && <option value="VERIFIED_PROFILE">Dùng tài khoản đã được Admin duyệt</option>}
      <option value="MANUAL">Tài khoản riêng cho lô này</option><option value="DIRECT">Tiền mặt / hình thức khác đã thỏa thuận</option>
    </Select></label>
    {value.mode === 'VERIFIED_PROFILE' && <p className="text-sm">{options?.verifiedProfile?.bankName} · {options?.verifiedProfile?.accountNumber} · {options?.verifiedProfile?.accountName}</p>}
    {value.mode === 'MANUAL' && <>
      <p className="text-sm">Tài khoản do kho cung cấp, chưa được Admin xác minh. Chỉ dùng cho lô này, không sửa tài khoản hoàn tiền gói.</p>
      {[['bankName', 'receivingBank', 'Ngân hàng', 100], ['accountNumber', 'receivingNumber', 'Số tài khoản nhận tiền', 20], ['accountName', 'receivingName', 'Tên chủ tài khoản', 100]].map(([key, name, label, max]) => <label key={key} className="block text-sm">{label}<Input data-validation-skip name={name} inputMode={key === 'accountNumber' ? 'numeric' : undefined} className={inputClass} maxLength={max} value={value[key] ?? ''} onChange={e => update(key, e.target.value)} /></label>)}
    </>}
    <label className="block text-sm">Ghi chú nhận tiền (tùy chọn)<Textarea className={inputClass} maxLength={500} value={value.note ?? ''} onChange={e => update('note', e.target.value)} /></label>
  </div>;
}

export function BatchPaymentAccountSummary({ query, id }) {
  const [edit, setEdit] = useState(null);
  const save = useDepotMutation('put', `batches/${id}/payment-account`, () => setEdit(null));
  const current = query.data?.current;
  return <QueryState query={query}><section className="space-y-3 rounded-xl border border-d-border-subtle p-3">
    <h4 className="font-semibold">Thông tin nhận tiền đã chốt</h4>
    {current ? <><p className="text-sm">{current.mode === 'DIRECT' ? 'Tiền mặt / hình thức khác đã thỏa thuận' : `${current.bankName} · ${current.accountNumber} · ${current.accountName}`}</p>
      {current.mode !== 'DIRECT' && <p className="text-sm">{current.mode === 'MANUAL' ? 'Do kho cung cấp — chưa được Admin xác minh.' : 'Đã được Admin duyệt tại thời điểm chốt thông tin.'}</p>}
      {current.note && <p className="text-sm whitespace-pre-wrap">{current.note}</p>}</> : <p className="text-sm">Lô cũ chưa lưu tài khoản riêng. Kiểm tra và chốt với nhà máy trước khi thanh toán.</p>}
    {!edit && query.data?.canEdit && <button type="button" className={secondaryButtonClass} onClick={() => setEdit({ revision: current?.revision ?? 0, value: current ?? defaultPaymentAccount(query.data) })}>Đổi thông tin nhận tiền</button>}
    {edit && <Form validate={() => paymentAccountProblems(edit.value)} onSubmit={e => { e.preventDefault(); save.mutate({ body: { expectedRevision: edit.revision, account: edit.value } }); }}>
      <fieldset disabled={save.isPending} className="space-y-3"><BatchPaymentAccountFields options={query.data} value={edit.value} onChange={value => setEdit({ ...edit, value })} />
        <p className="text-sm">Nhà máy sẽ nhận thông báo thay đổi. Không đổi được sau khi nhà máy báo đã thanh toán.</p>
        <div className="flex flex-wrap gap-2"><button className={buttonClass}>Lưu và thông báo nhà máy</button><button type="button" className={secondaryButtonClass} onClick={() => setEdit(null)}>Hủy</button></div>
      </fieldset><MutationError mutation={save} />
    </Form>}
  </section></QueryState>;
}

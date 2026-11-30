import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import api from '@/lib/axios';
import { Form, Input, Select } from '@/components/forms/ValidatedForm';
import { Badge } from '@/components/ui/kit';
import { buttonClass, inputClass, MutationError, QueryState } from './DepotUI';
import { BANK_POLICY_TEXT, bankHelpText, bankStatusMeta, buildBankBody, validateBankForm } from '../subscriptionPayout';

const bankKey = ['depot-owner', 'bank'];

/**
 * Tài khoản ngân hàng nhận tiền hoàn gói của chủ kho (theo tài khoản người dùng, dùng chung cho mọi kho).
 * Mọi thay đổi chờ Admin duyệt; chỉ tài khoản đã duyệt mới được chuyển tiền hoàn tự động.
 */
export default function OwnerBankAccount() {
  const client = useQueryClient();
  const bank = useQuery({ queryKey: bankKey, queryFn: async ({ signal }) => (await api.get('/depot/bank', { signal })).data.data });
  const banks = useQuery({ queryKey: ['depot-owner', 'bank-options'], staleTime: 3600_000, queryFn: async ({ signal }) => (await api.get('/depot/bank/banks', { signal })).data.data });
  const [editing, setEditing] = useState(false);
  const [form, setForm] = useState({ bankBin: '', accountNumber: '', accountName: '' });
  const save = useMutation({
    mutationFn: (body) => api.put('/depot/bank', body),
    onSuccess: async () => { await client.invalidateQueries({ queryKey: bankKey }); setEditing(false); },
  });
  const errors = validateBankForm(form);
  const firstError = Object.values(errors)[0];
  const data = bank.data;
  const status = bankStatusMeta(data?.status);
  const open = () => { setForm({ bankBin: data?.bankBin ?? '', accountNumber: '', accountName: data?.accountName ?? '' }); save.reset(); setEditing(true); };
  return <section className="space-y-3 rounded-2xl border border-d-border-subtle bg-white p-5 shadow-sm">
    <div className="flex flex-wrap items-center justify-between gap-2">
      <h2 className="text-lg font-bold">Tài khoản nhận tiền hoàn gói</h2>
      {data && <Badge tone={status.tone}>{status.label}</Badge>}
    </div>
    <QueryState query={bank}>
      {data?.accountNumberMasked && <div className="text-sm">
        <p>Ngân hàng: <strong>{data.bankName}</strong> ({data.bankBin})</p>
        <p>Số tài khoản: <strong>{data.accountNumberMasked}</strong> · Chủ tài khoản: <strong>{data.accountName}</strong></p>
      </div>}
      <p className="text-sm text-d-on-surface-variant">{bankHelpText(data)}</p>
      {data?.rejectReason && <p role="status" className="rounded-xl bg-d-error-container/40 p-3 text-sm">Lý do từ chối: {data.rejectReason}</p>}
      {!editing ? <button type="button" className={buttonClass} onClick={open}>{data?.accountNumberMasked ? 'Đổi tài khoản' : 'Nhập tài khoản'}</button>
        : <Form className="space-y-3" validate={() => (firstError ? { accountNumber: firstError } : {})}
          onSubmit={(e) => { e.preventDefault(); if (!firstError && !save.isPending) save.mutate(buildBankBody(form, banks.data ?? [])); }}>
          <fieldset className="space-y-3" disabled={save.isPending}>
            <label className="block text-sm">Ngân hàng
              <Select required className={inputClass} value={form.bankBin} onChange={(e) => setForm({ ...form, bankBin: e.target.value })}>
                <option value="">Chọn ngân hàng</option>
                {(banks.data ?? []).map((b) => <option key={b.bin} value={b.bin}>{b.name} ({b.bin})</option>)}
              </Select>
            </label>
            <label className="block text-sm">Số tài khoản (6–20 chữ số)
              <Input name="accountNumber" data-field-label="Số tài khoản" required inputMode="numeric" maxLength={20} autoComplete="off" className={inputClass}
                value={form.accountNumber} onChange={(e) => setForm({ ...form, accountNumber: e.target.value.replace(/\D/g, '') })} />
            </label>
            <label className="block text-sm">Tên chủ tài khoản (đúng như trên ngân hàng)
              <Input required maxLength={100} className={inputClass} value={form.accountName} onChange={(e) => setForm({ ...form, accountName: e.target.value.toUpperCase() })} />
            </label>
            <p className="text-xs text-d-on-surface-variant">{BANK_POLICY_TEXT}</p>
            <MutationError mutation={save} />
            <div className="flex flex-wrap gap-2">
              <button className={buttonClass} disabled={save.isPending || !!firstError}>{save.isPending ? 'Đang lưu…' : 'Lưu và gửi Admin duyệt'}</button>
              <button type="button" className="min-h-11 rounded-full border border-d-border-subtle bg-white px-5 text-sm font-semibold" onClick={() => setEditing(false)}>Hủy</button>
            </div>
          </fieldset>
        </Form>}
      {save.isSuccess && !editing && <p role="status" className="text-sm">Đã lưu tài khoản, đang chờ Admin duyệt.</p>}
    </QueryState>
  </section>;
}

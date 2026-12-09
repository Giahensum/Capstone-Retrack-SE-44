import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import toast from 'react-hot-toast';
import { Landmark, Send, Wallet } from 'lucide-react';
import api from '@/lib/axios';
import { Form, Input, Select, Textarea } from '@/components/forms/ValidatedForm';
import { Badge } from '@/components/ui/kit';
import { formatCurrency, formatDate } from '@/lib/utils';
import { Panel, inputClass } from '../components/AdminUI';
import { Dialog, buttonClass, secondaryButtonClass, MutationError, Pager, QueryState } from '@/features/depot/components/DepotUI';
import { BANK_STATUS, bankStatusMeta, newTestKey, payoutActions, payoutStatusMeta, providerUsable } from '@/features/depot/subscriptionPayout';

// Chuyển tiền hoàn gói tự động (chi hộ) phía Admin: cấu hình kênh chi, duyệt tài khoản chủ kho, thao tác trên từng lệnh hoàn.
// Chỉ áp dụng cho hoàn tiền gói; tiền hàng không đi qua RETRACK.

const settingsKey = ['admin', 'subscriptions', 'payout-settings'];
export function usePayoutSettings() {
  return useQuery({ queryKey: settingsKey, queryFn: async () => (await api.get('/admin/subscriptions/payout/settings')).data.data });
}

/** Chi tiết và thao tác chuyển tiền tự động của một yêu cầu đã duyệt (Chuyển tự động / Thử lại / Đối soát). */
export function RefundPayoutBox({ refund, busy, onDone }) {
  const client = useQueryClient();
  const settings = usePayoutSettings();
  const actions = payoutActions(refund);
  const p = refund.payout;
  const meta = payoutStatusMeta(refund.payoutStatus);
  const act = useMutation({
    mutationFn: (path) => api.post(`/admin/subscriptions/refunds/${refund.id}/${path}`),
    onSuccess: async (res) => { toast.success(res.data.message); await client.invalidateQueries({ queryKey: ['admin', 'subscriptions'] }); onDone?.(res.data.data); },
  });
  const disabled = busy || act.isPending;
  const bankReady = p?.ownerBankStatus === 'VERIFIED';
  return <div className="mt-4 space-y-2 rounded-xl border border-d-border-subtle p-3 text-sm">
    <div className="flex flex-wrap items-center justify-between gap-2">
      <strong>Chuyển tiền tự động</strong>
      {meta ? <Badge tone={meta.tone}>{meta.label}</Badge> : <span className="text-xs text-d-on-surface-variant">Chưa tạo lệnh</span>}
    </div>
    {meta?.hint && <p className="text-xs text-d-on-surface-variant">{meta.hint}</p>}
    {p?.code && <p>Mã lệnh <strong>{p.code}</strong> · {p.provider === 'PAYOS' ? 'payOS' : 'Mô phỏng'} · lần gửi {p.attempt}{p.providerRef && <> · mã nhà cung cấp {p.providerRef}</>}</p>}
    {p?.snapshotAccountMasked && <p>Chuyển tới {p.snapshotBankName} {p.snapshotAccountMasked} · {p.snapshotHolder}</p>}
    {p?.failReason && <p role="status" className="rounded-lg bg-amber-50 p-2 text-amber-900">{p.failReason}</p>}
    {!refund.payoutStatus && <p>Tài khoản chủ kho: <Badge tone={bankStatusMeta(p?.ownerBankStatus).tone}>{bankStatusMeta(p?.ownerBankStatus).label}</Badge>
      {p?.ownerAccountMasked && <> {p.ownerBankName} {p.ownerAccountMasked}</>}</p>}
    {actions.start && !bankReady && <p className="text-xs">Chủ kho chưa có tài khoản được duyệt nên chưa chuyển tự động được. Duyệt tài khoản ở mục "Tài khoản ngân hàng chủ kho" hoặc chuyển tay bên dưới.</p>}
    {actions.start && settings.data && !providerUsable(settings.data) && <p className="text-xs text-d-error">Kênh chi payOS chưa có khóa; đổi sang mô phỏng hoặc cấu hình khóa trước.</p>}
    <MutationError mutation={act} />
    <div className="flex flex-wrap gap-2">
      {actions.start && <button type="button" className={buttonClass} disabled={disabled || !bankReady || !providerUsable(settings.data)} onClick={() => act.mutate('payout')}>Chuyển tự động</button>}
      {actions.retry && <button type="button" className={buttonClass} disabled={disabled} onClick={() => act.mutate('payout/retry')}>Thử lại</button>}
      {actions.reconcile && <button type="button" className={secondaryButtonClass} disabled={disabled} onClick={() => act.mutate('payout/reconcile')}>Đối soát</button>}
    </div>
  </div>;
}

function TestTransfer({ settings }) {
  const banks = useQuery({ queryKey: ['admin', 'payout-banks'], staleTime: 3600_000, queryFn: async () => (await api.get('/admin/subscriptions/payout/banks')).data.data });
  const [form, setForm] = useState({ amount: '2000', toBin: '', toAccountNumber: '' });
  const [key, setKey] = useState(newTestKey);
  const send = useMutation({ mutationFn: () => api.post('/admin/subscriptions/payout/test-transfer', { clientKey: key, amount: Number(form.amount), toBin: form.toBin, toAccountNumber: form.toAccountNumber }) });
  const status = useMutation({ mutationFn: async () => (await api.get('/admin/subscriptions/payout/test-transfer/status', { params: { key } })).data.data });
  const result = send.data?.data?.data;
  const busy = send.isPending || status.isPending;
  if (!settings.testEnabled) return <p className="text-sm text-d-on-surface-variant">Chuyển thử đang tắt.</p>;
  return <Form className="space-y-3" onSubmit={(e) => { e.preventDefault(); if (!busy) send.mutate(); }}>
    <p className="text-sm">Chuyển thử số nhỏ (tối đa {formatCurrency(settings.testMaxAmount)}) qua kênh đang chọn để kiểm tra kênh chi. Gửi lại cùng khóa không chuyển trùng; bấm "Lần chuyển mới" để tạo khóa mới.</p>
    <fieldset className="grid gap-3 sm:grid-cols-3" disabled={busy}>
      <label className="block text-sm">Ngân hàng<Select required className={inputClass} value={form.toBin} onChange={(e) => setForm({ ...form, toBin: e.target.value })}>
        <option value="">Chọn ngân hàng</option>{(banks.data ?? []).map((b) => <option key={b.bin} value={b.bin}>{b.name} ({b.bin})</option>)}</Select></label>
      <label className="block text-sm">Số tài khoản<Input required inputMode="numeric" pattern="[0-9]{6,20}" maxLength={20} className={inputClass} value={form.toAccountNumber} onChange={(e) => setForm({ ...form, toAccountNumber: e.target.value.replace(/\D/g, '') })} /></label>
      <label className="block text-sm">Số tiền (₫)<Input currency required type="number" min="1000" max={settings.testMaxAmount} step="1" className={inputClass} value={form.amount} onChange={(e) => setForm({ ...form, amount: e.target.value })} /></label>
    </fieldset>
    <MutationError mutation={send} /><MutationError mutation={status} />
    {result && <p role="status" className="text-sm">Kết quả gửi: <strong>{result.outcome}</strong>{result.providerRef && <> · mã {result.providerRef}</>}{result.message && <> · {result.message}</>}</p>}
    {status.data && <p role="status" className="text-sm">Trạng thái: <strong>{status.data.status}</strong>{status.data.message && <> · {status.data.message}</>}</p>}
    <div className="flex flex-wrap gap-2">
      <button className={buttonClass} disabled={busy}>Gửi chuyển thử</button>
      {result && <button type="button" className={secondaryButtonClass} disabled={busy} onClick={() => status.mutate()}>Kiểm tra trạng thái</button>}
      <button type="button" className={secondaryButtonClass} disabled={busy} onClick={() => { setKey(newTestKey()); send.reset(); status.reset(); }}>Lần chuyển mới</button>
    </div>
  </Form>;
}

/** Cấu hình kênh chi hộ: nhà cung cấp, số dư, chuyển thử. */
export function PayoutSettingsPanel() {
  const client = useQueryClient();
  const settings = usePayoutSettings();
  const balance = useQuery({ queryKey: ['admin', 'subscriptions', 'payout-balance'], queryFn: async () => (await api.get('/admin/subscriptions/payout/balance')).data.data });
  const [draft, setDraft] = useState(null);
  const form = draft ?? (settings.data ? { provider: settings.data.provider, testEnabled: settings.data.testEnabled, testMaxAmount: String(settings.data.testMaxAmount) } : null);
  const save = useMutation({
    mutationFn: () => api.put('/admin/subscriptions/payout/settings', { provider: form.provider, testEnabled: form.testEnabled, testMaxAmount: Number(form.testMaxAmount) }),
    onSuccess: async () => { setDraft(null); toast.success('Đã lưu cấu hình chi hộ.'); await client.invalidateQueries({ queryKey: ['admin', 'subscriptions'] }); },
  });
  return <Panel icon={Wallet} title="Kênh chi hộ hoàn tiền gói">
    <div className="space-y-4 p-4">
      <QueryState query={settings}>{form && <Form className="space-y-3" onSubmit={(e) => { e.preventDefault(); if (!save.isPending) save.mutate(); }}>
        <p className="text-sm">Sau khi Admin duyệt hoàn tiền gói, RETRACK chuyển tiền tới tài khoản ngân hàng đã duyệt của chủ kho qua kênh này. Mô phỏng không chạm tiền thật. payOS cần khóa kênh chi riêng (PayOSPayout__*) và số dư đã nạp.</p>
        <fieldset className="grid gap-3 sm:grid-cols-3" disabled={save.isPending}>
          <label className="block text-sm">Nhà cung cấp<Select className={inputClass} value={form.provider} onChange={(e) => setDraft({ ...form, provider: e.target.value })}>
            <option value="SIMULATED">Mô phỏng (demo)</option><option value="PAYOS" disabled={!settings.data.payOsConfigured}>payOS{settings.data.payOsConfigured ? '' : ' (chưa có khóa)'}</option></Select></label>
          <label className="flex items-center gap-2 pt-6 text-sm"><Input type="checkbox" checked={form.testEnabled} onChange={(e) => setDraft({ ...form, testEnabled: e.target.checked })} />Cho phép chuyển thử</label>
          <label className="block text-sm">Chuyển thử tối đa (₫)<Input currency type="number" min="1000" max="100000" step="1" className={inputClass} value={form.testMaxAmount} onChange={(e) => setDraft({ ...form, testMaxAmount: e.target.value })} /></label>
        </fieldset>
        <MutationError mutation={save} />
        <button className={buttonClass} disabled={save.isPending || !draft}>Lưu cấu hình chi hộ</button>
      </Form>}</QueryState>
      <QueryState query={balance}>{balance.data && <p className="text-sm">Số dư tài khoản chi ({balance.data.provider === 'PAYOS' ? 'payOS' : 'mô phỏng'}): <strong>{balance.data.balance != null ? formatCurrency(Number(balance.data.balance)) : '—'}</strong>{balance.data.error && <span className="text-d-error"> · {balance.data.error}</span>}</p>}</QueryState>
      {settings.data && <details className="rounded-xl border border-d-border-subtle p-3"><summary className="flex min-h-11 cursor-pointer items-center gap-2 font-semibold"><Send size={16} aria-hidden="true" />Chuyển thử</summary><div className="pt-3"><TestTransfer settings={settings.data} /></div></details>}
    </div>
  </Panel>;
}

function OwnerBankReview({ userId, onClose }) {
  const client = useQueryClient();
  const detail = useQuery({ queryKey: ['admin', 'subscriptions', 'owner-bank', userId], queryFn: async () => (await api.get(`/admin/subscriptions/owner-banks/${userId}`)).data.data });
  const [checked, setChecked] = useState(false);
  const [reason, setReason] = useState('');
  const done = async (res) => { toast.success(res.data.message); await client.invalidateQueries({ queryKey: ['admin', 'subscriptions'] }); onClose(); };
  const verify = useMutation({ mutationFn: () => api.post(`/admin/subscriptions/owner-banks/${userId}/verify`, { expectedAccountNumber: detail.data.accountNumber }), onSuccess: done });
  const reject = useMutation({ mutationFn: () => api.post(`/admin/subscriptions/owner-banks/${userId}/reject`, { expectedAccountNumber: detail.data.accountNumber, reason: reason.trim() }), onSuccess: done });
  const busy = verify.isPending || reject.isPending;
  const d = detail.data;
  return <Dialog icon={Landmark} title="Duyệt tài khoản ngân hàng chủ kho" busy={busy} onClose={onClose}>
    <QueryState query={detail}>{d && <div className="space-y-3 text-sm">
      <p>Chủ kho <strong>{d.fullName}</strong>{d.email && <> · {d.email}</>}</p>
      <div className="rounded-xl bg-d-surface-container-low p-3">
        <p>Ngân hàng: <strong>{d.bankName}</strong> (BIN {d.bankBin})</p>
        <p>Số tài khoản: <strong>{d.accountNumber}</strong></p>
        <p>Chủ tài khoản: <strong>{d.accountName}</strong></p>
        <p className="mt-1 text-xs">{d.nameMatchesFullName ? 'Tên chủ tài khoản khớp họ tên hồ sơ (chỉ là gợi ý).' : 'Tên chủ tài khoản KHÁC họ tên hồ sơ, cần đối chiếu kỹ.'}</p>
      </div>
      <p>Trạng thái: <Badge tone={bankStatusMeta(d.status).tone}>{bankStatusMeta(d.status).label}</Badge>{d.changedAt && <> · đổi lúc {formatDate(d.changedAt)}</>}</p>
      <label className="flex gap-2"><Input type="checkbox" checked={checked} disabled={busy} onChange={(e) => setChecked(e.target.checked)} />Tôi đã đối chiếu số tài khoản và tên chủ tài khoản với chứng từ của chủ kho.</label>
      <MutationError mutation={verify} />
      <button type="button" className={buttonClass} disabled={busy || !checked || d.status === 'INCOMPLETE'} onClick={() => verify.mutate()}>Duyệt tài khoản</button>
      <details><summary className="min-h-11 cursor-pointer py-3 text-d-primary">Từ chối tài khoản</summary>
        <label className="block">Lý do (5–255 ký tự, gửi cho chủ kho)<Textarea rows={2} maxLength={255} className={inputClass} disabled={busy} value={reason} onChange={(e) => setReason(e.target.value)} /></label>
        <MutationError mutation={reject} />
        <button type="button" className="mt-3 min-h-11 rounded-full border border-d-error/40 bg-white px-5 text-sm font-semibold text-d-error disabled:opacity-50" disabled={busy || reason.trim().length < 5} onClick={() => reject.mutate()}>Từ chối</button>
      </details>
    </div>}</QueryState>
  </Dialog>;
}

/** Danh sách tài khoản ngân hàng của chủ kho để Admin duyệt/từ chối (số tài khoản che; mở chi tiết mới thấy đầy đủ). */
export function OwnerBanksPanel() {
  const [page, setPage] = useState(1);
  const [status, setStatus] = useState('PENDING_VERIFICATION');
  const [selected, setSelected] = useState(null);
  const q = useQuery({ queryKey: ['admin', 'subscriptions', 'owner-banks', page, status],
    queryFn: async () => (await api.get('/admin/subscriptions/owner-banks', { params: { page, pageSize: 20, status } })).data.data });
  return <Panel icon={Landmark} title="Tài khoản ngân hàng chủ kho" toolbar={<label className="text-sm">Trạng thái<Select className={inputClass} value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}>
    <option value="">Tất cả</option>{['PENDING_VERIFICATION', 'VERIFIED', 'REJECTED'].map((k) => <option key={k} value={k}>{BANK_STATUS[k].label}</option>)}</Select></label>}>
    <QueryState query={q}><div className="overflow-x-auto"><table className="w-full min-w-[680px] text-left text-sm"><thead><tr>{['Chủ kho', 'Ngân hàng', 'Tài khoản', 'Trạng thái', 'Thao tác'].map((x) => <th key={x} className="p-4">{x}</th>)}</tr></thead>
      <tbody>{q.data?.items.map((u) => <tr key={u.userId} className="border-t border-d-border-subtle">
        <td className="p-4"><strong>{u.fullName}</strong><p className="text-xs text-d-on-surface-variant">{u.email}</p></td>
        <td className="p-4">{u.bankName}</td><td className="p-4">{u.accountNumberMasked} · {u.accountName}</td>
        <td className="p-4"><Badge tone={bankStatusMeta(u.status).tone}>{bankStatusMeta(u.status).label}</Badge></td>
        <td className="p-4"><button type="button" className={secondaryButtonClass} onClick={() => setSelected(u.userId)}>Xem và duyệt</button></td>
      </tr>)}</tbody></table>{q.data?.items.length === 0 && <p className="p-5">Không có tài khoản ở trạng thái này.</p>}</div>
      <div className="p-4"><Pager page={page} setPage={setPage} total={q.data?.totalCount} /></div></QueryState>
    {selected && <OwnerBankReview userId={selected} onClose={() => setSelected(null)} />}
  </Panel>;
}

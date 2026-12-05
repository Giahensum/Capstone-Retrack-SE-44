import { useEffect, useState } from 'react';
import { Download, Eye, FileText } from 'lucide-react';
import api from '@/lib/axios';
import { Dialog, buttonClass } from './DepotUI';
import { documentKinds, documentSize } from './VerificationUploadForm';

// previewPdf: Trung tâm xác minh của Admin xem PDF ngay; mặc định tắt nên giao diện Chủ kho không đổi.
export default function VerificationDocument({ file, previewPdf = false }) {
  const [busy, setBusy] = useState(false), [error, setError] = useState(''), [preview, setPreview] = useState(null);
  useEffect(() => () => { if (preview) URL.revokeObjectURL(preview); }, [preview]);
  const load = async (show) => {
    setBusy(true); setError('');
    try {
      const response = await api.get('/depot/verifications/documents/' + file.id, { responseType: 'blob' });
      // Xem trước ép đúng loại đã khai báo (chỉ PDF/ảnh), không để trình duyệt tự suy diễn.
      const url = URL.createObjectURL(show ? new Blob([response.data], { type: file.contentType }) : response.data);
      if (show) setPreview(url);
      else {
        const link = document.createElement('a'); link.href = url; link.download = file.name; link.click();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
      }
    } catch (failure) { setError(failure.response?.status === 429 ? 'Bạn tải hồ sơ quá nhanh. Hãy chờ một phút rồi thử lại.' : 'Không tải được hồ sơ. Hãy kiểm tra quyền truy cập hoặc thử lại.'); }
    finally { setBusy(false); }
  };
  const image = ['image/png', 'image/jpeg'].includes(file.contentType);
  const pdf = previewPdf && file.contentType === 'application/pdf';
  return <div className="min-w-0 rounded-xl border border-d-border-subtle bg-d-surface p-3 space-y-2 flex-1 basis-64">
    <div className="flex gap-2 items-start"><FileText size={18} className="shrink-0 text-d-primary mt-1" aria-hidden="true" />
      <div className="min-w-0"><p className="font-medium break-all">{file.name}</p><p className="text-xs text-d-on-surface-variant">{documentKinds[file.kind] ?? documentKinds.LEGACY} · {documentSize(file.size)}</p></div>
    </div>
    <p className="text-xs text-d-on-surface-variant">{file.scanStatus === 'CLEAN'
      ? 'Đã quét mã độc' + (file.scannedAt ? ' · ' + new Date(file.scannedAt).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' }) : '')
      : 'Chưa quét mã độc · không coi chữ ký định dạng là kết quả an toàn'}</p>
    <div className="flex flex-wrap gap-2">
      {(image || pdf) && <button type="button" className={buttonClass} disabled={busy} onClick={() => load(true)} aria-label={'Xem ' + file.name}><Eye size={16} aria-hidden="true" />{pdf ? 'Xem PDF' : 'Xem ảnh'}</button>}
      <button type="button" className="inline-flex items-center justify-center gap-2 rounded-full font-semibold transition active:scale-[.98] disabled:pointer-events-none disabled:opacity-50 outline-none focus-visible:ring-2 focus-visible:ring-d-primary/30 focus-visible:ring-offset-1 min-h-11 px-5 py-2 text-sm border border-d-border-subtle bg-white text-d-on-surface hover:bg-d-surface-container"
        disabled={busy} onClick={() => load(false)} aria-label={'Tải ' + file.name}><Download size={16} aria-hidden="true" />{busy ? 'Đang tải…' : 'Tải tệp'}</button>
    </div>
    {error && <p role="alert" className="text-sm text-d-error">{error}</p>}
    {preview && <Dialog title={file.name} wide onClose={() => setPreview(null)}>
      <p className="text-sm text-d-on-surface-variant mb-3">{documentKinds[file.kind] ?? documentKinds.LEGACY} · Chỉ chủ kho và Admin được truy cập.</p>
      {pdf
        ? <iframe src={preview} title={file.name} className="h-[60vh] w-full rounded-xl border border-d-border-subtle bg-white" />
        : <img src={preview} alt={file.name} className="w-full max-h-[60vh] object-contain rounded-xl bg-white" />}
    </Dialog>}
  </div>;
}

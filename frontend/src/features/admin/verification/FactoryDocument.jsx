import { useEffect, useState } from 'react';
import { Download, Eye, FileText } from 'lucide-react';
import Modal from '@/components/ui/Modal';
import { Button } from '../components/AdminUI';
import { downloadFactoryAttachment } from '@/features/factory/workspace/data/factoryApi';
import { verificationApi } from './verificationApi';

const PREVIEWABLE = ['application/pdf', 'image/png', 'image/jpeg'];

export default function FactoryDocument({ file }) {
  const [busy, setBusy] = useState(false), [error, setError] = useState(''), [preview, setPreview] = useState(null);
  useEffect(() => () => { if (preview) URL.revokeObjectURL(preview.url); }, [preview]);
  const internal = file.url.startsWith('/api/factory/attachments/');
  // Liên kết cũ bên ngoài chỉ mở khi là http(s).
  const openable = internal || /^https?:\/\//i.test(file.url);

  const run = async (action) => {
    setBusy(true); setError('');
    try { await action(); }
    catch (failure) { setError(failure.response?.status === 429 ? 'Bạn tải hồ sơ quá nhanh. Hãy chờ một phút rồi thử lại.' : 'Không mở được tệp hồ sơ. Hãy thử lại.'); }
    finally { setBusy(false); }
  };
  const view = () => run(async () => {
    const blob = await verificationApi.factoryFile(file.url);
    if (!PREVIEWABLE.includes(blob.type)) { setError('Định dạng này không xem trực tiếp được. Hãy tải tệp về.'); return; }
    setPreview({ url: URL.createObjectURL(blob), pdf: blob.type === 'application/pdf' });
  });

  return (
    <div className="min-w-0 space-y-2 rounded-xl border border-d-border-subtle bg-d-surface p-3">
      <p className="flex items-center gap-2 font-medium"><FileText size={18} className="shrink-0 text-d-primary" aria-hidden="true" />{file.name}</p>
      {openable ? (
        <div className="flex flex-wrap gap-2">
          {internal && <Button size="sm" icon={Eye} disabled={busy} onClick={view} aria-label={`Xem ${file.name}`}>Xem</Button>}
          <Button size="sm" variant="secondary" icon={Download} loading={busy} onClick={() => run(() => downloadFactoryAttachment(file.url, file.fileName))} aria-label={`Tải ${file.name}`}>Tải tệp</Button>
        </div>
      ) : <p className="text-sm text-d-error">Liên kết tệp không hợp lệ.</p>}
      {error && <p role="alert" className="text-sm text-d-error">{error}</p>}
      {preview && (
        <Modal icon={FileText} size="xl" title={file.name} subtitle="Chỉ nhà máy và Admin được truy cập." onClose={() => setPreview(null)}>
          {preview.pdf
            ? <iframe src={preview.url} title={file.name} className="h-[60vh] w-full rounded-xl border border-d-border-subtle bg-white" />
            : <img src={preview.url} alt={file.name} className="max-h-[60vh] w-full rounded-xl bg-white object-contain" />}
        </Modal>
      )}
    </div>
  );
}

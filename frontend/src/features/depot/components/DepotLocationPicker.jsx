import { lazy, Suspense, useEffect, useRef, useState } from 'react';
import { MapPin, Navigation, Loader2 } from 'lucide-react';
import { Input } from '@/components/forms/ValidatedForm';
import { inputClass, secondaryButtonClass } from './DepotUI';

import { dispatchPoint as locationPoint } from '../dispatch/dispatchPresentation';

const LocationMap = lazy(() => import('./DepotLocationMap'));

export default function DepotLocationPicker({ latitude, longitude, onChange, disabled, onLocatingChange, needsReview }) {
  const [locating, setLocating] = useState(false), [error, setError] = useState(''), [accuracy, setAccuracy] = useState(null);
  const request = useRef(0);
  useEffect(() => () => { request.current++; }, []);
  const position = locationPoint(latitude, longitude);
  const select = coordinates => { setError(''); setAccuracy(null); onChange(coordinates); };
  const locate = () => {
    setError(''); setAccuracy(null);
    if (!window.isSecureContext) { setError('Trình duyệt cần HTTPS hoặc localhost để lấy vị trí. Bạn vẫn có thể chọn trên bản đồ.'); return; }
    if (!navigator.geolocation) { setError('Thiết bị chưa hỗ trợ lấy vị trí. Hãy chọn trên bản đồ.'); return; }
    const current = ++request.current;
    setLocating(true); onLocatingChange(true);
    const finish = () => { setLocating(false); onLocatingChange(false); };
    try { navigator.geolocation.getCurrentPosition(result => {
      if (request.current !== current) return;
      const { latitude: lat, longitude: lng, accuracy: metres } = result.coords;
      if (!locationPoint(lat, lng)) setError('Thiết bị trả vị trí không hợp lệ. Hãy chọn lại trên bản đồ.');
      else { onChange({ latitude: lat, longitude: lng }); setAccuracy(metres); }
      finish();
    }, result => {
      if (request.current !== current) return;
      setError(({ 1: 'Bạn chưa cấp quyền vị trí. Cho phép trong trình duyệt hoặc chọn trên bản đồ.', 2: 'Chưa xác định được vị trí thiết bị. Hãy chọn trên bản đồ.', 3: 'Lấy vị trí quá lâu. Thử lại hoặc chọn trên bản đồ.' })[result.code] ?? 'Không lấy được vị trí. Hãy thử lại hoặc chọn trên bản đồ.');
      finish();
    }, { enableHighAccuracy: true, timeout: 10000, maximumAge: 0 }); }
    catch { setError('Trình duyệt chặn lấy vị trí. Hãy chọn trên bản đồ.'); finish(); }
  };
  const busy = disabled || locating;
  return <section aria-label="Vị trí kho vựa" className="space-y-3 rounded-2xl border border-d-border-subtle bg-white p-4">
    <h3 className="flex items-center gap-2 font-semibold text-d-primary"><MapPin size={18} />Vị trí kho trên bản đồ</h3>
    <p className="text-sm text-d-on-surface-variant">Bấm đúng vị trí kho trên bản đồ. Chỉ lấy vị trí hiện tại khi bạn đang ở kho; địa chỉ ở trên vẫn giữ nguyên.</p>
    <button type="button" className={secondaryButtonClass} disabled={busy} onClick={locate}>{locating ? <Loader2 className="animate-spin" size={17} /> : <Navigation size={17} />}{locating ? 'Đang lấy vị trí…' : 'Lấy vị trí hiện tại'}</button>
    {error && <p role="alert" className="text-sm text-d-error">{error}</p>}
    {needsReview && <p role="status" className="rounded-xl bg-d-surface-accent p-3 text-sm">Địa chỉ đã thay đổi. Hãy chọn lại vị trí hoặc xác nhận giữ ghim hiện tại trước khi lưu.</p>}
    <Suspense fallback={<p role="status" className="text-sm">Đang tải bản đồ…</p>}><LocationMap position={position} onSelect={select} disabled={busy} /></Suspense>
    <p role="status" className="text-sm">{position ? 'Đã ghim vị trí kho. Kiểm tra ghim khớp với địa chỉ trước khi lưu.' : 'Chưa ghim vị trí. Tâm bản đồ mặc định không được lưu thành vị trí kho.'}</p>
    {Number.isFinite(accuracy) && <p className="text-xs text-d-on-surface-variant">Sai số thiết bị khoảng {Math.ceil(accuracy)} m. {accuracy > 100 ? 'Vị trí có thể chưa sát kho; hãy chỉnh ghim trên bản đồ.' : 'Có thể bấm bản đồ để chỉnh ghim.'}</p>}
    {needsReview && position && <button type="button" className={secondaryButtonClass} disabled={busy} onClick={() => select({ latitude: position[0], longitude: position[1] })}>Giữ ghim hiện tại cho địa chỉ này</button>}
    <details className="text-sm"><summary className="min-h-11 cursor-pointer py-3 font-semibold text-d-primary">Tọa độ chi tiết (tùy chọn)</summary>
      <div className="grid gap-3 sm:grid-cols-2">{[['latitude', 'Vĩ độ', latitude, -90, 90], ['longitude', 'Kinh độ', longitude, -180, 180]].map(([name, label, value, min, max]) => <label key={name}>{label}<Input name={name} type="number" step="any" min={min} max={max} value={value ?? ''} disabled={busy} className={inputClass} onChange={e => select({ latitude, longitude, [name]: e.target.value })} /></label>)}</div>
      <p className="mt-2 text-xs text-d-on-surface-variant">Vĩ độ và kinh độ là tọa độ ghim, dùng tính khoảng cách và vận chuyển. Nếu nhập tay, cần đủ cả hai.</p>
    </details>
  </section>;
}

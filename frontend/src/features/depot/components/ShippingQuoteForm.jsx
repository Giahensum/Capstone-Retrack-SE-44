import { useMemo, useState } from 'react';
import { Select } from '@/components/forms/ValidatedForm';
import { useDepotQuery, useDepotMutation, money, number } from '../depotApi';
import { MutationError, inputClass, secondaryButtonClass } from './DepotUI';

export default function ShippingQuoteForm({ factoryId, materialType, weightKg, method, onQuote }) {
  const [quote, setQuote] = useState(null);
  const [chosenService, setChosenService] = useState('');
  const servicesQuery = useDepotQuery('shipping/services', { deliveryType: 'TRUCK' }, true);
  const request = useDepotMutation('post', 'shipping/quotes');

  const weight = Number(weightKg) || 0;
  const vehicles = useMemo(() => servicesQuery.data?.vehicles ?? [], [servicesQuery.data]);
  const defaultService = servicesQuery.data?.defaultServiceType ?? '';

  const isFit = (vehicle) => !weight || !vehicle.maxWeightKg || vehicle.maxWeightKg >= weight;
  const recommendedId = useMemo(() => {
    const suitable = vehicles.filter(isFit);
    if (suitable.length === 0) return defaultService;
    if (weight > 0) return suitable[0].id;
    return suitable.some(v => v.id === defaultService) ? defaultService : suitable[0].id;
  }, [vehicles, weight, defaultService]);

  const activeService = useMemo(() => {
    if (chosenService && vehicles.some(v => v.id === chosenService && isFit(v))) return chosenService;
    return recommendedId;
  }, [chosenService, vehicles, recommendedId, weight]);

  const activeVehicle = vehicles.find(v => v.id === activeService);
  const quoteVehicleName = vehicles.find(v => v.id === quote?.serviceType)?.name ?? quote?.serviceType;
  const noFitVehicle = vehicles.length > 0 && weight > 0 && !vehicles.some(isFit);

  return <section className="rounded-xl border border-d-border-subtle p-4 space-y-2 sm:col-span-2" aria-label="Báo giá vận chuyển">
    <p className="font-semibold text-d-primary">Báo giá vận chuyển</p>
    <p className="text-sm text-d-on-surface-variant">Giá tham khảo theo tuyến kho → nhà máy và loại xe bạn chọn. Lấy lại báo giá trước khi đặt xe nếu đã hết hạn.</p>
    {servicesQuery.isLoading && <p className="text-sm text-d-on-surface-variant">Đang tải danh sách loại xe vận chuyển…</p>}
    {vehicles.length > 0 && <label className="block text-sm">Loại xe vận chuyển
      <Select
        className={inputClass}
        value={activeService}
        disabled={request.isPending || noFitVehicle}
        onChange={e => {
          setChosenService(e.target.value);
          setQuote(null);
          onQuote?.(null);
        }}
      >
        {vehicles.map(v => {
          const fit = isFit(v);
          return <option key={v.id} value={v.id} disabled={!fit}>
            {v.name}{!fit ? ' (không đủ tải)' : ''}
          </option>;
        })}
      </Select>
    </label>}
    {noFitVehicle && <p role="alert" className="text-sm text-red-700">Khối lượng {number(weight)} kg vượt tải trọng tối đa của các loại xe hiện có. Hãy chia nhỏ lô hàng hoặc dùng xe tải của kho.</p>}
    <button
      type="button"
      className={secondaryButtonClass}
      disabled={!factoryId || !(weight > 0) || !materialType || request.isPending || noFitVehicle || (vehicles.length > 0 && !activeService)}
      onClick={async () => {
        try {
          const response = await request.mutateAsync({
            body: { factoryId, materialType, weightKg: weight, method, serviceType: activeService || null }
          });
          const value = response.data.data;
          setQuote(value);
          onQuote?.(value);
        } catch { /* MutationError hiển thị lỗi từ backend. */ }
      }}
    >
      {request.isPending ? 'Đang lấy báo giá…' : 'Lấy báo giá vận chuyển'}
    </button>
    {!factoryId && <p className="text-sm">Chọn nhà máy để xác định tuyến giao hàng. Lô công khai có thể báo giá sau khi nhà máy nhận.</p>}
    <MutationError mutation={request} />
    {quote && <dl className="grid sm:grid-cols-2 gap-2 text-sm" aria-live="polite">
      {(quoteVehicleName || activeVehicle?.name) && <div className="sm:col-span-2"><dt>Loại xe áp dụng</dt><dd className="font-semibold">{quoteVehicleName || activeVehicle?.name} {quote.serviceType ? `(${quote.serviceType})` : ''}</dd></div>}
      <div><dt>Giá thuê ngoài tham khảo</dt><dd className="font-bold">{money(quote.amount)}</dd></div>
      <div><dt>Khoảng cách tham khảo</dt><dd>{number(quote.distanceKm)} km</dd></div>
      <div><dt>Hệ số {method === 'INTERNAL' ? 'xe kho' : 'thuê ngoài'}</dt><dd>{number(quote.factor * 100)}%</dd></div>
      <div><dt>Chi phí vận chuyển dự kiến</dt><dd className="font-bold">{money(quote.estimatedCost)}</dd></div>
      <div className="sm:col-span-2"><dt>Hiệu lực báo giá</dt><dd>{new Date(quote.expiresAt).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' })}</dd></div>
    </dl>}
  </section>;
}

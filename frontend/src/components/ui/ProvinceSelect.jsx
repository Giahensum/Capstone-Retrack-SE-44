import { useId } from 'react';
import { useQuery } from '@tanstack/react-query';
import { fetchProvinces } from '@/lib/vnAdministrative';
import { Select } from '@/components/forms/ValidatedForm';

export default function ProvinceSelect({ value, onChange, required = false, className = '', label = 'Tỉnh/thành phố' }) {
  const id = useId();
  const query = useQuery({ queryKey: ['vn-provinces'], queryFn: ({ signal }) => fetchProvinces(signal), staleTime: Infinity });
  return <label htmlFor={id} className="block">{label}
    <Select id={id} aria-label={label} required={required} className={className} value={value ?? ''} onChange={e => onChange(e.target.value)}>
      <option value="">{required ? 'Chọn tỉnh/thành phố' : 'Toàn quốc'}</option>
      {query.data?.map(p => <option key={p.code} value={p.code}>{p.name}</option>)}
    </Select>
    {query.isPending && <span role="status" className="block text-xs mt-1">Đang tải tỉnh/thành…</span>}
    {query.isError && <span role="alert" className="block text-xs mt-1">Chưa tải được tỉnh/thành. <button type="button" className="underline" onClick={() => query.refetch()}>Thử lại</button></span>}
  </label>;
}

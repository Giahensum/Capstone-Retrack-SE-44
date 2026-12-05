import { BadgeCheck, Factory, FileSignature, Lock } from 'lucide-react';
import { Badge, DetailList, Td } from '../components/AdminUI';
import DirectoryScreen from '../directory/DirectoryScreen';
import { CountGrid, DrawerSection } from '../directory/DirectoryDrawer';
import { factoryDirectoryApi } from '../directory/directoryApi';
import { formatDay } from '../directory/directoryView';
import { MATERIAL_TYPE_LABEL } from '@/lib/utils';

const stats = (s) => [
  { label: 'Tổng nhà máy', icon: Factory, value: s?.total },
  { label: 'Đã xác minh', icon: BadgeCheck, tone: 'teal', value: s?.verified, hint: s && `${s.pendingVerification} hồ sơ chờ duyệt` },
  { label: 'Hợp đồng đang hiệu lực', icon: FileSignature, tone: 'amber', value: s?.activeContracts },
  { label: 'Nhà máy có chủ bị khóa', icon: Lock, tone: 'red', value: s?.lockedOwner },
];

const weight = (kg) => (kg > 0 ? `${Number(kg).toLocaleString('vi-VN')} kg/tháng` : 'Chưa khai báo');

function Materials({ items }) {
  if (!items.length) return <span className="text-d-on-surface-variant">—</span>;
  return <div className="flex max-w-56 flex-wrap gap-1">{items.map((m) => <Badge key={m}>{MATERIAL_TYPE_LABEL[m] ?? m}</Badge>)}</div>;
}

export default function FactoryDirectory() {
  return (
    <DirectoryScreen
      kind="factory" api={factoryDirectoryApi} icon={Factory} crumb="Nhà máy" title="Quản lý nhà máy"
      description="Tra cứu chủ nhà máy, xác minh, vật liệu nhận, hợp đồng và khóa hoặc mở tài khoản chủ nhà máy."
      searchPlaceholder="Tên nhà máy, chủ, số điện thoại…" emptyTitle="Chưa có nhà máy nào" stats={stats}
      columns={['Nhà máy', 'Chủ nhà máy', 'Xác minh', 'Vật liệu và công suất', 'Đối tác', 'Tài khoản chủ']}
      renderRow={(row) => (
        <>
          <Td><Materials items={row.acceptedMaterials} /><p className="mt-1 text-xs text-d-on-surface-variant">{weight(row.capacityKgPerMonth)}</p></Td>
          <Td className="whitespace-nowrap"><p className="font-semibold">{row.depotPartnerCount} vựa</p><p className="text-xs text-d-on-surface-variant">{row.activeContractCount} hợp đồng hiệu lực</p></Td>
        </>
      )}
      renderDetail={(d) => (
        <>
          <DrawerSection icon={Factory} title="Thông tin nhà máy">
            <DetailList rows={[
              { label: 'Mã số thuế', value: d.taxCode || '—' }, { label: 'SĐT liên hệ', value: d.contactPhone || '—' },
              { label: 'Khu công nghiệp', value: d.industrialZone || '—' }, { label: 'Đánh giá', value: d.rating },
              { label: 'Ngày tạo', value: formatDay(d.createdAt) },
              { label: 'Giấy phép kinh doanh', value: d.hasBusinessLicense ? 'Đã nộp' : 'Chưa có' },
              { label: 'Giấy phép môi trường', value: d.hasEnvironmentalLicense ? 'Đã nộp' : 'Chưa có' },
            ]} />
          </DrawerSection>
          <DrawerSection title="Năng lực thu mua">
            <Materials items={d.acceptedMaterials} />
            <div className="mt-3">
              <DetailList rows={[{ label: 'Công suất', value: weight(d.capacityKgPerMonth) }, { label: 'Độ tinh khiết tối thiểu', value: `${d.minimumPurityPercent}%` }]} />
            </div>
          </DrawerSection>
          <DrawerSection title="Đối tác và đơn hàng">
            <CountGrid items={[
              ['Vựa đối tác', d.depotPartnerCount], ['Hợp đồng hiệu lực', d.activeContractCount],
              [`Lô gắn nhà máy (${d.recentWindowDays} ngày)`, d.recentBatchCount], ['Lô đang xử lý', d.openBatchCount],
            ]} />
          </DrawerSection>
        </>
      )}
    />
  );
}

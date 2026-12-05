import { BadgeCheck, CreditCard, Info, Lock, Warehouse } from 'lucide-react';
import { Badge, DetailList, Notice, Td } from '../components/AdminUI';
import DirectoryScreen from '../directory/DirectoryScreen';
import { CountGrid, DrawerSection } from '../directory/DirectoryDrawer';
import { depotDirectoryApi } from '../directory/directoryApi';
import { SUBSCRIPTION, formatDay, subscriptionMeta } from '../directory/directoryView';

const SUBSCRIPTION_FILTER = {
  key: 'subscription', label: 'Lọc theo gói dịch vụ',
  options: [['', 'Mọi trạng thái gói'], ['ACTIVE', 'Đang dùng (còn trên 7 ngày)'], ['EXPIRING', 'Sắp hết hạn (trong 7 ngày)'], ['EXPIRED', 'Hết hạn'], ['NONE', 'Chưa mua']],
};

const stats = (s) => [
  { label: 'Tổng kho vựa', icon: Warehouse, value: s?.total },
  { label: 'Đã xác minh', icon: BadgeCheck, tone: 'teal', value: s?.verified, hint: s && `${s.pendingVerification} hồ sơ chờ duyệt` },
  { label: 'Gói đang còn hạn', icon: CreditCard, tone: 'amber', value: s && s.subscriptionActive + s.subscriptionExpiring,
    hint: s && `${s.subscriptionExpiring} sắp hết hạn trong 7 ngày` },
  { label: 'Kho có chủ bị khóa', icon: Lock, tone: 'red', value: s?.lockedOwner },
];

function SubscriptionOverview({ summary }) {
  const counts = { ACTIVE: summary.subscriptionActive, EXPIRING: summary.subscriptionExpiring, EXPIRED: summary.subscriptionExpired, NONE: summary.subscriptionNone };
  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center gap-2" aria-label="Số kho theo trạng thái gói">
        {Object.entries(SUBSCRIPTION).map(([key, meta]) => <Badge key={key} tone={meta.tone}>{meta.label}: {counts[key]}</Badge>)}
      </div>
      {!summary.subscriptionEnabled && <Notice icon={Info}>Gói quản lý kho đang tắt: kho không bị chặn tính năng dù chưa mua hoặc hết hạn.</Notice>}
    </div>
  );
}

function SubscriptionCell({ status, isTrial, until }) {
  const meta = subscriptionMeta(status, isTrial);
  return (
    <>
      <Badge tone={meta.tone}>{meta.label}</Badge>
      {until && <p className="mt-1 whitespace-nowrap text-xs text-d-on-surface-variant">Hạn {formatDay(until)}</p>}
    </>
  );
}

export default function DepotDirectory() {
  return (
    <DirectoryScreen
      kind="depot" api={depotDirectoryApi} icon={Warehouse} crumb="Kho vựa" title="Quản lý kho vựa"
      description="Tra cứu chủ kho, tình trạng xác minh, gói dịch vụ và khóa hoặc mở tài khoản chủ kho."
      searchPlaceholder="Tên kho, chủ kho, số điện thoại…" emptyTitle="Chưa có kho vựa nào"
      extraFilters={[SUBSCRIPTION_FILTER]} stats={stats}
      notice={(s) => <SubscriptionOverview summary={s} />}
      columns={['Kho vựa', 'Chủ kho', 'Xác minh', 'Gói dịch vụ', 'Tài khoản chủ']}
      renderRow={(row) => <Td><SubscriptionCell status={row.subscriptionStatus} isTrial={row.isTrial} until={row.accessUntil} /></Td>}
      renderDetail={(d) => (
        <>
          <DrawerSection icon={Warehouse} title="Thông tin kho">
            <DetailList rows={[
              { label: 'Mã số thuế', value: d.taxCode || '—' }, { label: 'SĐT liên hệ kho', value: d.contactPhone || '—' },
              { label: 'Đánh giá', value: d.rating }, { label: 'Ngày tạo', value: formatDay(d.createdAt) },
              { label: 'Mô tả', value: d.description || '—' },
            ]} />
          </DrawerSection>
          <DrawerSection icon={CreditCard} title="Gói dịch vụ"
            action={<Badge tone={subscriptionMeta(d.subscription.status).tone}>{subscriptionMeta(d.subscription.status, d.subscription.isTrial).label}</Badge>}>
            <DetailList rows={[
              { label: 'Kỳ hiện tại', value: d.subscription.periodStart ? `${formatDay(d.subscription.periodStart)} đến ${formatDay(d.subscription.periodEnd)}` : 'Không có kỳ đang chạy' },
              { label: 'Hạn dùng xa nhất', value: formatDay(d.subscription.accessUntil) },
            ]} />
          </DrawerSection>
          <DrawerSection title="Quy mô và đối tác">
            <CountGrid items={[
              ['Nhân viên thu gom', d.activeEmployeeCount], ['Tài xế', d.activeDriverCount],
              ['Nhà máy đối tác', d.factoryPartnerCount], ['Hợp đồng hiệu lực', d.activeContractCount],
            ]} />
          </DrawerSection>
          <DrawerSection title="Đơn hàng">
            <CountGrid items={[
              [`Đơn thu gom (${d.recentWindowDays} ngày)`, d.recentPickupCount], [`Lô tạo mới (${d.recentWindowDays} ngày)`, d.recentBatchCount],
              ['Đơn thu gom chưa kết thúc', d.openPickupCount], ['Lô đang xử lý', d.openBatchCount],
            ]} />
          </DrawerSection>
        </>
      )}
    />
  );
}

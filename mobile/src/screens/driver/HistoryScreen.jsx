import { useCallback, useState } from "react";
import { Pressable, RefreshControl, Text, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import Screen from "../../components/common/Screen";
import Button from "../../components/common/Button";
import { EmptyState, FadeInView, FilterDropdown, PaginationBar, SegmentedTabs, StatusBadge } from "../../components/common/UiKit";
import ResourceState from "../../components/pickup/ResourceState";
import usePickupResource from "../../hooks/usePickupResource";
import { driverApi } from "../../api/driverApi";
import { materialLabel } from "../../helpers/collection";
import { colors, shadows, styles as s } from "../../theme";

const date = (value) => new Date(value).toLocaleString("vi-VN", { timeZone: "Asia/Ho_Chi_Minh" });
const PERIOD_OPTIONS = [
  { value: "all", label: "Toàn bộ thời gian" },
  { value: "month", label: "Tháng này" },
];
const RECEIPT_OPTIONS = [
  { value: "all", label: "Tất cả xác nhận" },
  { value: "waiting", label: "Chờ nhà máy" },
  { value: "received", label: "Nhà máy đã nhận" },
];

function StatTile({ icon, label, value }) {
  return (
    <View style={{ flex: 1, backgroundColor: colors.surface, borderRadius: 12, padding: 12, gap: 4 }}>
      <View style={[s.row, { gap: 6 }]}>
        <Feather name={icon} size={13.5} color={colors.primary} />
        <Text style={[s.muted, { fontSize: 12 }]} numberOfLines={1}>{label}</Text>
      </View>
      <Text style={{ fontFamily: "Inter_700Bold", fontSize: 16, color: colors.ink }} numberOfLines={1}>
        {value}
      </Text>
    </View>
  );
}

export default function HistoryScreen({ navigation }) {
  const [tab, setTab] = useState("history");
  const [page, setPage] = useState(1);
  const [period, setPeriod] = useState("all");
  const [receipt, setReceipt] = useState("all");

  const loader = useCallback((signal) => driverApi.history(page, period, receipt, signal), [page, period, receipt]);
  const history = usePickupResource(loader);
  const statsLoader = useCallback((signal) => driverApi.stats(signal), []);
  const stats = usePickupResource(statsLoader);
  const totalPages = history.data ? Math.max(1, Math.ceil((history.data.totalCount || 0) / (history.data.pageSize || 20))) : 1;

  return (
    <Screen
      bleedTop
      refreshControl={
        <RefreshControl
          refreshing={history.refreshing || stats.refreshing}
          onRefresh={() => {
            void history.reload(true);
            void stats.reload(true);
          }}
          colors={[colors.primary]}
        />
      }
    >
      <View
        style={{
          backgroundColor: colors.card,
          paddingHorizontal: 16,
          paddingTop: 12,
          paddingBottom: 12,
          gap: 10,
          borderBottomWidth: 1,
          borderBottomColor: colors.border,
        }}
      >
        <Text style={[s.title, { fontSize: 19 }]}>Lịch sử &amp; thống kê</Text>
        <SegmentedTabs
          value={tab}
          onChange={setTab}
          options={[
            { value: "history", label: "Lịch sử chuyến", icon: "clock" },
            { value: "stats", label: "Thống kê", icon: "bar-chart-2" },
          ]}
        />
        {tab === "history" ? (
          <View style={s.row}>
            <FilterDropdown
              label="Thời gian"
              icon="calendar"
              options={PERIOD_OPTIONS}
              value={period}
              onChange={(v) => {
                setPeriod(v);
                setPage(1);
              }}
            />
            <FilterDropdown
              label="Xác nhận"
              icon="check-circle"
              options={RECEIPT_OPTIONS}
              value={receipt}
              onChange={(v) => {
                setReceipt(v);
                setPage(1);
              }}
            />
          </View>
        ) : null}
      </View>

      <View style={{ paddingHorizontal: 16, gap: 12 }}>
        {tab === "stats" ? (
          <>
            <ResourceState loading={stats.loading} error={stats.error} retry={() => stats.reload()} />
            {!stats.loading && stats.data ? (
              <>
                {[
                  { title: "Tháng này", icon: "calendar", total: stats.data.thisMonth },
                  { title: "Toàn thời gian", icon: "award", total: stats.data.allTime },
                ].map(({ title, icon, total }, idx) => (
                  <FadeInView key={title} delay={idx * 70} style={s.card}>
                    <View style={[s.row, { justifyContent: "space-between" }]}>
                      <View style={[s.row, { gap: 8 }]}>
                        <View
                          style={{
                            width: 34,
                            height: 34,
                            borderRadius: 10,
                            backgroundColor: colors.primarySoft,
                            alignItems: "center",
                            justifyContent: "center",
                          }}
                        >
                          <Feather name={icon} size={16} color={colors.primaryDark} />
                        </View>
                        <Text style={s.sectionTitle}>{title}</Text>
                      </View>
                      <StatusBadge label={`${total.trips} chuyến`} tone="green" />
                    </View>

                    <View style={s.row}>
                      <StatTile
                        icon="package"
                        label="Khối lượng"
                        value={`${Number(total.declaredWeightKg).toLocaleString("vi-VN", { maximumFractionDigits: 2 })} kg`}
                      />
                      <StatTile
                        icon="check-circle"
                        label="Nhà máy nhận"
                        value={`${total.factoryReceived} chuyến`}
                      />
                    </View>
                  </FadeInView>
                ))}
                <Button
                  title="Xem danh sách chuyến đã giao"
                  icon="arrow-right"
                  variant="secondary"
                  onPress={() => setTab("history")}
                />
              </>
            ) : null}
          </>
        ) : (
          <>
            <ResourceState loading={history.loading} error={history.error} retry={() => history.reload()} />
            {!history.loading && history.data ? (
              <>
                {!history.data.items.length ? (
                  <EmptyState icon="truck" title="Chưa có chuyến phù hợp" subtitle="Thử đổi khoảng thời gian hoặc trạng thái xác nhận." />
                ) : (
                  history.data.items.map((job, idx) => (
                    <FadeInView
                      key={job.id}
                      delay={Math.min(idx * 35, 160)}
                      style={[
                        {
                          backgroundColor: colors.card,
                          borderRadius: 16,
                          borderWidth: 1,
                          borderColor: colors.border,
                          overflow: "hidden",
                        },
                        shadows.sm,
                      ]}
                    >
                      <View style={{ padding: 14, gap: 7 }}>
                        <View style={[s.row, { justifyContent: "space-between", alignItems: "flex-start" }]}>
                          <Text style={[s.sectionTitle, { flex: 1 }]} numberOfLines={1}>{job.batchCode || job.id}</Text>
                          <StatusBadge
                            label={job.factoryReceivedAt ? "Đã nhận hàng" : "Chờ nhà máy"}
                            tone={job.factoryReceivedAt ? "green" : "amber"}
                          />
                        </View>
                        <View style={[s.row, { gap: 7 }]}>
                          <Feather name="navigation" size={14} color={colors.primary} />
                          <Text style={[s.text, { flex: 1 }]}>{job.depotName} → {job.factoryName}</Text>
                        </View>
                        <Text style={s.muted}>{materialLabel(job.materialType)} · {job.weightKg} kg · Báo giao {date(job.deliveredAt)}</Text>
                      </View>
                      <Pressable
                        accessibilityRole="button"
                        onPress={() => navigation.navigate("Jobs", { screen: "JobDetail", params: { jobId: job.id } })}
                        style={({ pressed }) => ({
                          flexDirection: "row",
                          alignItems: "center",
                          justifyContent: "space-between",
                          paddingHorizontal: 14,
                          paddingVertical: 10,
                          backgroundColor: colors.surface,
                          borderTopWidth: 1,
                          borderTopColor: colors.border,
                          opacity: pressed ? 0.78 : 1,
                        })}
                      >
                        <Text style={{ fontFamily: "Inter_600SemiBold", fontSize: 13, color: colors.primaryDark }}>
                          Xem chi tiết &amp; bằng chứng
                        </Text>
                        <Feather name="arrow-right" size={14} color={colors.primaryDark} />
                      </Pressable>
                    </FadeInView>
                  ))
                )}
                <PaginationBar
                  page={page}
                  totalPages={totalPages}
                  total={history.data.totalCount}
                  unit="chuyến"
                  busy={history.refreshing}
                  onChange={setPage}
                />
              </>
            ) : null}
          </>
        )}
      </View>
    </Screen>
  );
}

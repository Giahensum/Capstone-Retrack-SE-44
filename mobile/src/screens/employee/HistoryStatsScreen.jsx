import { useCallback, useState } from "react";
import { Pressable, RefreshControl, Text, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import Screen from "../../components/common/Screen";
import Button from "../../components/common/Button";
import { EmptyState, FadeInView, FilterDropdown, PaginationBar, SegmentedTabs, StatusBadge } from "../../components/common/UiKit";
import ResourceState from "../../components/pickup/ResourceState";
import usePickupResource from "../../hooks/usePickupResource";
import { pickupApi } from "../../api/pickupApi";
import { money, pickupStatus } from "../../helpers/collection";
import { formatViDatetime } from "../../helpers/format";
import { colors, shadows, styles as s } from "../../theme";

const STATUS_OPTIONS = [
  { value: undefined, label: "Tất cả trạng thái" },
  { value: "SCHEDULED", label: "Chưa check-in" },
  { value: "IN_PROGRESS", label: "Đang cân" },
  { value: "WEIGHED", label: "Chờ Seller" },
  { value: "SELLER_CONFIRMED", label: "Seller đồng ý" },
  { value: "AWAITING_PAYMENT", label: "Chờ thanh toán" },
  { value: "PAYMENT_SENT", label: "Đã chuyển tiền" },
  { value: "DONE", label: "Hoàn tất" },
  { value: "CANCELLED", label: "Đã hủy" },
];

const statusTone = (st) => {
  if (st === "DONE") return "green";
  if (st === "CANCELLED") return "red";
  if (st === "IN_PROGRESS" || st === "WEIGHED" || st === "SELLER_CONFIRMED") return "blue";
  return "amber";
};

function StatTile({ icon, label, value }) {
  return (
    <View
      style={{
        flex: 1,
        backgroundColor: colors.surface,
        borderRadius: 12,
        padding: 12,
        gap: 4,
      }}
    >
      <View style={[s.row, { gap: 6 }]}>
        <Feather name={icon} size={13.5} color={colors.primary} />
        <Text style={[s.muted, { fontSize: 12 }]} numberOfLines={1}>{label}</Text>
      </View>
      <Text style={{ fontFamily: "Inter_700Bold", fontSize: 17, color: colors.ink }} numberOfLines={1}>
        {value}
      </Text>
    </View>
  );
}

export default function HistoryStatsScreen({ navigation }) {
  const [tab, setTab] = useState("history");
  const [status, setStatus] = useState(undefined);
  const [page, setPage] = useState(1);

  const loader = useCallback(
    (signal) => (tab === "stats" ? pickupApi.getStats(signal) : pickupApi.getHistory(page, status, signal)),
    [tab, page, status],
  );
  const { data, loading, refreshing, error, reload } = usePickupResource(loader);
  const totalPages = data?.totalCount != null ? Math.max(1, Math.ceil(data.totalCount / (data.pageSize || 20))) : 1;

  return (
    <Screen
      bleedTop
      refreshControl={
        <RefreshControl refreshing={refreshing} onRefresh={() => { void reload(true); }} colors={[colors.primary]} />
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
            { value: "history", label: "Lịch sử đơn", icon: "clock" },
            { value: "stats", label: "Thống kê", icon: "bar-chart-2" },
          ]}
        />
        {tab === "history" ? (
          <FilterDropdown
            label="Lọc theo trạng thái"
            icon="filter"
            options={STATUS_OPTIONS}
            value={status}
            onChange={(v) => {
              setStatus(v);
              setPage(1);
            }}
          />
        ) : null}
      </View>

      <View style={{ paddingHorizontal: 16, gap: 12 }}>
        <ResourceState loading={loading} error={error} retry={() => reload()} />

        {!loading && data ? (
          tab === "history" && data.items ? (
            <>
              {!data.items.length ? (
                <EmptyState icon="inbox" title="Chưa có đơn phù hợp" subtitle="Thử chọn trạng thái khác để xem thêm." />
              ) : (
                data.items.map((item, idx) => (
                  <FadeInView
                    key={item.id}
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
                        <Text style={[s.sectionTitle, { flex: 1 }]} numberOfLines={1}>{item.sellerName}</Text>
                        <StatusBadge label={pickupStatus(item.status)} tone={statusTone(item.status)} />
                      </View>
                      <View style={[s.row, { alignItems: "flex-start", gap: 7 }]}>
                        <Feather name="map-pin" size={14} color={colors.primary} style={{ marginTop: 3 }} />
                        <Text style={[s.text, { flex: 1 }]}>{item.address}</Text>
                      </View>
                      <View style={[s.row, { gap: 7 }]}>
                        <Feather name="calendar" size={13} color={colors.muted} />
                        <Text style={s.muted}>{formatViDatetime(item.updatedAt)}</Text>
                      </View>
                    </View>
                    <Pressable
                      accessibilityRole="button"
                      onPress={() =>
                        navigation.navigate("Pool", {
                          screen: "SubmitResult",
                          params: { pickupId: item.id },
                          initial: false,
                        })
                      }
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
                        Xem chi tiết đơn
                      </Text>
                      <Feather name="arrow-right" size={14} color={colors.primaryDark} />
                    </Pressable>
                  </FadeInView>
                ))
              )}
              <PaginationBar
                page={page}
                totalPages={totalPages}
                total={data.totalCount}
                unit="đơn"
                busy={refreshing}
                onChange={setPage}
              />
            </>
          ) : tab === "stats" && data.allTime ? (
            <>
              {[
                { title: "Tháng này", icon: "calendar", value: data.thisMonth },
                { title: "Toàn thời gian", icon: "award", value: data.allTime },
              ].map(({ title, icon, value }, idx) => {
                const avgKg = value.pickups > 0 ? Math.round((Number(value.weightKg) / value.pickups) * 10) / 10 : 0;
                return (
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
                      <StatusBadge label={`${value.pickups} đơn xong`} tone="green" />
                    </View>

                    <View style={s.row}>
                      <StatTile icon="package" label="Khối lượng" value={`${Number(value.weightKg).toLocaleString("vi-VN")} kg`} />
                      <StatTile icon="trending-up" label="TB mỗi đơn" value={`${avgKg} kg`} />
                    </View>

                    <View
                      style={{
                        backgroundColor: colors.primaryDark,
                        borderRadius: 12,
                        paddingHorizontal: 14,
                        paddingVertical: 11,
                        flexDirection: "row",
                        justifyContent: "space-between",
                        alignItems: "center",
                      }}
                    >
                      <Text style={{ fontFamily: "Inter_600SemiBold", fontSize: 13, color: "rgba(255,255,255,0.82)" }}>
                        Tổng giá trị phế liệu
                      </Text>
                      <Text style={{ fontFamily: "Inter_700Bold", fontSize: 16, color: "#FFFFFF" }}>
                        {money(value.grossAmount)}
                      </Text>
                    </View>
                  </FadeInView>
                );
              })}

              <Button
                title="Xem danh sách đơn hoàn tất"
                icon="arrow-right"
                variant="secondary"
                onPress={() => {
                  setStatus("DONE");
                  setPage(1);
                  setTab("history");
                }}
              />
            </>
          ) : null
        ) : null}
      </View>
    </Screen>
  );
}

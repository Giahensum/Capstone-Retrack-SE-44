import { useCallback, useMemo, useState } from "react";
import { FlatList, Text, View } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { useIsFocused } from "@react-navigation/native";
import Button from "../../components/common/Button";
import Screen from "../../components/common/Screen";
import { EmptyState, FilterDropdown, PaginationBar, SearchBar, SegmentedTabs } from "../../components/common/UiKit";
import DispatchAvailability from "../../components/pickup/DispatchAvailability";
import PickupCard from "../../components/pickup/PickupCard";
import PickupMap from "../../components/pickup/PickupMap";
import ResourceState from "../../components/pickup/ResourceState";
import usePickupResource from "../../hooks/usePickupResource";
import useAcceptPickup from "../../hooks/useAcceptPickup";
import useEmployeeLocation from "../../hooks/useEmployeeLocation";
import { coordinatesOf } from "../../helpers/coordinates";
import {
  SELLER_TIME_SLOTS,
  matchSellerTimeSlot,
  pickupNotStarted,
  pickupWindowClosed,
} from "../../helpers/pickupSchedule";
import { pickupApi } from "../../api/pickupApi";
import { colors, styles as s } from "../../theme";

const POOL_STATUS_FILTERS = [
  { value: "ALL", label: "Tất cả trạng thái" },
  { value: "ACTIVE_NOW", label: "Đang trong giờ" },
  { value: "UPCOMING", label: "Sắp tới giờ" },
  { value: "OVERDUE", label: "Quá khung giờ" },
];

function matchPoolStatus(pickup, filter) {
  if (filter === "ALL") return true;
  const closed = pickupWindowClosed(pickup);
  const upcoming = pickupNotStarted(pickup);
  if (filter === "OVERDUE") return closed;
  if (filter === "UPCOMING") return !closed && upcoming;
  if (filter === "ACTIVE_NOW") return !closed && !upcoming;
  return true;
}

export default function PickupPoolScreen({ navigation }) {
  const [page, setPage] = useState(1);
  const [search, setSearch] = useState("");
  const [timeSlot, setTimeSlot] = useState("ALL");
  const [poolStatus, setPoolStatus] = useState("ALL");
  const [mode, setMode] = useState("list");
  const [selectedId, setSelectedId] = useState(null);
  const focused = useIsFocused();

  const loader = useCallback((signal) => pickupApi.getPickupPool(signal, page), [page]);
  const { data, setData, loading, refreshing, error, reload } = usePickupResource(loader, 30000);
  const automatic = Boolean(data?.automatic);
  const rawPickups = useMemo(() => (Array.isArray(data) ? data : data?.items || []), [data]);

  const pickups = useMemo(() => {
    const term = search.trim().toLowerCase();
    return rawPickups.filter((p) => {
      if (!matchSellerTimeSlot(p, timeSlot)) return false;
      if (!matchPoolStatus(p, poolStatus)) return false;
      if (!term) return true;
      return (
        String(p.sellerName || "").toLowerCase().includes(term) ||
        String(p.address || "").toLowerCase().includes(term) ||
        String(p.description || "").toLowerCase().includes(term)
      );
    });
  }, [rawPickups, search, timeSlot, poolStatus]);

  const gps = useEmployeeLocation(mode === "map" && focused);
  const { acceptingId, confirm } = useAcceptPickup(
    (accepted) => {
      setData((items) => (Array.isArray(items) ? items.filter((item) => item.id !== accepted.id) : items));
      setSelectedId(null);
      void reload("silent");
    },
    () => {
      setSelectedId(null);
      void reload("silent");
    },
  );

  const detail = (pickup) => navigation.navigate("PickupDetail", { pickupId: pickup.id, pickup });
  const selected = pickups.find((p) => p.id === selectedId);
  const missingCoordinates = pickups.filter((p) => !coordinatesOf(p)).length;
  const totalPages = automatic ? Math.max(1, Math.ceil((data?.total || 0) / 20)) : 1;

  const card = (item) => (
    <PickupCard
      pickup={item}
      onDetail={() => detail(item)}
      onAccept={automatic ? undefined : confirm}
      busy={acceptingId === item.id}
      disabled={Boolean(acceptingId)}
    />
  );

  return (
    <SafeAreaView edges={[]} style={s.page}>
      {/* Thanh điều khiển trắng liền mạch */}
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
        <View style={[s.row, { justifyContent: "space-between" }]}>
          <Text style={[s.title, { fontSize: 19 }]}>{automatic ? "Đơn được phân công" : "Đơn chờ thu gom"}</Text>
          <Text style={[s.muted, { fontFamily: "Inter_600SemiBold" }]}>{pickups.length} đơn</Text>
        </View>
        <SegmentedTabs
          value={mode}
          onChange={setMode}
          options={[
            { value: "list", label: "Danh sách", icon: "list" },
            { value: "map", label: "Bản đồ", icon: "map-pin" },
          ]}
        />
        <SearchBar
          value={search}
          onChangeText={setSearch}
          placeholder="Tìm theo tên người bán, địa chỉ..."
        />
        <View style={s.row}>
          <FilterDropdown
            label="Khung giờ"
            icon="clock"
            options={SELLER_TIME_SLOTS}
            value={timeSlot}
            onChange={setTimeSlot}
          />
          <FilterDropdown
            label="Trạng thái"
            icon="filter"
            options={POOL_STATUS_FILTERS}
            value={poolStatus}
            onChange={setPoolStatus}
          />
        </View>
      </View>

      <View style={{ paddingHorizontal: 16, paddingTop: loading || error ? 12 : 0 }}>
        <ResourceState loading={loading} error={error} retry={() => reload()} />
      </View>

      {!loading && !error && mode === "list" ? (
        <FlatList
          data={pickups}
          keyExtractor={(item) => item.id}
          renderItem={({ item }) => card(item)}
          showsVerticalScrollIndicator={false}
          contentContainerStyle={{ paddingHorizontal: 16, paddingTop: 12, paddingBottom: 104, gap: 12, flexGrow: 1 }}
          refreshing={refreshing}
          onRefresh={() => reload(true)}
          ListHeaderComponent={<DispatchAvailability onChanged={() => reload("silent")} />}
          ListEmptyComponent={
            <EmptyState
              icon="inbox"
              title="Chưa có đơn thu gom phù hợp"
              subtitle={timeSlot !== "ALL" || poolStatus !== "ALL" || search ? "Thử đổi bộ lọc hoặc xóa từ khóa tìm kiếm." : "Đơn mới được phân công sẽ tự xuất hiện tại đây."}
            />
          }
          ListFooterComponent={
            automatic ? (
              <PaginationBar
                page={page}
                totalPages={totalPages}
                total={data?.total || 0}
                unit="đơn"
                busy={refreshing}
                onChange={setPage}
              />
            ) : null
          }
        />
      ) : null}

      {!loading && !error && mode === "map" ? (
        <Screen>
          {pickups.length === 0 ? (
            <EmptyState icon="map-pin" title="Không có đơn trên bản đồ" subtitle="Thử đổi bộ lọc khung giờ hoặc làm mới." />
          ) : (
            <>
              <PickupMap
                pickups={pickups}
                employee={gps.location}
                onSelect={(item) => setSelectedId(item.id)}
                onAccept={automatic ? undefined : confirm}
              />
              {missingCoordinates > 0 ? (
                <Text style={s.muted}>{missingCoordinates} đơn chưa có tọa độ. Xem thêm ở tab Danh sách.</Text>
              ) : null}
              {selected ? card(selected) : null}
            </>
          )}
          {gps.error ? <Text style={s.error}>{gps.error}</Text> : null}
          <View style={s.row}>
            <Button title="Làm mới đơn" variant="secondary" compact style={{ flex: 1 }} onPress={() => reload(true)} loading={refreshing} />
            <Button title="Vị trí của tôi" variant="secondary" compact style={{ flex: 1 }} onPress={gps.refresh} loading={gps.loading} />
          </View>
        </Screen>
      ) : null}
    </SafeAreaView>
  );
}

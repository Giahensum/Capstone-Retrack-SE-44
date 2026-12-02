import { useCallback, useMemo, useState } from "react";
import { RefreshControl, Text, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import Screen from "../../components/common/Screen";
import Button from "../../components/common/Button";
import { EmptyState, FadeInView, FilterChips, PaginationBar, SearchBar, StatusBadge } from "../../components/common/UiKit";
import ResourceState from "../../components/pickup/ResourceState";
import usePickupResource from "../../hooks/usePickupResource";
import { pickupApi } from "../../api/pickupApi";
import { pickupStatus } from "../../helpers/collection";
import { SELLER_TIME_SLOTS, matchSellerTimeSlot } from "../../helpers/pickupSchedule";
import { colors, styles as s } from "../../theme";

const STATUS_FILTERS = [
  { value: undefined, label: "Tất cả" },
  { value: "SCHEDULED", label: "Chưa check-in" },
  { value: "IN_PROGRESS", label: "Đang cân" },
  { value: "SELLER_CONFIRMED", label: "Seller đồng ý" },
];

const statusTone = (st) =>
  st === "SELLER_CONFIRMED" ? "green" : st === "IN_PROGRESS" ? "blue" : "amber";

export default function ActivePickupsScreen({ navigation }) {
  const [page, setPage] = useState(1);
  const [status, setStatus] = useState(undefined);
  const [timeSlot, setTimeSlot] = useState("ALL");
  const [searchInput, setSearchInput] = useState("");
  const [search, setSearch] = useState("");

  const loader = useCallback(
    (signal) => pickupApi.getActive(page, signal, status, search),
    [page, status, search],
  );
  const { data, loading, refreshing, error, reload } = usePickupResource(loader);
  const totalPages = data ? Math.max(1, Math.ceil((data.total || 0) / (data.pageSize || 20))) : 1;
  const visibleItems = useMemo(
    () => (data?.items || []).filter((p) => matchSellerTimeSlot(p, timeSlot)),
    [data, timeSlot],
  );

  return (
    <Screen refreshControl={<RefreshControl refreshing={refreshing} onRefresh={() => { void reload(true); }} />}>
      <Text style={s.title}>Đơn đang thực hiện</Text>
      <SearchBar
        value={searchInput}
        onChangeText={setSearchInput}
        onSubmit={(v) => { setSearch((typeof v === "string" ? v : searchInput).trim()); setPage(1); }}
        placeholder="Tìm theo tên người bán, địa chỉ..."
      />
      <FilterChips
        options={STATUS_FILTERS}
        value={status}
        onChange={(v) => { setStatus(v); setPage(1); }}
      />
      <FilterChips
        options={SELLER_TIME_SLOTS}
        value={timeSlot}
        onChange={setTimeSlot}
      />
      <ResourceState loading={loading} error={error} retry={() => reload()} />
      {!loading && data ? (
        <>
          {visibleItems.length === 0 ? (
            <EmptyState icon="clipboard" title="Chưa có đơn đang thực hiện" subtitle="Thử đổi trạng thái, khung giờ hoặc nhận thêm đơn mới." />
          ) : (
            visibleItems.map((p, idx) => (
              <FadeInView key={p.id} delay={Math.min(idx * 40, 200)} style={s.card}>
                <View style={[s.row, { justifyContent: "space-between" }]}>
                  <Text style={[s.sectionTitle, { flex: 1 }]} numberOfLines={1}>{p.sellerName}</Text>
                  <StatusBadge label={pickupStatus(p.status)} tone={statusTone(p.status)} />
                </View>
                <View style={[s.row, { alignItems: "flex-start", gap: 6 }]}>
                  <Feather name="map-pin" size={14} color={colors.primary} style={{ marginTop: 3 }} />
                  <Text style={[s.muted, { flex: 1 }]}>{p.address}</Text>
                </View>
                <Button title="Mở đơn" compact onPress={() => navigation.navigate("PickupDetail", { pickupId: p.id })} />
              </FadeInView>
            ))
          )}
          <PaginationBar
            page={page}
            totalPages={totalPages}
            total={data.total}
            unit="đơn"
            busy={refreshing}
            onChange={setPage}
          />
        </>
      ) : null}
    </Screen>
  );
}

import { useCallback, useState } from "react";
import { RefreshControl, Text, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import Screen from "../../components/common/Screen";
import Button from "../../components/common/Button";
import { EmptyState, FadeInView, FilterChips, PaginationBar, SearchBar, SegmentedTabs, StatusBadge } from "../../components/common/UiKit";
import ResourceState from "../../components/pickup/ResourceState";
import usePickupResource from "../../hooks/usePickupResource";
import { driverApi } from "../../api/driverApi";
import { colors, styles as s } from "../../theme";
import { jobStatus } from "../../helpers/driverJobs";

const MY_JOB_STATUSES = [
  { value: undefined, label: "Tất cả" },
  { value: "ACCEPTED", label: "Đã nhận" },
  { value: "PICKED_UP", label: "Đã lấy hàng" },
  { value: "IN_TRANSIT", label: "Đang giao" },
  { value: "DELIVERED", label: "Đã báo giao" },
];

const jobTone = (st) => {
  if (st === "DELIVERED") return "green";
  if (st === "IN_TRANSIT" || st === "PICKED_UP") return "blue";
  return "amber";
};

export default function JobPoolScreen({ navigation }) {
  const [mine, setMine] = useState(false);
  const [page, setPage] = useState(1);
  const [status, setStatus] = useState(undefined);
  const [searchInput, setSearchInput] = useState("");
  const [search, setSearch] = useState("");

  const loader = useCallback(
    (signal) => driverApi.list(mine, page, signal, status, search),
    [mine, page, status, search],
  );
  const { data, loading, error, refreshing, reload } = usePickupResource(loader);
  const totalPages = data ? Math.max(1, Math.ceil((data.totalCount || 0) / (data.pageSize || 20))) : 1;

  return (
    <Screen refreshControl={<RefreshControl refreshing={refreshing} onRefresh={() => { void reload(true); }} />}>
      <Text style={s.title}>Chuyến vận chuyển</Text>
      <SegmentedTabs
        value={mine}
        onChange={(v) => { setMine(v); setStatus(undefined); setPage(1); }}
        options={[
          { value: false, label: "Chuyến chờ nhận", icon: "truck" },
          { value: true, label: "Chuyến của tôi", icon: "check-circle" },
        ]}
      />
      <SearchBar
        value={searchInput}
        onChangeText={setSearchInput}
        onSubmit={(v) => { setSearch((typeof v === "string" ? v : searchInput).trim()); setPage(1); }}
        placeholder="Tìm mã lô, kho, nhà máy, vật liệu..."
      />
      {mine ? (
        <FilterChips
          options={MY_JOB_STATUSES}
          value={status}
          onChange={(v) => { setStatus(v); setPage(1); }}
        />
      ) : null}

      <ResourceState loading={loading} error={error} retry={() => reload()} />
      {!loading && data ? (
        <>
          {!data.items.length ? (
            <EmptyState
              icon="truck"
              title="Chưa có chuyến vận chuyển phù hợp"
              subtitle={mine ? "Thử đổi trạng thái lọc hoặc chuyển sang tab Chuyến chờ nhận." : "Chuyến mới từ kho sẽ xuất hiện tại đây."}
            />
          ) : (
            data.items.map((job, idx) => (
              <FadeInView key={job.id} delay={Math.min(idx * 35, 180)} style={[s.card, { borderLeftWidth: 4, borderLeftColor: colors.primary }]}>
                <View style={[s.row, { justifyContent: "space-between", alignItems: "flex-start" }]}>
                  <Text style={[s.sectionTitle, { flex: 1 }]} numberOfLines={1}>{job.batchCode || job.batchId}</Text>
                  <StatusBadge label={jobStatus(job.status)} tone={jobTone(job.status)} />
                </View>
                <View style={[s.row, { gap: 6 }]}>
                  <Feather name="navigation" size={14} color={colors.primary} />
                  <Text style={[s.text, { flex: 1 }]}>{job.depot.name} → {job.factory.name}</Text>
                </View>
                <View style={[s.row, { gap: 6 }]}>
                  <Feather name="package" size={14} color={colors.muted} />
                  <Text style={s.muted}>{job.materialType} · {job.weightKg} kg</Text>
                </View>
                <Button title="Xem chi tiết chuyến" compact onPress={() => navigation.navigate("JobDetail", { jobId: job.id })} />
              </FadeInView>
            ))
          )}
          <PaginationBar
            page={page}
            totalPages={totalPages}
            total={data.totalCount}
            unit="chuyến"
            busy={refreshing}
            onChange={setPage}
          />
        </>
      ) : null}
    </Screen>
  );
}

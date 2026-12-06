import { useCallback, useState } from "react";
import { Pressable, RefreshControl, Text, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import Screen from "../../components/common/Screen";
import { EmptyState, FadeInView, FilterDropdown, PaginationBar, SearchBar, SegmentedTabs, StatusBadge } from "../../components/common/UiKit";
import ResourceState from "../../components/pickup/ResourceState";
import usePickupResource from "../../hooks/usePickupResource";
import { driverApi } from "../../api/driverApi";
import { colors, shadows, styles as s } from "../../theme";
import { jobStatus } from "../../helpers/driverJobs";
import { materialLabel } from "../../helpers/collection";

const MY_JOB_STATUSES = [
  { value: undefined, label: "Tất cả trạng thái" },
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
        <View style={[s.row, { justifyContent: "space-between" }]}>
          <Text style={[s.title, { fontSize: 19 }]}>Chuyến vận chuyển</Text>
          {data ? <Text style={[s.muted, { fontFamily: "Inter_600SemiBold" }]}>{data.totalCount ?? 0} chuyến</Text> : null}
        </View>
        <SegmentedTabs
          value={mine}
          onChange={(v) => {
            setMine(v);
            setStatus(undefined);
            setPage(1);
          }}
          options={[
            { value: false, label: "Chuyến chờ nhận", icon: "truck" },
            { value: true, label: "Chuyến của tôi", icon: "check-circle" },
          ]}
        />
        <SearchBar
          value={searchInput}
          onChangeText={setSearchInput}
          onSubmit={(v) => {
            setSearch((typeof v === "string" ? v : searchInput).trim());
            setPage(1);
          }}
          placeholder="Tìm mã lô, kho, nhà máy, vật liệu..."
        />
        {mine ? (
          <FilterDropdown
            label="Trạng thái chuyến"
            icon="filter"
            options={MY_JOB_STATUSES}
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
          <>
            {!data.items.length ? (
              <EmptyState
                icon="truck"
                title="Chưa có chuyến vận chuyển phù hợp"
                subtitle={mine ? "Thử đổi trạng thái lọc hoặc chuyển sang tab Chuyến chờ nhận." : "Chuyến mới từ kho sẽ xuất hiện tại đây."}
              />
            ) : (
              data.items.map((job, idx) => (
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
                  <View style={{ padding: 14, gap: 8 }}>
                    <View style={[s.row, { justifyContent: "space-between", alignItems: "flex-start" }]}>
                      <Text style={[s.sectionTitle, { flex: 1 }]} numberOfLines={1}>{job.batchCode || job.batchId}</Text>
                      <StatusBadge label={jobStatus(job.status)} tone={jobTone(job.status)} />
                    </View>
                    <View style={[s.row, { gap: 7 }]}>
                      <Feather name="navigation" size={14} color={colors.primary} />
                      <Text style={[s.text, { flex: 1 }]}>{job.depot.name} → {job.factory.name}</Text>
                    </View>
                    <View style={[s.row, { gap: 7 }]}>
                      <Feather name="package" size={13.5} color={colors.muted} />
                      <Text style={s.muted}>{materialLabel(job.materialType)} · {job.weightKg} kg</Text>
                    </View>
                  </View>
                  <Pressable
                    accessibilityRole="button"
                    onPress={() => navigation.navigate("JobDetail", { jobId: job.id })}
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
                      Xem chi tiết chuyến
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
              unit="chuyến"
              busy={refreshing}
              onChange={setPage}
            />
          </>
        ) : null}
      </View>
    </Screen>
  );
}

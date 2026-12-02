import { useCallback } from "react";
import { Pressable, RefreshControl, Text, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import Screen from "../../components/common/Screen";
import { CommandHeader, EmptyState, FadeInView, KpiTile, StatusBadge } from "../../components/common/UiKit";
import ResourceState from "../../components/pickup/ResourceState";
import usePickupResource from "../../hooks/usePickupResource";
import useAuthStore from "../../store/authStore";
import { driverApi } from "../../api/driverApi";
import { jobStatus } from "../../helpers/driverJobs";
import { colors, shadows, styles as s } from "../../theme";

function QuickAction({ icon, title, subtitle, primary = false, onPress }) {
  return (
    <Pressable
      accessibilityRole="button"
      onPress={onPress}
      style={({ pressed }) => [
        {
          flex: 1,
          borderRadius: 15,
          padding: 13,
          gap: 6,
          backgroundColor: primary ? colors.primary : colors.card,
          borderWidth: primary ? 0 : 1,
          borderColor: colors.border,
          opacity: pressed ? 0.85 : 1,
        },
        shadows.sm,
      ]}
    >
      <View
        style={{
          width: 34,
          height: 34,
          borderRadius: 10,
          backgroundColor: primary ? "rgba(255,255,255,0.18)" : colors.primarySoft,
          alignItems: "center",
          justifyContent: "center",
        }}
      >
        <Feather name={icon} size={17} color={primary ? "#FFFFFF" : colors.primary} />
      </View>
      <Text
        numberOfLines={1}
        style={{ fontFamily: "Inter_700Bold", fontSize: 14, color: primary ? "#FFFFFF" : colors.ink }}
      >
        {title}
      </Text>
      <Text
        numberOfLines={1}
        style={{
          fontFamily: "Inter_400Regular",
          fontSize: 12,
          color: primary ? "rgba(255,255,255,0.8)" : colors.muted,
        }}
      >
        {subtitle}
      </Text>
    </Pressable>
  );
}

export default function DashboardScreen({ navigation }) {
  const user = useAuthStore((state) => state.user);
  const loader = useCallback((signal) => driverApi.dashboard(signal), []);
  const { data, loading, error, refreshing, reload } = usePickupResource(loader, 30000);
  const openJob = (id) => navigation.navigate("Jobs", { screen: "JobDetail", params: { jobId: id } });

  const todayText = new Date().toLocaleDateString("vi-VN", {
    weekday: "long",
    day: "2-digit",
    month: "2-digit",
    year: "numeric",
  });

  return (
    <Screen
      bleedTop
      refreshControl={
        <RefreshControl
          refreshing={refreshing}
          onRefresh={() => reload(true)}
          colors={[colors.primary]}
        />
      }
    >
      <CommandHeader
        greeting={`Xin chào, ${user?.fullName || "Tài xế"}`}
        subtitle={todayText}
        badge="Sẵn sàng vận chuyển"
        stats={
          data
            ? [
                { label: "Chờ nhận", value: data.availableJobs },
                { label: "Đang chạy", value: data.activeJobs },
                { label: "Giao hôm nay", value: data.deliveredToday },
              ]
            : []
        }
      />

      <View style={{ paddingHorizontal: 16, gap: 16 }}>
        <FadeInView delay={30} style={s.row}>
          <QuickAction
            icon="truck"
            title="Chuyến vận chuyển"
            subtitle="Nhận & quản lý chuyến"
            primary
            onPress={() => navigation.navigate("Jobs", { screen: "JobPool" })}
          />
          <QuickAction
            icon="clock"
            title="Lịch sử & thống kê"
            subtitle="Xem chuyến đã giao"
            onPress={() => navigation.navigate("History")}
          />
        </FadeInView>

        <ResourceState loading={loading} error={error} retry={() => reload()} />

        {!loading && data ? (
          <>
            <View style={{ gap: 10 }}>
              <Text style={s.overline}>TỔNG QUAN VẬN CHUYỂN</Text>
              <View style={s.row}>
                <KpiTile
                  icon="truck"
                  label="Chờ nhận chuyến"
                  value={data.availableJobs}
                  tone="blue"
                  onPress={() => navigation.navigate("Jobs", { screen: "JobPool" })}
                />
                <KpiTile
                  icon="clock"
                  label="Chờ nhà máy nhận"
                  value={data.awaitingFactory}
                  tone="amber"
                  onPress={() => navigation.navigate("History")}
                />
              </View>
            </View>

            <View style={{ gap: 10 }}>
              <Text style={s.overline}>CHUYẾN CẦN TIẾP TỤC</Text>
              {!data.activePreview.length ? (
                <EmptyState
                  icon="truck"
                  title="Chưa có chuyến đang thực hiện"
                  subtitle="Mở mục Chuyến vận chuyển để nhận lô hàng mới từ kho."
                />
              ) : (
                data.activePreview.map((job, idx) => (
                  <FadeInView
                    key={job.id}
                    delay={idx * 45}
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
                        <Text style={[s.sectionTitle, { flex: 1 }]} numberOfLines={1}>
                          {job.batchCode || job.id}
                        </Text>
                        <StatusBadge label={jobStatus(job.status)} tone="blue" />
                      </View>
                      <View style={[s.row, { gap: 7 }]}>
                        <Feather name="navigation" size={14} color={colors.primary} />
                        <Text style={[s.text, { flex: 1 }]}>
                          {job.depotName} → {job.factoryName}
                        </Text>
                      </View>
                    </View>
                    <Pressable
                      accessibilityRole="button"
                      onPress={() => openJob(job.id)}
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
                        Tiếp tục chuyến
                      </Text>
                      <Feather name="arrow-right" size={14} color={colors.primaryDark} />
                    </Pressable>
                  </FadeInView>
                ))
              )}
              {data.activeJobs > 3 ? (
                <Text style={s.muted}>
                  Hiển thị 3 chuyến ưu tiên. Xem tất cả trong Chuyến xe → Chuyến của tôi.
                </Text>
              ) : null}
            </View>
          </>
        ) : null}
      </View>
    </Screen>
  );
}

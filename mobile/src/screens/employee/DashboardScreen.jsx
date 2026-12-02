import { Pressable, RefreshControl, Text, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import Screen from "../../components/common/Screen";
import { CommandHeader, EmptyState, FadeInView, KpiTile } from "../../components/common/UiKit";
import PickupCard from "../../components/pickup/PickupCard";
import ResourceState from "../../components/pickup/ResourceState";
import useAuthStore from "../../store/authStore";
import usePickupResource from "../../hooks/usePickupResource";
import { pickupApi } from "../../api/pickupApi";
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
        style={{
          fontFamily: "Inter_700Bold",
          fontSize: 14,
          color: primary ? "#FFFFFF" : colors.ink,
        }}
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
  const { data, loading, refreshing, error, reload } = usePickupResource(
    pickupApi.getDashboard,
    30000,
  );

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
        greeting={`Xin chào, ${user?.fullName || "Nhân viên"}`}
        subtitle={todayText}
        badge="Đang trực ca"
        stats={
          data
            ? [
                { label: "Chờ thu gom", value: data.availableCount },
                { label: "Xong hôm nay", value: data.completedToday },
                { label: "Tổng hoàn tất", value: data.totalPickupsCompleted },
              ]
            : []
        }
      />

      <View style={{ paddingHorizontal: 16, gap: 16 }}>
        <FadeInView delay={30} style={s.row}>
          <QuickAction
            icon="inbox"
            title="Đơn chờ thu gom"
            subtitle="Xem & nhận đơn mới"
            primary
            onPress={() => navigation.navigate("Pool", { screen: "PickupPool" })}
          />
          <QuickAction
            icon="activity"
            title="Đơn đang làm"
            subtitle="Check-in & cân hàng"
            onPress={() => navigation.navigate("Pool", { screen: "ActivePickups", initial: false })}
          />
        </FadeInView>

        <ResourceState loading={loading} error={error} retry={() => reload()} />

        {!loading && data ? (
          <>
            <View style={{ gap: 10 }}>
              <View style={[s.row, { justifyContent: "space-between" }]}>
                <Text style={s.overline}>TIẾN ĐỘ XỬ LÝ</Text>
                <Pressable onPress={() => navigation.navigate("History")}>
                  <Text style={{ fontFamily: "Inter_600SemiBold", fontSize: 12.5, color: colors.primary }}>
                    Xem lịch sử
                  </Text>
                </Pressable>
              </View>
              <View style={s.row}>
                <KpiTile
                  icon="package"
                  label="Đang cân"
                  value={data.checkedInCount}
                  tone="blue"
                  onPress={() => navigation.navigate("Pool", { screen: "ActivePickups", initial: false })}
                />
                <KpiTile
                  icon="clock"
                  label="Chờ Seller"
                  value={data.waitingSellerCount}
                  tone="amber"
                  onPress={() => navigation.navigate("History")}
                />
              </View>
              <View style={s.row}>
                <KpiTile
                  icon="check-circle"
                  label="Cần bàn giao"
                  value={data.readyToHandoverCount}
                  tone="green"
                  onPress={() => navigation.navigate("Pool", { screen: "ActivePickups", initial: false })}
                />
                <KpiTile
                  icon="credit-card"
                  label="Chờ thanh toán"
                  value={data.waitingPaymentCount}
                  tone="gray"
                  onPress={() => navigation.navigate("History")}
                />
              </View>
            </View>

            <View style={{ gap: 10 }}>
              <Text style={s.overline}>ĐƠN ƯU TIÊN HIỆN TẠI</Text>
              {data.activePickup ? (
                <PickupCard
                  pickup={data.activePickup}
                  onDetail={() =>
                    navigation.navigate("Pool", {
                      screen: "PickupDetail",
                      params: { pickupId: data.activePickup.id },
                      initial: false,
                    })
                  }
                />
              ) : (
                <EmptyState
                  icon="inbox"
                  title="Chưa có đơn đang xử lý"
                  subtitle="Chọn Đơn chờ thu gom ở trên để bắt đầu ca làm việc."
                />
              )}
            </View>
          </>
        ) : null}
      </View>
    </Screen>
  );
}

import { Pressable, Text, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import { pickupNotStarted, pickupScheduleLabel, pickupWindowClosed } from "../../helpers/pickupSchedule";
import Button from "../common/Button";
import { FadeInView, StatusBadge } from "../common/UiKit";
import { callSeller } from "../../helpers/pickupLinks";
import { colors, shadows, styles as s } from "../../theme";

export default function PickupCard({
  pickup,
  onDetail,
  onAccept = undefined,
  busy = false,
  disabled = false,
}) {
  const closed = pickupWindowClosed(pickup);
  const upcoming = pickupNotStarted(pickup);
  const windowBadge = closed
    ? { label: "Quá khung giờ", tone: "red" }
    : upcoming
      ? { label: "Sắp tới giờ", tone: "blue" }
      : { label: "Trong khung giờ", tone: "green" };

  return (
    <FadeInView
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
      {/* Dải tiêu đề trên */}
      <View
        style={{
          flexDirection: "row",
          alignItems: "center",
          justifyContent: "space-between",
          paddingHorizontal: 14,
          paddingTop: 13,
          paddingBottom: 10,
          gap: 8,
        }}
      >
        <View style={{ flex: 1, gap: 5 }}>
          <Text numberOfLines={1} style={[s.sectionTitle, { fontSize: 15.5 }]}>
            {pickup.sellerName}
          </Text>
          <StatusBadge label={windowBadge.label} tone={windowBadge.tone} />
        </View>
        {pickup.sellerPhone || pickup.phone ? (
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={`Gọi ${pickup.sellerName}`}
            style={({ pressed }) => ({
              width: 38,
              height: 38,
              borderRadius: 12,
              backgroundColor: colors.primarySoft,
              borderWidth: 1,
              borderColor: colors.lime,
              alignItems: "center",
              justifyContent: "center",
              opacity: pressed ? 0.78 : 1,
            })}
            onPress={() => callSeller(pickup.sellerPhone || pickup.phone)}
          >
            <Feather name="phone" size={16} color={colors.primaryDark} />
          </Pressable>
        ) : null}
      </View>

      {/* Nội dung địa chỉ & khung giờ */}
      <Pressable
        accessibilityRole="button"
        accessibilityLabel="Xem chi tiết đơn"
        onPress={onDetail}
        style={{ paddingHorizontal: 14, paddingBottom: 12, gap: 7 }}
      >
        <View style={[s.row, { alignItems: "flex-start", gap: 8 }]}>
          <Feather name="map-pin" size={14} color={colors.primary} style={{ marginTop: 3 }} />
          <Text style={[s.text, { flex: 1 }]}>{pickup.address}</Text>
        </View>
        <View style={[s.row, { gap: 8 }]}>
          <Feather name="clock" size={13.5} color={colors.muted} />
          <Text style={[s.muted, { flex: 1 }]}>{pickupScheduleLabel(pickup)}</Text>
        </View>
        {pickup.description ? (
          <View
            style={{
              backgroundColor: colors.surface,
              borderRadius: 10,
              paddingHorizontal: 10,
              paddingVertical: 7,
              marginTop: 2,
            }}
          >
            <Text style={[s.muted, { color: colors.inkSoft }]} numberOfLines={2}>
              {pickup.description}
            </Text>
          </View>
        ) : null}
      </Pressable>

      {/* Thanh hành động đáy */}
      <View
        style={{
          flexDirection: "row",
          alignItems: "center",
          justifyContent: "space-between",
          paddingHorizontal: 14,
          paddingVertical: 10,
          backgroundColor: colors.surface,
          borderTopWidth: 1,
          borderTopColor: colors.border,
          gap: 10,
        }}
      >
        <Pressable
          accessibilityRole="button"
          onPress={onDetail}
          style={({ pressed }) => ({
            flexDirection: "row",
            alignItems: "center",
            gap: 5,
            paddingVertical: 4,
            opacity: pressed ? 0.7 : 1,
          })}
        >
          <Text style={{ fontFamily: "Inter_600SemiBold", fontSize: 13, color: colors.primaryDark }}>
            Xem chi tiết
          </Text>
          <Feather name="arrow-right" size={14} color={colors.primaryDark} />
        </Pressable>

        {onAccept ? (
          <Button
            title="Nhận đơn"
            onPress={() => onAccept(pickup)}
            loading={busy}
            disabled={disabled}
            compact
          />
        ) : null}
      </View>
    </FadeInView>
  );
}

import { Pressable, Text, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import { pickupScheduleLabel } from "../../helpers/pickupSchedule";
import Button from "../common/Button";
import { FadeInView } from "../common/UiKit";
import { callSeller } from "../../helpers/pickupLinks";
import { colors, styles as s } from "../../theme";

export default function PickupCard({
  pickup,
  onDetail,
  onAccept = undefined,
  busy = false,
  disabled = false,
}) {
  return (
    <FadeInView
      style={[
        s.card,
        {
          borderLeftWidth: 4,
          borderLeftColor: colors.primary,
          gap: 10,
        },
      ]}
    >
      <View style={[s.row, { justifyContent: "space-between" }]}>
        <Text
          numberOfLines={1}
          style={[s.sectionTitle, { flex: 1, fontSize: 16 }]}
        >
          {pickup.sellerName}
        </Text>
        {pickup.sellerPhone || pickup.phone ? (
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={`Gọi ${pickup.sellerName}`}
            style={{
              width: 36,
              height: 36,
              borderRadius: 18,
              backgroundColor: colors.primarySoft,
              alignItems: "center",
              justifyContent: "center",
            }}
            onPress={() => callSeller(pickup.sellerPhone || pickup.phone)}
          >
            <Feather name="phone" size={17} color={colors.primary} />
          </Pressable>
        ) : null}
      </View>

      <Pressable
        accessibilityRole="button"
        accessibilityLabel="Xem chi tiết đơn"
        onPress={onDetail}
        style={{ gap: 6 }}
      >
        <View style={[s.row, { alignItems: "flex-start", gap: 6 }]}>
          <Feather name="map-pin" size={14} color={colors.primary} style={{ marginTop: 3 }} />
          <Text style={[s.text, { flex: 1 }]}>{pickup.address}</Text>
        </View>
        <View style={[s.row, { gap: 6 }]}>
          <Feather name="clock" size={14} color={colors.muted} />
          <Text style={s.muted}>{pickupScheduleLabel(pickup)}</Text>
        </View>
        {pickup.description ? (
          <Text style={s.muted} numberOfLines={2}>
            {pickup.description}
          </Text>
        ) : null}
        <View style={[s.row, { gap: 4, marginTop: 2 }]}>
          <Text style={{ fontFamily: "Inter_600SemiBold", fontSize: 13, color: colors.primary }}>
            Xem chi tiết
          </Text>
          <Feather name="arrow-right" size={14} color={colors.primary} />
        </View>
      </Pressable>

      {onAccept ? (
        <Button
          title="Nhận đơn thu gom"
          onPress={() => onAccept(pickup)}
          loading={busy}
          disabled={disabled}
          compact
        />
      ) : null}
    </FadeInView>
  );
}

import { useState } from "react";
import { Alert, LayoutAnimation, Platform, Pressable, Text, TextInput, UIManager, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import Button from "../common/Button";
import { StatusBadge } from "../common/UiKit";
import usePickupResource from "../../hooks/usePickupResource";
import { pickupApi } from "../../api/pickupApi";
import { errorMessage } from "../../api/client";
import { colors, styles as s } from "../../theme";

if (Platform.OS === "android" && UIManager.setLayoutAnimationEnabledExperimental) {
  UIManager.setLayoutAnimationEnabledExperimental(true);
}

const AVAILABILITY = {
  AVAILABLE: { label: "Đang nhận đơn", tone: "green" },
  FULL: { label: "Đầy xe · Tạm dừng", tone: "amber" },
  STOPPED: { label: "Đã ngừng ca", tone: "gray" },
};

const VEHICLE_LABELS = {
  motorcycle: "Xe máy",
  truck: "Xe tải",
  van: "Xe van",
  tricycle: "Xe ba gác",
};

const formatHour = (iso) => {
  if (!iso) return "";
  return new Date(iso).toLocaleTimeString("vi-VN", {
    hour: "2-digit",
    minute: "2-digit",
    timeZone: "Asia/Ho_Chi_Minh",
  });
};

export default function DispatchAvailability({ onChanged }) {
  const { data, loading, error, reload } = usePickupResource(pickupApi.getShifts, 30000);
  const [expanded, setExpanded] = useState(false);
  const [reason, setReason] = useState("");
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState("");

  function toggle() {
    LayoutAnimation.configureNext(LayoutAnimation.Presets.easeInEaseOut);
    setExpanded((v) => !v);
  }

  async function update(id, status) {
    if (busy) return;
    setBusy(true);
    setFailure("");
    try {
      await pickupApi.setAvailability(id, status, reason.trim());
      setReason("");
      await reload(true);
      await onChanged();
      setExpanded(false);
    } catch (e) {
      setFailure(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }

  function confirm(id, status) {
    if (status !== "AVAILABLE" && reason.trim().length < 10) {
      setFailure("Vui lòng nhập lý do ít nhất 10 ký tự.");
      return;
    }
    Alert.alert(
      "Cập nhật trạng thái ca",
      status === "AVAILABLE"
        ? "Tiếp tục nhận thêm đơn thu gom?"
        : "Các đơn chưa check-in sẽ được điều phối lại cho nhân viên khác.",
      [
        { text: "Hủy", style: "cancel" },
        { text: "Xác nhận", onPress: () => update(id, status) },
      ],
    );
  }

  const shifts = data || [];
  const primary = shifts[0];
  const badge = primary ? AVAILABILITY[primary.availability] || AVAILABILITY.AVAILABLE : null;

  return (
    <View style={[s.card, { padding: 14, gap: 10 }]}>
      <Pressable
        accessibilityRole="button"
        onPress={toggle}
        style={[s.row, { justifyContent: "space-between" }]}
      >
        <View style={{ flex: 1, gap: 4 }}>
          <View style={[s.row, { gap: 8, flexWrap: "wrap" }]}>
            <Text style={[s.label, { fontSize: 14 }]} numberOfLines={1}>
              {primary ? primary.name : "Ca thu gom hôm nay"}
            </Text>
            {badge ? <StatusBadge label={badge.label} tone={badge.tone} /> : null}
          </View>
          {primary ? (
            <Text style={s.muted}>
              {VEHICLE_LABELS[String(primary.vehicle || "").toLowerCase()] || primary.vehicle}
              {primary.capacityKg ? ` · ${primary.capacityKg} kg` : ""}
              {primary.endsAt ? ` · Đến ${formatHour(primary.endsAt)}` : ""}
            </Text>
          ) : loading ? (
            <Text style={s.muted}>Đang tải thông tin ca...</Text>
          ) : (
            <Text style={s.muted}>Chưa có ca hoạt động</Text>
          )}
        </View>
        <View
          style={{
            width: 32,
            height: 32,
            borderRadius: 16,
            backgroundColor: colors.surface,
            alignItems: "center",
            justifyContent: "center",
          }}
        >
          <Feather name={expanded ? "chevron-up" : "chevron-down"} size={18} color={colors.primaryDark} />
        </View>
      </Pressable>

      {error ? <Text style={s.error}>{error}</Text> : null}

      {expanded && shifts.length > 0 ? (
        <View style={{ gap: 10, borderTopWidth: 1, borderTopColor: colors.border, paddingTop: 10 }}>
          {shifts.map((shift) => (
            <View key={shift.id} style={{ gap: 8 }}>
              {shift.availability !== "STOPPED" ? (
                <>
                  <TextInput
                    accessibilityLabel="Lý do tạm dừng nhận đơn"
                    placeholder="Nhập lý do nếu tạm dừng / ngừng ca (tối thiểu 10 ký tự)"
                    placeholderTextColor="#8B998E"
                    multiline
                    maxLength={1000}
                    value={reason}
                    onChangeText={setReason}
                    editable={!busy}
                    style={[s.input, { minHeight: 52 }]}
                  />
                  <View style={s.row}>
                    {shift.availability === "FULL" ? (
                      <Button
                        title="Tiếp tục nhận đơn"
                        disabled={busy}
                        compact
                        style={{ flex: 1 }}
                        onPress={() => confirm(shift.id, "AVAILABLE")}
                      />
                    ) : (
                      <Button
                        title="Báo đầy xe"
                        disabled={busy}
                        compact
                        style={{ flex: 1 }}
                        onPress={() => confirm(shift.id, "FULL")}
                      />
                    )}
                    <Button
                      title="Ngừng ca"
                      variant="secondary"
                      disabled={busy}
                      compact
                      style={{ flex: 1 }}
                      onPress={() => confirm(shift.id, "STOPPED")}
                    />
                  </View>
                </>
              ) : null}
            </View>
          ))}
          {failure ? <Text accessibilityRole="alert" style={s.error}>{failure}</Text> : null}
        </View>
      ) : null}
    </View>
  );
}

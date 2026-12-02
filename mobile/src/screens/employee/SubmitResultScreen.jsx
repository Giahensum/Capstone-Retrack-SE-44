import { useCallback, useRef, useState } from "react";
import { Text, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import Screen from "../../components/common/Screen";
import Button from "../../components/common/Button";
import { AppDialog, FadeInView, StatusBadge } from "../../components/common/UiKit";
import ResourceState from "../../components/pickup/ResourceState";
import usePickupResource from "../../hooks/usePickupResource";
import { pickupApi } from "../../api/pickupApi";
import { errorMessage } from "../../api/client";
import { money, pickupStatus } from "../../helpers/collection";
import { colors, styles as s } from "../../theme";

const MATERIAL_LABELS = {
  PET: "Nhựa PET",
  HDPE: "Nhựa HDPE",
  PVC: "Nhựa PVC",
  PAPER: "Giấy",
  CARDBOARD: "Giấy carton",
  ALUMINUM: "Nhôm",
  IRON: "Sắt",
  STEEL: "Thép",
  COPPER: "Đồng",
  ELECTRONIC_WASTE: "Rác thải điện tử",
};

export default function SubmitResultScreen({ route, navigation }) {
  const id = route.params.pickupId;
  const loader = useCallback((signal) => pickupApi.getCollection(id, signal), [id]);
  const { data, setData, loading, error, reload } = usePickupResource(loader);
  const [busy, setBusy] = useState(false);
  const [actionError, setActionError] = useState("");
  const [dialog, setDialog] = useState(null);
  const pending = useRef(false);

  function confirm(action, title, message) {
    setDialog({ action, title, message });
  }

  async function runConfirmed() {
    if (!dialog || pending.current) return;
    const { action } = dialog;
    setDialog(null);
    pending.current = true;
    setBusy(true);
    setActionError("");
    try {
      setData(await pickupApi.transition(id, action, data.revision));
    } catch (e) {
      setActionError(errorMessage(e));
    } finally {
      pending.current = false;
      setBusy(false);
    }
  }

  return (
    <Screen>
      <Text style={s.title}>Kết quả cân &amp; bàn giao</Text>
      <ResourceState loading={loading} error={error} retry={() => reload()} />
      {data && !loading ? (
        <>
          <FadeInView style={s.card}>
            <View style={[s.row, { justifyContent: "space-between", alignItems: "flex-start" }]}>
              <View style={[s.row, { flex: 1, alignItems: "flex-start", gap: 6 }]}>
                <Feather name="map-pin" size={15} color={colors.primary} style={{ marginTop: 3 }} />
                <Text style={[s.text, { flex: 1 }]}>{data.address}</Text>
              </View>
            </View>
            <StatusBadge
              label={pickupStatus(data.status)}
              tone={data.status === "DONE" ? "green" : data.status === "CANCELLED" ? "red" : "blue"}
            />
          </FadeInView>

          <FadeInView delay={50} style={s.card}>
            <Text style={s.sectionTitle}>Chi tiết phế liệu ({data.items.length} loại)</Text>
            {data.items.map((i, idx) => (
              <View
                key={i.id}
                style={{
                  flexDirection: "row",
                  justifyContent: "space-between",
                  alignItems: "center",
                  paddingTop: idx === 0 ? 4 : 10,
                  borderTopWidth: idx === 0 ? 0 : 1,
                  borderTopColor: colors.border,
                }}
              >
                <View style={{ flex: 1, gap: 2 }}>
                  <Text style={s.label}>{MATERIAL_LABELS[i.materialType] || i.materialType}</Text>
                  <Text style={s.muted}>{i.weightKg} kg × {money(i.pricePerKg)}/kg</Text>
                </View>
                <Text style={{ fontFamily: "Inter_700Bold", fontSize: 15, color: colors.ink }}>
                  {money(i.subTotal)}
                </Text>
              </View>
            ))}
          </FadeInView>

          <FadeInView delay={100} style={[s.card, { backgroundColor: colors.primarySoft, borderColor: colors.lime }]}>
            <View style={[s.row, { justifyContent: "space-between" }]}>
              <Text style={[s.label, { color: colors.primaryDark }]}>Tổng khối lượng</Text>
              <Text style={{ fontFamily: "Inter_700Bold", fontSize: 15, color: colors.primaryDark }}>
                {data.totalWeightKg} kg
              </Text>
            </View>
            <View style={[s.row, { justifyContent: "space-between" }]}>
              <Text style={[s.sectionTitle, { color: colors.primaryDark }]}>Tổng tiền người bán nhận</Text>
              <Text style={{ fontFamily: "Inter_700Bold", fontSize: 20, color: colors.primaryDark }}>
                {money(data.netAmount ?? data.grossAmount)}
              </Text>
            </View>
          </FadeInView>

          {data.status === "IN_PROGRESS" ? (
            <Button
              title="Xác nhận & gửi người bán"
              disabled={busy || !data.items.length}
              loading={busy}
              onPress={() =>
                confirm(
                  "submit-weigh",
                  "Gửi kết quả cân?",
                  "Kiểm tra lại khối lượng và đơn giá trước khi gửi người bán xác nhận.",
                )
              }
            />
          ) : null}

          {data.status === "WEIGHED" ? (
            <Text style={s.muted}>Đã gửi kết quả cân. Đang chờ người bán xác nhận.</Text>
          ) : null}

          {data.status === "SELLER_CONFIRMED" ? (
            <Button
              title="Hoàn tất & bàn giao chủ kho"
              disabled={busy}
              loading={busy}
              onPress={() =>
                confirm(
                  "finalize",
                  "Bàn giao chủ kho?",
                  "Người bán đã đồng ý kết quả cân. Chuyển đơn sang chủ kho thanh toán.",
                )
              }
            />
          ) : null}

          {data.status === "SCHEDULED" && data.checkIn ? (
            <Button
              title="Mở lại để cân & định giá lại"
              disabled={busy}
              loading={busy}
              onPress={() =>
                confirm("reopen-weigh", "Mở lại bản cân?", "Mở lại bản nháp để chỉnh sửa kết quả cân.")
              }
            />
          ) : null}

          <View style={s.row}>
            {data.canEdit ? (
              <Button
                title="Sửa kết quả cân"
                variant="secondary"
                compact
                style={{ flex: 1 }}
                disabled={busy}
                onPress={() => navigation.navigate("ClassifyWeigh", { pickupId: id })}
              />
            ) : null}
            <Button
              title="Làm mới"
              variant="secondary"
              compact
              style={{ flex: 1 }}
              disabled={busy}
              onPress={() => reload(true)}
            />
          </View>
          {actionError ? <Text style={s.error} accessibilityRole="alert">{actionError}</Text> : null}
        </>
      ) : null}
      <AppDialog
        visible={Boolean(dialog)}
        title={dialog?.title || ""}
        message={dialog?.message || ""}
        tone="green"
        icon="help-circle"
        confirmLabel="Xác nhận"
        cancelLabel="Hủy"
        onConfirm={() => { void runConfirmed(); }}
        onClose={() => setDialog(null)}
      />
    </Screen>
  );
}

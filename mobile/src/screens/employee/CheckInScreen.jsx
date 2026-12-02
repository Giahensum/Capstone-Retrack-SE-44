import { useCallback, useRef, useState } from "react";
import { Image, Text, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import Screen from "../../components/common/Screen";
import Button from "../../components/common/Button";
import { AppDialog, FadeInView, StatusBadge } from "../../components/common/UiKit";
import ResourceState from "../../components/pickup/ResourceState";
import usePickupResource from "../../hooks/usePickupResource";
import { pickupApi } from "../../api/pickupApi";
import { errorMessage } from "../../api/client";
import { captureCheckInPhoto } from "../../helpers/checkInCapture";
import { pickupStatus } from "../../helpers/collection";
import { formatViDatetime } from "../../helpers/format";
import { colors, styles as s } from "../../theme";

export default function CheckInScreen({ route, navigation }) {
  const id = route.params.pickupId;
  const loader = useCallback((signal) => pickupApi.getCollection(id, signal), [id]);
  const { data, setData, loading, error, reload } = usePickupResource(loader);
  const [photo, setPhoto] = useState(null);
  const [busy, setBusy] = useState("");
  const [actionError, setActionError] = useState("");
  const [successOpen, setSuccessOpen] = useState(false);
  const pending = useRef(false);

  async function action(name, work) {
    if (pending.current) return;
    pending.current = true;
    setBusy(name);
    setActionError("");
    try {
      await work();
    } catch (e) {
      setActionError(errorMessage(e));
    } finally {
      pending.current = false;
      setBusy("");
    }
  }

  return (
    <Screen>
      <ResourceState loading={loading} error={error} retry={() => reload()} />
      {data && !loading ? (
        <>
          <Text style={s.title}>Check-in điểm bán</Text>
          <FadeInView style={s.card}>
            <View style={[s.row, { alignItems: "flex-start", gap: 8 }]}>
              <Feather name="map-pin" size={16} color={colors.primary} style={{ marginTop: 2 }} />
              <Text style={[s.text, { flex: 1 }]}>{data.address}</Text>
            </View>
            <StatusBadge
              label={pickupStatus(data.status)}
              tone={data.checkIn ? "green" : "amber"}
            />
          </FadeInView>

          {data.checkIn ? (
            <>
              <FadeInView delay={50} style={[s.card, { padding: 12 }]}>
                <Image
                  source={{ uri: data.checkIn.imageUrl }}
                  style={{ width: "100%", height: 280, borderRadius: 14, backgroundColor: colors.surface }}
                  resizeMode="cover"
                  accessibilityLabel="Ảnh check-in đã lưu"
                />
                <View style={[s.row, { gap: 6 }]}>
                  <Feather name="check-circle" size={15} color={colors.primary} />
                  <Text style={s.muted}>Đã check-in lúc {formatViDatetime(data.checkIn.checkedInAt)}</Text>
                </View>
              </FadeInView>
              <Button
                title={data.canEdit ? "Tiếp tục phân loại & cân" : "Xem kết quả cân"}
                onPress={() => navigation.replace("ClassifyWeigh", { pickupId: id })}
              />
            </>
          ) : data.status !== "SCHEDULED" ? (
            <Text style={s.error}>Đơn không ở trạng thái cho phép check-in.</Text>
          ) : (
            <>
              <FadeInView delay={50} style={[s.card, { padding: 12 }]}>
                {photo ? (
                  <Image
                    source={{ uri: photo.uri }}
                    style={{ width: "100%", height: 280, borderRadius: 14, backgroundColor: colors.surface }}
                    resizeMode="cover"
                    accessibilityLabel="Ảnh vừa chụp để check-in"
                  />
                ) : (
                  <View
                    style={{
                      minHeight: 200,
                      borderRadius: 14,
                      borderWidth: 1,
                      borderStyle: "dashed",
                      borderColor: colors.border,
                      backgroundColor: colors.surface,
                      alignItems: "center",
                      justifyContent: "center",
                      padding: 20,
                      gap: 10,
                    }}
                  >
                    <View
                      style={{
                        width: 52,
                        height: 52,
                        borderRadius: 26,
                        backgroundColor: colors.primarySoft,
                        alignItems: "center",
                        justifyContent: "center",
                      }}
                    >
                      <Feather name="camera" size={24} color={colors.primary} />
                    </View>
                    <Text style={[s.label, { textAlign: "center" }]}>Chụp ảnh xác nhận có mặt</Text>
                    <Text style={[s.muted, { textAlign: "center" }]}>
                      Chụp rõ địa điểm thu gom hoặc phế liệu tại nhà người bán.
                    </Text>
                  </View>
                )}
              </FadeInView>

              <Button
                title={photo ? "Chụp lại ảnh" : "Chụp ảnh tại địa điểm"}
                variant={photo ? "secondary" : "primary"}
                loading={busy === "photo"}
                disabled={!!busy}
                onPress={() =>
                  action("photo", async () => {
                    const captured = await captureCheckInPhoto();
                    if (captured) setPhoto(captured);
                  })
                }
              />

              <Button
                title="Xác nhận có mặt"
                loading={busy === "save"}
                disabled={!photo || !!busy}
                onPress={() =>
                  action("save", async () => {
                    if (Date.now() - Date.parse(photo.takenAt) > 600000) {
                      throw new Error("Ảnh đã quá 10 phút. Hãy chụp lại.");
                    }
                    const result = await pickupApi.checkIn(id, photo, null);
                    setData(result);
                    setPhoto(null);
                    setSuccessOpen(true);
                  })
                }
              />
            </>
          )}

          {actionError ? <Text accessibilityRole="alert" style={s.error}>{actionError}</Text> : null}
        </>
      ) : null}

      <AppDialog
        visible={successOpen}
        title="Check-in thành công"
        message="Bạn đã xác nhận có mặt tại điểm bán và có thể bắt đầu phân loại, cân phế liệu."
        tone="green"
        icon="check-circle"
        confirmLabel="Bắt đầu cân"
        cancelLabel="Đóng"
        onConfirm={() => {
          setSuccessOpen(false);
          navigation.replace("ClassifyWeigh", { pickupId: id });
        }}
        onClose={() => setSuccessOpen(false)}
      />
    </Screen>
  );
}

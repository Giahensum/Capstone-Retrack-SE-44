import { pickupScheduleLabel, pickupNotStarted, pickupWindowClosed } from "../../helpers/pickupSchedule";
import { useCallback, useEffect, useMemo, useState } from "react";
import { Image, Pressable, RefreshControl, Text, View } from "react-native";
import { useIsFocused } from "@react-navigation/native";
import Feather from "@expo/vector-icons/Feather";
import Screen from "../../components/common/Screen";
import Button from "../../components/common/Button";
import { AppDialog, FadeInView, StatusBadge, StepProgress } from "../../components/common/UiKit";
import PickupMap from "../../components/pickup/PickupMap";
import ResourceState from "../../components/pickup/ResourceState";
import RouteOptions from "../../components/pickup/RouteOptions";
import usePickupResource from "../../hooks/usePickupResource";
import useAcceptPickup from "../../hooks/useAcceptPickup";
import useEmployeeLocation from "../../hooks/useEmployeeLocation";
import { pickupApi } from "../../api/pickupApi";
import { errorMessage } from "../../api/client";
import { coordinatesOf } from "../../helpers/coordinates";
import { getRoutes } from "../../helpers/goongDirections";
import { selectRoute } from "../../helpers/routeSelection";
import {
  ROUTE_VEHICLES,
  formatRouteDistance,
  formatRouteDuration,
} from "../../helpers/routePreferences";
import { callSeller, openSellerMaps } from "../../helpers/pickupLinks";
import { colors, styles as s } from "../../theme";
import { pickupStatus } from "../../helpers/collection";

const PICKUP_STEPS = ["Check-in", "Cân & Định giá", "Bàn giao"];

function stepIndexFor(status) {
  if (status === "SCHEDULED") return 0;
  if (status === "IN_PROGRESS") return 1;
  if (status === "WEIGHED" || status === "SELLER_CONFIRMED") return 2;
  return 3;
}

export default function PickupDetailScreen({ route, navigation }) {
  const id = route.params?.pickupId || route.params?.pickup?.id;
  const loader = useCallback((signal) => pickupApi.getPickup(id, signal), [id]);
  const {
    data: pickup,
    setData,
    loading,
    refreshing,
    error,
    reload,
  } = usePickupResource(loader);
  const focused = useIsFocused();
  const gps = useEmployeeLocation(focused);
  const [scheduleNow, setScheduleNow] = useState(() => Date.now());
  useEffect(() => {
    const timer = setInterval(() => setScheduleNow(Date.now()), 15000);
    return () => clearInterval(timer);
  }, []);
  const [vehicle, setVehicle] = useState(null);
  const [routeResult, setRouteResult] = useState(null);
  const [retry, setRetry] = useState(0);
  const [quickDialogOpen, setQuickDialogOpen] = useState(false);
  const [quickBusy, setQuickBusy] = useState(false);
  const [quickError, setQuickError] = useState("");

  async function runQuickComplete() {
    if (quickBusy) return;
    setQuickDialogOpen(false);
    setQuickBusy(true);
    setQuickError("");
    try {
      await pickupApi.quickComplete(id);
      navigation.replace("SubmitResult", { pickupId: id });
    } catch (e) {
      setQuickError(errorMessage(e));
    } finally {
      setQuickBusy(false);
    }
  }
  const destination = coordinatesOf(pickup);
  const destLat = destination?.latitude;
  const destLng = destination?.longitude;
  const originLat = gps.location?.latitude;
  const originLng = gps.location?.longitude;

  const requestKey =
    focused && vehicle && destination && gps.location
      ? JSON.stringify([id, originLat, originLng, destLat, destLng, vehicle, retry])
      : null;
  const currentResult = requestKey && routeResult?.key === requestKey ? routeResult : null;
  const routeLoading = Boolean(requestKey && !currentResult);
  const routeError = currentResult?.error;
  const directions = useMemo(
    () => selectRoute(currentResult?.routes, "balanced"),
    [currentResult],
  );
  const vehicleLabel = ROUTE_VEHICLES.find((option) => option.value === vehicle)?.label;
  const { acceptingId, confirm } = useAcceptPickup(
    () => {
      setData((previous) => ({
        ...previous,
        status: "SCHEDULED",
        isAcceptedByMe: true,
      }));
      void reload(true);
    },
    () => {
      void reload(true);
    },
  );

  useEffect(() => {
    if (!requestKey) return;
    const controller = new AbortController();
    getRoutes(originLat, originLng, destLat, destLng, { vehicle, signal: controller.signal })
      .then((routes) => {
        if (!controller.signal.aborted) setRouteResult({ key: requestKey, routes, error: "" });
      })
      .catch((e) => {
        if (!controller.signal.aborted) {
          setRouteResult({
            key: requestKey,
            routes: [],
            error: e?.response
              ? "Chưa tải được chỉ đường. Hãy thử lại hoặc mở Google Maps."
              : e.message || "Không tải được tuyến đường.",
          });
        }
      });
    return () => controller.abort();
  }, [requestKey, destLat, destLng, originLat, originLng, vehicle]);

  return (
    <Screen
      refreshControl={
        <RefreshControl
          refreshing={refreshing}
          onRefresh={() => reload(true)}
          colors={[colors.primary]}
        />
      }
    >
      <ResourceState loading={loading} error={error} retry={() => reload()} />
      {!loading && pickup ? (
        <>
          {pickup.isAcceptedByMe ? (
            <StepProgress steps={PICKUP_STEPS} activeIndex={stepIndexFor(pickup.status)} />
          ) : null}

          <FadeInView style={s.card}>
            <View style={[s.row, { justifyContent: "space-between", alignItems: "flex-start" }]}>
              <View style={{ flex: 1, gap: 6 }}>
                <Text style={[s.title, { fontSize: 19 }]}>{pickup.sellerName}</Text>
                <StatusBadge
                  label={pickupStatus(pickup.status)}
                  tone={pickup.status === "DONE" ? "green" : pickup.status === "CANCELLED" ? "red" : "blue"}
                />
              </View>
              {pickup.sellerPhone ? (
                <Pressable
                  accessibilityRole="button"
                  accessibilityLabel={`Gọi ${pickup.sellerName}`}
                  onPress={() => callSeller(pickup.sellerPhone)}
                  style={{
                    width: 42,
                    height: 42,
                    borderRadius: 21,
                    backgroundColor: colors.primarySoft,
                    alignItems: "center",
                    justifyContent: "center",
                  }}
                >
                  <Feather name="phone" size={18} color={colors.primary} />
                </Pressable>
              ) : null}
            </View>

            <View style={{ gap: 8, paddingTop: 4 }}>
              <View style={[s.row, { alignItems: "flex-start", gap: 8 }]}>
                <Feather name="map-pin" size={15} color={colors.primary} style={{ marginTop: 2 }} />
                <Text style={[s.text, { flex: 1 }]}>{pickup.address}</Text>
              </View>
              <View style={[s.row, { gap: 8 }]}>
                <Feather name="phone" size={14} color={colors.muted} />
                <Text selectable style={s.muted}>{pickup.sellerPhone || "Chưa có số điện thoại"}</Text>
              </View>
              <View style={[s.row, { gap: 8 }]}>
                <Feather name="clock" size={14} color={colors.muted} />
                <Text style={s.muted}>{pickupScheduleLabel(pickup)}</Text>
              </View>
              {pickup.description ? (
                <View style={{ backgroundColor: colors.surface, borderRadius: 12, padding: 10 }}>
                  <Text style={s.text}>{pickup.description}</Text>
                </View>
              ) : null}
            </View>

            {pickup.requestImageUrl ? (
              <Image
                source={{ uri: pickup.requestImageUrl }}
                accessibilityLabel="Ảnh phế liệu người bán cung cấp"
                style={{ width: "100%", height: 210, borderRadius: 14, backgroundColor: colors.surface }}
                resizeMode="cover"
              />
            ) : null}
          </FadeInView>

          {pickup.isAcceptedByMe && pickup.status === "SCHEDULED" && pickupWindowClosed(pickup, scheduleNow) ? (
            <View style={[s.card, { backgroundColor: colors.amberBg, borderColor: "#FCD34D" }]}>
              <Text style={[s.label, { color: colors.amberText }]}>
                Khung thu gom đã kết thúc. Liên hệ chủ kho để xác nhận lịch mới.
              </Text>
            </View>
          ) : null}
          {pickup.isAcceptedByMe && pickupNotStarted(pickup, scheduleNow) ? (
            <View style={[s.card, { backgroundColor: colors.blueBg, borderColor: "#93C5FD" }]}>
              <Text style={[s.label, { color: colors.blueText }]}>
                Chưa đến khung giờ hẹn. Có thể xem trước tuyến đường và check-in khi đến giờ.
              </Text>
            </View>
          ) : null}

          {pickup.isAcceptedByMe ? (
            <FadeInView delay={50} style={s.card}>
              <Text style={s.sectionTitle}>Thao tác thu gom</Text>
              {pickup.status === "SCHEDULED" ? (
                <Button
                  disabled={pickupNotStarted(pickup, scheduleNow) || pickupWindowClosed(pickup, scheduleNow)}
                  title="Check-in tại địa điểm"
                  variant="primary"
                  onPress={() => navigation.navigate("CheckIn", { pickupId: id })}
                />
              ) : null}
              {pickup.status === "IN_PROGRESS" ? (
                <Button
                  title="Phân loại, cân & định giá"
                  variant="primary"
                  onPress={() => navigation.navigate("ClassifyWeigh", { pickupId: id })}
                />
              ) : null}
              <Button
                title={pickup.status === "SELLER_CONFIRMED" ? "Hoàn tất & bàn giao chủ kho" : "Kết quả & bàn giao"}
                variant={pickup.status === "WEIGHED" || pickup.status === "SELLER_CONFIRMED" ? "primary" : "secondary"}
                onPress={() => navigation.navigate("SubmitResult", { pickupId: id })}
              />
              {["SCHEDULED", "IN_PROGRESS", "WEIGHED", "SELLER_CONFIRMED"].includes(pickup.status) ? (
                <Button
                  title="Hoàn tất nhanh (Demo)"
                  icon="zap"
                  variant="ghost"
                  loading={quickBusy}
                  disabled={
                    quickBusy ||
                    (pickup.status === "SCHEDULED" &&
                      (pickupNotStarted(pickup, scheduleNow) || pickupWindowClosed(pickup, scheduleNow)))
                  }
                  onPress={() => setQuickDialogOpen(true)}
                />
              ) : null}
              {quickError ? <Text style={s.error}>{quickError}</Text> : null}
            </FadeInView>
          ) : null}

          <View style={{ gap: 10 }}>
            <Text style={s.sectionTitle}>Bản đồ &amp; chỉ đường</Text>
            <RouteOptions vehicle={vehicle} onVehicleChange={setVehicle} />
            {destination ? (
              <PickupMap
                pickups={[pickup]}
                employee={gps.location}
                routePoints={directions?.coordinates || []}
              />
            ) : (
              <View style={s.card}>
                <Text style={s.muted}>Đơn chưa có tọa độ. Bạn có thể mở Google Maps để tìm địa chỉ.</Text>
              </View>
            )}
            {gps.error ? <Text style={s.error}>{gps.error}</Text> : null}
            {routeLoading ? <Text style={s.muted}>Đang tính tuyến đường...</Text> : null}
            {routeError ? (
              <View style={s.card}>
                <Text style={s.error}>{routeError}</Text>
                <Button title="Thử lại chỉ đường" variant="secondary" compact onPress={() => setRetry((n) => n + 1)} />
              </View>
            ) : null}
            {directions ? (
              <View style={[s.card, { backgroundColor: colors.primarySoft, borderColor: colors.lime }]}>
                <Text style={[s.label, { color: colors.primaryDark }]}>{vehicleLabel}</Text>
                <View style={s.row}>
                  <Text style={[s.sectionTitle, { color: colors.primaryDark }]}>
                    {formatRouteDistance(directions.distanceMeters)}
                  </Text>
                  <Text style={s.muted}>·</Text>
                  <Text style={[s.sectionTitle, { color: colors.primaryDark }]}>
                    {formatRouteDuration(directions.durationSeconds)}
                  </Text>
                </View>
              </View>
            ) : null}
            <View style={s.row}>
              <Button
                title="Vị trí của tôi"
                variant="secondary"
                compact
                style={{ flex: 1 }}
                loading={gps.loading}
                onPress={gps.refresh}
              />
              <Button
                title="Mở Google Maps"
                variant="secondary"
                compact
                style={{ flex: 1 }}
                disabled={!vehicle}
                onPress={() => openSellerMaps(pickup, vehicle)}
              />
            </View>
          </View>

          {!pickup.isAcceptedByMe && pickup.status === "PENDING" ? (
            <Button
              title="Nhận đơn thu gom"
              loading={acceptingId === pickup.id}
              onPress={() => confirm(pickup)}
            />
          ) : null}
        </>
      ) : null}

      <AppDialog
        visible={quickDialogOpen}
        title="Hoàn tất nhanh bước thu gom?"
        message="Hệ thống sẽ tự chọn 2–3 loại phế liệu theo bảng giá kho, chuyển đơn sang Chờ thanh toán và giữ hàng tạm trên xe chờ báo đầy xe / ngừng ca về kho kiểm đếm."
        tone="green"
        icon="zap"
        confirmLabel="Hoàn tất ngay"
        cancelLabel="Hủy"
        onConfirm={() => { void runQuickComplete(); }}
        onClose={() => setQuickDialogOpen(false)}
      />
    </Screen>
  );
}

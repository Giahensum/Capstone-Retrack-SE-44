import MoneyTextInput from '../../components/common/MoneyTextInput';
import { useCallback, useEffect, useRef, useState } from "react";
import { Pressable, Text, TextInput, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import Screen from "../../components/common/Screen";
import Button from "../../components/common/Button";
import { AppDialog, FadeInView, FilterDropdown, StatusBadge } from "../../components/common/UiKit";
import ResourceState from "../../components/pickup/ResourceState";
import { pickupApi } from "../../api/pickupApi";
import { errorMessage } from "../../api/client";
import { itemTotal, money, parsePrice, parseWeight, pickupStatus, validateRows } from "../../helpers/collection";
import { formatViDatetime } from "../../helpers/format";
import { colors, shadows, styles as s } from "../../theme";

export default function ClassifyWeighScreen({ route, navigation }) {
  const id = route.params.pickupId;
  const [data, setData] = useState(null);
  const [materials, setMaterials] = useState([]);
  const [rows, setRows] = useState([]);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");
  const [dirty, setDirty] = useState(false);
  const [conflict, setConflict] = useState(false);
  const [dialog, setDialog] = useState(null);
  const pending = useRef(false);
  const nextKey = useRef(0);

  const apply = useCallback((snapshot) => {
    setData(snapshot);
    setRows(
      snapshot.items.map((i) => ({
        key: String(++nextKey.current),
        materialType: i.materialType,
        weight: String(i.weightKg),
        price: String(i.pricePerKg),
      })),
    );
    setDirty(false);
    setConflict(false);
  }, []);

  const load = useCallback(
    async (signal = undefined) => {
      try {
        const [snapshot, catalog] = await Promise.all([
          pickupApi.getCollection(id, signal),
          pickupApi.getMaterials(id, signal),
        ]);
        if (!signal?.aborted) {
          apply(snapshot);
          setMaterials(catalog);
          setError("");
        }
      } catch (e) {
        if (!signal?.aborted) setError(errorMessage(e));
      } finally {
        if (!signal?.aborted) setLoading(false);
      }
    },
    [id, apply],
  );

  useEffect(() => {
    const controller = new AbortController();
    Promise.all([pickupApi.getCollection(id, controller.signal), pickupApi.getMaterials(id, controller.signal)])
      .then(([snapshot, catalog]) => {
        if (!controller.signal.aborted) {
          apply(snapshot);
          setMaterials(catalog);
          setError("");
        }
      })
      .catch((e) => {
        if (!controller.signal.aborted) setError(errorMessage(e));
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false);
      });
    return () => controller.abort();
  }, [id, apply]);

  useEffect(
    () =>
      navigation.addListener("beforeRemove", (event) => {
        if (!dirty && !pending.current) return;
        event.preventDefault();
        if (pending.current) return;
        setDialog({
          title: "Chưa lưu thay đổi",
          message: "Rời màn hình lúc này sẽ bỏ các thay đổi chưa lưu.",
          tone: "amber",
          icon: "alert-triangle",
          confirmLabel: "Bỏ thay đổi",
          cancelLabel: "Ở lại",
          onConfirm: () => {
            setDialog(null);
            navigation.dispatch(event.data.action);
          },
        });
      }),
    [navigation, dirty],
  );

  const editable = data?.canEdit && !saving && !loading && !conflict;
  function change(key, field, value) {
    setRows((old) => old.map((r) => (r.key === key ? { ...r, [field]: value } : r)));
    setDirty(true);
  }

  let total = null;
  try {
    total = validateRows(rows).reduce((sum, i) => sum + itemTotal(i.weightKg, i.pricePerKg), 0);
  } catch {
    /* Chưa tính tổng khi còn dòng nhập sai. */
  }

  async function save() {
    if (pending.current || !editable) return;
    setError("");
    let items;
    try {
      items = validateRows(rows);
    } catch (e) {
      setError(e.message);
      return;
    }
    pending.current = true;
    setSaving(true);
    try {
      const snapshot = await pickupApi.saveClassification(id, data.revision, items);
      apply(snapshot);
      setDialog({
        title: "Đã lưu bản nháp cân",
        message: "Kết quả cân đã lưu trên hệ thống. Bạn có thể tiếp tục gửi cho người bán xác nhận.",
        tone: "green",
        icon: "check-circle",
        confirmLabel: "Đã hiểu",
        cancelLabel: "",
        onConfirm: () => setDialog(null),
      });
    } catch (e) {
      setError(errorMessage(e));
      if (e?.response?.status === 409) setConflict(true);
    } finally {
      pending.current = false;
      setSaving(false);
    }
  }

  function reload() {
    const refresh = () => {
      setDialog(null);
      setLoading(true);
      void load();
    };
    if (dirty) {
      setDialog({
        title: "Tải lại dữ liệu?",
        message: "Các thay đổi chưa lưu sẽ bị bỏ.",
        tone: "amber",
        icon: "refresh-cw",
        confirmLabel: "Tải lại",
        cancelLabel: "Hủy",
        onConfirm: refresh,
      });
    } else {
      refresh();
    }
  }

  return (
    <Screen>
      <ResourceState loading={loading} error={!data ? error : ""} retry={() => load()} />
      {data && !loading ? (
        <>
          <FadeInView style={s.card}>
            <View style={[s.row, { justifyContent: "space-between", alignItems: "flex-start" }]}>
              <View style={[s.row, { flex: 1, alignItems: "flex-start", gap: 7 }]}>
                <Feather name="map-pin" size={15} color={colors.primary} style={{ marginTop: 2 }} />
                <Text style={[s.text, { flex: 1 }]}>{data.address}</Text>
              </View>
            </View>
            <View style={[s.row, { justifyContent: "space-between" }]}>
              <StatusBadge label={pickupStatus(data.status)} tone={data.canEdit ? "blue" : "green"} />
              <Text style={s.muted}>{rows.length} loại phế liệu</Text>
            </View>
            {!data.canEdit ? (
              <Text style={s.error}>Chỉ được chỉnh sửa sau khi check-in và trước khi gửi kết quả cân.</Text>
            ) : null}
          </FadeInView>

          {rows.length === 0 ? (
            <FadeInView style={[s.card, { alignItems: "center", paddingVertical: 24, gap: 6 }]}>
              <Feather name="layers" size={22} color={colors.primary} />
              <Text style={s.sectionTitle}>Chưa có dòng phế liệu</Text>
              <Text style={[s.muted, { textAlign: "center" }]}>
                Nhấn nút bên dưới để thêm từng loại phế liệu cần cân.
              </Text>
            </FadeInView>
          ) : null}

          {rows.map((row, index) => {
            const material = materials.find((m) => m.code === row.materialType);
            const weight = parseWeight(row.weight);
            const price = parsePrice(row.price);
            const subTotal =
              Number.isFinite(weight) && weight > 0 && Number.isFinite(price) && price > 0
                ? money(itemTotal(weight, price))
                : "—";

            return (
              <FadeInView key={row.key} delay={Math.min(index * 35, 140)} style={s.card}>
                <View style={[s.row, { justifyContent: "space-between" }]}>
                  <Text style={s.overline}>PHẾ LIỆU #{index + 1}</Text>
                  <Pressable
                    accessibilityRole="button"
                    accessibilityLabel="Xóa loại phế liệu"
                    disabled={!editable}
                    onPress={() =>
                      setDialog({
                        title: "Xóa loại phế liệu?",
                        message: "Thay đổi sẽ có hiệu lực sau khi bạn nhấn Lưu bản nháp.",
                        tone: "red",
                        icon: "trash-2",
                        confirmLabel: "Xóa",
                        cancelLabel: "Hủy",
                        onConfirm: () => {
                          setDialog(null);
                          setRows((old) => old.filter((r) => r.key !== row.key));
                          setDirty(true);
                        },
                      })
                    }
                    style={{ padding: 4, opacity: editable ? 1 : 0.35 }}
                  >
                    <Feather name="trash-2" size={16} color={colors.redText} />
                  </Pressable>
                </View>

                <FilterDropdown
                  label="Chọn loại phế liệu"
                  icon="layers"
                  value={row.materialType}
                  onChange={(code) => {
                    if (editable) change(row.key, "materialType", code);
                  }}
                  options={materials.map((m) => ({
                    value: m.code,
                    label: m.label,
                    disabled: !editable || rows.some((r) => r.key !== row.key && r.materialType === m.code),
                  }))}
                />

                {material?.referencePrice != null ? (
                  <View
                    style={[
                      s.row,
                      {
                        justifyContent: "space-between",
                        backgroundColor: colors.surface,
                        borderRadius: 10,
                        paddingHorizontal: 10,
                        paddingVertical: 7,
                      },
                    ]}
                  >
                    <Text style={[s.muted, { flex: 1, fontSize: 12 }]}>
                      Giá kho: <Text style={{ fontFamily: "Inter_700Bold", color: colors.ink }}>{money(material.referencePrice)}/kg</Text>
                      {material.effectiveDate ? ` · ${formatViDatetime(material.effectiveDate)}` : ""}
                    </Text>
                    {material.referencePrice > 0 && editable ? (
                      <Pressable
                        onPress={() => change(row.key, "price", String(Math.round(material.referencePrice)))}
                        style={{
                          paddingHorizontal: 9,
                          paddingVertical: 4,
                          borderRadius: 8,
                          backgroundColor: colors.primarySoft,
                        }}
                      >
                        <Text style={{ fontFamily: "Inter_700Bold", fontSize: 11.5, color: colors.primaryDark }}>
                          Áp giá
                        </Text>
                      </Pressable>
                    ) : null}
                  </View>
                ) : (
                  <Text style={[s.muted, { fontSize: 12 }]}>Chưa có giá kho. Nhập đơn giá thỏa thuận với người bán.</Text>
                )}

                {/* 2 cột Khối lượng & Đơn giá song song gọn gàng */}
                <View style={s.row}>
                  <View style={{ flex: 1, gap: 5 }}>
                    <Text style={[s.label, { fontSize: 12 }]}>Khối lượng (kg)</Text>
                    <TextInput
                      accessibilityLabel={`Khối lượng ${material?.label || index + 1}`}
                      style={s.input}
                      editable={!!editable}
                      keyboardType="decimal-pad"
                      maxLength={9}
                      value={row.weight}
                      placeholder="12,5"
                      placeholderTextColor={colors.subtle}
                      onChangeText={(v) => change(row.key, "weight", v)}
                    />
                  </View>
                  <View style={{ flex: 1, gap: 5 }}>
                    <Text style={[s.label, { fontSize: 12 }]}>Đơn giá (₫/kg)</Text>
                    <MoneyTextInput
                      accessibilityLabel={`Đơn giá ${material?.label || index + 1}`}
                      style={s.input}
                      editable={!!editable}
                      keyboardType="number-pad"
                      maxLength={8}
                      value={row.price}
                      placeholder="15.000"
                      placeholderTextColor={colors.subtle}
                      onChangeText={(v) => change(row.key, "price", v)}
                    />
                  </View>
                </View>

                <View style={[s.row, { justifyContent: "space-between", paddingTop: 4, borderTopWidth: 1, borderTopColor: colors.border }]}>
                  <Text style={s.muted}>Thành tiền</Text>
                  <Text style={{ fontFamily: "Inter_700Bold", fontSize: 15.5, color: colors.primaryDark }}>
                    {subTotal}
                  </Text>
                </View>
              </FadeInView>
            );
          })}

          <Button
            title="Thêm loại phế liệu"
            icon="plus"
            variant="secondary"
            disabled={!editable || rows.length >= materials.length}
            onPress={() => {
              const material = materials.find((m) => !rows.some((r) => r.materialType === m.code));
              if (material) {
                setRows((old) => [
                  ...old,
                  { key: String(++nextKey.current), materialType: material.code, weight: "", price: "" },
                ]);
                setDirty(true);
              }
            }}
          />

          {/* Thẻ tổng kết màu xanh rừng đậm */}
          <View
            style={[
              {
                backgroundColor: colors.primaryDark,
                borderRadius: 16,
                padding: 16,
                gap: 4,
              },
              shadows.md,
            ]}
          >
            <View style={[s.row, { justifyContent: "space-between" }]}>
              <Text style={{ fontFamily: "Inter_600SemiBold", fontSize: 13, color: "rgba(255,255,255,0.8)" }}>
                Tổng giá trị tạm tính
              </Text>
              <Text style={{ fontFamily: "Inter_600SemiBold", fontSize: 11.5, color: colors.mint }}>
                {dirty ? "Chưa lưu nháp" : "Đã đồng bộ"}
              </Text>
            </View>
            <Text style={{ fontFamily: "Inter_700Bold", fontSize: 24, color: "#FFFFFF", letterSpacing: -0.5 }}>
              {total == null ? "—" : money(total)}
            </Text>
          </View>

          {error ? <Text accessibilityRole="alert" style={s.error}>{error}</Text> : null}

          <View style={{ gap: 10 }}>
            <Button
              title="Lưu bản nháp kết quả cân"
              icon="save"
              loading={saving}
              disabled={!editable || !dirty}
              onPress={() => {
                if (!rows.length) {
                  setDialog({
                    title: "Xóa toàn bộ các dòng cân?",
                    message: "Bản nháp sẽ không còn loại phế liệu nào.",
                    tone: "amber",
                    icon: "alert-triangle",
                    confirmLabel: "Xác nhận lưu",
                    cancelLabel: "Hủy",
                    onConfirm: () => {
                      setDialog(null);
                      void save();
                    },
                  });
                } else {
                  void save();
                }
              }}
            />
            <Button
              title="Xem kết quả & gửi người bán"
              icon="send"
              variant={dirty ? "secondary" : "primary"}
              disabled={saving || dirty}
              onPress={() => navigation.navigate("SubmitResult", { pickupId: id })}
            />
            <Button
              title="Tải lại dữ liệu máy chủ"
              icon="refresh-cw"
              variant="secondary"
              compact
              disabled={saving}
              onPress={reload}
            />
          </View>
        </>
      ) : null}

      <AppDialog
        visible={Boolean(dialog)}
        title={dialog?.title || ""}
        message={dialog?.message || ""}
        tone={dialog?.tone || "green"}
        icon={dialog?.icon || "info"}
        confirmLabel={dialog?.confirmLabel || "Xác nhận"}
        cancelLabel={dialog?.cancelLabel ?? "Hủy"}
        onConfirm={dialog?.onConfirm}
        onClose={() => setDialog(null)}
      />
    </Screen>
  );
}

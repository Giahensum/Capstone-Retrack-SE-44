import { useEffect, useState } from "react";
import { Animated, Modal, Pressable, ScrollView, StyleSheet, Text, TextInput, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import { colors, shadows, styles as s } from "../../theme";

const TONES = {
  green: { bg: colors.primarySoft, text: colors.primaryDark, dot: colors.primary, border: colors.lime },
  amber: { bg: colors.amberBg, text: colors.amberText, dot: "#D97706", border: colors.amberBorder },
  blue: { bg: colors.blueBg, text: colors.blueText, dot: "#2563EB", border: colors.blueBorder },
  red: { bg: colors.redBg, text: colors.redText, dot: "#DC2626", border: colors.redBorder },
  gray: { bg: colors.grayBg, text: colors.grayText, dot: "#6B7280", border: colors.border },
};

export function FadeInView({ delay = 0, style = undefined, children }) {
  const [opacity] = useState(() => new Animated.Value(0));
  const [translateY] = useState(() => new Animated.Value(8));

  useEffect(() => {
    Animated.parallel([
      Animated.timing(opacity, { toValue: 1, duration: 220, delay, useNativeDriver: true }),
      Animated.timing(translateY, { toValue: 0, duration: 220, delay, useNativeDriver: true }),
    ]).start();
  }, [delay, opacity, translateY]);

  return (
    <Animated.View style={[{ opacity, transform: [{ translateY }] }, style]}>
      {children}
    </Animated.View>
  );
}

// Đầu trang màu xanh rừng toàn chiều ngang + thẻ KPI nổi chồng lấn (phong cách Grab/Ahamove Driver).
export function CommandHeader({ greeting, subtitle, badge, badgeTone = "green", stats = [] }) {
  const dotColor = badgeTone === "amber" ? "#F59E0B" : "#4ADE80";
  return (
    <View style={{ marginBottom: stats.length > 0 ? 4 : 0 }}>
      <View
        style={{
          backgroundColor: colors.primaryDark,
          paddingHorizontal: 18,
          paddingTop: 14,
          paddingBottom: stats.length > 0 ? 48 : 22,
          overflow: "hidden",
        }}
      >
        {/* Vòng tròn trang trí nhẹ tạo chiều sâu hiện đại */}
        <View
          pointerEvents="none"
          style={{
            position: "absolute",
            right: -36,
            top: -36,
            width: 150,
            height: 150,
            borderRadius: 75,
            backgroundColor: "rgba(255,255,255,0.06)",
          }}
        />
        <View
          pointerEvents="none"
          style={{
            position: "absolute",
            right: 40,
            bottom: -54,
            width: 110,
            height: 110,
            borderRadius: 55,
            backgroundColor: "rgba(163,241,178,0.07)",
          }}
        />

        <View style={[s.row, { justifyContent: "space-between", alignItems: "flex-start" }]}>
          <View style={{ flex: 1, gap: 4 }}>
            <Text style={{ fontFamily: "Inter_700Bold", fontSize: 21, color: "#FFFFFF", letterSpacing: -0.4 }}>
              {greeting}
            </Text>
            {subtitle ? (
              <Text style={{ fontFamily: "Inter_400Regular", fontSize: 13, color: "rgba(255,255,255,0.72)" }}>
                {subtitle}
              </Text>
            ) : null}
          </View>
          {badge ? (
            <View
              style={{
                flexDirection: "row",
                alignItems: "center",
                gap: 6,
                backgroundColor: "rgba(255,255,255,0.12)",
                borderWidth: 1,
                borderColor: "rgba(255,255,255,0.16)",
                paddingVertical: 5,
                paddingHorizontal: 10,
                borderRadius: 99,
              }}
            >
              <View style={{ width: 7, height: 7, borderRadius: 4, backgroundColor: dotColor }} />
              <Text style={{ fontFamily: "Inter_600SemiBold", fontSize: 11, color: "#FFFFFF" }}>{badge}</Text>
            </View>
          ) : null}
        </View>
      </View>

      {stats.length > 0 ? (
        <FadeInView
          style={{
            marginHorizontal: 16,
            marginTop: -32,
            backgroundColor: colors.card,
            borderRadius: 18,
            paddingVertical: 14,
            paddingHorizontal: 8,
            flexDirection: "row",
            borderWidth: 1,
            borderColor: colors.border,
            ...shadows.md,
          }}
        >
          {stats.map((item, idx) => (
            <View
              key={item.label}
              style={{
                flex: 1,
                alignItems: "center",
                gap: 3,
                borderLeftWidth: idx === 0 ? 0 : 1,
                borderLeftColor: colors.border,
                paddingHorizontal: 6,
              }}
            >
              <Text
                style={{
                  fontFamily: "Inter_700Bold",
                  fontSize: 22,
                  color: idx === 0 ? colors.primary : colors.ink,
                  letterSpacing: -0.5,
                }}
              >
                {item.value}
              </Text>
              <Text numberOfLines={1} style={{ fontFamily: "Inter_600SemiBold", fontSize: 11.5, color: colors.muted }}>
                {item.label}
              </Text>
            </View>
          ))}
        </FadeInView>
      ) : null}
    </View>
  );
}

// Giữ alias HeroBanner để tương thích ngược.
export const HeroBanner = CommandHeader;

export function SegmentedTabs({ options, value, onChange }) {
  const [width, setWidth] = useState(0);
  const activeIndex = Math.max(0, options.findIndex((o) => o.value === value));
  const [slideX] = useState(() => new Animated.Value(0));
  const itemWidth = width > 6 && options.length > 0 ? (width - 6) / options.length : 0;

  useEffect(() => {
    if (itemWidth <= 0) return;
    Animated.spring(slideX, {
      toValue: activeIndex * itemWidth,
      speed: 24,
      bounciness: 4,
      useNativeDriver: true,
    }).start();
  }, [activeIndex, itemWidth, slideX]);

  return (
    <View
      onLayout={(e) => setWidth(e.nativeEvent.layout.width)}
      style={{
        flexDirection: "row",
        backgroundColor: colors.surface,
        borderRadius: 12,
        padding: 3,
        position: "relative",
      }}
    >
      {itemWidth > 0 ? (
        <Animated.View
          pointerEvents="none"
          style={[
            {
              position: "absolute",
              top: 3,
              bottom: 3,
              left: 3,
              width: itemWidth,
              borderRadius: 9,
              backgroundColor: colors.card,
              transform: [{ translateX: slideX }],
            },
            shadows.sm,
          ]}
        />
      ) : null}
      {options.map((opt) => {
        const active = value === opt.value;
        return (
          <Pressable
            key={String(opt.value)}
            accessibilityRole="button"
            accessibilityState={{ selected: active }}
            onPress={() => onChange(opt.value)}
            style={({ pressed }) => ({
              flex: 1,
              flexDirection: "row",
              alignItems: "center",
              justifyContent: "center",
              gap: 6,
              paddingVertical: 9,
              paddingHorizontal: 10,
              borderRadius: 9,
              backgroundColor: itemWidth <= 0 && active ? colors.card : "transparent",
              opacity: pressed ? 0.8 : 1,
            })}
          >
            {opt.icon ? (
              <Feather name={opt.icon} size={14} color={active ? colors.primaryDark : colors.muted} />
            ) : null}
            <Text
              numberOfLines={1}
              style={{
                fontFamily: active ? "Inter_700Bold" : "Inter_600SemiBold",
                fontSize: 13,
                color: active ? colors.primaryDark : colors.muted,
              }}
            >
              {opt.label}
            </Text>
          </Pressable>
        );
      })}
    </View>
  );
}

// Quan trọng: flexGrow: 0 ngăn ScrollView ngang bị kéo dãn chiều cao khi nằm trong ScrollView dọc.
export function FilterChips({ options, value, onChange }) {
  return (
    <ScrollView
      horizontal
      showsHorizontalScrollIndicator={false}
      style={{ flexGrow: 0, flexShrink: 0 }}
      contentContainerStyle={{ gap: 8, paddingVertical: 2, alignItems: "center" }}
    >
      {options.map((opt) => {
        const active = value === opt.value;
        return (
          <Pressable
            key={String(opt.value ?? "all")}
            accessibilityRole="button"
            accessibilityState={{ selected: active }}
            onPress={() => onChange(opt.value)}
            style={({ pressed }) => ({
              paddingVertical: 7,
              paddingHorizontal: 13,
              borderRadius: 99,
              borderWidth: 1,
              borderColor: active ? colors.primary : colors.border,
              backgroundColor: active ? colors.primary : colors.card,
              opacity: pressed ? 0.82 : 1,
            })}
          >
            <Text
              numberOfLines={1}
              style={{
                fontFamily: "Inter_600SemiBold",
                fontSize: 12.5,
                color: active ? "#FFFFFF" : colors.inkSoft,
              }}
            >
              {opt.label}
            </Text>
          </Pressable>
        );
      })}
    </ScrollView>
  );
}

export function StatusBadge({ label, tone = "green", dot = true }) {
  const palette = TONES[tone] || TONES.green;
  return (
    <View
      style={{
        alignSelf: "flex-start",
        flexDirection: "row",
        alignItems: "center",
        gap: 5,
        paddingVertical: 4,
        paddingHorizontal: 9,
        borderRadius: 8,
        backgroundColor: palette.bg,
        borderWidth: 1,
        borderColor: palette.border,
      }}
    >
      {dot ? <View style={{ width: 6, height: 6, borderRadius: 3, backgroundColor: palette.dot }} /> : null}
      <Text style={{ fontFamily: "Inter_600SemiBold", fontSize: 11.5, color: palette.text }}>
        {label}
      </Text>
    </View>
  );
}

export function SearchBar({ value, onChangeText, onSubmit, placeholder }) {
  return (
    <View
      style={{
        flexDirection: "row",
        alignItems: "center",
        backgroundColor: colors.surface,
        borderRadius: 12,
        borderWidth: 1,
        borderColor: colors.border,
        paddingLeft: 12,
        paddingRight: 6,
        minHeight: 42,
        gap: 8,
      }}
    >
      <Feather name="search" size={16} color={colors.muted} />
      <TextInput
        style={{
          flex: 1,
          fontFamily: "Inter_400Regular",
          fontSize: 14,
          color: colors.ink,
          paddingVertical: 7,
        }}
        value={value}
        onChangeText={onChangeText}
        placeholder={placeholder}
        placeholderTextColor={colors.subtle}
        returnKeyType="search"
        onSubmitEditing={onSubmit}
        maxLength={100}
      />
      {value ? (
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Xóa tìm kiếm"
          onPress={() => {
            onChangeText("");
            onSubmit?.("");
          }}
          style={{ padding: 6 }}
        >
          <Feather name="x-circle" size={16} color={colors.subtle} />
        </Pressable>
      ) : null}
    </View>
  );
}

export function PaginationBar({ page, totalPages, total, unit = "mục", busy = false, onChange }) {
  const safeTotalPages = Math.max(1, totalPages || 1);
  return (
    <View
      style={{
        flexDirection: "row",
        alignItems: "center",
        justifyContent: "space-between",
        backgroundColor: colors.card,
        borderRadius: 14,
        borderWidth: 1,
        borderColor: colors.border,
        paddingVertical: 8,
        paddingHorizontal: 10,
        marginTop: 2,
      }}
    >
      <Pressable
        accessibilityRole="button"
        disabled={page <= 1 || busy}
        onPress={() => onChange(page - 1)}
        style={{
          flexDirection: "row",
          alignItems: "center",
          gap: 3,
          paddingVertical: 6,
          paddingHorizontal: 10,
          borderRadius: 9,
          backgroundColor: page <= 1 || busy ? "transparent" : colors.surface,
          opacity: page <= 1 || busy ? 0.35 : 1,
        }}
      >
        <Feather name="chevron-left" size={16} color={colors.primaryDark} />
        <Text style={{ fontFamily: "Inter_600SemiBold", fontSize: 13, color: colors.primaryDark }}>Trước</Text>
      </Pressable>

      <Text style={s.muted}>
        <Text style={{ fontFamily: "Inter_700Bold", color: colors.ink }}>{page}/{safeTotalPages}</Text> · {total ?? 0} {unit}
      </Text>

      <Pressable
        accessibilityRole="button"
        disabled={page >= safeTotalPages || busy}
        onPress={() => onChange(page + 1)}
        style={{
          flexDirection: "row",
          alignItems: "center",
          gap: 3,
          paddingVertical: 6,
          paddingHorizontal: 10,
          borderRadius: 9,
          backgroundColor: page >= safeTotalPages || busy ? "transparent" : colors.surface,
          opacity: page >= safeTotalPages || busy ? 0.35 : 1,
        }}
      >
        <Text style={{ fontFamily: "Inter_600SemiBold", fontSize: 13, color: colors.primaryDark }}>Sau</Text>
        <Feather name="chevron-right" size={16} color={colors.primaryDark} />
      </Pressable>
    </View>
  );
}

export function EmptyState({ icon = "inbox", title, subtitle = "" }) {
  return (
    <FadeInView style={[s.card, { alignItems: "center", paddingVertical: 30, paddingHorizontal: 20, gap: 8 }]}>
      <View
        style={{
          width: 48,
          height: 48,
          borderRadius: 14,
          backgroundColor: colors.surface,
          borderWidth: 1,
          borderColor: colors.border,
          alignItems: "center",
          justifyContent: "center",
        }}
      >
        <Feather name={icon} size={22} color={colors.primary} />
      </View>
      <Text style={[s.sectionTitle, { textAlign: "center" }]}>{title}</Text>
      {subtitle ? <Text style={[s.muted, { textAlign: "center", maxWidth: 260 }]}>{subtitle}</Text> : null}
    </FadeInView>
  );
}

export function FilterDropdown({ label, icon = "sliders", options, value, onChange, style = undefined }) {
  const [open, setOpen] = useState(false);
  const [sheetY] = useState(() => new Animated.Value(280));
  const selected = options.find((o) => o.value === value) || options[0];
  const isFiltered = options.length > 0 && value !== options[0].value;

  useEffect(() => {
    if (!open) return;
    sheetY.setValue(280);
    Animated.spring(sheetY, {
      toValue: 0,
      speed: 22,
      bounciness: 4,
      useNativeDriver: true,
    }).start();
  }, [open, sheetY]);

  return (
    <>
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={`${label}: ${selected?.label || ""}`}
        onPress={() => setOpen(true)}
        style={({ pressed }) => [
          {
            flex: 1,
            flexDirection: "row",
            alignItems: "center",
            justifyContent: "space-between",
            gap: 6,
            minHeight: 40,
            paddingHorizontal: 11,
            paddingVertical: 7,
            borderRadius: 11,
            borderWidth: 1,
            borderColor: isFiltered ? colors.primary : colors.border,
            backgroundColor: isFiltered ? colors.primarySoft : colors.card,
            opacity: pressed ? 0.8 : 1,
          },
          style,
        ]}
      >
        <View style={{ flexDirection: "row", alignItems: "center", gap: 6, flex: 1 }}>
          <Feather name={icon} size={13.5} color={isFiltered ? colors.primaryDark : colors.muted} />
          <Text
            numberOfLines={1}
            style={{
              flex: 1,
              fontFamily: isFiltered ? "Inter_700Bold" : "Inter_600SemiBold",
              fontSize: 12.5,
              color: isFiltered ? colors.primaryDark : colors.ink,
            }}
          >
            {selected?.label || label}
          </Text>
        </View>
        <Feather name="chevron-down" size={15} color={isFiltered ? colors.primaryDark : colors.muted} />
      </Pressable>

      <Modal transparent statusBarTranslucent visible={open} animationType="fade" onRequestClose={() => setOpen(false)}>
        <View style={{ flex: 1, justifyContent: "flex-end" }}>
          <Pressable
            style={[StyleSheet.absoluteFill, { backgroundColor: "rgba(11, 46, 24, 0.42)" }]}
            onPress={() => setOpen(false)}
          />
          <Animated.View
            style={{
              backgroundColor: colors.card,
              borderTopLeftRadius: 24,
              borderTopRightRadius: 24,
              padding: 18,
              paddingBottom: 28,
              maxHeight: "72%",
              gap: 12,
              transform: [{ translateY: sheetY }],
            }}
          >
            <View style={{ alignSelf: "center", width: 38, height: 4, borderRadius: 2, backgroundColor: colors.borderStrong }} />
            <View style={[s.row, { justifyContent: "space-between" }]}>
              <Text style={[s.sectionTitle, { fontSize: 16 }]}>{label}</Text>
              <Pressable
                accessibilityRole="button"
                accessibilityLabel="Đóng"
                onPress={() => setOpen(false)}
                style={{
                  width: 32,
                  height: 32,
                  borderRadius: 16,
                  backgroundColor: colors.surface,
                  alignItems: "center",
                  justifyContent: "center",
                }}
              >
                <Feather name="x" size={17} color={colors.ink} />
              </Pressable>
            </View>
            <ScrollView style={{ flexGrow: 0 }} contentContainerStyle={{ gap: 6 }}>
              {options.map((opt) => {
                const active = opt.value === value;
                const isDisabled = Boolean(opt.disabled) && !active;
                return (
                  <Pressable
                    key={String(opt.value ?? "all")}
                    disabled={isDisabled}
                    accessibilityRole="button"
                    accessibilityState={{ selected: active, disabled: isDisabled }}
                    onPress={() => {
                      onChange(opt.value);
                      setOpen(false);
                    }}
                    style={({ pressed }) => ({
                      flexDirection: "row",
                      alignItems: "center",
                      justifyContent: "space-between",
                      paddingVertical: 12,
                      paddingHorizontal: 14,
                      borderRadius: 12,
                      backgroundColor: active ? colors.primarySoft : pressed ? colors.surface : colors.card,
                      borderWidth: 1,
                      borderColor: active ? colors.primary : colors.border,
                      opacity: isDisabled ? 0.45 : 1,
                    })}
                  >
                    <Text
                      style={{
                        fontFamily: active ? "Inter_700Bold" : "Inter_600SemiBold",
                        fontSize: 14,
                        color: active ? colors.primaryDark : colors.ink,
                      }}
                    >
                      {opt.label}
                    </Text>
                    {active ? (
                      <Feather name="check" size={17} color={colors.primary} />
                    ) : isDisabled ? (
                      <Text style={{ fontFamily: "Inter_600SemiBold", fontSize: 11.5, color: colors.muted }}>
                        Đã chọn
                      </Text>
                    ) : null}
                  </Pressable>
                );
              })}
            </ScrollView>
          </Animated.View>
        </View>
      </Modal>
    </>
  );
}

export function AppDialog({
  visible,
  title,
  message,
  tone = "green",
  icon = "check-circle",
  confirmLabel = "Xác nhận",
  cancelLabel = "Hủy",
  onConfirm,
  onClose,
}) {
  const palette = TONES[tone] || TONES.green;
  const [scale] = useState(() => new Animated.Value(0.92));

  useEffect(() => {
    if (!visible) return;
    scale.setValue(0.92);
    Animated.spring(scale, {
      toValue: 1,
      speed: 26,
      bounciness: 5,
      useNativeDriver: true,
    }).start();
  }, [visible, scale]);

  return (
    <Modal transparent statusBarTranslucent visible={Boolean(visible)} animationType="fade" onRequestClose={onClose}>
      <View style={{ flex: 1, justifyContent: "center", alignItems: "center", padding: 24 }}>
        <Pressable
          style={[StyleSheet.absoluteFill, { backgroundColor: "rgba(11, 46, 24, 0.46)" }]}
          onPress={onClose}
        />
        <Animated.View
          style={[
            {
              width: "100%",
              maxWidth: 350,
              backgroundColor: colors.card,
              borderRadius: 20,
              padding: 20,
              gap: 14,
              borderWidth: 1,
              borderColor: colors.border,
              transform: [{ scale }],
            },
            shadows.lg,
          ]}
        >
          <View style={[s.row, { gap: 12 }]}>
            <View
              style={{
                width: 40,
                height: 40,
                borderRadius: 12,
                backgroundColor: palette.bg,
                alignItems: "center",
                justifyContent: "center",
              }}
            >
              <Feather name={icon} size={19} color={palette.text} />
            </View>
            <Text style={[s.sectionTitle, { flex: 1, fontSize: 16.5 }]}>{title}</Text>
          </View>
          {message ? <Text style={[s.text, { color: colors.muted }]}>{message}</Text> : null}
          <View style={[s.row, { justifyContent: "flex-end", marginTop: 2 }]}>
            {cancelLabel ? (
              <Pressable
                accessibilityRole="button"
                onPress={onClose}
                style={({ pressed }) => ({
                  flex: 1,
                  minHeight: 42,
                  borderRadius: 11,
                  borderWidth: 1,
                  borderColor: colors.borderStrong,
                  backgroundColor: colors.card,
                  alignItems: "center",
                  justifyContent: "center",
                  opacity: pressed ? 0.8 : 1,
                })}
              >
                <Text style={{ fontFamily: "Inter_600SemiBold", fontSize: 14, color: colors.inkSoft }}>{cancelLabel}</Text>
              </Pressable>
            ) : null}
            <Pressable
              accessibilityRole="button"
              onPress={() => {
                if (onConfirm) onConfirm();
                else onClose?.();
              }}
              style={({ pressed }) => ({
                flex: 1,
                minHeight: 42,
                borderRadius: 11,
                backgroundColor: tone === "red" ? colors.error : colors.primary,
                alignItems: "center",
                justifyContent: "center",
                opacity: pressed ? 0.85 : 1,
              })}
            >
              <Text style={{ fontFamily: "Inter_700Bold", fontSize: 14, color: "#FFFFFF" }}>{confirmLabel}</Text>
            </Pressable>
          </View>
        </Animated.View>
      </View>
    </Modal>
  );
}

export function KpiTile({ icon, label, value, tone = "green", onPress = undefined }) {
  const palette = TONES[tone] || TONES.green;
  const Wrapper = onPress ? Pressable : View;
  return (
    <Wrapper
      onPress={onPress}
      style={({ pressed } = {}) => [
        {
          flex: 1,
          backgroundColor: colors.card,
          borderRadius: 15,
          padding: 13,
          gap: 10,
          borderWidth: 1,
          borderColor: colors.border,
          opacity: pressed ? 0.82 : 1,
        },
        shadows.sm,
      ]}
    >
      <View style={[s.row, { justifyContent: "space-between" }]}>
        <View
          style={{
            width: 34,
            height: 34,
            borderRadius: 10,
            backgroundColor: palette.bg,
            alignItems: "center",
            justifyContent: "center",
          }}
        >
          <Feather name={icon} size={16} color={palette.text} />
        </View>
        {onPress ? <Feather name="chevron-right" size={15} color={colors.subtle} /> : null}
      </View>
      <View style={{ gap: 2 }}>
        <Text style={{ fontFamily: "Inter_700Bold", fontSize: 20, color: colors.ink, letterSpacing: -0.4 }} numberOfLines={1}>
          {value}
        </Text>
        <Text style={[s.muted, { fontSize: 12.5 }]} numberOfLines={1}>{label}</Text>
      </View>
    </Wrapper>
  );
}

export function StepProgress({ steps, activeIndex }) {
  return (
    <View style={[s.card, { paddingVertical: 13, paddingHorizontal: 12 }]}>
      <View style={{ flexDirection: "row", alignItems: "center" }}>
        {steps.map((label, idx) => {
          const done = idx < activeIndex;
          const current = idx === activeIndex;
          return (
            <View key={label} style={{ flex: 1, alignItems: "center", gap: 6 }}>
              <View style={{ flexDirection: "row", alignItems: "center", width: "100%" }}>
                <View style={{ flex: 1, height: 2, backgroundColor: idx === 0 ? "transparent" : done || current ? colors.primary : colors.border }} />
                <View
                  style={{
                    width: 24,
                    height: 24,
                    borderRadius: 12,
                    alignItems: "center",
                    justifyContent: "center",
                    backgroundColor: done || current ? colors.primary : colors.surface,
                    borderWidth: current ? 2 : 1,
                    borderColor: done || current ? colors.primary : colors.borderStrong,
                  }}
                >
                  {done ? (
                    <Feather name="check" size={12} color="#FFFFFF" />
                  ) : (
                    <Text style={{ fontFamily: "Inter_700Bold", fontSize: 11, color: current ? "#FFFFFF" : colors.muted }}>
                      {idx + 1}
                    </Text>
                  )}
                </View>
                <View style={{ flex: 1, height: 2, backgroundColor: idx === steps.length - 1 ? "transparent" : done ? colors.primary : colors.border }} />
              </View>
              <Text
                numberOfLines={1}
                style={{
                  fontFamily: current || done ? "Inter_600SemiBold" : "Inter_400Regular",
                  fontSize: 11,
                  color: current || done ? colors.primaryDark : colors.muted,
                }}
              >
                {label}
              </Text>
            </View>
          );
        })}
      </View>
    </View>
  );
}

export function RouteTimeline({ fromLabel, fromTitle, fromAddress, toLabel, toTitle, toAddress }) {
  return (
    <FadeInView style={s.card}>
      <View style={{ flexDirection: "row", gap: 12 }}>
        <View style={{ alignItems: "center", paddingTop: 4 }}>
          <View style={{ width: 11, height: 11, borderRadius: 6, backgroundColor: colors.primary, borderWidth: 2, borderColor: colors.primarySoft }} />
          <View style={{ width: 1.5, flex: 1, minHeight: 38, backgroundColor: colors.borderStrong, marginVertical: 4 }} />
          <View style={{ width: 11, height: 11, borderRadius: 3, backgroundColor: colors.amberText }} />
        </View>
        <View style={{ flex: 1, gap: 16 }}>
          <View style={{ gap: 2 }}>
            <Text style={[s.overline, { color: colors.primary }]}>{fromLabel}</Text>
            <Text style={s.sectionTitle}>{fromTitle}</Text>
            <Text style={s.muted}>{fromAddress}</Text>
          </View>
          <View style={{ gap: 2 }}>
            <Text style={[s.overline, { color: colors.amberText }]}>{toLabel}</Text>
            <Text style={s.sectionTitle}>{toTitle}</Text>
            <Text style={s.muted}>{toAddress}</Text>
          </View>
        </View>
      </View>
    </FadeInView>
  );
}

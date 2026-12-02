import { useEffect, useState } from "react";
import { Animated, Modal, Pressable, ScrollView, StyleSheet, Text, TextInput, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import { colors, styles as s } from "../../theme";

export function FadeInView({ delay = 0, style = undefined, children }) {
  const [opacity] = useState(() => new Animated.Value(0));
  const [translateY] = useState(() => new Animated.Value(10));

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

export function SegmentedTabs({ options, value, onChange }) {
  const [width, setWidth] = useState(0);
  const activeIndex = Math.max(0, options.findIndex((o) => o.value === value));
  const [slideX] = useState(() => new Animated.Value(0));
  const itemWidth = width > 8 && options.length > 0 ? (width - 8) / options.length : 0;

  useEffect(() => {
    if (itemWidth <= 0) return;
    Animated.spring(slideX, {
      toValue: activeIndex * itemWidth,
      speed: 22,
      bounciness: 5,
      useNativeDriver: true,
    }).start();
  }, [activeIndex, itemWidth, slideX]);

  return (
    <View
      onLayout={(e) => setWidth(e.nativeEvent.layout.width)}
      style={{
        flexDirection: "row",
        backgroundColor: colors.surface,
        borderRadius: 14,
        padding: 4,
        borderWidth: 1,
        borderColor: colors.border,
        position: "relative",
      }}
    >
      {itemWidth > 0 ? (
        <Animated.View
          pointerEvents="none"
          style={{
            position: "absolute",
            top: 4,
            bottom: 4,
            left: 4,
            width: itemWidth,
            borderRadius: 10,
            backgroundColor: colors.primary,
            transform: [{ translateX: slideX }],
          }}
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
              paddingVertical: 10,
              paddingHorizontal: 10,
              borderRadius: 10,
              backgroundColor: itemWidth <= 0 && active ? colors.primary : "transparent",
              opacity: pressed ? 0.8 : 1,
            })}
          >
            {opt.icon ? (
              <Feather name={opt.icon} size={15} color={active ? "#FFFFFF" : colors.muted} />
            ) : null}
            <Text
              numberOfLines={1}
              style={{
                fontFamily: "Inter_600SemiBold",
                fontSize: 13,
                color: active ? "#FFFFFF" : colors.muted,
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
              paddingVertical: 8,
              paddingHorizontal: 14,
              borderRadius: 99,
              borderWidth: 1,
              borderColor: active ? colors.primary : colors.border,
              backgroundColor: active ? colors.primarySoft : colors.card,
              opacity: pressed ? 0.8 : 1,
            })}
          >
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
    </ScrollView>
  );
}

const TONES = {
  green: { bg: colors.primarySoft, text: colors.primaryDark },
  amber: { bg: colors.amberBg, text: colors.amberText },
  blue: { bg: colors.blueBg, text: colors.blueText },
  red: { bg: colors.redBg, text: colors.redText },
  gray: { bg: colors.grayBg, text: colors.grayText },
};

export function StatusBadge({ label, tone = "green" }) {
  const palette = TONES[tone] || TONES.green;
  return (
    <View
      style={{
        alignSelf: "flex-start",
        paddingVertical: 4,
        paddingHorizontal: 10,
        borderRadius: 99,
        backgroundColor: palette.bg,
      }}
    >
      <Text style={{ fontFamily: "Inter_600SemiBold", fontSize: 12, color: palette.text }}>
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
        backgroundColor: colors.card,
        borderRadius: 14,
        borderWidth: 1,
        borderColor: colors.border,
        paddingLeft: 12,
        paddingRight: 6,
        minHeight: 44,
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
          paddingVertical: 8,
        }}
        value={value}
        onChangeText={onChangeText}
        placeholder={placeholder}
        placeholderTextColor="#8B998E"
        returnKeyType="search"
        onSubmitEditing={onSubmit}
        maxLength={100}
      />
      {value ? (
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Xóa tìm kiếm"
          onPress={() => { onChangeText(""); onSubmit?.(""); }}
          style={{ padding: 6 }}
        >
          <Feather name="x" size={16} color={colors.muted} />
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
        marginTop: 4,
      }}
    >
      <Pressable
        accessibilityRole="button"
        disabled={page <= 1 || busy}
        onPress={() => onChange(page - 1)}
        style={{
          flexDirection: "row",
          alignItems: "center",
          gap: 4,
          paddingVertical: 6,
          paddingHorizontal: 10,
          borderRadius: 10,
          backgroundColor: page <= 1 || busy ? "transparent" : colors.surface,
          opacity: page <= 1 || busy ? 0.4 : 1,
        }}
      >
        <Feather name="chevron-left" size={16} color={colors.primaryDark} />
        <Text style={{ fontFamily: "Inter_600SemiBold", fontSize: 13, color: colors.primaryDark }}>Trước</Text>
      </Pressable>

      <Text style={s.muted}>
        Trang <Text style={{ fontFamily: "Inter_700Bold", color: colors.ink }}>{page}/{safeTotalPages}</Text> · {total ?? 0} {unit}
      </Text>

      <Pressable
        accessibilityRole="button"
        disabled={page >= safeTotalPages || busy}
        onPress={() => onChange(page + 1)}
        style={{
          flexDirection: "row",
          alignItems: "center",
          gap: 4,
          paddingVertical: 6,
          paddingHorizontal: 10,
          borderRadius: 10,
          backgroundColor: page >= safeTotalPages || busy ? "transparent" : colors.surface,
          opacity: page >= safeTotalPages || busy ? 0.4 : 1,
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
    <FadeInView style={[s.card, { alignItems: "center", paddingVertical: 28, gap: 8 }]}>
      <View
        style={{
          width: 48,
          height: 48,
          borderRadius: 24,
          backgroundColor: colors.primarySoft,
          alignItems: "center",
          justifyContent: "center",
        }}
      >
        <Feather name={icon} size={22} color={colors.primary} />
      </View>
      <Text style={[s.label, { fontSize: 15, textAlign: "center" }]}>{title}</Text>
      {subtitle ? <Text style={[s.muted, { textAlign: "center" }]}>{subtitle}</Text> : null}
    </FadeInView>
  );
}

export function FilterDropdown({ label, icon = "sliders", options, value, onChange, style = undefined }) {
  const [open, setOpen] = useState(false);
  const [sheetY] = useState(() => new Animated.Value(260));
  const selected = options.find((o) => o.value === value) || options[0];
  const isFiltered = options.length > 0 && value !== options[0].value;

  useEffect(() => {
    if (!open) return;
    sheetY.setValue(260);
    Animated.spring(sheetY, {
      toValue: 0,
      speed: 20,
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
            minHeight: 42,
            paddingHorizontal: 12,
            paddingVertical: 8,
            borderRadius: 12,
            borderWidth: 1,
            borderColor: isFiltered ? colors.primary : colors.border,
            backgroundColor: isFiltered ? colors.primarySoft : colors.card,
            opacity: pressed ? 0.82 : 1,
          },
          style,
        ]}
      >
        <View style={{ flexDirection: "row", alignItems: "center", gap: 6, flex: 1 }}>
          <Feather name={icon} size={14} color={isFiltered ? colors.primaryDark : colors.muted} />
          <Text
            numberOfLines={1}
            style={{
              flex: 1,
              fontFamily: isFiltered ? "Inter_700Bold" : "Inter_600SemiBold",
              fontSize: 13,
              color: isFiltered ? colors.primaryDark : colors.ink,
            }}
          >
            {selected?.label || label}
          </Text>
        </View>
        <Feather name="chevron-down" size={16} color={isFiltered ? colors.primaryDark : colors.muted} />
      </Pressable>

      <Modal transparent statusBarTranslucent visible={open} animationType="fade" onRequestClose={() => setOpen(false)}>
        <View style={{ flex: 1, justifyContent: "flex-end" }}>
          <Pressable
            style={[StyleSheet.absoluteFill, { backgroundColor: "rgba(16, 32, 22, 0.42)" }]}
            onPress={() => setOpen(false)}
          />
          <Animated.View
            style={{
              backgroundColor: colors.card,
              borderTopLeftRadius: 24,
              borderTopRightRadius: 24,
              padding: 18,
              paddingBottom: 28,
              maxHeight: "70%",
              gap: 12,
              borderTopWidth: 1,
              borderColor: colors.border,
              transform: [{ translateY: sheetY }],
            }}
          >
            <View style={{ alignSelf: "center", width: 40, height: 4, borderRadius: 2, backgroundColor: colors.border }} />
            <View style={[s.row, { justifyContent: "space-between" }]}>
              <Text style={s.sectionTitle}>{label}</Text>
              <Pressable
                accessibilityRole="button"
                accessibilityLabel="Đóng"
                onPress={() => setOpen(false)}
                style={{ width: 34, height: 34, borderRadius: 17, backgroundColor: colors.surface, alignItems: "center", justifyContent: "center" }}
              >
                <Feather name="x" size={18} color={colors.ink} />
              </Pressable>
            </View>
            <ScrollView style={{ flexGrow: 0 }} contentContainerStyle={{ gap: 6 }}>
              {options.map((opt) => {
                const active = opt.value === value;
                return (
                  <Pressable
                    key={String(opt.value ?? "all")}
                    accessibilityRole="button"
                    accessibilityState={{ selected: active }}
                    onPress={() => {
                      onChange(opt.value);
                      setOpen(false);
                    }}
                    style={({ pressed }) => ({
                      flexDirection: "row",
                      alignItems: "center",
                      justifyContent: "space-between",
                      paddingVertical: 13,
                      paddingHorizontal: 14,
                      borderRadius: 14,
                      backgroundColor: active ? colors.primarySoft : pressed ? colors.surface : colors.card,
                      borderWidth: 1,
                      borderColor: active ? colors.primary : colors.border,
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
                    {active ? <Feather name="check" size={18} color={colors.primary} /> : null}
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
      speed: 24,
      bounciness: 6,
      useNativeDriver: true,
    }).start();
  }, [visible, scale]);

  return (
    <Modal transparent statusBarTranslucent visible={Boolean(visible)} animationType="fade" onRequestClose={onClose}>
      <View style={{ flex: 1, justifyContent: "center", alignItems: "center", padding: 22 }}>
        <Pressable
          style={[StyleSheet.absoluteFill, { backgroundColor: "rgba(16, 32, 22, 0.45)" }]}
          onPress={onClose}
        />
        <Animated.View
          style={{
            width: "100%",
            maxWidth: 360,
            backgroundColor: colors.card,
            borderRadius: 22,
            padding: 20,
            gap: 14,
            borderWidth: 1,
            borderColor: colors.border,
            elevation: 8,
            transform: [{ scale }],
          }}
        >
          <View style={[s.row, { gap: 12 }]}>
            <View
              style={{
                width: 42,
                height: 42,
                borderRadius: 21,
                backgroundColor: palette.bg,
                alignItems: "center",
                justifyContent: "center",
              }}
            >
              <Feather name={icon} size={20} color={palette.text} />
            </View>
            <Text style={[s.sectionTitle, { flex: 1, fontSize: 17 }]}>{title}</Text>
          </View>
          {message ? <Text style={[s.text, { color: colors.muted }]}>{message}</Text> : null}
          <View style={[s.row, { justifyContent: "flex-end", marginTop: 4 }]}>
            {cancelLabel ? (
              <Pressable
                accessibilityRole="button"
                onPress={onClose}
                style={({ pressed }) => ({
                  flex: 1,
                  minHeight: 42,
                  borderRadius: 12,
                  borderWidth: 1,
                  borderColor: colors.border,
                  backgroundColor: colors.card,
                  alignItems: "center",
                  justifyContent: "center",
                  opacity: pressed ? 0.8 : 1,
                })}
              >
                <Text style={{ fontFamily: "Inter_600SemiBold", fontSize: 14, color: colors.muted }}>{cancelLabel}</Text>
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
                borderRadius: 12,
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

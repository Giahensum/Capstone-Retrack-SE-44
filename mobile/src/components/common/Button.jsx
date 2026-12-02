import { useState } from "react";
import { ActivityIndicator, Animated, Pressable, Text, View } from "react-native";
import Feather from "@expo/vector-icons/Feather";
import { colors, shadows } from "../../theme";

export default function Button({
  title,
  onPress,
  loading = false,
  variant = "primary",
  disabled = false,
  compact = false,
  icon = undefined,
  style = undefined,
}) {
  const [scale] = useState(() => new Animated.Value(1));
  const isPrimary = variant === "primary";
  const isDanger = variant === "danger";
  const isGhost = variant === "ghost";

  const bg = isPrimary
    ? colors.primary
    : isDanger
      ? colors.redBg
      : isGhost
        ? colors.primarySoft
        : colors.card;

  const textColor = isPrimary
    ? "#FFFFFF"
    : isDanger
      ? colors.redText
      : colors.primaryDark;

  const borderColor = isPrimary
    ? colors.primary
    : isDanger
      ? colors.redBorder
      : isGhost
        ? "transparent"
        : colors.borderStrong;

  const animateTo = (toValue) => {
    Animated.spring(scale, {
      toValue,
      speed: 36,
      bounciness: 5,
      useNativeDriver: true,
    }).start();
  };

  return (
    <Animated.View style={[{ transform: [{ scale }] }, style]}>
      <Pressable
        accessibilityRole="button"
        accessibilityState={{ disabled: loading || disabled, busy: loading }}
        disabled={loading || disabled}
        onPressIn={() => {
          if (!disabled && !loading) animateTo(0.97);
        }}
        onPressOut={() => animateTo(1)}
        onPress={onPress}
        style={[
          {
            minHeight: compact ? 38 : 46,
            paddingVertical: compact ? 8 : 11,
            paddingHorizontal: compact ? 13 : 16,
            borderRadius: 12,
            backgroundColor: bg,
            borderWidth: isPrimary || isGhost ? 0 : 1,
            borderColor,
            opacity: loading || disabled ? 0.45 : 1,
            alignItems: "center",
            justifyContent: "center",
          },
          isPrimary && !disabled ? shadows.sm : null,
        ]}
      >
        {loading ? (
          <ActivityIndicator size="small" color={isPrimary ? "#FFFFFF" : colors.primary} />
        ) : (
          <View style={{ flexDirection: "row", alignItems: "center", justifyContent: "center", gap: 6 }}>
            {icon ? <Feather name={icon} size={compact ? 14 : 16} color={textColor} /> : null}
            <Text
              numberOfLines={1}
              style={{
                fontFamily: "Inter_600SemiBold",
                fontSize: compact ? 13 : 14,
                color: textColor,
              }}
            >
              {title}
            </Text>
          </View>
        )}
      </Pressable>
    </Animated.View>
  );
}

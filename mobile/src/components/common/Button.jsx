import { useState } from "react";
import { ActivityIndicator, Animated, Pressable, Text } from "react-native";
import { colors } from "../../theme";

export default function Button({
  title,
  onPress,
  loading = false,
  variant = "primary",
  disabled = false,
  compact = false,
  style = undefined,
}) {
  const [scale] = useState(() => new Animated.Value(1));
  const isPrimary = variant === "primary";
  const isDanger = variant === "danger";
  const bg = isPrimary
    ? colors.primary
    : isDanger
      ? colors.redBg
      : colors.card;
  const textColor = isPrimary
    ? "#FFFFFF"
    : isDanger
      ? colors.redText
      : colors.primaryDark;

  const animateTo = (toValue) => {
    Animated.spring(scale, {
      toValue,
      speed: 32,
      bounciness: 6,
      useNativeDriver: true,
    }).start();
  };

  return (
    <Animated.View style={[{ transform: [{ scale }] }, style]}>
      <Pressable
        accessibilityRole="button"
        accessibilityState={{ disabled: loading || disabled, busy: loading }}
        disabled={loading || disabled}
        onPressIn={() => { if (!disabled && !loading) animateTo(0.965); }}
        onPressOut={() => animateTo(1)}
        onPress={onPress}
        style={{
          minHeight: compact ? 38 : 46,
          paddingVertical: compact ? 8 : 11,
          paddingHorizontal: compact ? 14 : 18,
          borderRadius: 14,
          backgroundColor: bg,
          borderWidth: variant === "secondary" ? 1 : 0,
          borderColor: colors.border,
          opacity: loading || disabled ? 0.45 : 1,
          alignItems: "center",
          justifyContent: "center",
        }}
      >
        {loading ? (
          <ActivityIndicator size="small" color={isPrimary ? "#FFFFFF" : colors.primary} />
        ) : (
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
        )}
      </Pressable>
    </Animated.View>
  );
}

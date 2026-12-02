import { useEffect, useState } from "react";
import { Animated, Pressable, StyleSheet, Text, View } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import Feather from "@expo/vector-icons/Feather";
import { colors, shadows } from "../../theme";

// Thanh điều hướng nổi (Floating Pill Tab Bar) với con trỏ trượt mượt bằng Animated.spring.
export default function FloatingTabBar({ state, descriptors, navigation, icons }) {
  const insets = useSafeAreaInsets();
  const [barWidth, setBarWidth] = useState(0);
  const [slideX] = useState(() => new Animated.Value(0));
  const count = state.routes.length;
  const tabWidth = barWidth > 12 && count > 0 ? (barWidth - 12) / count : 0;

  useEffect(() => {
    if (tabWidth <= 0) return;
    Animated.spring(slideX, {
      toValue: state.index * tabWidth,
      speed: 24,
      bounciness: 5,
      useNativeDriver: true,
    }).start();
  }, [state.index, tabWidth, slideX]);

  return (
    <View
      pointerEvents="box-none"
      style={[
        css.wrapper,
        { paddingBottom: Math.max(insets.bottom, 10) },
      ]}
    >
      <View
        onLayout={(e) => setBarWidth(e.nativeEvent.layout.width)}
        style={css.bar}
      >
        {tabWidth > 0 ? (
          <Animated.View
            pointerEvents="none"
            style={[
              css.indicator,
              {
                width: tabWidth,
                transform: [{ translateX: slideX }],
              },
            ]}
          />
        ) : null}

        {state.routes.map((route, index) => {
          const { options } = descriptors[route.key];
          const label =
            options.tabBarLabel !== undefined
              ? options.tabBarLabel
              : options.title !== undefined
                ? options.title
                : route.name;
          const isFocused = state.index === index;

          const onPress = () => {
            const event = navigation.emit({
              type: "tabPress",
              target: route.key,
              canPreventDefault: true,
            });
            if (!isFocused && !event.defaultPrevented) {
              navigation.navigate(route.name, route.params);
            }
          };

          const onLongPress = () => {
            navigation.emit({
              type: "tabLongPress",
              target: route.key,
            });
          };

          const iconName = icons[route.name] || "circle";

          return (
            <Pressable
              key={route.key}
              accessibilityRole="button"
              accessibilityState={isFocused ? { selected: true } : {}}
              accessibilityLabel={options.tabBarAccessibilityLabel || label}
              onPress={onPress}
              onLongPress={onLongPress}
              style={css.tab}
            >
              <Feather
                name={iconName}
                size={19}
                color={isFocused ? colors.primaryDark : colors.subtle}
              />
              <Text
                numberOfLines={1}
                style={[
                  css.label,
                  {
                    color: isFocused ? colors.primaryDark : colors.subtle,
                    fontFamily: isFocused ? "Inter_700Bold" : "Inter_600SemiBold",
                  },
                ]}
              >
                {label}
              </Text>
            </Pressable>
          );
        })}
      </View>
    </View>
  );
}

const css = StyleSheet.create({
  wrapper: {
    position: "absolute",
    left: 0,
    right: 0,
    bottom: 0,
    paddingHorizontal: 14,
    paddingTop: 6,
  },
  bar: {
    flexDirection: "row",
    alignItems: "center",
    backgroundColor: "rgba(255, 255, 255, 0.97)",
    borderRadius: 22,
    padding: 6,
    borderWidth: 1,
    borderColor: colors.border,
    ...shadows.lg,
  },
  indicator: {
    position: "absolute",
    top: 6,
    bottom: 6,
    left: 6,
    borderRadius: 16,
    backgroundColor: colors.primarySoft,
  },
  tab: {
    flex: 1,
    alignItems: "center",
    justifyContent: "center",
    paddingVertical: 7,
    gap: 3,
    borderRadius: 16,
  },
  label: {
    fontSize: 10.5,
    letterSpacing: -0.1,
  },
});

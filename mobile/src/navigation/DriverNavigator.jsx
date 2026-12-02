import { createBottomTabNavigator } from "@react-navigation/bottom-tabs";
import { createStackNavigator, TransitionPresets } from "@react-navigation/stack";
import ProfileNavigator from "./ProfileNavigator";
import DashboardScreen from "../screens/driver/DashboardScreen";
import JobPoolScreen from "../screens/driver/JobPoolScreen";
import Brand from "../components/common/Brand";
import HistoryScreen from "../screens/driver/HistoryScreen";
import JobDetailScreen from "../screens/driver/JobDetailScreen";
import MapScreen from "../screens/driver/MapScreen";
import NotificationBell from "../components/common/NotificationBell";
import CheckInDeliveryScreen from "../screens/driver/CheckInDeliveryScreen";
import FloatingTabBar from "../components/common/FloatingTabBar";
import { colors } from "../theme";

const Stack = createStackNavigator();

function JobNavigator() {
  return (
    <Stack.Navigator
      id="DriverJobs"
      screenOptions={{
        ...TransitionPresets.SlideFromRightIOS,
        gestureEnabled: true,
        headerRight: () => <NotificationBell />,
        headerTintColor: colors.primaryDark,
        headerStyle: { backgroundColor: colors.card, borderBottomWidth: 1, borderBottomColor: colors.border },
        headerTitleStyle: { fontFamily: "Inter_700Bold", fontSize: 17 },
        headerShadowVisible: false,
      }}
    >
      <Stack.Screen name="JobPool" component={JobPoolScreen} options={{ headerTitle: () => <Brand /> }} />
      <Stack.Screen name="JobDetail" component={JobDetailScreen} options={{ title: "Chi tiết chuyến" }} />
      <Stack.Screen name="JobMap" component={MapScreen} options={{ title: "Bản đồ chuyến" }} />
      <Stack.Screen name="DriverDelivery" component={CheckInDeliveryScreen} options={{ title: "Lấy hàng / Giao hàng" }} />
    </Stack.Navigator>
  );
}

const Tabs = createBottomTabNavigator();
const icons = {
  Dashboard: "home",
  Jobs: "truck",
  History: "clock",
  Profile: "user",
};

export default function DriverNavigator() {
  return (
    <Tabs.Navigator
      id="DriverTabs"
      tabBar={(props) => <FloatingTabBar {...props} icons={icons} />}
      screenOptions={{
        animation: "fade",
        headerRight: () => <NotificationBell />,
        headerStyle: { backgroundColor: colors.card, borderBottomWidth: 1, borderBottomColor: colors.border },
        headerTintColor: colors.primaryDark,
        headerShadowVisible: false,
        headerTitle: () => <Brand />,
      }}
    >
      <Tabs.Screen
        name="Dashboard"
        component={DashboardScreen}
        options={{ title: "Trang chủ" }}
      />
      <Tabs.Screen
        name="Jobs"
        component={JobNavigator}
        options={{ title: "Chuyến xe", headerShown: false }}
      />
      <Tabs.Screen
        name="History"
        component={HistoryScreen}
        options={{ title: "Lịch sử" }}
      />
      <Tabs.Screen
        name="Profile"
        component={ProfileNavigator}
        options={{ title: "Hồ sơ", headerShown: false }}
      />
    </Tabs.Navigator>
  );
}

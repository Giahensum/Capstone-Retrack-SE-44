import { createBottomTabNavigator } from "@react-navigation/bottom-tabs";
import { createStackNavigator, TransitionPresets } from "@react-navigation/stack";
import ProfileNavigator from "./ProfileNavigator";
import DashboardScreen from "../screens/employee/DashboardScreen";
import PickupPoolScreen from "../screens/employee/PickupPoolScreen";
import PickupDetailScreen from "../screens/employee/PickupDetailScreen";
import CheckInScreen from "../screens/employee/CheckInScreen";
import ClassifyWeighScreen from "../screens/employee/ClassifyWeighScreen";
import ActivePickupsScreen from "../screens/employee/ActivePickupsScreen";
import SubmitResultScreen from "../screens/employee/SubmitResultScreen";
import HistoryStatsScreen from "../screens/employee/HistoryStatsScreen";
import NotificationBell from "../components/common/NotificationBell";
import Brand from "../components/common/Brand";
import FloatingTabBar from "../components/common/FloatingTabBar";
import { colors } from "../theme";

const Tabs = createBottomTabNavigator();
const Stack = createStackNavigator();
const icons = {
  Dashboard: "home",
  Pool: "package",
  History: "clock",
  Profile: "user",
};

function PickupStackNavigator() {
  return (
    <Stack.Navigator
      id="PickupStack"
      initialRouteName="PickupPool"
      screenOptions={{
        ...TransitionPresets.SlideFromRightIOS,
        gestureEnabled: true,
        headerRight: () => <NotificationBell />,
        headerStyle: { backgroundColor: colors.card, borderBottomWidth: 1, borderBottomColor: colors.border },
        headerTintColor: colors.primaryDark,
        headerTitleStyle: { fontFamily: "Inter_700Bold", fontSize: 17 },
        headerShadowVisible: false,
      }}
    >
      <Stack.Screen name="ActivePickups" component={ActivePickupsScreen} options={{ title: "Đơn đang thực hiện" }} />
      <Stack.Screen name="SubmitResult" component={SubmitResultScreen} options={{ title: "Kết quả và bàn giao" }} />
      <Stack.Screen name="CheckIn" component={CheckInScreen} options={{ title: "Check-in điểm bán" }} />
      <Stack.Screen name="ClassifyWeigh" component={ClassifyWeighScreen} options={{ title: "Phân loại và cân" }} />
      <Stack.Screen
        name="PickupPool"
        component={PickupPoolScreen}
        options={{ headerTitle: () => <Brand /> }}
      />
      <Stack.Screen
        name="PickupDetail"
        component={PickupDetailScreen}
        options={{ title: "Chi tiết đơn" }}
      />
    </Stack.Navigator>
  );
}

export default function EmployeeNavigator() {
  return (
    <Tabs.Navigator
      id="EmployeeTabs"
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
        name="Pool"
        component={PickupStackNavigator}
        options={{ title: "Thu gom", headerShown: false }}
      />
      <Tabs.Screen
        name="History"
        component={HistoryStatsScreen}
        options={{ title: "Lịch sử" }}
      />
      <Tabs.Screen
        name="Profile"
        component={ProfileNavigator}
        options={{ title: "Cá nhân", headerShown: false }}
      />
    </Tabs.Navigator>
  );
}

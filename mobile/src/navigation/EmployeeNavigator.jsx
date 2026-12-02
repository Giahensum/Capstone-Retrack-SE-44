import { createBottomTabNavigator } from "@react-navigation/bottom-tabs";
import { createStackNavigator, TransitionPresets } from "@react-navigation/stack";
import Feather from "@expo/vector-icons/Feather";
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
const Tabs = createBottomTabNavigator();
const Stack = createStackNavigator();
const icons = {
  Dashboard: "home",
  Pool: "list",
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
        headerStyle: { backgroundColor: "#FFFFFF" },
        headerTintColor: "#1B5E20",
        headerTitleStyle: { fontFamily: "Inter_700Bold" },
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
      screenOptions={({ route }) => ({
        animation: "fade",
        headerRight: () => <NotificationBell />,
        tabBarActiveTintColor: "#2E7D32",
        tabBarInactiveTintColor: "#8B998E",
        tabBarStyle: { backgroundColor: "#ffffff", borderTopColor: "#DCE5DC" },
        tabBarLabelStyle: { fontFamily: "Inter_600SemiBold", fontSize: 11 },
        headerStyle: { backgroundColor: "#FFFFFF" },
        headerTintColor: "#1B5E20",
        headerTitle: () => <Brand />,
        tabBarIcon: ({ color, size }) => (
          <Feather name={icons[route.name]} color={color} size={size} />
        ),
      })}
    >
      <Tabs.Screen
        name="Dashboard"
        component={DashboardScreen}
        options={{ title: "Trang chủ" }}
      />
      <Tabs.Screen
        name="Pool"
        component={PickupStackNavigator}
        options={{ title: "Đơn thu gom", headerShown: false }}
      />
      <Tabs.Screen name="History" component={HistoryStatsScreen} options={{ title: "Lịch sử" }} />
      <Tabs.Screen
        name="Profile"
        component={ProfileNavigator}
        options={{ title: "Cá nhân", headerShown: false }}
      />
    </Tabs.Navigator>
  );
}

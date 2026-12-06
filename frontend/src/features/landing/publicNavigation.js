// Đích đến công khai dùng cùng vai trò và route guard hiện hành.
export const workspacePath = role => ({
  SELLER: '/seller', DEPOT_OWNER: '/depot/dashboard', FACTORY: '/factory',
  ADMIN: '/admin', DEPOT_EMPLOYEE: '/staff-app', DRIVER: '/staff-app',
}[role] ?? '/login');

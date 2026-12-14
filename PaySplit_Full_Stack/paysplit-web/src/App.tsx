import { lazy, Suspense } from "react";
import { Navigate, Route, Routes } from "react-router-dom";
import { GuestOnly, RequireAdmin, RequireAuth } from "./auth/guards";
import { AppLayout } from "./components/layout/AppLayout";
import { AdminLayout } from "./components/layout/AdminLayout";
import { FullPageSpinner } from "./components/ui/States";
import { ConfirmEmailPage, ForgotPasswordPage, LoginPage, RegisterPage, ResetPasswordPage } from "./pages/auth/AuthPages";
import { DashboardPage } from "./pages/Dashboard";
import { LandingPage } from "./pages/Landing";

// Less-visited screens load on demand to keep the first load small.
const KycPage = lazy(() => import("./pages/Kyc").then((m) => ({ default: m.KycPage })));
const SplitRulesPage = lazy(() => import("./pages/SplitRules").then((m) => ({ default: m.SplitRulesPage })));
const DestinationsPage = lazy(() => import("./pages/Destinations").then((m) => ({ default: m.DestinationsPage })));
const WalletDetailPage = lazy(() => import("./pages/WalletDetail").then((m) => ({ default: m.WalletDetailPage })));
const TransactionsPage = lazy(() => import("./pages/Transactions").then((m) => ({ default: m.TransactionsPage })));
const SplitDetailPage = lazy(() => import("./pages/OtherPages").then((m) => ({ default: m.SplitDetailPage })));
const AnalyticsPage = lazy(() => import("./pages/OtherPages").then((m) => ({ default: m.AnalyticsPage })));
const NotificationsPage = lazy(() => import("./pages/OtherPages").then((m) => ({ default: m.NotificationsPage })));
const SettingsPage = lazy(() => import("./pages/Settings").then((m) => ({ default: m.SettingsPage })));
const AdminOverviewPage = lazy(() => import("./pages/admin/AdminPages").then((m) => ({ default: m.AdminOverviewPage })));
const AdminUsersPage = lazy(() => import("./pages/admin/AdminPages").then((m) => ({ default: m.AdminUsersPage })));
const AdminUserDetailPage = lazy(() => import("./pages/admin/AdminPages").then((m) => ({ default: m.AdminUserDetailPage })));
const AdminTransfersPage = lazy(() => import("./pages/admin/AdminPages").then((m) => ({ default: m.AdminTransfersPage })));
const AdminSystemPage = lazy(() => import("./pages/admin/AdminPages").then((m) => ({ default: m.AdminSystemPage })));
const AdminSettingsPage = lazy(() => import("./pages/admin/AdminSettings").then((m) => ({ default: m.AdminSettingsPage })));
const AdminAuditPage = lazy(() => import("./pages/admin/AdminPages").then((m) => ({ default: m.AdminAuditPage })));
const NotFoundPage = lazy(() => import("./pages/OtherPages").then((m) => ({ default: m.NotFoundPage })));

export default function App() {
  return (
    <Suspense fallback={<FullPageSpinner />}>
      <Routes>
        <Route element={<GuestOnly />}>
          <Route path="/login" element={<LoginPage />} />
          <Route path="/register" element={<RegisterPage />} />
          <Route path="/forgot-password" element={<ForgotPasswordPage />} />
          <Route path="/admin/login" element={<LoginPage admin />} />
        </Route>
        <Route path="/" element={<LandingPage />} />
        <Route path="/reset-password" element={<ResetPasswordPage />} />
        <Route path="/confirm-email" element={<ConfirmEmailPage />} />

        <Route element={<RequireAuth />}>
          <Route element={<AppLayout />}>
            <Route path="/dashboard" element={<DashboardPage />} />
            <Route path="/verify" element={<KycPage />} />
            <Route path="/split-rules" element={<SplitRulesPage />} />
            <Route path="/destinations" element={<DestinationsPage />} />
            <Route path="/destinations/wallets/:id" element={<WalletDetailPage />} />
            <Route path="/transactions" element={<TransactionsPage />} />
            <Route path="/splits/:id" element={<SplitDetailPage />} />
            <Route path="/analytics" element={<AnalyticsPage />} />
            <Route path="/notifications" element={<NotificationsPage />} />
            <Route path="/settings" element={<SettingsPage />} />
            {/* Links used in notifications and emails from the API. */}
            <Route path="/settings/verification" element={<Navigate to="/verify" replace />} />
            <Route path="/savings" element={<Navigate to="/destinations" replace />} />
            <Route path="*" element={<NotFoundPage />} />
          </Route>

          <Route element={<RequireAdmin />}>
            <Route element={<AdminLayout />}>
              <Route path="/admin" element={<AdminOverviewPage />} />
              <Route path="/admin/users" element={<AdminUsersPage />} />
              <Route path="/admin/users/:id" element={<AdminUserDetailPage />} />
              <Route path="/admin/transfers" element={<AdminTransfersPage />} />
              <Route path="/admin/settings" element={<AdminSettingsPage />} />
              <Route path="/admin/system" element={<AdminSystemPage />} />
              <Route path="/admin/audit" element={<AdminAuditPage />} />
              <Route path="/admin/*" element={<NotFoundPage />} />
            </Route>
          </Route>
        </Route>
      </Routes>
    </Suspense>
  );
}

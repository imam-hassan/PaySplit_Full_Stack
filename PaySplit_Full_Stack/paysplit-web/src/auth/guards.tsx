import { Navigate, Outlet, useLocation } from "react-router-dom";
import { useAuth } from "./AuthContext";
import { FullPageSpinner } from "../components/ui/States";

/** Only signed-in users. Others go to /login and come back afterwards. */
export function RequireAuth() {
  const { user, booting } = useAuth();
  const location = useLocation();
  if (booting) return <FullPageSpinner />;
  if (!user) return <Navigate to="/login" replace state={{ from: location.pathname + location.search }} />;
  // Sign-up isn't finished until the email is confirmed and a password is set.
  if (!user.emailConfirmed || user.hasPassword === false) return <Navigate to="/confirm-email" replace />;
  return <Outlet />;
}

/** Only admins. */
export function RequireAdmin() {
  const { user, booting, isAdmin } = useAuth();
  if (booting) return <FullPageSpinner />;
  if (!user) return <Navigate to="/admin/login" replace />;
  if (!isAdmin) return <Navigate to="/dashboard" replace />;
  return <Outlet />;
}

/**
 * Login / register pages. Once signed in (including right after logging in or registering),
 * send the user to the next step: confirm email, then KYC, then the page they wanted or the dashboard.
 */
export function GuestOnly() {
  const { user, booting, isAdmin } = useAuth();
  const location = useLocation();
  if (booting) return <FullPageSpinner />;
  if (user) {
    const from = (location.state as { from?: string } | null)?.from;
    const to = location.pathname.startsWith("/admin") ? (isAdmin ? "/admin" : "/dashboard")
      : !user.emailConfirmed || user.hasPassword === false ? "/confirm-email"
      : from ?? (user.kycStatus === "Verified" ? "/dashboard" : "/verify");
    return <Navigate to={to} replace />;
  }
  return <Outlet />;
}

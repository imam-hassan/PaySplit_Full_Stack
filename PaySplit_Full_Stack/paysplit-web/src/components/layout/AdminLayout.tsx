import { useEffect, useState } from "react";
import { Link, NavLink, Outlet, useLocation } from "react-router-dom";
import { Menu, Search, X } from "lucide-react";
import { cn } from "../../lib/format";
import { NotificationsBell, UserMenu } from "./AppLayout";
import { Logo } from "./Logo";

/** The Figma admin bar: Overview · Manage Users · Settings. */
const NAV = [
  { to: "/admin", label: "Overview", end: true },
  { to: "/admin/users", label: "Manage Users" },
  { to: "/admin/settings", label: "Settings", also: ["/admin/system", "/admin/transfers", "/admin/audit"] },
];

/** The admin tools that live under "Settings". */
const SETTINGS_TABS = [
  { to: "/admin/settings", label: "My account" },
  { to: "/admin/system", label: "System Health" },
  { to: "/admin/transfers", label: "Transfers" },
  { to: "/admin/audit", label: "Audit Log" },
];

/** Admin area: same top bar as the user app, with the admin menu. */
export function AdminLayout() {
  const location = useLocation();
  const [open, setOpen] = useState(false);
  useEffect(() => setOpen(false), [location.pathname]);
  // The tab bar shows on the system tools; "My account" (the Figma Settings page) has its own layout.
  const inSettings = SETTINGS_TABS.some((t) => t.to !== "/admin/settings" && location.pathname.startsWith(t.to));
  const isActive = (n: (typeof NAV)[number], active: boolean) => active || !!n.also?.some((p) => location.pathname.startsWith(p));

  return (
    <div className="min-h-screen bg-white">
      <a href="#admin-main" className="sr-only focus:not-sr-only focus:fixed focus:left-4 focus:top-4 focus:z-50 focus:rounded-lg focus:bg-white focus:px-4 focus:py-2">
        Skip to content
      </a>
      <header className="sticky top-0 z-40 border-b border-line bg-white/95 backdrop-blur">
        <div className="mx-auto flex h-16 max-w-[1440px] items-center gap-4 px-4 sm:px-6 lg:px-9">
          <Link to="/admin" aria-label="PaySplit admin home"><Logo /></Link>

          <nav aria-label="Admin" className="mx-auto hidden h-full items-stretch gap-1 md:flex">
            {NAV.map((n) => (
              <NavLink key={n.to} to={n.to} end={n.end}
                className={({ isActive: a }) => cn("relative flex items-center px-3 text-sm transition-colors",
                  isActive(n, a) ? "font-semibold text-ink after:absolute after:inset-x-2 after:bottom-0 after:h-[3px] after:rounded-full after:bg-brand-500" : "text-gray-600 hover:text-ink")}>
                {n.label}
              </NavLink>
            ))}
          </nav>

          <div className="ml-auto flex items-center gap-2 md:ml-0">
            <Link to="/admin/users?focus=search" aria-label="Search users"
              className="hidden size-10 items-center justify-center rounded-xl border border-line hover:bg-gray-50 sm:flex">
              <Search className="size-[18px]" />
            </Link>
            <NotificationsBell />
            <UserMenu />
            <button type="button" className="flex size-10 items-center justify-center rounded-xl border border-line md:hidden"
              aria-label={open ? "Close menu" : "Open menu"} aria-expanded={open} onClick={() => setOpen((o) => !o)}>
              {open ? <X className="size-5" /> : <Menu className="size-5" />}
            </button>
          </div>
        </div>
        {open && (
          <nav aria-label="Admin" className="border-t border-line px-4 py-2 md:hidden">
            {NAV.map((n) => (
              <NavLink key={n.to} to={n.to} end={n.end}
                className={({ isActive: a }) => cn("block rounded-lg px-3 py-2.5 text-sm", isActive(n, a) ? "bg-brand-50 font-semibold text-brand-700" : "text-gray-700")}>
                {n.label}
              </NavLink>
            ))}
          </nav>
        )}
      </header>

      <main id="admin-main" className="mx-auto max-w-[1440px] px-4 py-6 sm:px-6 lg:px-9">
        {inSettings && (
          <nav aria-label="Settings sections" className="mb-5 inline-flex rounded-xl bg-gray-100 p-1">
            {SETTINGS_TABS.map((t) => (
              <NavLink key={t.to} to={t.to}
                className={({ isActive }) => cn("rounded-lg px-3.5 py-1.5 text-sm", isActive ? "bg-white font-medium text-ink shadow-sm" : "text-gray-600 hover:text-ink")}>
                {t.label}
              </NavLink>
            ))}
          </nav>
        )}
        <Outlet />
      </main>
    </div>
  );
}

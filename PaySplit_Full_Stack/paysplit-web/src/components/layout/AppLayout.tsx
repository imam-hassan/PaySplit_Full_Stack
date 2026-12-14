import { useEffect, useRef, useState } from "react";
import { Link, NavLink, Outlet, useLocation, useNavigate } from "react-router-dom";
import { Bell, Check, Copy, Menu, Search, ShieldCheck, X } from "lucide-react";
import { useAuth } from "../../auth/AuthContext";
import { useCollectionAccount, useMarkRead, useNotifications, useUnreadCount } from "../../api/hooks";
import { Button } from "../ui/Button";
import { Avatar } from "../ui/Avatar";
import { cn, timeAgo } from "../../lib/format";
import { Logo } from "./Logo";

const NAV = [
  { to: "/dashboard", label: "Dashboard" },
  { to: "/transactions", label: "Transactions" },
  { to: "/destinations", label: "Destination" },
  { to: "/split-rules", label: "Split Rules" },
];

export function AppLayout() {
  const { user } = useAuth();
  const [mobileOpen, setMobileOpen] = useState(false);
  const location = useLocation();
  useEffect(() => setMobileOpen(false), [location.pathname]);

  return (
    <div className="min-h-screen">
      <a href="#main" className="sr-only focus:not-sr-only focus:fixed focus:left-4 focus:top-4 focus:z-50 focus:rounded-lg focus:bg-white focus:px-4 focus:py-2">
        Skip to content
      </a>
      <header className="sticky top-0 z-40 border-b border-line bg-white/95 backdrop-blur">
        <div className="mx-auto flex h-16 max-w-[1440px] items-center gap-4 px-4 sm:px-6 lg:px-9">
          <Link to="/dashboard" aria-label="PaySplit home"><Logo /></Link>

          <nav aria-label="Main" className="mx-auto hidden h-full items-stretch gap-1 md:flex">
            {NAV.map((n) => (
              <NavLink key={n.to} to={n.to}
                className={({ isActive }) => cn(
                  "relative flex items-center px-3 text-sm transition-colors",
                  isActive ? "font-semibold text-ink after:absolute after:inset-x-2 after:bottom-0 after:h-[3px] after:rounded-full after:bg-brand-500" : "text-gray-600 hover:text-ink",
                )}>
                {n.label}
              </NavLink>
            ))}
          </nav>

          <div className="ml-auto flex items-center gap-2 md:ml-0">
            <Link to="/transactions?focus=search" aria-label="Search transactions"
              className="hidden size-10 items-center justify-center rounded-xl border border-line hover:bg-gray-50 sm:flex">
              <Search className="size-[18px]" />
            </Link>
            <NotificationsBell />
            <UserMenu />
            <button type="button" className="flex size-10 items-center justify-center rounded-xl border border-line md:hidden"
              aria-label={mobileOpen ? "Close menu" : "Open menu"} aria-expanded={mobileOpen} onClick={() => setMobileOpen((o) => !o)}>
              {mobileOpen ? <X className="size-5" /> : <Menu className="size-5" />}
            </button>
          </div>
        </div>
        {mobileOpen && (
          <nav aria-label="Main" className="border-t border-line px-4 py-2 md:hidden">
            {NAV.map((n) => (
              <NavLink key={n.to} to={n.to}
                className={({ isActive }) => cn("block rounded-lg px-3 py-2.5 text-sm", isActive ? "bg-brand-50 font-semibold text-brand-700" : "text-gray-700")}>
                {n.label}
              </NavLink>
            ))}
          </nav>
        )}
      </header>

      {user?.isFrozen && (
        <div role="alert" className="bg-danger-600 px-4 py-2 text-center text-sm text-white">
          Your account is on hold. No money will move until it's active again. Please contact support.
        </div>
      )}
      {user && !user.isFrozen && user.kycStatus !== "Verified" && location.pathname !== "/verify" && location.pathname !== "/dashboard" && (
        <div className="bg-warning-50 px-4 py-2.5 text-center text-sm text-warning-600">
          Verify your identity to get your salary account and start splitting.{" "}
          <Link to="/verify" className="font-semibold underline">Verify now</Link>
        </div>
      )}

      <main id="main" className="mx-auto max-w-[1440px] px-4 py-6 sm:px-6 lg:px-9">
        <Outlet />
      </main>
    </div>
  );
}

function useClickOutside(open: boolean, close: () => void) {
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!open) return;
    const onDown = (e: MouseEvent) => { if (ref.current && !ref.current.contains(e.target as Node)) close(); };
    const onKey = (e: KeyboardEvent) => { if (e.key === "Escape") close(); };
    document.addEventListener("mousedown", onDown);
    document.addEventListener("keydown", onKey);
    return () => { document.removeEventListener("mousedown", onDown); document.removeEventListener("keydown", onKey); };
  }, [open, close]);
  return ref;
}

export function NotificationsBell() {
  const [open, setOpen] = useState(false);
  const close = () => setOpen(false);
  const ref = useClickOutside(open, close);
  const unread = useUnreadCount();
  const list = useNotifications(1);
  const markRead = useMarkRead();
  const navigate = useNavigate();
  const count = unread.data ?? 0;

  return (
    <div ref={ref} className="relative">
      <button type="button" onClick={() => setOpen((o) => !o)} aria-expanded={open} aria-haspopup="true"
        aria-label={count ? `Notifications, ${count} unread` : "Notifications"}
        className="relative flex size-10 items-center justify-center rounded-xl border border-line hover:bg-gray-50">
        <Bell className="size-[18px]" />
        {count > 0 && (
          <span className="absolute -right-1 -top-1 flex min-w-5 items-center justify-center rounded-full bg-danger-600 px-1 text-[11px] font-semibold text-white">
            {count > 9 ? "9+" : count}
          </span>
        )}
      </button>
      {open && (
        <div className="absolute right-0 mt-2 w-[min(92vw,380px)] overflow-hidden rounded-2xl border border-line bg-white shadow-xl">
          <div className="flex items-center justify-between border-b border-line px-4 py-3">
            <p className="font-semibold">Notifications</p>
            {count > 0 && (
              <button type="button" className="text-sm text-brand-600 hover:underline" onClick={() => markRead.mutate("all")}>Mark all read</button>
            )}
          </div>
          <ul className="max-h-96 overflow-y-auto">
            {list.data?.items.length === 0 && <li className="px-4 py-8 text-center text-sm text-muted">You're all caught up.</li>}
            {list.data?.items.slice(0, 8).map((n) => (
              <li key={n.id}>
                <button type="button"
                  className={cn("w-full px-4 py-3 text-left hover:bg-gray-50", !n.isRead && "bg-brand-50/60")}
                  onClick={() => {
                    if (!n.isRead) markRead.mutate(n.id);
                    setOpen(false);
                    if (n.link) navigate(n.link);
                  }}>
                  <p className="text-sm font-medium text-ink">{n.title}</p>
                  <p className="mt-0.5 line-clamp-2 text-sm text-gray-600">{n.message}</p>
                  <p className="mt-1 text-xs text-muted">{timeAgo(n.createdAt)}</p>
                </button>
              </li>
            ))}
          </ul>
          <Link to="/notifications" onClick={close} className="block border-t border-line px-4 py-3 text-center text-sm font-medium text-brand-600 hover:bg-gray-50">
            See all notifications
          </Link>
        </div>
      )}
    </div>
  );
}

/** Avatar + name. Opens the profile card from the Figma, with a sign-out confirmation. */
export function UserMenu() {
  const { user, logout, isAdmin } = useAuth();
  const [view, setView] = useState<"closed" | "profile" | "signout">("closed");
  const close = () => setView("closed");
  const ref = useClickOutside(view !== "closed", close);
  const navigate = useNavigate();
  const location = useLocation();
  const account = useCollectionAccount(!!user?.hasCollectionAccount && view === "profile");
  const [copied, setCopied] = useState(false);
  const [signingOut, setSigningOut] = useState(false);
  if (!user) return null;
  const fullName = user.legalName ?? `${user.firstName} ${user.lastName}`;
  const tier = user.kycStatus === "Verified" ? "Tier 2" : "Tier 1";
  const avatar = (size: string) => <Avatar user={user} className={size} />;

  async function copy(text: string) {
    try { await navigator.clipboard.writeText(text); setCopied(true); setTimeout(() => setCopied(false), 1500); } catch { /* clipboard blocked */ }
  }

  async function signOut() {
    setSigningOut(true);
    const toAdminLogin = location.pathname.startsWith("/admin");
    try { await logout(); } finally { setSigningOut(false); close(); navigate(toAdminLogin ? "/admin/login" : "/login"); }
  }

  return (
    <div ref={ref} className="relative">
      <button type="button" onClick={() => setView((v) => (v === "closed" ? "profile" : "closed"))} aria-expanded={view !== "closed"} aria-haspopup="dialog"
        className="flex h-10 items-center gap-2 rounded-xl border border-line pl-1.5 pr-3 hover:bg-gray-50">
        {avatar("size-7 text-xs")}
        <span className="hidden text-sm font-medium sm:inline">{user.firstName}</span>
      </button>

      {view === "profile" && (
        <div role="dialog" aria-label="Your profile" className="absolute right-0 mt-2 w-[340px] max-w-[calc(100vw-2rem)] rounded-2xl border border-line bg-white shadow-xl">
          <div className="flex items-center gap-3 border-b border-line px-5 py-4">
            {avatar("size-10 text-sm")}
            <div className="min-w-0 flex-1">
              <p className="truncate font-semibold">{fullName}</p>
              <p className="text-xs text-muted">{tier}</p>
            </div>
            <button type="button" onClick={close} aria-label="Close" className="rounded-lg p-1 text-muted hover:bg-gray-100 hover:text-ink"><X className="size-5" /></button>
          </div>

          <div className="space-y-3 px-5 py-4">
            {account.data ? (
              <>
                <div className="flex items-start justify-between gap-3">
                  <div>
                    <p className="text-xs text-muted">Account Number</p>
                    <p className="text-xl font-semibold tracking-wide tabular-nums">{account.data.accountNumber}</p>
                  </div>
                  <button type="button" onClick={() => copy(account.data!.accountNumber)} aria-label="Copy account number"
                    className="rounded-lg p-1.5 text-success-600 hover:bg-success-50">
                    {copied ? <Check className="size-5" /> : <Copy className="size-5" />}
                  </button>
                </div>
                <div>
                  <p className="text-xs text-muted">Account Name</p>
                  <p className="text-sm font-medium">{account.data.accountName}</p>
                </div>
                <div>
                  <p className="text-xs text-muted">Bank Name</p>
                  <p className="text-sm font-medium">{account.data.bankName} / PaySplit</p>
                </div>
                <span className="sr-only" aria-live="polite">{copied ? "Account number copied" : ""}</span>
              </>
            ) : user.hasCollectionAccount ? (
              <p className="text-sm text-muted">Loading your account…</p>
            ) : (
              <p className="text-sm text-muted">
                Complete KYC to get your dedicated salary account number.{" "}
                <Link to="/verify" onClick={close} className="font-medium text-brand-600 hover:underline">Verify now</Link>
              </p>
            )}
            {isAdmin && (
              <Link to="/admin" onClick={close} className="flex items-center gap-2 text-sm font-medium text-brand-600 hover:underline">
                <ShieldCheck className="size-4" aria-hidden /> Admin
              </Link>
            )}
          </div>

          <div className="grid grid-cols-2 gap-3 border-t border-line px-5 py-4">
            <Button variant="secondary" onClick={() => setView("signout")}>Log Out</Button>
            <Button onClick={() => { close(); navigate("/settings"); }}>View Profile</Button>
          </div>
        </div>
      )}

      {view === "signout" && (
        <div role="alertdialog" aria-labelledby="signout-title" aria-describedby="signout-desc"
          className="absolute right-0 mt-2 w-[340px] max-w-[calc(100vw-2rem)] rounded-2xl border border-line bg-white shadow-xl">
          <div className="px-5 pb-4 pt-5">
            <p id="signout-title" className="font-semibold">Sign out of Paysplit?</p>
            <p id="signout-desc" className="mt-1 text-sm text-muted">If you sign out, you'll need to sign in again to access your account.</p>
          </div>
          <div className="grid grid-cols-2 gap-3 border-t border-line px-5 py-4">
            <Button variant="secondary" data-autofocus onClick={close}>Cancel</Button>
            <Button loading={signingOut} onClick={signOut}>Sign out</Button>
          </div>
        </div>
      )}
    </div>
  );
}

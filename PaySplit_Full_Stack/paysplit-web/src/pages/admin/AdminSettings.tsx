import { useRef, useState, type SyntheticEvent } from "react";
import { Link, useNavigate } from "react-router-dom";
import { Activity, ArrowRightLeft, ChevronRight, ScrollText } from "lucide-react";
import { api, errorMessage } from "../../api/client";
import { useChangePassword } from "../../api/hooks";
import { useAuth } from "../../auth/AuthContext";
import { Avatar } from "../../components/ui/Avatar";
import { Panel, useToast } from "../../components/ui/Bits";
import { Input } from "../../components/ui/Field";
import { ConfirmDialog } from "../../components/ui/Modal";
import { Alert } from "../../components/ui/States";
import { PersonalDetails, toAvatarDataUrl } from "../Settings";

const ymd = (iso: string) => new Intl.DateTimeFormat("en-CA", { timeZone: "Africa/Lagos" }).format(new Date(iso));

/** Admin "Setting" from the Figma: profile card on the left, personal details and password on the right. */
export function AdminSettingsPage() {
  return (
    <div className="space-y-5">
      <div>
        <h1 className="text-2xl font-semibold">Setting</h1>
        <nav aria-label="Breadcrumb" className="mt-1 text-sm">
          <Link to="/admin" className="text-brand-600 hover:underline">Dashboard</Link>
          <span className="mx-2 text-gray-400">/</span><span className="text-gray-600">Setting</span>
        </nav>
      </div>
      <div className="grid gap-4 rounded-[24px] border border-line bg-white p-3 lg:grid-cols-[minmax(0,1fr)_minmax(0,2fr)]">
        <div className="space-y-4">
          <AdminProfileCard />
          <SystemTools />
        </div>
        <div className="space-y-4 rounded-2xl bg-gray-50 p-2">
          <PersonalDetails />
          <PasswordSection />
        </div>
      </div>
    </div>
  );
}

function AdminProfileCard() {
  const { user, logout, refreshUser } = useAuth();
  const navigate = useNavigate();
  const toast = useToast();
  const fileRef = useRef<HTMLInputElement>(null);
  const [busy, setBusy] = useState(false);
  const [confirm, setConfirm] = useState(false);
  const [signingOut, setSigningOut] = useState(false);
  if (!user) return null;
  const name = user.legalName ?? `${user.firstName} ${user.lastName}`;

  async function onFile(file: File | undefined) {
    if (!file) return;
    if (!file.type.startsWith("image/")) return toast.error("Please choose a photo.");
    setBusy(true);
    try {
      await api("/api/me/avatar", { method: "PUT", body: { dataUrl: await toAvatarDataUrl(file) } });
      await refreshUser();
      toast.success("Profile photo updated.");
    } catch (err) { toast.error(errorMessage(err)); }
    finally { setBusy(false); if (fileRef.current) fileRef.current.value = ""; }
  }

  async function signOut() {
    setSigningOut(true);
    await logout().catch(() => undefined);
    navigate("/admin/login", { replace: true });
  }

  return (
    <section className="rounded-2xl bg-gradient-to-b from-brand-50 to-white p-5 ring-1 ring-black/5">
      <div className="flex items-center gap-4">
        <button type="button" onClick={() => fileRef.current?.click()} disabled={busy} aria-label="Change profile photo" title="Change profile photo"
          className="shrink-0 rounded-full focus:outline-none focus-visible:ring-2 focus-visible:ring-brand-400 disabled:opacity-60">
          <Avatar user={user} className="size-16 text-lg" />
        </button>
        <div className="min-w-0">
          <p className="truncate text-xl font-semibold">{name}</p>
          <p className="text-xs text-muted">Super Admin</p>
        </div>
      </div>
      <input ref={fileRef} type="file" accept="image/jpeg,image/png,image/webp" className="sr-only" tabIndex={-1} aria-hidden
        onChange={(e) => onFile(e.target.files?.[0])} />
      <dl className="mt-8 space-y-3 text-sm">
        <div className="flex items-center justify-between gap-3">
          <dt className="shrink-0 text-muted">Account ID:</dt>
          <dd className="truncate font-medium" title={user.email}>{user.email}</dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-muted">Created:</dt>
          <dd className="font-medium">{ymd(user.createdAt)}</dd>
        </div>
      </dl>
      <button type="button" onClick={() => setConfirm(true)}
        className="mt-6 flex h-11 w-full items-center justify-center rounded-xl border border-brand-400 text-sm font-medium text-brand-600 hover:bg-brand-50">
        Sign Out
      </button>
      <ConfirmDialog open={confirm} onClose={() => setConfirm(false)} onConfirm={signOut} loading={signingOut}
        title="Sign out of Paysplit?" message="If you sign out, you'll need to sign in again to access the admin area." confirmLabel="Sign out" />
    </section>
  );
}

/** The old Settings tabs, so nothing is lost. */
function SystemTools() {
  const links = [
    { to: "/admin/system", label: "System Health", sub: "Ledger check and webhooks", icon: Activity },
    { to: "/admin/transfers", label: "Transfers", sub: "Transfers that need a look", icon: ArrowRightLeft },
    { to: "/admin/audit", label: "Audit Log", sub: "Every admin action", icon: ScrollText },
  ];
  return (
    <section className="rounded-2xl bg-white p-2 ring-1 ring-black/5">
      <h2 className="px-3 pb-1 pt-2 text-sm font-medium">System tools</h2>
      <ul>
        {links.map(({ to, label, sub, icon: Icon }) => (
          <li key={to}>
            <Link to={to} className="flex items-center gap-3 rounded-xl px-3 py-2.5 hover:bg-gray-50">
              <span className="grid size-8 place-items-center rounded-lg bg-brand-50 text-brand-600"><Icon className="size-4" aria-hidden /></span>
              <span className="min-w-0 flex-1"><span className="block text-sm font-medium">{label}</span><span className="block text-xs text-muted">{sub}</span></span>
              <ChevronRight className="size-4 text-gray-400" aria-hidden />
            </Link>
          </li>
        ))}
      </ul>
    </section>
  );
}

/** Password form shown inline, as in the Figma. */
function PasswordSection() {
  const { user, logout } = useAuth();
  const change = useChangePassword();
  const navigate = useNavigate();
  const [current, setCurrent] = useState("");
  const [next, setNext] = useState("");
  const [confirm, setConfirm] = useState("");
  const [error, setError] = useState<string | null>(null);
  const updated = user?.passwordChangedAt
    ? new Intl.DateTimeFormat("en-GB", { day: "2-digit", month: "2-digit", year: "numeric", timeZone: "Africa/Lagos" }).format(new Date(user.passwordChangedAt)).replace(/\//g, ".")
    : null;

  async function submit(e: SyntheticEvent) {
    e.preventDefault();
    setError(null);
    if (!current || !next) return setError("Fill in your current and new password.");
    if (next.length < 8 || !/[A-Z]/.test(next) || !/[a-z]/.test(next) || !/\d/.test(next))
      return setError("Use at least 8 characters, with an uppercase letter, a lowercase letter and a number.");
    if (next !== confirm) return setError("The new passwords don't match.");
    try {
      await change.mutateAsync({ currentPassword: current, newPassword: next });
      // The API signs out every session after a password change.
      await logout().catch(() => undefined);
      navigate("/admin/login", { replace: true });
    } catch (err) { setError(errorMessage(err)); }
  }

  return (
    <Panel title="Security">
      <form onSubmit={submit} noValidate className="space-y-4 p-4">
        <div>
          <p className="text-sm font-medium">Password</p>
          <p className="text-xs text-muted">{updated ? `Last updated ${updated}` : "Last updated: not recorded yet"}</p>
        </div>
        {error && <Alert>{error}</Alert>}
        <Input label="Current Password" type="password" autoComplete="current-password" placeholder="Enter current password"
          value={current} onChange={(e) => setCurrent(e.target.value)} />
        <div className="grid gap-4 sm:grid-cols-2">
          <Input label="New Password" type="password" autoComplete="new-password" placeholder="Enter new password"
            value={next} onChange={(e) => setNext(e.target.value)} />
          <Input label="Confirm New Password" type="password" autoComplete="new-password" placeholder="Re-enter new password"
            value={confirm} onChange={(e) => setConfirm(e.target.value)} />
        </div>
        <p className="text-xs text-muted">At least 8 characters, with an uppercase letter, a lowercase letter and a number. You'll be signed out after changing it.</p>
        <button type="submit" disabled={change.isPending}
          className="h-9 rounded-xl border border-brand-400 px-4 text-sm font-medium text-brand-600 hover:bg-brand-50 disabled:opacity-60">
          {change.isPending ? "Please wait…" : "Change password"}
        </button>
      </form>
    </Panel>
  );
}

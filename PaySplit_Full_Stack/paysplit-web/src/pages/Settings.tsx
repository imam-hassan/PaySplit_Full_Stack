import { useEffect, useRef, useState, type ReactNode } from "react";
import { Link, useLocation, useNavigate } from "react-router-dom";
import { ArrowRight, Check, ChevronRight, Copy } from "lucide-react";
import { api, errorMessage } from "../api/client";
import {
  useChangePassword, useCollectionAccount, useNotificationPreferences, useSaveNotificationPreferences, useSaveSettings,
  useSettings, useUpdateProfile, useWallets, type NotificationPreferences,
} from "../api/hooks";
import type { SplitSettings, User } from "../api/types";
import { useAuth } from "../auth/AuthContext";
import { WalletIconBadge } from "../components/destinations/WalletForm";
import { Avatar } from "../components/ui/Avatar";
import { PageHeader, Panel, Segmented, useToast } from "../components/ui/Bits";
import { Button } from "../components/ui/Button";
import { Checkbox, Input, MoneyInput, Select } from "../components/ui/Field";
import { Modal } from "../components/ui/Modal";
import { Alert, Skeleton } from "../components/ui/States";
import { accent, cn, naira } from "../lib/format";

/** Where "Contact support" points. Change it to your real support address. */
const SUPPORT_EMAIL = "support@paysplit.app";

const PHONE_CODES = ["+234", "+233", "+1", "+44"];

const ordinal = (n: number) => {
  const s = n % 100 >= 11 && n % 100 <= 13 ? "th" : ({ 1: "st", 2: "nd", 3: "rd" } as Record<number, string>)[n % 10] ?? "th";
  return `${n}${s}`;
};

/** "Profile & Setting" from the Figma: account summary on the left, editable sections on the right. */
export function SettingsPage() {
  const location = useLocation();
  useEffect(() => {
    if (location.hash) document.getElementById(location.hash.slice(1))?.scrollIntoView({ behavior: "smooth" });
  }, [location.hash]);

  return (
    <div>
      <PageHeader title="Profile & Setting" crumbs={[{ label: "Dashboard", to: "/dashboard" }, { label: "Profile & Setting" }]} />
      <div className="rounded-[24px] border border-line bg-white p-3 sm:p-4">
        <div className="grid items-start gap-4 lg:grid-cols-[minmax(300px,380px)_1fr]">
          <div className="space-y-4">
            <ProfileSummary />
            <AccountDetails />
            <WalletsMini />
            <HelpCard />
          </div>
          <div className="space-y-4">
            <PersonalDetails />
            <SalarySource />
            <SplitPreferences />
            <NotificationsSection />
            <SecuritySection />
          </div>
        </div>
      </div>
    </div>
  );
}

// ---------- Left column ----------

/** A short, stable display ID made from the account id, e.g. USER0842196. */
const accountId = (id: string) => `USER${(parseInt(id.replace(/-/g, "").slice(0, 8), 16) % 10_000_000).toString().padStart(7, "0")}`;

function CopyButton({ text, label }: { text: string; label: string }) {
  const [done, setDone] = useState(false);
  return (
    <button type="button" aria-label={label} className="rounded-lg p-1 text-ink hover:bg-gray-100"
      onClick={async () => { try { await navigator.clipboard.writeText(text); setDone(true); setTimeout(() => setDone(false), 1500); } catch { /* blocked */ } }}>
      {done ? <Check className="size-4 text-success-600" /> : <Copy className="size-4" />}
      <span className="sr-only" aria-live="polite">{done ? "Copied" : ""}</span>
    </button>
  );
}

/** Shrinks the photo to 320px square JPEG in the browser, so uploads stay small. */
export async function toAvatarDataUrl(file: File): Promise<string> {
  const img = await new Promise<HTMLImageElement>((resolve, reject) => {
    const i = new Image();
    i.onload = () => resolve(i);
    i.onerror = () => reject(new Error("That file isn't a photo we can read."));
    i.src = URL.createObjectURL(file);
  });
  const size = 320;
  const side = Math.min(img.naturalWidth, img.naturalHeight);
  const canvas = document.createElement("canvas");
  canvas.width = size; canvas.height = size;
  canvas.getContext("2d")!.drawImage(img, (img.naturalWidth - side) / 2, (img.naturalHeight - side) / 2, side, side, 0, 0, size, size);
  URL.revokeObjectURL(img.src);
  return canvas.toDataURL("image/jpeg", 0.85);
}

function ProfileSummary() {
  const { user, refreshUser } = useAuth();
  const toast = useToast();
  const fileRef = useRef<HTMLInputElement>(null);
  const [busy, setBusy] = useState(false);
  if (!user) return null;
  const verified = user.kycStatus === "Verified";
  const memberSince = new Intl.DateTimeFormat("en-US", { month: "long", year: "numeric", timeZone: "Africa/Lagos" }).format(new Date(user.createdAt));

  async function onFile(file: File | undefined) {
    if (!file) return;
    if (!file.type.startsWith("image/")) return toast.error("Please choose a photo.");
    setBusy(true);
    try {
      await api("/api/me/avatar", { method: "PUT", body: { dataUrl: await toAvatarDataUrl(file) } });
      await refreshUser();
      toast.success("Profile photo updated.");
    } catch (err) {
      toast.error(errorMessage(err));
    } finally {
      setBusy(false);
      if (fileRef.current) fileRef.current.value = "";
    }
  }

  async function removePhoto() {
    setBusy(true);
    try { await api("/api/me/avatar", { method: "DELETE" }); await refreshUser(); toast.success("Photo removed."); }
    catch (err) { toast.error(errorMessage(err)); }
    finally { setBusy(false); }
  }

  return (
    <section className="rounded-2xl bg-gradient-to-b from-brand-50 to-white p-5 ring-1 ring-black/5">
      <div className="flex items-center gap-4">
        <Avatar user={user} className="size-16 text-lg" />
        <div className="min-w-0">
          <p className="truncate text-xl font-semibold">{user.legalName ?? `${user.firstName} ${user.lastName}`}</p>
          <p className="text-xs text-muted">
            {verified ? "Tier 2" : <>Tier 1 · <Link to="/verify" className="font-medium text-brand-600 hover:underline">Verify to upgrade</Link></>}
          </p>
        </div>
      </div>
      <dl className="mt-6 space-y-3 text-sm">
        <div className="flex items-center justify-between gap-3">
          <dt className="text-muted">Account ID:</dt>
          <dd className="flex items-center gap-1 font-medium">{accountId(user.id)} <CopyButton text={accountId(user.id)} label="Copy account ID" /></dd>
        </div>
        <div className="flex items-center justify-between gap-3">
          <dt className="text-muted">Member since:</dt>
          <dd className="font-medium">{memberSince}</dd>
        </div>
      </dl>
      <input ref={fileRef} type="file" accept="image/jpeg,image/png,image/webp" className="sr-only" tabIndex={-1} aria-hidden
        onChange={(e) => onFile(e.target.files?.[0])} />
      <button type="button" disabled={busy} onClick={() => fileRef.current?.click()}
        className="mt-5 flex h-11 w-full items-center justify-center rounded-xl border border-brand-400 text-sm font-medium text-brand-600 hover:bg-brand-50 disabled:opacity-60">
        {busy ? "Saving…" : "Change profile photo"}
      </button>
      {user.avatarVersion ? (
        <button type="button" disabled={busy} onClick={removePhoto} className="mt-2 w-full text-center text-xs text-muted hover:text-danger-600">Remove photo</button>
      ) : null}
    </section>
  );
}

function AccountDetails() {
  const { user } = useAuth();
  const q = useCollectionAccount(!!user?.hasCollectionAccount);
  return (
    <Panel title="Account Details">
      <div className="p-4">
        {!user?.hasCollectionAccount ? (
          <div className="space-y-3 text-sm">
            <p className="text-muted">Complete KYC to get your dedicated salary account number.</p>
            <Link to="/verify"><Button size="sm">Verify now</Button></Link>
          </div>
        ) : !q.data ? <Skeleton className="h-28" /> : (
          <div className="space-y-3">
            <div className="flex items-start justify-between gap-3">
              <div>
                <p className="text-xs text-muted">Account Number:</p>
                <p className="text-3xl font-semibold tracking-wide tabular-nums">{q.data.accountNumber}</p>
              </div>
              <CopyButton text={q.data.accountNumber} label="Copy account number" />
            </div>
            <div><p className="text-xs text-muted">Account Name:</p><p className="text-sm font-medium">{q.data.accountName}</p></div>
            <div><p className="text-xs text-muted">Bank Name:</p><p className="text-sm font-medium">{q.data.bankName} / PaySplit</p></div>
          </div>
        )}
      </div>
    </Panel>
  );
}

function WalletsMini() {
  const q = useWallets();
  return (
    <Panel title="Wallets">
      <div className="space-y-2 p-2">
        {q.isLoading ? <Skeleton className="h-32" /> : !q.data?.length ? (
          <p className="p-2 text-sm text-muted">No wallets yet. <Link to="/destinations" className="font-medium text-brand-600 hover:underline">Create one</Link></p>
        ) : q.data.map((w) => (
          <Link key={w.id} to={`/destinations/wallets/${w.id}`} className="flex items-center gap-3 rounded-xl px-3 py-2.5 hover:brightness-[0.98]"
            style={{ background: `linear-gradient(90deg, ${accent(w.accentColor).soft}, #ffffff)` }}>
            <WalletIconBadge category={w.category} color={w.accentColor} />
            <span className="min-w-0 flex-1">
              <span className="block truncate text-sm font-medium">{w.name}</span>
              <span className="block truncate text-xs text-muted">{w.category}</span>
            </span>
            <span className="text-sm font-medium tabular-nums">{naira(w.balance)}</span>
            <ChevronRight className="size-4 text-gray-600" aria-hidden />
          </Link>
        ))}
      </div>
    </Panel>
  );
}

function HelpCard() {
  return (
    <Panel title="Here to help">
      <div className="p-4 text-sm">
        <p className="text-gray-600">Questions about your account? Our support team is available around the clock.</p>
        <a href={`mailto:${SUPPORT_EMAIL}`} className="mt-3 inline-flex items-center gap-1 font-medium text-brand-600 hover:underline">
          Contact support <ArrowRight className="size-4" aria-hidden />
        </a>
      </div>
    </Panel>
  );
}

// ---------- Right column ----------

/** Section with a Save button that only shows when something changed. */
function EditSection({ id, title, dirty, saving, onSave, children }: {
  id?: string; title: string; dirty?: boolean; saving?: boolean; onSave?: () => void; children: ReactNode;
}) {
  return (
    <div id={id} className="scroll-mt-24">
      <Panel title={title}
        actions={dirty && onSave ? <Button size="sm" loading={saving} onClick={onSave}>Save changes</Button> : undefined}>
        <div className="p-4">{children}</div>
      </Panel>
    </div>
  );
}

function splitPhone(phone: string | null | undefined): { code: string; number: string } {
  if (!phone) return { code: "+234", number: "" };
  const code = PHONE_CODES.find((c) => phone.startsWith(c));
  return code ? { code, number: phone.slice(code.length).trim() } : { code: "+234", number: phone };
}

/** Also used on the admin Settings page. */
export function PersonalDetails() {
  const { user, refreshUser } = useAuth();
  const update = useUpdateProfile();
  const toast = useToast();
  const initial = (u: User | null) => ({ firstName: u?.firstName ?? "", lastName: u?.lastName ?? "", ...splitPhone(u?.phoneNumber) });
  const [f, setF] = useState(() => initial(user));
  const [errors, setErrors] = useState<Record<string, string>>({});
  useEffect(() => { setF(initial(user)); }, [user]); // eslint-disable-line react-hooks/exhaustive-deps
  const base = initial(user);
  const dirty = f.firstName !== base.firstName || f.lastName !== base.lastName || f.code !== base.code || f.number !== base.number;

  async function save() {
    const v: Record<string, string> = {};
    if (!f.firstName.trim()) v.firstName = "Enter your first name.";
    if (!f.lastName.trim()) v.lastName = "Enter your last name.";
    const digits = f.number.replace(/\D/g, "").replace(/^0/, "");
    if (f.number && (digits.length < 7 || digits.length > 11)) v.number = "Enter a valid phone number.";
    setErrors(v);
    if (Object.keys(v).length) return;
    try {
      await update.mutateAsync({ firstName: f.firstName.trim(), lastName: f.lastName.trim(), phoneNumber: digits ? `${f.code}${digits}` : null });
      await refreshUser();
      toast.success("Personal details saved.");
    } catch (err) { toast.error(errorMessage(err)); }
  }

  return (
    <EditSection title="Personal details" dirty={dirty} saving={update.isPending} onSave={save}>
      <div className="grid gap-4 sm:grid-cols-2">
        <Input label="First name" value={f.firstName} onChange={(e) => setF({ ...f, firstName: e.target.value })} error={errors.firstName} maxLength={80} />
        <Input label="Last name" value={f.lastName} onChange={(e) => setF({ ...f, lastName: e.target.value })} error={errors.lastName} maxLength={80} />
        <Input label="Email address" value={user?.email ?? ""} readOnly disabled hint="Contact support to change your email." />
        <div>
          <span className="mb-1.5 block text-sm font-medium text-gray-700" id="phone-label">Phone Number</span>
          <div className="flex">
            <select aria-label="Country code" value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })}
              className="h-12 rounded-l-xl border border-r-0 border-line bg-white px-3 text-sm focus:outline-none focus:ring-2 focus:ring-brand-200">
              {PHONE_CODES.map((c) => <option key={c} value={c}>{c}</option>)}
            </select>
            <input aria-labelledby="phone-label" type="tel" inputMode="tel" placeholder="803 456 7890" value={f.number}
              onChange={(e) => setF({ ...f, number: e.target.value.replace(/[^\d\s]/g, "") })} aria-invalid={!!errors.number || undefined}
              className="h-12 min-w-0 flex-1 rounded-r-xl border border-line px-4 text-sm focus:outline-none focus:ring-2 focus:ring-brand-200" />
          </div>
          {errors.number && <p role="alert" className="mt-1 text-sm text-danger-600">{errors.number}</p>}
        </div>
      </div>
    </EditSection>
  );
}

function SalarySource() {
  const q = useSettings();
  const save = useSaveSettings();
  const toast = useToast();
  const [f, setF] = useState<{ employer: string; salary: number | null; payDay: number } | null>(null);
  useEffect(() => { if (q.data) setF({ employer: q.data.employerName ?? "", salary: q.data.expectedIncome, payDay: q.data.payDay }); }, [q.data]);
  const d = q.data;
  const dirty = !!(f && d && (f.employer !== (d.employerName ?? "") || f.salary !== d.expectedIncome || f.payDay !== d.payDay));

  return (
    <EditSection title="Salary Income Source" dirty={dirty} saving={save.isPending}
      onSave={() => d && f && save.mutate({ ...d, employerName: f.employer.trim(), expectedIncome: f.salary, payDay: f.payDay }, {
        onSuccess: () => toast.success("Salary details saved."), onError: (e) => toast.error(errorMessage(e)),
      })}>
      {!f ? <Skeleton className="h-40" /> : (
        <div className="space-y-4">
          <Input label="Employer" placeholder="e.g. Talent Nation" value={f.employer} onChange={(e) => setF({ ...f, employer: e.target.value })} maxLength={120} />
          <div className="grid gap-4 sm:grid-cols-2">
            <div>
              <span className="mb-1.5 block text-sm font-medium text-gray-700">Monthly Salary Amount</span>
              <div className="flex">
                <span className="flex h-12 items-center rounded-l-xl border border-r-0 border-line bg-white px-3 text-sm" title="Nigerian naira">NGN</span>
                <MoneyInput wrapperClassName="flex-1 [&_input]:rounded-l-none" placeholder="850,000" value={f.salary} onChange={(v) => setF({ ...f, salary: v })} />
              </div>
            </div>
            <Select label="Expected Payday Day of Month" value={f.payDay} onChange={(e) => setF({ ...f, payDay: Number(e.target.value) })}>
              {Array.from({ length: 28 }, (_, i) => <option key={i + 1} value={i + 1}>{ordinal(i + 1)}</option>)}
            </Select>
          </div>
        </div>
      )}
    </EditSection>
  );
}

/** When splits run and what happens if money is short. Linked as /settings#splits. */
function SplitPreferences() {
  const q = useSettings();
  const save = useSaveSettings();
  const toast = useToast();
  const [s, setS] = useState<SplitSettings | null>(null);
  useEffect(() => { if (q.data) setS(q.data); }, [q.data]);
  const d = q.data;
  const dirty = !!(s && d && (s.autoRun !== d.autoRun || s.triggerMode !== d.triggerMode || s.insufficientFundsPolicy !== d.insufficientFundsPolicy));

  return (
    <EditSection id="splits" title="How splits run" dirty={dirty} saving={save.isPending}
      onSave={() => d && s && save.mutate({ ...d, autoRun: s.autoRun, triggerMode: s.triggerMode, insufficientFundsPolicy: s.insufficientFundsPolicy }, {
        onSuccess: () => toast.success("Split settings saved."), onError: (e) => toast.error(errorMessage(e)),
      })}>
      {!s ? <Skeleton className="h-24" /> : (
        <div className="space-y-4">
          <Checkbox label="Split my salary automatically" checked={s.autoRun} onChange={(e) => setS({ ...s, autoRun: e.target.checked })} />
          <div className="grid gap-4 sm:grid-cols-2">
            <Select label="When" value={s.triggerMode} disabled={!s.autoRun}
              onChange={(e) => setS({ ...s, triggerMode: e.target.value as SplitSettings["triggerMode"] })}>
              <option value="OnPayIn">As soon as money lands</option>
              <option value="OnPayDay">On my payday</option>
            </Select>
            <Select label="If money is short" value={s.insufficientFundsPolicy}
              onChange={(e) => setS({ ...s, insufficientFundsPolicy: e.target.value as SplitSettings["insufficientFundsPolicy"] })}>
              <option value="PayInPriorityOrder">Pay rules in order, skip what doesn't fit</option>
              <option value="SkipCycle">Don't split at all, and tell me</option>
            </Select>
          </div>
        </div>
      )}
    </EditSection>
  );
}

function Toggle({ checked, onChange, label, disabled }: { checked: boolean; onChange: (v: boolean) => void; label: string; disabled?: boolean }) {
  return (
    <div className="flex items-center justify-between gap-4 py-2.5">
      <span className={cn("text-sm", disabled && "text-muted")}>{label}</span>
      <button type="button" role="switch" aria-checked={checked} aria-label={label} disabled={disabled} onClick={() => onChange(!checked)}
        className={cn("relative h-5 w-9 shrink-0 rounded-full transition-colors disabled:opacity-60", checked ? "bg-brand-500" : "bg-gray-200")}>
        <span className={cn("absolute top-0.5 size-4 rounded-full bg-white shadow transition-[left]", checked ? "left-[18px]" : "left-0.5")} />
      </button>
    </div>
  );
}

function NotificationsSection() {
  const [tab, setTab] = useState<"push" | "sms" | "email">("email");
  const q = useNotificationPreferences();
  const save = useSaveNotificationPreferences();
  const toast = useToast();
  const set = (patch: Partial<NotificationPreferences>) => q.data && save.mutate({ ...q.data, ...patch }, {
    onSuccess: () => toast.success("Notification settings saved."), onError: (e) => toast.error(errorMessage(e)),
  });

  return (
    <EditSection title="Notifications">
      <Segmented label="Notification channel" value={tab} onChange={setTab}
        options={[{ value: "push", label: "Push Notifications" }, { value: "sms", label: "SMS Alerts" }, { value: "email", label: "Email Notifications" }]} />
      <div className="mt-3">
        {tab === "push" && <p className="py-2 text-sm text-muted">Push notifications will come with the PaySplit mobile app. Until then, every alert shows in the bell at the top of the page.</p>}
        {tab === "sms" && <p className="py-2 text-sm text-muted">SMS alerts are coming soon.</p>}
        {tab === "email" && (!q.data ? <Skeleton className="h-36" /> : (
          <div className="divide-y divide-line">
            <Toggle label="Salary received in your account" checked={q.data.emailSalaryAlerts} disabled={save.isPending}
              onChange={(v) => set({ emailSalaryAlerts: v })} />
            <Toggle label="Splits, transfers and wallet moves" checked={q.data.emailSplitAlerts} disabled={save.isPending}
              onChange={(v) => set({ emailSplitAlerts: v })} />
            <Toggle label="KYC and account updates" checked={q.data.emailAccountAlerts} disabled={save.isPending}
              onChange={(v) => set({ emailAccountAlerts: v })} />
            <Toggle label="Security alerts (always on, for your safety)" checked disabled onChange={() => {}} />
          </div>
        ))}
      </div>
    </EditSection>
  );
}

function SecuritySection() {
  const { user } = useAuth();
  const [open, setOpen] = useState(false);
  const updated = user?.passwordChangedAt
    ? new Intl.DateTimeFormat("en-GB", { day: "2-digit", month: "2-digit", year: "numeric", timeZone: "Africa/Lagos" }).format(new Date(user.passwordChangedAt)).replace(/\//g, ".")
    : null;
  return (
    <EditSection title="Security">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <p className="text-sm font-medium">Password</p>
          <p className="text-xs text-muted">{updated ? `Last updated ${updated}` : "Last updated: not recorded yet"}</p>
        </div>
        <button type="button" onClick={() => setOpen(true)}
          className="h-9 rounded-xl border border-brand-400 px-4 text-sm font-medium text-brand-600 hover:bg-brand-50">Change password</button>
      </div>
      <ChangePasswordModal open={open} onClose={() => setOpen(false)} />
    </EditSection>
  );
}

function ChangePasswordModal({ open, onClose }: { open: boolean; onClose: () => void }) {
  const change = useChangePassword();
  const { logout } = useAuth();
  const navigate = useNavigate();
  const [current, setCurrent] = useState("");
  const [next, setNext] = useState("");
  const [confirm, setConfirm] = useState("");
  const [error, setError] = useState<string | null>(null);
  useEffect(() => { if (open) { setCurrent(""); setNext(""); setConfirm(""); setError(null); } }, [open]);

  async function submit() {
    setError(null);
    if (!current || !next) return setError("Fill in both passwords.");
    if (next.length < 8 || !/[A-Z]/.test(next) || !/[a-z]/.test(next) || !/\d/.test(next))
      return setError("Use at least 8 characters, with an uppercase letter, a lowercase letter and a number.");
    if (next !== confirm) return setError("The new passwords don't match.");
    try {
      await change.mutateAsync({ currentPassword: current, newPassword: next });
      // The API signs out every session after a password change.
      await logout().catch(() => undefined);
      navigate("/login", { replace: true });
    } catch (err) { setError(errorMessage(err)); }
  }

  return (
    <Modal open={open} onClose={onClose} title="Change password" description="You'll be signed out everywhere and asked to sign in again." size="sm"
      footer={<div className="grid grid-cols-2 gap-3">
        <Button variant="secondary" onClick={onClose}>Cancel</Button>
        <Button loading={change.isPending} onClick={submit}>Change password</Button>
      </div>}>
      <form className="space-y-4 pt-2" onSubmit={(e) => { e.preventDefault(); void submit(); }} noValidate>
        {error && <Alert>{error}</Alert>}
        <Input label="Current password" type="password" autoComplete="current-password" value={current} onChange={(e) => setCurrent(e.target.value)} />
        <Input label="New password" type="password" autoComplete="new-password" value={next} onChange={(e) => setNext(e.target.value)}
          hint="At least 8 characters, with an uppercase letter, a lowercase letter and a number." />
        <Input label="Confirm new password" type="password" autoComplete="new-password" value={confirm} onChange={(e) => setConfirm(e.target.value)} />
        <button type="submit" className="hidden" tabIndex={-1} aria-hidden />
      </form>
    </Modal>
  );
}

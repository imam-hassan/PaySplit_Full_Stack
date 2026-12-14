import { useEffect, useRef, useState, type ReactNode } from "react";
import { Link, useNavigate } from "react-router-dom";
import { ArrowRight, ArrowUpRight, Bell, CheckCircle2, ChevronRight, Download, Eye, EyeOff, Layers, Plus, RefreshCw, Wallet as WalletIcon, X } from "lucide-react";
import { errorMessage } from "../api/client";
import { downloadStatement, useAnalytics, useDashboard, useDevStatus, useRunSplit, useSimulatePayIn, useSyncPayments, useTransactions } from "../api/hooks";
import { MoneyInput } from "../components/ui/Field";
import type { Dashboard as DashboardData } from "../api/types";
import { CashFlowChart, PartitionDonut } from "../components/dashboard/Charts";
import { WalletFormModal, WalletIconBadge } from "../components/destinations/WalletForm";
import { TransactionsTable } from "../components/transactions/TransactionsTable";
import { Panel, Segmented, StatusBadge, useToast } from "../components/ui/Bits";
import { Button } from "../components/ui/Button";
import { Modal } from "../components/ui/Modal";
import { ErrorState, Skeleton } from "../components/ui/States";
import { AccountBox } from "./Kyc";
import { SetupWizard, wizardDismissed } from "../components/setup/SetupWizard";
import { useAuth } from "../auth/AuthContext";
import { cn, formatDate, greeting, lagosToday, longDate, naira, timeAgo } from "../lib/format";

export function DashboardPage() {
  const q = useDashboard();
  const { user } = useAuth();
  const [walletOpen, setWalletOpen] = useState(false);
  const [wizardOpen, setWizardOpen] = useState(false);
  const noRuleYet = q.data?.setup.steps.some((s) => s.key === "rule" && !s.done) ?? false;

  // First visit with no split rule yet: open "Configure your Salary Partitions", unless they skipped it before.
  useEffect(() => {
    if (user && noRuleYet && !wizardDismissed(user.id)) setWizardOpen(true);
  }, [user, noRuleYet]);

  if (q.isLoading) return <DashboardSkeleton />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const d = q.data!;

  return (
    <div className="space-y-6">
      <Hero d={d} onCreateWallet={() => setWalletOpen(true)} />
      <OnboardingBanner d={d} setupDone={!noRuleYet} onStartSetup={() => setWizardOpen(true)} />
      {user && <SetupWizard open={wizardOpen} userId={user.id} onClose={() => setWizardOpen(false)} />}
      <PendingInflows d={d} />
      <Cards d={d} />

      <div className="grid gap-6 xl:grid-cols-[1fr_340px]">
        <CashFlowPanel />
        <PartitionPanel d={d} />
      </div>

      <div className="grid gap-6 xl:grid-cols-[1fr_340px]">
        <RecentActivity />
        <WalletsPanel d={d} onCreate={() => setWalletOpen(true)} />
      </div>

      <WalletFormModal open={walletOpen} onClose={() => setWalletOpen(false)} />
    </div>
  );
}

// ---------- Hero ----------

function Hero({ d, onCreateWallet }: { d: DashboardData; onCreateWallet: () => void }) {
  const toast = useToast();
  const [exporting, setExporting] = useState(false);
  const notes = d.latestNotifications;
  const [i, setI] = useState(0);
  useEffect(() => {
    if (notes.length < 2) return;
    const t = setInterval(() => setI((x) => (x + 1) % notes.length), 6000);
    return () => clearInterval(t);
  }, [notes.length]);
  const note = notes[i % Math.max(1, notes.length)];

  async function exportMonth() {
    setExporting(true);
    const today = lagosToday();
    try { await downloadStatement(`${today.slice(0, 8)}01`, today, "pdf"); }
    catch (err) { toast.error(errorMessage(err)); }
    finally { setExporting(false); }
  }

  return (
    <section className="relative -mx-4 -mt-6 overflow-hidden bg-brand-900 px-6 pb-8 pt-10 text-white sm:-mx-6 sm:px-9 lg:-mx-9 lg:pb-9 lg:pt-14">
      <div className="absolute inset-0 bg-[radial-gradient(ellipse_at_70%_0%,rgba(51,161,245,0.35),transparent_60%)]" aria-hidden />
      <div className="relative grid items-end gap-6 lg:grid-cols-[1fr_auto_auto]">
        <div>
          <h1 className="text-3xl font-medium sm:text-4xl">{greeting()}, {d.user.firstName}!</h1>
          <p className="mt-2 text-white/80"><span className="font-semibold text-white">{longDate().split(",")[0]},</span>{longDate().slice(longDate().indexOf(",") + 1)}</p>
        </div>

        {note ? (
          <Link to={note.link ?? "/notifications"} className="block w-full max-w-xs self-start rounded-2xl border border-white/15 bg-black/40 p-5 backdrop-blur hover:bg-black/50 lg:-mt-4">
            <div className="flex items-center justify-between text-sm">
              <span className="flex items-center gap-2 text-white/80"><Bell className="size-4" aria-hidden /> Notification</span>
              <span className="flex items-center text-brand-300">View <ChevronRight className="size-4" aria-hidden /></span>
            </div>
            <p className="mt-4 line-clamp-3 text-[15px] leading-relaxed">{note.message}</p>
            <span className="sr-only">{timeAgo(note.createdAt)}</span>
            {notes.length > 1 && (
              <span className="mt-4 flex justify-center gap-1.5" aria-hidden>
                {notes.map((n, k) => <span key={n.id} className={cn("h-1 rounded-full", k === i % notes.length ? "w-6 bg-brand-400" : "w-3 bg-white/30")} />)}
              </span>
            )}
          </Link>
        ) : <div />}

        <div className="flex gap-3">
          <Button variant="dark" loading={exporting} onClick={exportMonth} icon={<Download className="size-4" />}>Export</Button>
          <Button onClick={onCreateWallet} icon={<Plus className="size-4" />}>Create Wallet</Button>
        </div>
      </div>
    </section>
  );
}

// ---------- Complete Onboarding (banner + panel) ----------

/** Shown until KYC is done and the first split rule exists. Opens the "Complete your account setup" panel. */
export function OnboardingBanner({ d, setupDone, onStartSetup }: { d: DashboardData; setupDone: boolean; onStartSetup: () => void }) {
  const [open, setOpen] = useState(false);
  const kycDone = d.user.kycStatus === "Verified";
  if (kycDone && setupDone) return null;
  return (
    <>
      <section aria-labelledby="onboarding-title"
        className="flex flex-wrap items-center gap-4 rounded-2xl border border-brand-100 bg-gradient-to-r from-brand-50 to-white p-4 sm:p-5">
        <span className="flex size-11 items-center justify-center rounded-xl bg-brand-100 text-brand-600" aria-hidden><Layers className="size-5" /></span>
        <div className="min-w-0 flex-1">
          <h2 id="onboarding-title" className="font-semibold"><span className="text-brand-600">Complete</span> Onboarding</h2>
          <p className="text-sm text-gray-600">
            {kycDone ? "Add your salary source and set your first rule to start splitting." : "Verify your account to unlock splitting and get a dedicated account number"}
          </p>
        </div>
        <Button onClick={() => setOpen(true)}>Complete Onboarding <ArrowRight className="size-4" aria-hidden /></Button>
      </section>
      <OnboardingPanel open={open} onClose={() => setOpen(false)} kycDone={kycDone} setupDone={setupDone}
        onStartSetup={() => { setOpen(false); onStartSetup(); }} />
    </>
  );
}

function OnboardingPanel({ open, onClose, kycDone, setupDone, onStartSetup }: {
  open: boolean; onClose: () => void; kycDone: boolean; setupDone: boolean; onStartSetup: () => void;
}) {
  const navigate = useNavigate();
  const panel = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!open) return;
    const onKey = (e: KeyboardEvent) => { if (e.key === "Escape") onClose(); };
    document.addEventListener("keydown", onKey);
    requestAnimationFrame(() => panel.current?.focus());
    return () => document.removeEventListener("keydown", onKey);
  }, [open, onClose]);
  if (!open) return null;

  const items = [
    { title: "Signup Account", sub: "Create your Paysplit account", done: true, start: () => {} },
    { title: "Complete KYC", sub: "Verify using a government-issued ID", done: kycDone, start: () => { onClose(); navigate("/verify"); } },
    { title: "Setup Checklist", sub: "Add salary source and set your first rule.", done: setupDone, start: onStartSetup },
  ];
  const pct = Math.ceil((items.filter((x) => x.done).length / items.length) * 100);

  return (
    <div className="fixed inset-0 z-50">
      <div className="absolute inset-0 bg-gray-900/50 backdrop-blur-[2px]" onClick={onClose} aria-hidden />
      <div ref={panel} tabIndex={-1} role="dialog" aria-modal="true" aria-labelledby="setup-panel-title"
        className="absolute right-4 top-20 w-[380px] max-w-[calc(100vw-2rem)] overflow-hidden rounded-2xl bg-white shadow-2xl outline-none">
        <div className="flex items-center justify-between border-b border-line px-5 py-3">
          <p className="text-sm font-medium text-gray-700">Complete Onboarding</p>
          <button type="button" onClick={onClose} aria-label="Close" className="rounded-lg p-1 text-muted hover:bg-gray-100 hover:text-ink"><X className="size-5" /></button>
        </div>
        <div className="flex items-start gap-4 px-5 pt-5">
          <div className="flex-1">
            <h2 id="setup-panel-title" className="text-xl font-semibold leading-tight">Complete your account setup</h2>
            <p className="mt-2 text-xs text-gray-600">Verify your account to upgrade to a Tier 2. Unlock splitting and get a dedicated account number</p>
          </div>
          <ProgressRing percent={pct} />
        </div>
        <ul className="space-y-3 p-5">
          {items.map((it) => (
            <li key={it.title} className="flex items-center gap-3 rounded-xl border border-line px-4 py-3">
              <div className="min-w-0 flex-1">
                <p className="text-sm font-semibold">{it.title}</p>
                <p className="text-xs text-gray-600">{it.sub}</p>
              </div>
              {it.done ? (
                <span className="flex items-center gap-1 rounded-full bg-gray-100 px-2.5 py-1 text-xs text-gray-600">
                  <CheckCircle2 className="size-3.5 text-success-600" aria-hidden /> Done
                </span>
              ) : (
                <Button size="sm" onClick={it.start}>Start</Button>
              )}
            </li>
          ))}
        </ul>
      </div>
    </div>
  );
}

function ProgressRing({ percent }: { percent: number }) {
  const r = 30, c = 2 * Math.PI * r;
  return (
    <div className="relative size-[76px] shrink-0" role="img" aria-label={`${percent}% complete`}>
      <svg viewBox="0 0 76 76" className="size-full -rotate-90">
        <circle cx="38" cy="38" r={r} fill="none" stroke="#e8f4fe" strokeWidth="12" />
        <circle cx="38" cy="38" r={r} fill="none" stroke="#33a1f5" strokeWidth="12" strokeDasharray={`${(percent / 100) * c} ${c}`} />
      </svg>
      <span className="absolute inset-0 flex items-center justify-center text-sm font-semibold">{percent}%</span>
    </div>
  );
}

// ---------- Pay-ins waiting to be split ----------

function PendingInflows({ d }: { d: DashboardData }) {
  const run = useRunSplit();
  const toast = useToast();
  const pending = d.nextSplit.pendingInflows;
  if (!pending.length) return null;
  const total = pending.reduce((s, p) => s + p.amount, 0);
  return (
    <div className="flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-brand-200 bg-brand-50 px-5 py-4">
      <p className="text-sm text-brand-800">
        <span className="font-semibold">{naira(total)}</span> from {pending.length} payment{pending.length > 1 ? "s" : ""} is waiting to be split
        {pending[0].scheduledFor ? ` on ${formatDate(pending[0].scheduledFor)}` : ""}.
      </p>
      <Button size="sm" loading={run.isPending} onClick={() => run.mutate({ mode: "PendingInflows" }, {
        onSuccess: (r) => toast.success(r.started ? `Split started for ${r.started} payment${r.started > 1 ? "s" : ""}.` : r.message ?? "Nothing to split."),
        onError: (e) => toast.error(errorMessage(e)),
      })}>Split now</Button>
    </div>
  );
}

// ---------- Summary cards ----------

function Cards({ d }: { d: DashboardData }) {
  const [hidden, setHidden] = useState(false);
  const [accountOpen, setAccountOpen] = useState(false);
  const sync = useSyncPayments();
  const toast = useToast();
  const navigate = useNavigate();
  const acc = d.collectionAccount;

  return (
    <div className="grid gap-4 lg:grid-cols-[1.1fr_repeat(3,1fr)]">
      <div className="flex flex-col justify-center p-2">
        <p className="text-sm text-gray-700">Salary Account Balance</p>
        <div className="mt-2 flex items-center gap-3">
          <p className="text-4xl font-semibold tabular-nums" aria-live="polite">{hidden ? "₦ • • • • •" : naira(d.availableBalance)}</p>
          <button type="button" onClick={() => setHidden((h) => !h)} aria-label={hidden ? "Show balance" : "Hide balance"}
            className="rounded-lg p-1.5 text-gray-700 hover:bg-gray-100">{hidden ? <EyeOff className="size-6" /> : <Eye className="size-6" />}</button>
        </div>
        <div className="mt-2 flex flex-wrap items-center gap-x-3 gap-y-1 text-sm">
          {acc ? (
            <>
              <span className="text-gray-600">*****{acc.accountNumber.slice(-4)} {d.user.legalName ?? `${d.user.firstName} ${d.user.lastName}`}</span>
              <button type="button" onClick={() => setAccountOpen(true)} className="font-medium text-brand-600 hover:underline">View Account Details</button>
            </>
          ) : (
            <Link to="/verify" className="font-medium text-brand-600 hover:underline">Get your salary account</Link>
          )}
        </div>
        {d.pendingOutgoing > 0 && <p className="mt-1 text-xs text-muted">{naira(d.pendingOutgoing)} on its way to beneficiaries</p>}
      </div>

      <StatCard title="Split Allocation" to="/split-rules"
        value={naira(d.splitAllocation.plannedMonthly)}
        left={`${d.splitAllocation.activeRules} split${d.splitAllocation.activeRules === 1 ? "" : "s"} running`}
        right={d.splitAllocation.salaryBaseline > 0
          ? <span className="flex items-center gap-1 font-medium text-success-600"><ArrowUpRight className="size-3.5" aria-hidden />{d.splitAllocation.percentOfSalary}% of Salary</span>
          : <span className="text-muted">Set a salary baseline</span>} />

      <StatCard title="Total in Wallets" to="/destinations"
        value={naira(d.wallets.total)}
        left={`${d.wallets.activeWallets} active wallet${d.wallets.activeWallets === 1 ? "" : "s"}`}
        right={<span className="text-gray-700">{d.wallets.targetWallets} with targets</span>} />

      <StatCard title="Expected Next Split Run" to="/split-rules"
        value={d.nextSplit.triggerMode === "OnPayDay" || !d.nextSplit.autoRun ? formatDate(d.nextSplit.nextPayDate) : "On next salary"}
        left="Fund Status:"
        right={<StatusBadge status={d.nextSplit.fundStatus} />} />

      <Modal open={accountOpen} onClose={() => setAccountOpen(false)} title="Salary account details"
        description="Money sent here is split automatically by your rules."
        footer={<Button variant="secondary" block icon={<RefreshCw className="size-4" />} loading={sync.isPending}
          onClick={() => sync.mutate(undefined, {
            onSuccess: (r) => { toast.success(r.newPayIns ? `${r.newPayIns} new payment${r.newPayIns > 1 ? "s" : ""} found.` : "No new payments."); setAccountOpen(false); navigate("/dashboard"); },
            onError: (e) => toast.error(errorMessage(e)),
          })}>Check for new payments</Button>}>
        <AccountBox account={acc} />
        <SimulatePayIn onDone={() => { setAccountOpen(false); navigate("/dashboard"); }} />
      </Modal>
    </div>
  );
}

function StatCard({ title, value, left, right, to }: { title: string; value: string; left: ReactNode; right: ReactNode; to: string }) {
  return (
    <Link to={to} className="group rounded-[20px] bg-gradient-to-b from-brand-50 to-white p-1.5 ring-1 ring-brand-100 hover:ring-brand-300">
      <div className="flex items-center justify-between px-3 pt-2.5 pb-3 text-sm text-gray-700">
        {title}<ChevronRight className="size-4 text-gray-500 group-hover:text-ink" aria-hidden />
      </div>
      <div className="rounded-2xl bg-white px-4 py-4 shadow-[0_1px_2px_rgba(16,24,40,0.04)]">
        <p className="text-2xl font-semibold tabular-nums">{value}</p>
        <div className="mt-2 flex items-center justify-between gap-2 text-xs text-gray-600">{left}{right}</div>
      </div>
    </Link>
  );
}

// ---------- Charts ----------

function CashFlowPanel() {
  const [range, setRange] = useState<"6m" | "12m" | "30d">("6m");
  const today = lagosToday();
  const from = range === "30d" ? lagosToday(-29) : monthsBack(today, range === "6m" ? 5 : 11);
  const q = useAnalytics(from, today, range === "30d" ? "day" : "month");
  const total = q.data ? q.data.totalToWallets + q.data.totalToBeneficiaries : 0;

  return (
    <section className="rounded-[20px] border border-line bg-white p-5" aria-labelledby="cashflow-title">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2 id="cashflow-title" className="text-sm text-gray-700">Salary Allocation &amp; Split Cash Flow</h2>
          <p className="mt-1 text-2xl font-semibold tabular-nums">{naira(total)}
            {q.data?.outflowChangePercent != null && (
              <span className={cn("ml-2 text-xs font-medium", q.data.outflowChangePercent >= 0 ? "text-success-600" : "text-danger-600")}>
                {q.data.outflowChangePercent >= 0 ? "+" : ""}{q.data.outflowChangePercent}% <span className="text-muted">vs previous period</span>
              </span>
            )}
          </p>
        </div>
        <div className="flex flex-wrap items-center gap-4">
          <div className="flex items-center gap-3 text-xs text-gray-700" aria-hidden>
            <span className="flex items-center gap-1.5"><span className="size-2 rounded-full bg-brand-500" />Wallets</span>
            <span className="flex items-center gap-1.5"><span className="size-2 rounded-full bg-ink" />Beneficiaries</span>
          </div>
          <Segmented label="Chart range" value={range} onChange={setRange}
            options={[{ value: "30d", label: "30 days" }, { value: "6m", label: "6 months" }, { value: "12m", label: "12 months" }]} />
        </div>
      </div>
      <div className="mt-4">
        {q.isLoading ? <Skeleton className="h-[280px]" /> : q.isError ? <ErrorState error={q.error} onRetry={() => q.refetch()} />
          : <CashFlowChart series={q.data!.series} />}
      </div>
    </section>
  );
}

function monthsBack(today: string, n: number) {
  const [y, m] = today.split("-").map(Number);
  const d = new Date(Date.UTC(y, m - 1 - n, 1));
  return d.toISOString().slice(0, 10);
}

function PartitionPanel({ d }: { d: DashboardData }) {
  const p = d.salaryPartition;
  return (
    <section className="rounded-[20px] border border-line bg-gray-50/80 p-2" aria-labelledby="partition-title">
      <div className="flex items-center justify-between px-3 py-2.5">
        <h2 id="partition-title" className="text-[17px] font-medium">Salary Partition</h2>
        <Link to="/split-rules" className="flex items-center text-sm text-brand-600 hover:underline">See rules <ChevronRight className="size-4" aria-hidden /></Link>
      </div>
      <div className="rounded-2xl border border-line bg-white p-5">
        <PartitionDonut {...p} />
        <div className="mt-5 grid grid-cols-2 gap-3">
          <div className="border-l-2 border-brand-500 pl-3"><p className="font-semibold tabular-nums">{naira(p.toWallets)}</p><p className="text-xs text-muted">Wallets</p></div>
          <div className="border-l-2 border-ink pl-3"><p className="font-semibold tabular-nums">{naira(p.toBeneficiaries)}</p><p className="text-xs text-muted">Beneficiaries</p></div>
        </div>
      </div>
    </section>
  );
}

// ---------- Recent activity & wallets ----------

function RecentActivity() {
  const [tab, setTab] = useState<"all" | "wallets" | "beneficiaries">("all");
  const q = useTransactions(1, tab === "all" ? {} : { category: tab }, 5);
  return (
    <Panel title="Recent Activity & Splits"
      actions={<Segmented label="Filter activity" value={tab} onChange={setTab}
        options={[{ value: "all", label: "All Transactions" }, { value: "wallets", label: "Wallets" }, { value: "beneficiaries", label: "Beneficiaries" }]} />}
      footer={
        <div className="flex items-center justify-between">
          <span>{q.data ? `Showing ${q.data.items.length} of ${q.data.totalCount} activity entries` : ""}</span>
          <Link to="/transactions" className="flex items-center font-medium text-brand-600 hover:underline">View Full Ledger <ChevronRight className="size-4" aria-hidden /></Link>
        </div>
      }>
      <TransactionsTable items={q.data?.items} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} />
    </Panel>
  );
}

function WalletsPanel({ d, onCreate }: { d: DashboardData; onCreate: () => void }) {
  return (
    <section className="rounded-[20px] border border-line bg-gray-50/80 p-2" aria-labelledby="wallets-title">
      <div className="flex items-center justify-between px-3 py-2.5">
        <h2 id="wallets-title" className="text-[17px] font-medium">Wallets</h2>
        <Link to="/destinations" aria-label="All wallets" className="rounded-lg p-1 hover:bg-gray-100"><ChevronRight className="size-5" /></Link>
      </div>
      {d.wallets.items.length === 0 ? (
        <div className="rounded-2xl border border-line bg-white px-5 py-8 text-center">
          <WalletIcon className="mx-auto size-8 text-brand-500" aria-hidden />
          <p className="mt-2 font-medium">No wallets yet</p>
          <p className="text-sm text-muted">Create one for savings, rent or emergencies.</p>
          <Button size="sm" className="mt-4" onClick={onCreate} icon={<Plus className="size-4" />}>Create wallet</Button>
        </div>
      ) : (
        <ul className="space-y-2">
          {d.wallets.items.slice(0, 4).map((w) => (
            <li key={w.id}>
              <Link to="/destinations" className="flex items-center gap-3 rounded-2xl border border-line bg-white px-4 py-3 hover:bg-gray-50">
                <WalletIconBadge category={w.category} color={w.accentColor} />
                <div className="min-w-0 flex-1">
                  <p className="truncate font-medium">{w.name}</p>
                  <p className="text-xs text-muted">{w.category}</p>
                </div>
                <p className="font-semibold tabular-nums">{naira(w.balance)}</p>
              </Link>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

function DashboardSkeleton() {
  return (
    <div className="space-y-6" role="status" aria-label="Loading dashboard">
      <Skeleton className="h-52 rounded-3xl" />
      <div className="grid gap-4 lg:grid-cols-4">{[0, 1, 2, 3].map((i) => <Skeleton key={i} className="h-32 rounded-[20px]" />)}</div>
      <div className="grid gap-6 xl:grid-cols-[1fr_340px]"><Skeleton className="h-80 rounded-[20px]" /><Skeleton className="h-80 rounded-[20px]" /></div>
    </div>
  );
}

/** Shown only when the server has demo pay-ins on (Dev:AllowSimulatedPayIns, Monnify sandbox only). */
function SimulatePayIn({ onDone }: { onDone: () => void }) {
  const dev = useDevStatus();
  const simulate = useSimulatePayIn();
  const toast = useToast();
  const [amount, setAmount] = useState<number | null>(25_000_000);
  if (!dev.data?.simulatePayIns) return null;
  return (
    <div className="mt-6 rounded-2xl border border-dashed border-warning-600/40 bg-warning-50 p-4">
      <p className="text-sm font-medium text-ink">Test mode: simulate a salary payment</p>
      <p className="mt-1 text-xs text-gray-600">Demo only, no real money. It runs the real ledger and split, without a bank transfer.</p>
      <div className="mt-3 flex items-end gap-2">
        <MoneyInput label="Amount" value={amount} onChange={setAmount} wrapperClassName="flex-1" />
        <Button loading={simulate.isPending} disabled={!amount || amount < 10_000}
          onClick={() => simulate.mutate({ amountKobo: amount! }, {
            onSuccess: (r) => { toast.success(`${naira(r.amount)} received. Your split is running.`); onDone(); },
            onError: (e) => toast.error(errorMessage(e)),
          })}>Send test salary</Button>
      </div>
    </div>
  );
}

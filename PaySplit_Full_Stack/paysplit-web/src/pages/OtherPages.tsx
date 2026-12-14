import { useState } from "react";
import { Link, useNavigate, useParams } from "react-router-dom";
import { ArrowDownRight, ArrowUpRight } from "lucide-react";
import { useAnalytics, useMarkRead, useNotifications, useSplit } from "../api/hooks";
import { CashFlowChart } from "../components/dashboard/Charts";
import { Card, PageHeader, Pagination, Segmented, StatusBadge } from "../components/ui/Bits";
import { Button } from "../components/ui/Button";
import { Alert, EmptyState, ErrorState, Skeleton, SkeletonRows } from "../components/ui/States";
import { accent, cn, formatDate, lagosToday, naira, percent, timeAgo } from "../lib/format";

// ---------- Split detail ----------

export function SplitDetailPage() {
  const { id = "" } = useParams();
  const q = useSplit(id);
  if (q.isLoading) return <Skeleton className="h-96" />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const { summary: s, allocations, note } = q.data!;

  return (
    <div className="mx-auto max-w-4xl">
      <PageHeader title="Split details" crumbs={[{ label: "Dashboard", to: "/dashboard" }, { label: "Transactions", to: "/transactions" }, { label: "Split" }]} />
      <Card className="p-6">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <div>
            <p className="text-sm text-muted">{s.source === "PayIn" ? `Salary${s.senderName ? ` from ${s.senderName}` : ""}` : "Split from balance"} · {formatDate(s.createdAt, "datetime")}</p>
            <p className="mt-1 text-3xl font-semibold tabular-nums">{naira(s.baseAmount)}</p>
          </div>
          <StatusBadge status={s.status} />
        </div>
        <dl className="mt-6 grid grid-cols-2 gap-4 sm:grid-cols-3">
          <Stat label="Split out" value={naira(s.allocatedAmount)} />
          <Stat label="Left in account" value={naira(s.leftoverAmount)} />
          <Stat label="Triggered by" value={s.trigger === "PayIn" ? "Money arriving" : s.trigger === "Schedule" ? "Pay day" : "You"} />
        </dl>
        {note && <div className="mt-4"><Alert tone="info">{note}</Alert></div>}
        {s.status === "Processing" && <p className="mt-4 text-sm text-muted" aria-live="polite">Transfers are on their way. This page updates by itself.</p>}
      </Card>

      <Card className="mt-6 overflow-hidden">
        <h2 className="border-b border-line px-6 py-4 font-semibold">Where the money went</h2>
        <ul className="divide-y divide-line">
          {allocations.map((a) => (
            <li key={a.id} className={cn("flex flex-wrap items-center justify-between gap-3 px-6 py-4", a.status === "Skipped" && "text-muted")}>
              <div className="min-w-0">
                <p className="font-medium text-ink">{a.ruleName}</p>
                <p className="text-sm">{a.destinationLabel} · {a.amountType === "Fixed" ? "Fixed" : percent(a.percentageBasisPoints)}</p>
                {a.note && <p className="mt-0.5 text-xs text-muted">{a.note}</p>}
                {a.transfer?.lastError && a.status !== "Succeeded" && <p className="mt-0.5 text-xs text-warning-600">{a.transfer.lastError}</p>}
              </div>
              <div className="flex items-center gap-3">
                <span className="font-semibold tabular-nums">{naira(a.amount)}</span>
                <StatusBadge status={a.transfer ? a.transfer.statusLabel : a.status} />
              </div>
            </li>
          ))}
          {allocations.length === 0 && <li className="px-6 py-8 text-center text-sm text-muted">No rules applied to this money.</li>}
        </ul>
      </Card>
    </div>
  );
}

function Stat({ label, value }: { label: string; value: string }) {
  return <div><dt className="text-xs text-muted">{label}</dt><dd className="mt-0.5 font-semibold tabular-nums">{value}</dd></div>;
}

// ---------- Analytics ----------

export function AnalyticsPage() {
  const [range, setRange] = useState<"30d" | "3m" | "6m" | "12m">("6m");
  const today = lagosToday();
  const from = range === "30d" ? lagosToday(-29) : monthStart(today, range === "3m" ? 2 : range === "6m" ? 5 : 11);
  const q = useAnalytics(from, today, range === "30d" ? "day" : "month");
  const a = q.data;

  return (
    <div>
      <PageHeader title="Analytics" crumbs={[{ label: "Dashboard", to: "/dashboard" }, { label: "Analytics" }]}
        actions={<Segmented label="Period" value={range} onChange={setRange}
          options={[{ value: "30d", label: "30 days" }, { value: "3m", label: "3 months" }, { value: "6m", label: "6 months" }, { value: "12m", label: "12 months" }]} />} />
      {q.isLoading ? <Skeleton className="h-96" /> : q.isError ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : a && (
        <div className="space-y-6">
          <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
            <Kpi label="Money in" value={a.totalInflow} change={a.inflowChangePercent} />
            <Kpi label="To wallets" value={a.totalToWallets} />
            <Kpi label="To beneficiaries" value={a.totalToBeneficiaries} change={a.outflowChangePercent} />
            <Kpi label="Refunded (failed transfers)" value={a.totalRefunds} />
          </div>
          <Card className="p-5">
            <div className="mb-3 flex items-center justify-between">
              <h2 className="font-semibold">Cash flow</h2>
              <div className="flex gap-3 text-xs text-gray-700" aria-hidden>
                <span className="flex items-center gap-1.5"><span className="size-2 rounded-full bg-brand-500" />Wallets</span>
                <span className="flex items-center gap-1.5"><span className="size-2 rounded-full bg-ink" />Beneficiaries</span>
              </div>
            </div>
            <CashFlowChart series={a.series} height={320} />
          </Card>
          <div className="grid gap-6 lg:grid-cols-2">
            <Breakdowns title="Where your money went" items={a.byDestination} />
            <Breakdowns title="By category" items={a.byCategory} />
          </div>
        </div>
      )}
    </div>
  );
}

function monthStart(today: string, back: number) {
  const [y, m] = today.split("-").map(Number);
  return new Date(Date.UTC(y, m - 1 - back, 1)).toISOString().slice(0, 10);
}

function Kpi({ label, value, change }: { label: string; value: number; change?: number | null }) {
  return (
    <Card className="p-5">
      <p className="text-sm text-muted">{label}</p>
      <p className="mt-1 text-2xl font-semibold tabular-nums">{naira(value)}</p>
      {change != null && (
        <p className={cn("mt-1 flex items-center gap-1 text-xs font-medium", change >= 0 ? "text-success-600" : "text-danger-600")}>
          {change >= 0 ? <ArrowUpRight className="size-3.5" aria-hidden /> : <ArrowDownRight className="size-3.5" aria-hidden />}
          {Math.abs(change)}% vs previous period
        </p>
      )}
    </Card>
  );
}

function Breakdowns({ title, items }: { title: string; items: { label: string; amount: number; percent: number; accentColor: string | null; kind: string }[] }) {
  return (
    <Card className="p-5">
      <h2 className="mb-4 font-semibold">{title}</h2>
      {items.length === 0 ? <p className="text-sm text-muted">Nothing to show for this period yet.</p> : (
        <ul className="space-y-4">
          {items.map((b) => (
            <li key={`${b.kind}-${b.label}`}>
              <div className="flex justify-between text-sm"><span>{b.label}</span><span className="font-medium tabular-nums">{naira(b.amount)} <span className="text-muted">· {b.percent}%</span></span></div>
              <div className="mt-1.5 h-2 overflow-hidden rounded-full bg-gray-100">
                <div className="h-full rounded-full" style={{ width: `${b.percent}%`, backgroundColor: b.accentColor ? accent(b.accentColor).bg : b.kind === "Beneficiary" || b.label === "Beneficiaries" ? "#101828" : "#33a1f5" }} />
              </div>
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}

// ---------- Notifications ----------

export function NotificationsPage() {
  const [page, setPage] = useState(1);
  const [unreadOnly, setUnreadOnly] = useState(false);
  const q = useNotifications(page, unreadOnly);
  const markRead = useMarkRead();
  const navigate = useNavigate();

  return (
    <div className="mx-auto max-w-3xl">
      <PageHeader title="Notifications" crumbs={[{ label: "Dashboard", to: "/dashboard" }, { label: "Notifications" }]}
        actions={<Button variant="secondary" onClick={() => markRead.mutate("all")} loading={markRead.isPending}>Mark all read</Button>} />
      <div className="mb-4">
        <Segmented label="Show" value={unreadOnly ? "unread" : "all"} onChange={(v) => { setUnreadOnly(v === "unread"); setPage(1); }}
          options={[{ value: "all", label: "All" }, { value: "unread", label: "Unread" }]} />
      </div>
      <Card className="overflow-hidden">
        {q.isLoading ? <SkeletonRows /> : q.isError ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data?.items.length ? (
          <EmptyState title="You're all caught up" message="We'll tell you when money lands, a split finishes or a transfer needs attention." />
        ) : (
          <ul className="divide-y divide-line">
            {q.data.items.map((n) => (
              <li key={n.id}>
                <button type="button" className={cn("w-full px-5 py-4 text-left hover:bg-gray-50", !n.isRead && "bg-brand-50/50")}
                  onClick={() => { if (!n.isRead) markRead.mutate(n.id); if (n.link) navigate(n.link); }}>
                  <div className="flex items-start justify-between gap-3">
                    <p className="font-medium">{!n.isRead && <span className="mr-2 inline-block size-2 rounded-full bg-brand-500" aria-label="Unread" />}{n.title}</p>
                    <span className="shrink-0 text-xs text-muted">{timeAgo(n.createdAt)}</span>
                  </div>
                  <p className="mt-1 text-sm text-gray-600">{n.message}</p>
                </button>
              </li>
            ))}
          </ul>
        )}
      </Card>
      {q.data && <div className="mt-4 flex justify-center"><Pagination page={page} totalPages={q.data.totalPages} onChange={setPage} /></div>}
    </div>
  );
}

// ---------- 404 ----------

export function NotFoundPage() {
  return (
    <EmptyState className="min-h-[60vh]" title="Page not found" message="The page you're looking for doesn't exist."
      action={<Link to="/dashboard"><Button>Go to dashboard</Button></Link>} />
  );
}

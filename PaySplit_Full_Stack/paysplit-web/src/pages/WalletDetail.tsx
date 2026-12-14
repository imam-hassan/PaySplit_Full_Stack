import { useState, type ReactNode } from "react";
import { Link, useNavigate, useParams } from "react-router-dom";
import { ArrowLeft, ChevronRight, CircleArrowLeft, Pencil, Plus, RotateCcw, Search, Trash2 } from "lucide-react";
import { errorMessage } from "../api/client";
import { useArchiveWallet, useRules, useTransactions, useWallet, useWalletSummary } from "../api/hooks";
import type { SplitRule, TransactionFilter } from "../api/types";
import { WalletFormModal, WithdrawModal } from "../components/destinations/WalletForm";
import { RuleFormModal } from "../components/rules/RuleFormModal";
import { TransactionsTable } from "../components/transactions/TransactionsTable";
import { PageHeader, Pagination, Panel, Segmented, useToast } from "../components/ui/Bits";
import { Button } from "../components/ui/Button";
import { ConfirmDialog } from "../components/ui/Modal";
import { ErrorState, Skeleton } from "../components/ui/States";
import { naira, percent } from "../lib/format";
import { GoalBar } from "./Destinations";

type Show = "all" | "allocated" | "moved";

/** One wallet: balances, goal, the rule that fills it, and its history. Opened from "View wallet". */
export function WalletDetailPage() {
  const { id = "" } = useParams();
  const navigate = useNavigate();
  const toast = useToast();
  const wallet = useWallet(id);
  const summary = useWalletSummary(id);
  const rules = useRules();
  const archive = useArchiveWallet();
  const [show, setShow] = useState<Show>("all");
  const [editOpen, setEditOpen] = useState(false);
  const [moveOpen, setMoveOpen] = useState(false);
  const [removeOpen, setRemoveOpen] = useState(false);
  const [ruleForm, setRuleForm] = useState<{ open: boolean; rule?: SplitRule | null }>({ open: false });

  if (wallet.isLoading) return <div className="space-y-4"><Skeleton className="h-10 w-60" /><Skeleton className="h-40" /><Skeleton className="h-80" /></div>;
  if (wallet.isError) return <ErrorState error={wallet.error} onRetry={() => wallet.refetch()} />;
  const w = wallet.data!;
  const linked = (rules.data ?? []).filter((r) => r.savingsWalletId === w.id);

  return (
    <div>
      <PageHeader title="Destinations" crumbs={[{ label: "Dashboard", to: "/dashboard" }, { label: "Destinations", to: "/destinations" }, { label: w.name }]} />

      <div className="rounded-[24px] border border-line bg-white p-4 sm:p-5">
        <div className="mb-5 flex flex-wrap items-center justify-between gap-3">
          <div className="flex items-center gap-3">
            <Link to="/destinations" aria-label="Back to destinations" className="rounded-lg p-1 text-ink hover:bg-gray-100"><ArrowLeft className="size-5" /></Link>
            <h2 className="text-xl font-semibold">{w.name}</h2>
          </div>
          <div className="flex items-center gap-2">
            <Button variant="ghost" icon={<Pencil className="size-4" />} onClick={() => setEditOpen(true)}>Edit Wallet</Button>
            <Button icon={<CircleArrowLeft className="size-4" />} disabled={w.balance === 0} onClick={() => setMoveOpen(true)}
              title={w.balance === 0 ? "Nothing to move yet" : "Move money back to your salary account"}>Move</Button>
          </div>
        </div>

        <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
          <Stat title="Available Balance" value={naira(w.balance)} note="Available in wallet" onClick={() => setShow("all")} />
          <Stat title="Total Allocated" value={summary.data ? naira(summary.data.totalAllocated) : "…"} note="Cumulative salary split" onClick={() => setShow("allocated")} />
          <Stat title="Total Moved back" value={summary.data ? naira(summary.data.totalMovedBack) : "…"} note="Transferred to main salary" onClick={() => setShow("moved")} />
          <div className="rounded-2xl bg-gradient-to-b from-brand-50 to-white p-4 ring-1 ring-black/5">
            <p className="text-sm font-medium text-gray-700">Goal Progress Target</p>
            {w.targetAmount ? (
              <div className="mt-6">
                <div className="mb-2 flex justify-between text-xs text-gray-600">
                  <span>Target: {naira(w.targetAmount)}</span>
                  <span className="font-semibold text-ink">{Math.round(w.progressPercent ?? 0)}%</span>
                </div>
                <GoalBar percent={w.progressPercent ?? 0} label={`${w.name} goal progress`} />
              </div>
            ) : (
              <p className="mt-6 text-sm text-muted">No target set. <button type="button" onClick={() => setEditOpen(true)} className="font-medium text-brand-600 hover:underline">Add one</button></p>
            )}
          </div>
        </div>

        <h3 className="mb-3 mt-7 font-medium">Linked Rule</h3>
        <div className="space-y-3">
          {rules.isLoading ? <Skeleton className="h-20" /> : linked.length === 0 ? (
            <div className="flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-line p-4">
              <p className="text-sm text-muted">No rule fills this wallet yet. Add one and part of every salary lands here.</p>
              <Button variant="secondary" icon={<Plus className="size-4" />} onClick={() => setRuleForm({ open: true })}>Create Rule</Button>
            </div>
          ) : linked.map((r) => (
            <div key={r.id} className="flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-line p-4">
              <div>
                <p className="text-sm text-gray-600">Allocation Method/Value{linked.length > 1 && <> · {r.name}</>}</p>
                <p className="mt-1 text-lg font-semibold">
                  {r.amountType === "Percentage" ? percent(r.percentageBasisPoints) : naira(r.fixedAmount)}
                  {!r.isActive && <span className="ml-2 text-xs font-normal text-warning-600">Paused</span>}
                </p>
              </div>
              <div className="flex flex-wrap items-center gap-4">
                <span className="text-sm text-gray-600">Last Modified: {lastModified(r.updatedAt)}</span>
                <button type="button" onClick={() => setRuleForm({ open: true, rule: r })}
                  className="inline-flex h-10 items-center gap-2 rounded-xl border border-brand-400 px-4 text-sm font-medium text-brand-600 hover:bg-brand-50">
                  <RotateCcw className="size-4" aria-hidden /> Reconfigure Rule
                </button>
              </div>
            </div>
          ))}
        </div>

        <div className="mt-6"><WalletHistory walletId={w.id} show={show} onShow={setShow} /></div>

        <div className="mt-6 text-right">
          <button type="button" onClick={() => setRemoveOpen(true)} className="inline-flex items-center gap-1.5 text-sm text-danger-600 hover:underline">
            <Trash2 className="size-4" aria-hidden /> Remove this wallet
          </button>
        </div>
      </div>

      <WalletFormModal open={editOpen} wallet={w} onClose={() => setEditOpen(false)} />
      <WithdrawModal wallet={moveOpen ? w : null} onClose={() => setMoveOpen(false)} />
      <RuleFormModal open={ruleForm.open} rule={ruleForm.rule} ruleCount={rules.data?.length ?? 0} presetWalletId={w.id}
        onClose={() => setRuleForm({ open: false })} />
      <ConfirmDialog open={removeOpen} onClose={() => setRemoveOpen(false)} danger confirmLabel="Remove wallet" loading={archive.isPending}
        title="Remove this wallet?"
        message={w.balance > 0
          ? `${w.name} still has ${naira(w.balance)}. Move it back to your salary account first, then you can remove the wallet.`
          : "Rules that pay into this wallet will be paused. Its history stays in your records."}
        onConfirm={() => archive.mutate(w.id, {
          onSuccess: () => { toast.success("Wallet removed."); navigate("/destinations"); },
          onError: (e) => toast.error(errorMessage(e)),
        })} />
    </div>
  );
}

/** "Nov, 21 2025", as written on the Figma. */
function lastModified(iso: string) {
  const d = new Date(iso);
  const f = (o: Intl.DateTimeFormatOptions) => new Intl.DateTimeFormat("en-US", { ...o, timeZone: "Africa/Lagos" }).format(d);
  return `${f({ month: "short" })}, ${f({ day: "numeric" })} ${f({ year: "numeric" })}`;
}

function Stat({ title, value, note, onClick }: { title: string; value: ReactNode; note: string; onClick: () => void }) {
  return (
    <button type="button" onClick={onClick}
      className="rounded-2xl bg-gradient-to-b from-brand-50 to-white p-4 text-left ring-1 ring-black/5 hover:ring-brand-200">
      <span className="flex items-center justify-between text-sm font-medium text-gray-700">{title} <ChevronRight className="size-4" aria-hidden /></span>
      <span className="mt-5 block text-3xl font-semibold tabular-nums">{value}</span>
      <span className="mt-1 block text-xs text-gray-600">{note}</span>
    </button>
  );
}

function WalletHistory({ walletId, show, onShow }: { walletId: string; show: Show; onShow: (s: Show) => void }) {
  const [page, setPage] = useState(1);
  const [search, setSearch] = useState("");
  const filter: TransactionFilter = {
    savingsWalletId: walletId,
    // From the salary account's side: a split into the wallet is "out", a move back is "in".
    ...(show === "allocated" ? { direction: "out" } : show === "moved" ? { direction: "in" } : {}),
    ...(search.trim() ? { search: search.trim() } : {}),
  };
  const q = useTransactions(page, filter);

  return (
    <Panel title="Wallet Transaction History"
      actions={<>
        <div className="relative">
          <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-muted" aria-hidden />
          <input type="search" aria-label="Search this wallet's history" placeholder="Search" value={search}
            onChange={(e) => { setSearch(e.target.value); setPage(1); }}
            className="h-9 w-40 rounded-xl border border-line bg-white pl-9 pr-3 text-sm focus:border-brand-400 focus:outline-none" />
        </div>
        <Segmented label="Show" value={show} onChange={(v) => { onShow(v); setPage(1); }}
          options={[{ value: "all", label: "All" }, { value: "allocated", label: "Allocated" }, { value: "moved", label: "Moved" }]} />
      </>}
      footer={q.data && (
        <div className="flex flex-wrap items-center justify-between gap-2">
          <span>Showing {q.data.items.length} of {q.data.totalCount.toLocaleString()} activity entries</span>
          <Pagination page={page} totalPages={q.data.totalPages} onChange={setPage} />
        </div>
      )}>
      <TransactionsTable items={q.data?.items} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} showReference
        emptyMessage="Splits into this wallet, and money you move back, will show here." />
    </Panel>
  );
}

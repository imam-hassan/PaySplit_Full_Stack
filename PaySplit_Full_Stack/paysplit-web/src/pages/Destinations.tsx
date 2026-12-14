import { useState } from "react";
import { Link } from "react-router-dom";
import { ArrowRight, Pencil, Plus, Search, Trash2, UserRound, Wallet as WalletIcon } from "lucide-react";
import { errorMessage } from "../api/client";
import { useBeneficiaries, useDeleteBeneficiary, useRenameBeneficiary, useTransactions, useWallets } from "../api/hooks";
import type { Beneficiary, TransactionFilter, Wallet } from "../api/types";
import { BeneficiaryFormModal } from "../components/destinations/BeneficiaryForm";
import { WalletFormModal, WalletIconBadge } from "../components/destinations/WalletForm";
import { TransactionsTable } from "../components/transactions/TransactionsTable";
import { PageHeader, Pagination, Panel, Segmented, useToast } from "../components/ui/Bits";
import { Button } from "../components/ui/Button";
import { Input } from "../components/ui/Field";
import { ConfirmDialog, Modal } from "../components/ui/Modal";
import { EmptyState, ErrorState, Skeleton } from "../components/ui/States";
import { accent, cn, formatDate, naira } from "../lib/format";

export function DestinationsPage() {
  const [tab, setTab] = useState<"wallets" | "beneficiaries">("wallets");
  const [walletForm, setWalletForm] = useState<{ open: boolean; wallet?: Wallet | null }>({ open: false });
  const [benForm, setBenForm] = useState(false);

  return (
    <div>
      <PageHeader title="Destinations" crumbs={[{ label: "Dashboard", to: "/dashboard" }, { label: "Destinations" }]} />
      <div className="rounded-[24px] border border-line bg-white p-4 sm:p-5">
        <div className="mb-5 flex flex-wrap items-center justify-between gap-3">
          <Segmented label="Destination type" value={tab} onChange={setTab}
            options={[{ value: "wallets", label: "Wallets" }, { value: "beneficiaries", label: "Beneficiary" }]} />
          {tab === "wallets"
            ? <Button onClick={() => setWalletForm({ open: true })} icon={<Plus className="size-4" />}>Create Wallet</Button>
            : <Button onClick={() => setBenForm(true)} icon={<Plus className="size-4" />}>Add Beneficiary</Button>}
        </div>
        {tab === "wallets"
          ? <WalletsTab onCreate={() => setWalletForm({ open: true })} />
          : <BeneficiariesTab onAdd={() => setBenForm(true)} />}
      </div>
      <WalletFormModal open={walletForm.open} wallet={walletForm.wallet} onClose={() => setWalletForm({ open: false })} />
      <BeneficiaryFormModal open={benForm} onClose={() => setBenForm(false)} />
    </div>
  );
}

// ---------- Wallets ----------

function WalletsTab({ onCreate }: { onCreate: () => void }) {
  const q = useWallets();

  if (q.isLoading) return <div className="grid gap-4 md:grid-cols-3">{[0, 1, 2].map((i) => <Skeleton key={i} className="h-52 rounded-3xl" />)}</div>;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const wallets = q.data!;

  if (!wallets.length) {
    return <EmptyState icon={<WalletIcon className="size-6" />} title="No wallets yet"
      message="Wallets hold money inside PaySplit: emergency funds, rent, school fees. Your rules can fill them automatically."
      action={<Button onClick={onCreate} icon={<Plus className="size-4" />}>Create your first wallet</Button>} />;
  }

  return (
    <div className="space-y-6">
      <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
        {wallets.map((w) => <WalletCard key={w.id} w={w} />)}
      </div>
      <WalletActivity />
    </div>
  );
}

/** "Dec 23 2026", as on the Figma cards. */
export const cardDate = (iso: string) => {
  const d = new Date(iso);
  const f = (o: Intl.DateTimeFormatOptions) => new Intl.DateTimeFormat("en-US", { ...o, timeZone: "Africa/Lagos" }).format(d);
  return `${f({ month: "short" })} ${f({ day: "numeric" })} ${f({ year: "numeric" })}`;
};

/** Striped bar with the round knob from the Figma. */
export function GoalBar({ percent, label, hasTarget = true }: { percent: number; label: string; hasTarget?: boolean }) {
  const pct = Math.min(100, Math.max(0, percent));
  const shown = hasTarget ? Math.max(pct, 6) : 0;
  return (
    <div className="relative h-5" role="progressbar" aria-valuenow={Math.round(pct)} aria-valuemin={0} aria-valuemax={100} aria-label={label}>
      <div className="absolute inset-0 overflow-hidden rounded-full bg-gray-100">
        <div className="bar-stripes h-full rounded-full bg-ink transition-[width]" style={{ width: `${shown}%` }} />
      </div>
      {hasTarget && (
        <span className="absolute top-1/2 size-7 -translate-x-1/2 -translate-y-1/2 rounded-full border border-gray-300 bg-gradient-to-b from-white to-gray-200 shadow-md"
          style={{ left: `${shown}%` }} aria-hidden />
      )}
    </div>
  );
}

/** linkTo: null hides "View wallet" (the admin view shows only the created date, centred). */
export function WalletCard({ w, linkTo = `/destinations/wallets/${w.id}` }: { w: Wallet; linkTo?: string | null }) {
  const a = accent(w.accentColor);
  const pct = w.progressPercent ?? 0;
  return (
    <article className="relative rounded-3xl p-5 ring-1 ring-black/5" style={{ background: `linear-gradient(180deg, ${a.soft} 0%, #ffffff 100%)` }}>
      <div className="flex items-start justify-between gap-3">
        <div className="flex min-w-0 items-center gap-3">
          <WalletIconBadge category={w.category} color={w.accentColor} size="lg" />
          <div className="min-w-0"><h3 className="truncate font-semibold">{w.name}</h3><p className="truncate text-xs text-muted">{w.category}</p></div>
        </div>
        <p className="shrink-0 whitespace-nowrap text-2xl font-semibold leading-tight tabular-nums">{naira(w.balance)}</p>
      </div>

      <div className="mt-7">
        <div className="mb-2 flex justify-between text-xs text-gray-600">
          <span>{w.targetAmount ? `Target: ${naira(w.targetAmount)}` : "No target"}</span>
          {w.targetAmount ? <span className="font-semibold text-ink">{Math.round(pct)}%</span> : null}
        </div>
        <GoalBar percent={pct} hasTarget={!!w.targetAmount} label={`${w.name} progress`} />
      </div>

      <div className={cn("mt-7 flex items-center text-xs", linkTo ? "justify-between" : "justify-center")}>
        <span className="text-gray-600">Created: <span className="ml-1 text-ink">{cardDate(w.createdAt)}</span></span>
        {linkTo && (
          <Link to={linkTo} className="flex items-center gap-1 font-medium text-ink hover:underline">
            View wallet <ArrowRight className="size-3.5" aria-hidden />
          </Link>
        )}
      </div>
    </article>
  );
}

function WalletActivity() {
  const [page, setPage] = useState(1);
  const [dir, setDir] = useState<"all" | "in" | "out">("all");
  const [search, setSearch] = useState("");
  const filter: TransactionFilter = {
    category: "wallets",
    // Seen from the wallets: money in is a split from salary; money out is a move back to salary.
    ...(dir === "all" ? {} : { direction: dir === "in" ? "out" : "in" }),
    ...(search.trim() ? { search: search.trim() } : {}),
  };
  const q = useTransactions(page, filter);

  return (
    <Panel title="All Wallet Activity"
      actions={<>
        <div className="relative">
          <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-muted" aria-hidden />
          <input type="search" aria-label="Search wallet activity" placeholder="Search" value={search}
            onChange={(e) => { setSearch(e.target.value); setPage(1); }}
            className="h-9 w-40 rounded-xl border border-line bg-white pl-9 pr-3 text-sm focus:border-brand-400 focus:outline-none" />
        </div>
        <Segmented label="Money direction" value={dir} onChange={(v) => { setDir(v); setPage(1); }}
          options={[{ value: "all", label: "All" }, { value: "in", label: "Money in" }, { value: "out", label: "Money out" }]} />
      </>}
      footer={q.data && (
        <div className="flex flex-wrap items-center justify-between gap-2">
          <span>Showing {q.data.items.length} of {q.data.totalCount.toLocaleString()} activity entries</span>
          <Pagination page={page} totalPages={q.data.totalPages} onChange={setPage} />
        </div>
      )}>
      <TransactionsTable items={q.data?.items} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} showReference
        emptyMessage="Money moved into or out of your wallets will show here." />
    </Panel>
  );
}

// ---------- Beneficiaries ----------

function BeneficiariesTab({ onAdd }: { onAdd: () => void }) {
  const q = useBeneficiaries();
  const [renaming, setRenaming] = useState<Beneficiary | null>(null);
  const [removing, setRemoving] = useState<Beneficiary | null>(null);
  const del = useDeleteBeneficiary();
  const toast = useToast();

  if (q.isLoading) return <Skeleton className="h-64" />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const list = q.data!;

  if (!list.length) {
    return <EmptyState icon={<UserRound className="size-6" />} title="No beneficiaries yet"
      message="Add the people and accounts you send money to every month."
      action={<Button onClick={onAdd} icon={<Plus className="size-4" />}>Add a beneficiary</Button>} />;
  }

  return (
    <>
      <div className="overflow-x-auto rounded-2xl border border-line">
        <table className="w-full min-w-[680px] text-left text-sm">
          <thead className="border-b border-line bg-gray-50 text-xs text-muted">
            <tr>
              <th scope="col" className="px-4 py-3 font-medium">Name</th>
              <th scope="col" className="px-4 py-3 font-medium">Bank account</th>
              <th scope="col" className="px-4 py-3 font-medium">Active rules</th>
              <th scope="col" className="px-4 py-3 font-medium">Received so far</th>
              <th scope="col" className="px-4 py-3 font-medium">Added</th>
              <th scope="col" className="px-4 py-3 text-right font-medium">Action</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-line">
            {list.map((b) => (
              <tr key={b.id}>
                <td className="px-4 py-3.5"><p className="font-medium">{b.nickname}</p><p className="text-xs text-muted">{b.accountName}</p></td>
                <td className="px-4 py-3.5 text-gray-700">{b.bankName}<br /><span className="tabular-nums">{b.accountNumber}</span></td>
                <td className="px-4 py-3.5">{b.activeRuleCount}</td>
                <td className="px-4 py-3.5 font-medium tabular-nums">{naira(b.totalReceived)}</td>
                <td className="px-4 py-3.5 text-gray-700">{formatDate(b.createdAt)}</td>
                <td className="px-4 py-3.5">
                  <div className="flex justify-end gap-1">
                    <button type="button" aria-label={`Rename ${b.nickname}`} onClick={() => setRenaming(b)} className="rounded-lg p-1.5 hover:bg-gray-100"><Pencil className="size-4" /></button>
                    <button type="button" aria-label={`Remove ${b.nickname}`} onClick={() => setRemoving(b)} className="rounded-lg p-1.5 text-danger-600 hover:bg-danger-50"><Trash2 className="size-4" /></button>
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <RenameModal beneficiary={renaming} onClose={() => setRenaming(null)} />
      <ConfirmDialog open={!!removing} onClose={() => setRemoving(null)} danger confirmLabel="Remove" loading={del.isPending}
        title={`Remove ${removing?.nickname ?? ""}?`}
        message="Rules that pay this person will be paused. Past transfers stay in your history."
        onConfirm={() => removing && del.mutate(removing.id, {
          onSuccess: () => { toast.success("Beneficiary removed."); setRemoving(null); },
          onError: (e) => toast.error(errorMessage(e)),
        })} />
    </>
  );
}

function RenameModal({ beneficiary, onClose }: { beneficiary: Beneficiary | null; onClose: () => void }) {
  const rename = useRenameBeneficiary();
  const toast = useToast();
  const [name, setName] = useState("");
  const [current, setCurrent] = useState<string | null>(null);
  if (beneficiary && current !== beneficiary.id) { setCurrent(beneficiary.id); setName(beneficiary.nickname); }

  return (
    <Modal open={!!beneficiary} onClose={onClose} title="Rename beneficiary" size="sm">
      <form className="space-y-4 pt-2" onSubmit={(e) => {
        e.preventDefault();
        if (!beneficiary || !name.trim()) return;
        rename.mutate({ id: beneficiary.id, nickname: name.trim() }, {
          onSuccess: () => { toast.success("Saved."); onClose(); },
          onError: (err) => toast.error(errorMessage(err)),
        });
      }}>
        <Input label="Nickname" value={name} onChange={(e) => setName(e.target.value)} maxLength={60} required />
        <Button type="submit" block loading={rename.isPending}>Save</Button>
      </form>
    </Modal>
  );
}

import { useEffect, useRef, useState } from "react";
import { useSearchParams } from "react-router-dom";
import { Search, Upload } from "lucide-react";
import { errorMessage } from "../api/client";
import { downloadStatement, useTransactions } from "../api/hooks";
import type { TransactionFilter } from "../api/types";
import { TransactionsTable } from "../components/transactions/TransactionsTable";
import { PageHeader, Pagination, Panel, Segmented, useToast } from "../components/ui/Bits";
import { Button } from "../components/ui/Button";
import { Input } from "../components/ui/Field";
import { Modal } from "../components/ui/Modal";
import { lagosToday } from "../lib/format";

type Cat = "all" | "wallets" | "beneficiaries";

export function TransactionsPage() {
  const [params] = useSearchParams();
  const [page, setPage] = useState(1);
  const [cat, setCat] = useState<Cat>("all");
  const [search, setSearch] = useState("");
  const [debounced, setDebounced] = useState("");
  const [statementOpen, setStatementOpen] = useState(false);
  const searchRef = useRef<HTMLInputElement>(null);

  useEffect(() => { if (params.get("focus") === "search") searchRef.current?.focus(); }, [params]);
  useEffect(() => { const t = setTimeout(() => { setDebounced(search.trim()); setPage(1); }, 350); return () => clearTimeout(t); }, [search]);

  const filter: TransactionFilter = {
    ...(cat === "all" ? {} : { category: cat }),
    ...(debounced ? { search: debounced } : {}),
  };
  const q = useTransactions(page, filter);

  return (
    <div>
      <PageHeader title="Transactions" crumbs={[{ label: "Dashboard", to: "/dashboard" }, { label: "Transactions" }]}
        actions={<Button icon={<Upload className="size-4" />} onClick={() => setStatementOpen(true)}>Export Statement CSV</Button>} />

      <Panel title="Transaction & Splits History"
        actions={<>
          <div className="relative">
            <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-muted" aria-hidden />
            <input ref={searchRef} type="search" aria-label="Search by reference or name" placeholder="Search" value={search}
              onChange={(e) => setSearch(e.target.value)}
              className="h-9 w-44 rounded-xl border border-line bg-white pl-9 pr-3 text-sm focus:border-brand-400 focus:outline-none" />
          </div>
          <Segmented label="Show" value={cat} onChange={(v) => { setCat(v); setPage(1); }}
            options={[{ value: "all", label: "All" }, { value: "wallets", label: "Wallet" }, { value: "beneficiaries", label: "Beneficiary" }]} />
        </>}
        footer={q.data && (
          <div className="flex flex-wrap items-center justify-between gap-2">
            <span>Showing {q.data.items.length} of {q.data.totalCount.toLocaleString()} activity entries</span>
            <Pagination page={page} totalPages={q.data.totalPages} onChange={setPage} />
          </div>
        )}>
        <TransactionsTable items={q.data?.items} loading={q.isLoading} error={q.error} onRetry={() => q.refetch()} showReference
          emptyMessage={debounced || cat !== "all" ? "Nothing matches this search." : undefined} />
      </Panel>

      <StatementModal open={statementOpen} onClose={() => setStatementOpen(false)} />
    </div>
  );
}

function StatementModal({ open, onClose }: { open: boolean; onClose: () => void }) {
  const today = lagosToday();
  const [from, setFrom] = useState(`${today.slice(0, 8)}01`);
  const [to, setTo] = useState(today);
  const [busy, setBusy] = useState<"pdf" | "csv" | null>(null);
  const toast = useToast();
  const get = async (format: "pdf" | "csv") => {
    setBusy(format);
    try { await downloadStatement(from, to, format); onClose(); } catch (e) { toast.error(errorMessage(e)); } finally { setBusy(null); }
  };
  return (
    <Modal open={open} onClose={onClose} title="Export statement" description="Your salary account, with opening and closing balances." size="sm">
      <div className="space-y-4 pt-2">
        <div className="grid grid-cols-2 gap-3">
          <Input label="From" type="date" value={from} max={to} onChange={(e) => setFrom(e.target.value)} />
          <Input label="To" type="date" value={to} min={from} max={today} onChange={(e) => setTo(e.target.value)} />
        </div>
        <div className="flex gap-3">
          <Button block loading={busy === "csv"} onClick={() => get("csv")}>Download CSV</Button>
          <Button block variant="secondary" loading={busy === "pdf"} onClick={() => get("pdf")}>PDF instead</Button>
        </div>
      </div>
    </Modal>
  );
}

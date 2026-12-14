import { useEffect, useRef, useState, type SyntheticEvent, type ReactNode } from "react";
import { Link, useParams, useSearchParams } from "react-router-dom";
import { AlertTriangle, ArrowDownLeft, CheckCircle2, ChevronRight, Download, Eye, RefreshCw, Copy, Mail, Search, Snowflake, Sun, Trash2 } from "lucide-react";
import { errorMessage } from "../../api/client";
import {
  useAdminAudit, useAdminOverview, useAdminTransfers, useAdminUser, useAdminUsers, useAdminWebhooks, useFreezeUser,
  useLedgerAudit, useRecheckTransfer, useResolveTransfer, useRetryWebhook, useUnfreezeUser, downloadAdminReceipt, usePaySalary, useAdminUserTransactions, useRemoveUserBeneficiary, useTestEmail,
  type AdminTransfer, type AdminUserDetail, type AdminUserRow, type UserQuery,
} from "../../api/admin";
import { useAuth } from "../../auth/AuthContext";
import type { Beneficiary, TransactionFilter, TransferStatus } from "../../api/types";
import { Badge, Card, PageHeader, Pagination, Panel, Segmented, StatusBadge, Tag, useToast } from "../../components/ui/Bits";
import { Button } from "../../components/ui/Button";
import { Input, MoneyInput, Select } from "../../components/ui/Field";
import { destinationLabel, figmaDateTime, TransactionsTable } from "../../components/transactions/TransactionsTable";
import { WalletCard } from "../Destinations";
import { Avatar } from "../../components/ui/Avatar";
import { ConfirmDialog, Modal } from "../../components/ui/Modal";
import { Alert, EmptyState, ErrorState, Skeleton, SkeletonRows } from "../../components/ui/States";
import { cn, formatDate, greeting, longDate, naira, percent, shortDate, timeAgo } from "../../lib/format";

// =====================================================================
// Overview
// =====================================================================

export function AdminOverviewPage() {
  const { user } = useAuth();
  const q = useAdminOverview(6);
  const users = useAdminUsers({ page: 1 });
  const toast = useToast();
  const [userSearch, setUserSearch] = useState("");
  const [paySearch, setPaySearch] = useState("");
  const [picked, setPicked] = useState<Set<string>>(new Set());
  if (q.isLoading) return <Skeleton className="h-[480px]" />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const o = q.data!;
  const attention = o.transfersNeedingReview + o.transfersFailed + (o.webhooksBacklog > 0 ? 1 : 0) + (o.ledgerHealthy ? 0 : 1);
  const unverified = o.totalUsers - o.verifiedUsers;
  const rate = o.totalUsers ? Math.round((o.verifiedUsers / o.totalUsers) * 100) : 0;

  const ut = userSearch.trim().toLowerCase();
  const recentUsers = (users.data?.items ?? []).filter((u) => !ut || u.fullName.toLowerCase().includes(ut) || u.email.toLowerCase().includes(ut)).slice(0, 7);
  const pt = paySearch.trim().toLowerCase();
  const payIns = (o.recentPayIns ?? []).filter((p) => !pt || p.userName.toLowerCase().includes(pt) || p.userEmail.toLowerCase().includes(pt) || p.payId.toLowerCase().includes(pt));

  const searchBox = (value: string, onChange: (v: string) => void, label: string) => (
    <div className="relative">
      <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-muted" aria-hidden />
      <input type="search" aria-label={label} placeholder="Search" value={value} onChange={(e) => onChange(e.target.value)}
        className="h-9 w-40 rounded-xl border border-line bg-white pl-9 pr-3 text-sm focus:border-brand-400 focus:outline-none" />
    </div>
  );
  const th = "px-3 py-3 font-medium";
  const th2 = "px-2.5 py-3 font-medium";

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-3xl font-normal sm:text-[34px]">{greeting()}, {user?.firstName}!</h1>
        <p className="mt-2 text-gray-700"><span className="font-semibold">{longDate().split(",")[0]},</span>{longDate().slice(longDate().indexOf(",") + 1)}</p>
      </div>

      {attention > 0 && (
        <div role="alert" className="flex flex-wrap items-center gap-x-6 gap-y-2 rounded-2xl border border-amber-200 bg-warning-50 px-5 py-3 text-sm text-warning-600">
          <span className="flex items-center gap-2 font-semibold"><AlertTriangle className="size-5" aria-hidden /> Needs attention</span>
          {!o.ledgerHealthy && <Link to="/admin/system" className="underline">Ledger audit failed</Link>}
          {o.transfersNeedingReview > 0 && <Link to="/admin/transfers?status=NeedsReview" className="underline">{o.transfersNeedingReview} transfer(s) under review</Link>}
          {o.transfersFailed > 0 && <Link to="/admin/transfers?status=Failed" className="underline">{o.transfersFailed} failed transfer(s)</Link>}
          {o.webhooksBacklog > 0 && <Link to="/admin/system" className="underline">{o.webhooksBacklog} webhook(s) not processed</Link>}
        </div>
      )}

      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <OverviewStat title="Total Users" to="/admin/users" value={o.totalUsers.toLocaleString()} sub="Enrolled Employees"
          extra={<Link to="/admin/users" className="text-brand-600 hover:underline">Browse/view all</Link>} />
        <OverviewStat title="Verified Users" to="/admin/users?kyc=Verified" value={o.verifiedUsers.toLocaleString()} sub={`${rate}% verification rate`} />
        <OverviewStat title="Pending Verification" to="/admin/users?kyc=NotStarted" value={unverified.toLocaleString()} sub="Pending compliance ID review" />
        <OverviewStat title="Total Salary Paid" to="/admin/system" value={naira(o.totalInflow)}
          sub={`disbursed to ${o.usersPaid.toLocaleString()} employee${o.usersPaid === 1 ? "" : "s"}`} />
      </div>

      <div className="grid gap-4 rounded-[24px] border border-line bg-white p-3 xl:grid-cols-2">
        <Panel title="Recent Users" actions={searchBox(userSearch, setUserSearch, "Search recent users")}
          footer={<div className="flex items-center justify-between">
            <span>Showing {recentUsers.length} of {(users.data?.totalCount ?? 0).toLocaleString()} activity entries</span>
            <Link to="/admin/users" className="flex items-center gap-1 font-medium text-brand-600 hover:underline">View Full List <ChevronRight className="size-4" aria-hidden /></Link>
          </div>}>
          {users.isLoading ? <SkeletonRows /> : recentUsers.length === 0 ? <EmptyState title={ut ? "No matches" : "No users yet"} /> : (
            <div className="overflow-x-auto">
              <table className="w-full min-w-[480px] text-left text-[13px]">
                <thead className="border-b border-line text-xs text-muted">
                  <tr><th scope="col" className="w-8 pl-3">
                    <input type="checkbox" aria-label="Select all recent users" className="size-3.5 accent-brand-500"
                      checked={recentUsers.length > 0 && recentUsers.every((u) => picked.has(u.id))}
                      onChange={(e) => setPicked(e.target.checked ? new Set(recentUsers.map((u) => u.id)) : new Set())} />
                  </th><th scope="col" className={th}>Employee</th><th scope="col" className={th}>Joined</th><th scope="col" className={th}>Verification</th>
                    <th scope="col" className={th}>Status</th><th scope="col" className={th}>Action</th></tr>
                </thead>
                <tbody className="divide-y divide-line">
                  {recentUsers.map((u) => (
                    <tr key={u.id}>
                      <td className="pl-3">
                        <input type="checkbox" aria-label={`Select ${u.fullName}`} className="size-3.5 accent-brand-500" checked={picked.has(u.id)}
                          onChange={() => setPicked((prev) => { const n = new Set(prev); if (n.has(u.id)) n.delete(u.id); else n.add(u.id); return n; })} />
                      </td>
                      <td className="px-3 py-3"><p className="text-ink">{u.fullName}</p><p className="text-[11px] text-muted">{u.email}</p></td>
                      <td className="whitespace-nowrap px-3 py-3 text-gray-700">{shortDate(u.createdAt)}</td>
                      <td className="px-4 py-3 text-gray-700">{u.kycStatus === "NotStarted" ? "Not started" : u.kycStatus}</td>
                      <td className="px-3 py-3"><StatusBadge status={u.isFrozen ? "Frozen" : "Active"} /></td>
                      <td className="px-3 py-3">
                        <Link to={`/admin/users/${u.id}`} aria-label={`View ${u.fullName}`} className="inline-flex rounded-lg p-1.5 text-ink hover:bg-gray-100"><Eye className="size-4" /></Link>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </Panel>

        <Panel title="Recent Salary payment" actions={searchBox(paySearch, setPaySearch, "Search salary payments")}
          footer={<div className="flex items-center justify-between">
            <span>Showing {payIns.length} of {(o.recentPayIns?.length ?? 0).toLocaleString()} activity entries</span>
            <Link to="/admin/system" className="flex items-center gap-1 font-medium text-brand-600 hover:underline">View Full Ledger <ChevronRight className="size-4" aria-hidden /></Link>
          </div>}>
          {payIns.length === 0 ? <EmptyState title={pt ? "No matches" : "No salary payments yet"} /> : (
            <div className="overflow-x-auto">
              <table className="w-full min-w-[480px] text-left text-[13px]">
                <thead className="border-b border-line text-xs text-muted">
                  <tr><th scope="col" className={th2}>Employee</th><th scope="col" className={th2}>Pay ID</th><th scope="col" className={th2}>Status</th>
                    <th scope="col" className={th2}>Amount</th><th scope="col" className={th2}>Action</th></tr>
                </thead>
                <tbody className="divide-y divide-line">
                  {payIns.map((p) => (
                    <tr key={p.id}>
                      <td className="px-2.5 py-3">
                        <div className="flex items-center gap-2.5">
                          <ArrowDownLeft className="size-4 shrink-0 text-brand-500" aria-hidden />
                          <Link to={`/admin/users/${p.userId}`} className="min-w-0 max-w-[170px] hover:underline" title={p.userEmail}>
                            <p className="truncate text-ink">{p.userName}</p><p className="truncate text-[11px] text-muted">{p.userEmail}</p>
                          </Link>
                        </div>
                      </td>
                      <td className="whitespace-nowrap px-2.5 py-3 text-gray-700">{p.payId}</td>
                      <td className="px-2.5 py-3"><StatusBadge status={p.status} /></td>
                      <td className="whitespace-nowrap px-2.5 py-3 tabular-nums text-brand-500">-{naira(p.amount)}</td>
                      <td className="px-2.5 py-3">
                        <button type="button" aria-label={`Download receipt ${p.payId}`} className="rounded-lg p-1.5 text-ink hover:bg-gray-100"
                          onClick={() => downloadAdminReceipt(p.id).catch((e) => toast.error(errorMessage(e)))}><Download className="size-4" /></button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </Panel>
      </div>
    </div>
  );
}

function OverviewStat({ title, to, value, sub, extra }: { title: string; to: string; value: string; sub: string; extra?: ReactNode }) {
  return (
    <div className="rounded-2xl bg-gradient-to-b from-brand-50 to-white p-5 ring-1 ring-black/5">
      <Link to={to} className="flex items-center justify-between text-sm font-medium text-gray-700 hover:text-ink">
        {title} <ChevronRight className="size-4" aria-hidden />
      </Link>
      <p className="mt-6 text-3xl font-semibold tabular-nums">{value}</p>
      <div className="mt-2 flex items-center justify-between gap-2 text-xs text-gray-600"><span>{sub}</span>{extra}</div>
    </div>
  );
}

// =====================================================================
// Manage users
// =====================================================================

export function AdminUsersPage() {
  const [params] = useSearchParams();
  const searchRef = useRef<HTMLInputElement>(null);
  const [search, setSearch] = useState("");
  const [debounced, setDebounced] = useState("");
  // Links from the overview cards: ?kyc=Verified / ?kyc=NotStarted, and ?focus=search from the search icon.
  const [show, setShow] = useState<"all" | "verified" | "unverified">(() =>
    params.get("kyc") === "Verified" ? "verified" : params.get("kyc") ? "unverified" : "all");
  const [page, setPage] = useState(1);
  const [paying, setPaying] = useState<AdminUserRow | null>(null);
  useEffect(() => { if (params.get("focus") === "search") searchRef.current?.focus(); }, [params]);
  useEffect(() => { const t = setTimeout(() => { setDebounced(search.trim()); setPage(1); }, 350); return () => clearTimeout(t); }, [search]);

  const overview = useAdminOverview(6);
  const query: UserQuery = {
    page,
    ...(debounced ? { search: debounced } : {}),
    ...(show === "all" ? {} : { verified: show === "verified" }),
  };
  const q = useAdminUsers(query);
  const o = overview.data;
  const rate = o && o.totalUsers ? Math.round((o.verifiedUsers / o.totalUsers) * 100) : 0;
  const th = "px-3 py-3 font-medium";

  return (
    <div>
      <PageHeader title="Users" crumbs={[{ label: "Dashboard", to: "/admin" }, { label: "Manage Users" }]} />

      <div className="mb-6 grid gap-4 md:grid-cols-3">
        <OverviewStat title="Total Users" to="/admin/users" value={o ? o.totalUsers.toLocaleString() : "…"} sub="Enrolled Employees" />
        <OverviewStat title="Verified Users" to="/admin/users?kyc=Verified" value={o ? o.verifiedUsers.toLocaleString() : "…"} sub={`${rate}% verification rate`} />
        <OverviewStat title="Pending Verification" to="/admin/users?kyc=NotStarted" value={o ? (o.totalUsers - o.verifiedUsers).toLocaleString() : "…"} sub="Pending compliance ID review" />
      </div>

      <div className="rounded-[24px] border border-line bg-white p-3">
        <Panel title="All Employee"
          actions={<>
            <div className="relative">
              <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-muted" aria-hidden />
              <input ref={searchRef} type="search" aria-label="Search employees by name, email, phone or account" placeholder="Search" value={search}
                onChange={(e) => setSearch(e.target.value)}
                className="h-9 w-44 rounded-xl border border-line bg-white pl-9 pr-3 text-sm focus:border-brand-400 focus:outline-none" />
            </div>
            <Segmented label="Verification" value={show} onChange={(v) => { setShow(v); setPage(1); }}
              options={[{ value: "all", label: "All" }, { value: "verified", label: "Verified" }, { value: "unverified", label: "Unverified" }]} />
          </>}
          footer={q.data && (
            <div className="flex flex-wrap items-center justify-between gap-2">
              <span>Showing {q.data.items.length} of {q.data.totalCount.toLocaleString()} activity entries</span>
              <Pagination page={page} totalPages={q.data.totalPages} onChange={setPage} />
            </div>
          )}>
          {q.isLoading ? <SkeletonRows /> : q.isError ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data?.items.length ? (
            <EmptyState title={debounced || show !== "all" ? "No matching employees" : "No employees yet"} />
          ) : (
            <div className="overflow-x-auto">
              <table className="w-full min-w-[1000px] text-left text-[13px] [&_td]:whitespace-nowrap [&_th]:whitespace-nowrap">
                <thead className="border-b border-line text-xs text-muted">
                  <tr>
                    <th scope="col" className={th}>Employee</th><th scope="col" className={th}>Country</th><th scope="col" className={th}>Date Joined</th>
                    <th scope="col" className={th}>KYC Verification</th><th scope="col" className={th}>Salary Account</th>
                    <th scope="col" className={th}>Total Amount paid</th><th scope="col" className={th}>Pay date</th>
                    <th scope="col" className={th}>Salary Amount</th><th scope="col" className={th}>Action</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-line">
                  {q.data.items.map((u) => (
                    <tr key={u.id} className={cn(u.isFrozen && "bg-gray-50/70")}>
                      <td className="px-3 py-3">
                        <Link to={`/admin/users/${u.id}`} className="block max-w-[110px] hover:underline" title={u.email}>
                          <span className="block truncate text-ink">{u.fullName}</span>
                          <span className="block truncate text-[11px] text-muted">{u.email}</span>
                        </Link>
                      </td>
                      <td className="px-3 py-3 text-gray-700">{countryOf(u.phoneNumber)}</td>
                      <td className="whitespace-nowrap px-3 py-3 text-gray-700">{figmaDateTime(u.createdAt)}</td>
                      <td className="px-3 py-3">
                        <span className={cn("block", u.kycStatus === "Verified" ? "text-success-600" : u.kycStatus === "Failed" ? "text-danger-600" : "text-gray-600")}>
                          {u.kycStatus === "NotStarted" ? "Not started" : u.kycStatus}
                        </span>
                        {u.kycIdType && <span className="block text-[11px] text-muted">{u.kycIdType}{u.kycLiveness ? " + Biometrics ID" : ""}</span>}
                      </td>
                      <td className="px-3 py-3">
                        {u.accountNumber ? (<>
                          <span className="block text-ink">{u.bankName ?? "Bank"} / PaySplit</span>
                          <span className="block text-[11px] text-muted">******{u.accountNumber.slice(-4)} NGN</span>
                        </>) : <span className="text-muted">—</span>}
                      </td>
                      <td className="whitespace-nowrap px-3 py-3 tabular-nums text-ink">{naira(u.totalPaid)}</td>
                      <td className="px-3 py-3 text-gray-700">{u.payDay ? ordinalDay(u.payDay) : "—"}</td>
                      <td className="whitespace-nowrap px-3 py-3 tabular-nums text-ink">{u.salaryAmount ? naira(u.salaryAmount) : "—"}</td>
                      <td className="px-3 py-3">
                        <div className="flex items-center justify-end gap-2">
                          {u.paidThisMonth ? <span className="px-2 font-medium text-success-600">Paid</span> : (
                            <Button size="sm" onClick={() => setPaying(u)} disabled={!u.accountNumber || u.isFrozen}
                              title={u.isFrozen ? "This account is frozen" : !u.accountNumber ? "No PaySplit account yet: KYC not finished" : undefined}>
                              Pay salary
                            </Button>
                          )}
                          <Link to={`/admin/users/${u.id}`} aria-label={`View ${u.fullName}`} className="rounded-lg p-1.5 text-ink hover:bg-gray-100"><Eye className="size-4" /></Link>
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </Panel>
      </div>

      <PaySalaryModal user={paying} onClose={() => setPaying(null)} />
    </div>
  );
}

const ordinalDay = (n: number) => `${n}${n % 100 >= 11 && n % 100 <= 13 ? "th" : ({ 1: "st", 2: "nd", 3: "rd" } as Record<number, string>)[n % 10] ?? "th"}`;

/** KYC is Nigerian (BVN/NIN), so Nigeria unless the phone number says otherwise. */
const countryOf = (phone: string | null) => phone?.startsWith("+233") ? "Ghana" : phone?.startsWith("+44") ? "United Kingdom" : phone?.startsWith("+1") ? "United States" : "Nigeria";

function PaySalaryModal({ user, onClose }: { user: AdminUserRow | null; onClose: () => void }) {
  const pay = usePaySalary();
  const toast = useToast();
  const [amount, setAmount] = useState<number | null>(null);
  const [key, setKey] = useState("");
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    if (!user) return;
    setAmount(user.salaryAmount); setError(null);
    setKey(crypto.randomUUID()); // one key per payment: a retry or double click can't pay twice
  }, [user]);

  async function submit() {
    if (!user) return;
    if (!amount || amount < 10_000) return setError("Enter an amount of at least ₦100.");
    setError(null);
    try {
      const r = await pay.mutateAsync({ id: user.id, amountKobo: amount, key });
      toast.success(r.status === "Recorded"
        ? `${naira(r.amount)} paid to ${user.fullName}. Their split is running.`
        : `${naira(r.amount)} transfer sent to ${user.fullName}. It shows as paid once it lands.`);
      onClose();
    } catch (err) { setError(errorMessage(err)); }
  }

  return (
    <Modal open={!!user} onClose={onClose} title="Pay salary" size="sm"
      description={user ? `Into ${user.fullName}'s PaySplit account (${user.bankName ?? "bank"} ******${user.accountNumber?.slice(-4) ?? ""}).` : undefined}
      footer={<div className="grid grid-cols-2 gap-3">
        <Button variant="secondary" onClick={onClose}>Cancel</Button>
        <Button loading={pay.isPending} onClick={submit}>{amount ? `Pay ${naira(amount)}` : "Pay"}</Button>
      </div>}>
      <div className="space-y-4 pt-2">
        {error && <Alert>{error}</Alert>}
        <MoneyInput label="Salary amount" value={amount} onChange={setAmount} autoFocus
          hint={user?.salaryAmount ? "Their monthly salary from their profile. You can change it for this payment." : "They haven't set a monthly salary yet. Enter the amount to pay."} />
        <p className="text-xs text-muted">Their split rules run on this money as soon as it arrives.</p>
      </div>
    </Modal>
  );
}

type DetailTab = "transactions" | "split" | "wallets" | "beneficiary" | "profile";

export function AdminUserDetailPage() {
  const { id = "" } = useParams();
  const q = useAdminUser(id);
  const [tab, setTab] = useState<DetailTab>("split");

  if (q.isLoading) return <Skeleton className="h-[520px]" />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => q.refetch()} />;
  const d = q.data!;
  const u = d.user;
  const [first, ...rest] = u.fullName.split(" ");
  const activeWallets = d.wallets.filter((w) => !w.isArchived);
  const walletTotal = activeWallets.reduce((sum, w) => sum + w.balance, 0);
  const categories = new Set(d.beneficiaries.map((b) => b.category ?? "Other")).size;
  const activeRules = d.rules.filter((r) => r.isActive).length;

  return (
    <div className="space-y-5">
      <PageHeader title="Users" crumbs={[{ label: "Dashboard", to: "/admin" }, { label: "Manage Users", to: "/admin/users" }, { label: u.fullName }]} />

      <section className="flex flex-wrap items-center gap-4 rounded-2xl bg-gradient-to-r from-gray-50 to-brand-50/60 p-5 ring-1 ring-black/5">
        <Avatar user={{ firstName: first ?? "", lastName: rest.join(" "), avatarVersion: d.avatarVersion }} path={`/api/admin/users/${u.id}/avatar`} className="size-16 text-lg" />
        <div className="min-w-0">
          <div className="flex flex-wrap items-center gap-2">
            <h2 className="text-2xl font-medium">{u.fullName}</h2>
            <StatusBadge status={u.kycStatus === "NotStarted" ? "Not verified" : u.kycStatus} />
            {u.isFrozen && <StatusBadge status="Frozen" />}
          </div>
          <p className="mt-1 flex flex-wrap items-center gap-x-3 gap-y-1 text-sm">
            <span className="text-ink">{u.email}</span>
            <span className="text-xs text-gray-600">Country: {countryOf(u.phoneNumber)}</span>
            <span className="text-xs text-gray-600">Joined: {u.createdAt.slice(0, 10)}</span>
          </p>
        </div>
      </section>

      {u.isFrozen && (
        <Alert>
          <b>Frozen</b> {d.frozenAt ? `on ${formatDate(d.frozenAt, "datetime")}` : ""}. Reason: {d.frozenReason ?? "—"}.
          The user can't sign in and no splits run until the account is unfrozen.
        </Alert>
      )}

      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <TabStat title="Active Wallet" value={String(activeWallets.length)} sub={`Cumulative balance: NGN ${(walletTotal / 100).toLocaleString("en-NG", { minimumFractionDigits: 2 })}`} onClick={() => setTab("wallets")} />
        <TabStat title="Saved Beneficiaries" value={String(d.beneficiaries.length)} sub={`Across ${categories} categor${categories === 1 ? "y" : "ies"}`} onClick={() => setTab("beneficiary")} />
        <TabStat title="Active Split Rule" value={String(activeRules)} onClick={() => setTab("split")} />
        <TabStat title="Expected Salary Date" value={u.payDay ? `${ordinalDay(u.payDay)} of month` : "Not set"} onClick={() => setTab("profile")} />
      </div>

      <div role="tablist" aria-label="Employee details" className="inline-flex flex-wrap gap-0.5 rounded-lg bg-gray-100/70 p-0.5">
        {([["transactions", "Transactions"], ["split", "Split"], ["wallets", "Wallets"], ["beneficiary", "Beneficiary"], ["profile", "Profile & Verification"]] as const).map(([v, l]) => (
          <button key={v} type="button" role="tab" aria-selected={tab === v} onClick={() => setTab(v)}
            className={cn("rounded-md px-3 py-1 text-xs transition-colors", tab === v ? "bg-white font-semibold text-ink shadow-sm" : "text-gray-400 hover:text-gray-700")}>
            {l}
          </button>
        ))}
      </div>

      <div className="rounded-[24px] border border-line bg-white p-3">
        {tab === "transactions" && <UserTransactions d={d} />}
        {tab === "split" && <UserRules d={d} />}
        {tab === "wallets" && <UserWallets d={d} />}
        {tab === "beneficiary" && <UserBeneficiaries d={d} />}
        {tab === "profile" && <UserProfile d={d} />}
      </div>
    </div>
  );
}

function TabStat({ title, value, sub, onClick }: { title: string; value: string; sub?: string; onClick: () => void }) {
  return (
    <button type="button" onClick={onClick} className="flex flex-col justify-start rounded-2xl bg-gradient-to-b from-brand-50 to-white p-5 text-left ring-1 ring-black/5 hover:ring-brand-200">
      <span className="flex items-center justify-between text-sm font-medium text-gray-700">{title} <ChevronRight className="size-4" aria-hidden /></span>
      <span className="mt-6 block text-3xl font-semibold tabular-nums">{value}</span>
      {sub && <span className="mt-2 block text-xs text-gray-600">{sub}</span>}
    </button>
  );
}

const detailTh = "px-3 py-3 font-medium";
const detailTable = "w-full min-w-[760px] text-left text-[13px] [&_td]:whitespace-nowrap [&_th]:whitespace-nowrap";

function UserRules({ d }: { d: AdminUserDetail }) {
  const [filter, setFilter] = useState<"all" | "active" | "paused">("all");
  const [search, setSearch] = useState("");
  const [picked, setPicked] = useState<Set<string>>(new Set());
  const term = search.trim().toLowerCase();
  const rules = d.rules
    .filter((r) => filter === "all" || (filter === "active" ? r.isActive : !r.isActive))
    .filter((r) => !term || r.name.toLowerCase().includes(term) || r.destinationLabel.toLowerCase().includes(term));
  return (
    <div className="space-y-4">
      <Panel title="All Split Rules"
        actions={<>
          <DetailSearch value={search} onChange={setSearch} label="Search rules" />
          <Segmented label="Rule status" value={filter} onChange={setFilter}
            options={[{ value: "all", label: "All" }, { value: "active", label: "Active" }, { value: "paused", label: "Paused" }]} />
        </>}
        footer={`Showing ${rules.length} of ${d.rules.length} activity entries`}>
        {rules.length === 0 ? <EmptyState title={d.rules.length ? "No matching rules" : "No split rules yet"} /> : (
          <div className="overflow-x-auto">
            <table className={detailTable}>
              <thead className="border-b border-line text-xs text-muted">
                <tr>
                  <th scope="col" className="w-8 pl-3">
                    <input type="checkbox" aria-label="Select all rules" className="size-3.5 accent-brand-500" checked={rules.every((r) => picked.has(r.id))}
                      onChange={(e) => setPicked(e.target.checked ? new Set(rules.map((r) => r.id)) : new Set())} />
                  </th>
                  <th scope="col" className={detailTh}>Rule Name</th><th scope="col" className={detailTh}>Destination</th><th scope="col" className={detailTh}>Method</th>
                  <th scope="col" className={detailTh}>Date Created</th><th scope="col" className={detailTh}>Allocated This Month</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-line">
                {rules.map((r) => (
                  <tr key={r.id} className={cn(!r.isActive && "text-muted")}>
                    <td className="pl-3">
                      <input type="checkbox" aria-label={`Select ${r.name}`} className="size-3.5 accent-brand-500" checked={picked.has(r.id)}
                        onChange={() => setPicked((prev) => { const n = new Set(prev); if (n.has(r.id)) n.delete(r.id); else n.add(r.id); return n; })} />
                    </td>
                    <td className="px-3 py-3 text-ink">{r.name} {!r.isActive && <Badge tone="pending" className="ml-1">Paused</Badge>}</td>
                    <td className="px-3 py-3">{r.destinationLabel}</td>
                    <td className="px-3 py-3 tabular-nums">{r.amountType === "Fixed" ? naira(r.fixedAmount) : percent(r.percentageBasisPoints)}</td>
                    <td className="px-3 py-3">{figmaDateTime(r.createdAt)}</td>
                    <td className="px-3 py-3 font-semibold tabular-nums text-ink">{naira(r.allocatedThisMonth)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </Panel>

      {d.recentSplits.length > 0 && (
        <Panel title="Recent splits">
          <SimpleTable head={["Date", "Source", "Amount", "Split out", "Left", "Status"]}
            rows={d.recentSplits.map((s) => [figmaDateTime(s.createdAt), `${s.source === "PayIn" ? "Salary" : "Balance"} · ${s.trigger}`,
              naira(s.baseAmount), naira(s.allocatedAmount), naira(s.leftoverAmount), <StatusBadge key="s" status={s.status} />])} />
        </Panel>
      )}
    </div>
  );
}

function DetailSearch({ value, onChange, label }: { value: string; onChange: (v: string) => void; label: string }) {
  return (
    <div className="relative">
      <Search className="pointer-events-none absolute left-3 top-1/2 size-4 -translate-y-1/2 text-muted" aria-hidden />
      <input type="search" aria-label={label} placeholder="Search" value={value} onChange={(e) => onChange(e.target.value)}
        className="h-9 w-40 rounded-xl border border-line bg-white pl-9 pr-3 text-sm focus:border-brand-400 focus:outline-none" />
    </div>
  );
}

function UserTransactions({ d }: { d: AdminUserDetail }) {
  const toast = useToast();
  const [search, setSearch] = useState("");
  const term = search.trim().toLowerCase();
  const items = d.recentTransactions.filter((t) => !term || t.reference.toLowerCase().includes(term) || destinationLabel(t).toLowerCase().includes(term));
  return (
    <Panel title="Recent Transactions" actions={<DetailSearch value={search} onChange={setSearch} label="Search transactions" />}
      footer={`Showing ${items.length} of ${d.recentTransactions.length} activity entries`}>
      {items.length === 0 ? <EmptyState title={d.recentTransactions.length ? "No matches" : "No transactions yet"} /> : (
        <div className="overflow-x-auto">
          <table className={detailTable}>
            <thead className="border-b border-line text-xs text-muted">
              <tr>{["Reference", "Destination", "Category", "Date", "Status", "Amount"].map((h) => <th key={h} scope="col" className={detailTh}>{h}</th>)}
                <th scope="col" className={detailTh}><span className="sr-only">Receipt</span></th></tr>
            </thead>
            <tbody className="divide-y divide-line">
              {items.map((t) => (
                <tr key={t.id}>
                  <td className="px-3 py-3 text-gray-700">{t.reference}</td>
                  <td className="px-3 py-3 text-ink">{destinationLabel(t)}</td>
                  <td className="px-3 py-3"><Tag>{t.category}</Tag></td>
                  <td className="px-3 py-3 text-gray-700">{figmaDateTime(t.createdAt)}</td>
                  <td className="px-3 py-3"><StatusBadge status={t.status} /></td>
                  <td className={cn("px-3 py-3 tabular-nums", t.amount > 0 ? "text-success-600" : t.direction === "savings" ? "text-brand-500" : "text-danger-600")}>
                    {t.amount < 0 ? "-" : ""}{naira(Math.abs(t.amount))}
                  </td>
                  <td className="px-3 py-3">
                    <button type="button" aria-label={`Download receipt ${t.reference}`} className="rounded-lg p-1.5 hover:bg-gray-100"
                      onClick={() => downloadAdminReceipt(t.id).catch((e) => toast.error(errorMessage(e)))}><Download className="size-4" /></button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </Panel>
  );
}

function UserWallets({ d }: { d: AdminUserDetail }) {
  const toast = useToast();
  const [page, setPage] = useState(1);
  const [dir, setDir] = useState<"all" | "in" | "out">("all");
  const [search, setSearch] = useState("");
  const filter: TransactionFilter = {
    category: "wallets",
    // Seen from the wallets: money in is a split from salary; money out is a move back to salary.
    ...(dir === "all" ? {} : { direction: dir === "in" ? "out" : "in" }),
    ...(search.trim() ? { search: search.trim() } : {}),
  };
  const q = useAdminUserTransactions(d.user.id, page, filter);
  const wallets = d.wallets.filter((w) => !w.isArchived);

  return (
    <div className="space-y-3">
      {wallets.length === 0 ? <EmptyState title="No wallets yet" message="This employee hasn't created a savings wallet." /> : (
        <div className="grid gap-3 md:grid-cols-2 xl:grid-cols-3">
          {wallets.map((w) => <WalletCard key={w.id} w={w} linkTo={null} />)}
        </div>
      )}

      <Panel title="All Wallet Activity"
        actions={<>
          <DetailSearch value={search} onChange={(v) => { setSearch(v); setPage(1); }} label="Search wallet activity" />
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
          emptyMessage="Money moved into or out of this employee's wallets will show here."
          onOpen={(t) => downloadAdminReceipt(t.id).catch((e) => toast.error(errorMessage(e)))} />
      </Panel>
    </div>
  );
}

/** "Nov 25th": the next pay day, in Lagos time. */
function nextPayDay(payDay: number | null): string | null {
  if (!payDay) return null;
  const now = new Date(new Date().toLocaleString("en-US", { timeZone: "Africa/Lagos" }));
  let y = now.getFullYear(), m = now.getMonth();
  if (now.getDate() > payDay) { m += 1; if (m > 11) { m = 0; y += 1; } }
  const day = Math.min(payDay, new Date(y, m + 1, 0).getDate());
  const sfx = day % 100 >= 11 && day % 100 <= 13 ? "th" : ({ 1: "st", 2: "nd", 3: "rd" } as Record<number, string>)[day % 10] ?? "th";
  return `${new Date(y, m, day).toLocaleString("en-US", { month: "short" })} ${day}${sfx}`;
}

const maskAcct = (n: string) => `*****${n.replace(/\D/g, "").slice(-4)}`;

function UserBeneficiaries({ d }: { d: AdminUserDetail }) {
  const toast = useToast();
  const remove = useRemoveUserBeneficiary();
  const [filter, setFilter] = useState<"all" | "active" | "paused">("all");
  const [search, setSearch] = useState("");
  const [picked, setPicked] = useState<Set<string>>(new Set());
  const [viewing, setViewing] = useState<Beneficiary | null>(null);
  const [removing, setRemoving] = useState<Beneficiary | null>(null);
  const next = nextPayDay(d.user.payDay);
  const term = search.trim().toLowerCase();
  const list = d.beneficiaries
    .filter((b) => filter === "all" || (filter === "active" ? b.activeRuleCount > 0 : b.activeRuleCount === 0))
    .filter((b) => !term || [b.nickname, b.accountName, b.bankName, b.category ?? ""].some((x) => x.toLowerCase().includes(term)));

  async function confirmRemove() {
    if (!removing) return;
    try {
      await remove.mutateAsync({ userId: d.user.id, beneficiaryId: removing.id });
      toast.success(`${removing.nickname} removed. ${d.user.fullName} has been told.`);
      setRemoving(null);
    } catch (e) { toast.error(errorMessage(e)); }
  }

  return (
    <>
      <Panel title="All Beneficiary"
        actions={<>
          <DetailSearch value={search} onChange={setSearch} label="Search beneficiaries" />
          <Segmented label="Beneficiary status" value={filter} onChange={setFilter}
            options={[{ value: "all", label: "All" }, { value: "active", label: "Active" }, { value: "paused", label: "Paused" }]} />
        </>}
        footer={`Showing ${list.length} of ${d.beneficiaries.length} activity entries`}>
        {list.length === 0 ? <EmptyState title={d.beneficiaries.length ? "No matching beneficiaries" : "No beneficiaries yet"} /> : (
          <div className="overflow-x-auto">
            <table className={detailTable}>
              <thead className="border-b border-line text-xs text-muted">
                <tr>
                  <th scope="col" className="w-8 pl-3">
                    <input type="checkbox" aria-label="Select all beneficiaries" className="size-3.5 accent-brand-500" checked={list.every((b) => picked.has(b.id))}
                      onChange={(e) => setPicked(e.target.checked ? new Set(list.map((b) => b.id)) : new Set())} />
                  </th>
                  {["Recipient / Entity", "Bank Name", "Account Number", "Category", "Next split"].map((h) => <th key={h} scope="col" className={detailTh}>{h}</th>)}
                  <th scope="col" className={cn(detailTh, "pr-4 text-right")}>Action</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-line">
                {list.map((b) => (
                  <tr key={b.id}>
                    <td className="pl-3">
                      <input type="checkbox" aria-label={`Select ${b.nickname}`} className="size-3.5 accent-brand-500" checked={picked.has(b.id)}
                        onChange={() => setPicked((prev) => { const n = new Set(prev); if (n.has(b.id)) n.delete(b.id); else n.add(b.id); return n; })} />
                    </td>
                    <td className="px-3 py-3 text-ink">{b.nickname}</td>
                    <td className="px-3 py-3 text-ink">{b.bankName}</td>
                    <td className="px-3 py-3 tabular-nums text-ink">{maskAcct(b.accountNumber)}</td>
                    <td className="px-3 py-3"><Tag>{b.category || "Other"}</Tag></td>
                    <td className="px-3 py-3 font-semibold text-ink">{b.activeRuleCount > 0 && next ? next : <span className="font-normal text-muted">Paused</span>}</td>
                    <td className="px-3 py-3 pr-4">
                      <div className="flex justify-end gap-1">
                        <button type="button" aria-label={`View ${b.nickname}`} onClick={() => setViewing(b)}
                          className="rounded-lg p-1.5 text-gray-700 hover:bg-gray-100"><Eye className="size-4" /></button>
                        <button type="button" aria-label={`Remove ${b.nickname}`} onClick={() => setRemoving(b)}
                          className="rounded-lg p-1.5 text-danger-600 hover:bg-red-50"><Trash2 className="size-4" /></button>
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </Panel>

      <Modal open={!!viewing} onClose={() => setViewing(null)} title={viewing?.nickname ?? ""} size="sm">
        {viewing && (
          <dl className="divide-y divide-line text-sm">
            {([
              ["Account name", viewing.accountName], ["Bank", viewing.bankName], ["Account number", maskAcct(viewing.accountNumber)],
              ["Category", viewing.category || "Other"], ["Narration", viewing.narration || "—"],
              ["Active split rules", String(viewing.activeRuleCount)], ["Received so far", naira(viewing.totalReceived)],
              ["Next split", viewing.activeRuleCount > 0 && next ? next : "Paused"], ["Added", formatDate(viewing.createdAt)],
            ] as const).map(([k, v]) => (
              <div key={k} className="flex justify-between gap-4 py-2.5"><dt className="text-muted">{k}</dt><dd className="text-right font-medium text-ink">{v}</dd></div>
            ))}
          </dl>
        )}
      </Modal>

      <ConfirmDialog open={!!removing} onClose={() => setRemoving(null)} onConfirm={confirmRemove} danger loading={remove.isPending}
        title="Remove this beneficiary?" confirmLabel="Remove"
        message={removing && <>
          {removing.nickname} will be removed from {d.user.fullName}'s account.
          {removing.activeRuleCount > 0 && <> {removing.activeRuleCount} split rule(s) that pay them will be paused.</>} {d.user.fullName} will get an email about it.
        </>} />
    </>
  );
}

/** "+234 803 ••• 1928" */
function maskPhone(p: string | null): string {
  if (!p) return "Not added";
  const digits = p.replace(/\D/g, "");
  const local = digits.startsWith("234") ? digits.slice(3) : digits.replace(/^0/, "");
  return local.length >= 7 ? `+234 ${local.slice(0, 3)} ••• ${local.slice(-4)}` : p;
}

const ymd = (iso: string | null) => (iso ? new Intl.DateTimeFormat("en-CA", { timeZone: "Africa/Lagos" }).format(new Date(iso)) : "—");

function InfoCard({ children }: { children: ReactNode }) {
  return <div className="space-y-4 rounded-2xl bg-white p-4 ring-1 ring-black/5">{children}</div>;
}

function Field2({ label, children }: { label: string; children: ReactNode }) {
  return <div><p className="text-xs text-muted">{label}</p><div className="mt-0.5 text-sm font-medium text-ink">{children}</div></div>;
}

function KycRow({ title, submitted, status, by }: { title: string; submitted: string; status: "Approved" | "Rejected" | "Pending" | "Not required"; by?: string }) {
  const tone = status === "Approved" ? "success" : status === "Rejected" ? "failed" : status === "Pending" ? "pending" : "neutral";
  return (
    <li className="flex items-start justify-between gap-3 px-4 py-3">
      <div><p className="text-sm font-medium text-ink">{title}</p><p className="mt-0.5 text-xs text-muted">Submitted: {submitted}</p></div>
      <div className="text-right"><Badge tone={tone}>{status}</Badge>{by && <p className="mt-1 text-xs text-muted">by: {by}</p>}</div>
    </li>
  );
}

function UserProfile({ d }: { d: AdminUserDetail }) {
  const u = d.user;
  const unfreeze = useUnfreezeUser();
  const toast = useToast();
  const [freezeOpen, setFreezeOpen] = useState(false);
  const [copied, setCopied] = useState(false);
  const acct = d.collectionAccount;
  const k = d.kyc;
  const idStatus = k.status === "Verified" ? "Approved" : k.status === "Failed" ? "Rejected" : "Pending";
  const submitted = ymd(k.verifiedAt);

  function copy(text: string) {
    navigator.clipboard?.writeText(text).then(() => { setCopied(true); setTimeout(() => setCopied(false), 1500); })
      .catch(() => toast.error("Couldn't copy. Select the number and copy it yourself."));
  }

  return (
    <div className="grid gap-3 lg:grid-cols-[minmax(0,1fr)_minmax(0,2fr)]">
      <div className="space-y-3 rounded-2xl bg-gray-50 p-3 ring-1 ring-black/5">
        <h3 className="px-1 pt-1 font-medium">Account Details</h3>
        <InfoCard>
          {acct ? <>
            <div className="flex items-start justify-between gap-2">
              <Field2 label="Account Number"><span className="block text-3xl font-semibold tracking-wide tabular-nums">{acct.accountNumber}</span></Field2>
              <button type="button" onClick={() => copy(acct.accountNumber)} aria-label="Copy account number" className="rounded-lg p-1.5 hover:bg-gray-100">
                {copied ? <CheckCircle2 className="size-4 text-success-600" /> : <Copy className="size-4" />}
              </button>
            </div>
            <Field2 label="Account Name">{acct.accountName}</Field2>
            <Field2 label="Bank Name">{acct.bankName} / PaySplit</Field2>
          </> : <p className="text-sm text-muted">No salary account yet. It's created after KYC is verified.</p>}
        </InfoCard>

        <h3 className="px-1 pt-1 font-medium">Other Details</h3>
        <InfoCard>
          <Field2 label="Salary Amount">{u.salaryAmount ? naira(u.salaryAmount) : "Not set"}</Field2>
          <Field2 label="Phone Number">{maskPhone(u.phoneNumber)}</Field2>
          <Field2 label="Government ID / BVN / NIN">{k.idNumberMasked ? `${k.idType ? `${k.idType} ` : ""}${k.idNumberMasked}` : "Not submitted"}</Field2>
        </InfoCard>
      </div>

      <div className="space-y-3">
        <div className="rounded-2xl bg-gray-50 p-3 ring-1 ring-black/5">
          <h3 className="px-1 pb-3 pt-1 font-medium">KYC Verification Checklist:</h3>
          <ul className="divide-y divide-line rounded-2xl bg-white ring-1 ring-black/5">
            <KycRow title="Biometric Selfie" submitted={u.kycLiveness ? submitted : "—"}
              status={u.kycLiveness ? (k.status === "Verified" ? "Approved" : "Pending") : "Not required"}
              by={u.kycLiveness && k.status === "Verified" ? "Automated Liveness AI" : undefined} />
            <KycRow title={k.idType ?? "BVN / NIN"} submitted={k.status === "NotStarted" ? "—" : submitted}
              status={k.status === "NotStarted" ? "Pending" : idStatus} />
          </ul>
          {k.lastFailureReason && <p className="px-1 pt-2 text-xs text-danger-600">Last failure: {k.lastFailureReason}</p>}
        </div>

        <div className="flex flex-wrap items-center justify-between gap-3 rounded-2xl bg-white p-4 ring-1 ring-black/5">
          <p className="max-w-md text-xs text-muted">
            {u.isFrozen ? `Frozen${d.frozenReason ? `: ${d.frozenReason}` : "."}` : "Freezing signs them out everywhere and stops their splits. Money already sent isn't affected."}
          </p>
          {u.isFrozen ? (
            <Button icon={<Sun className="size-4" />} loading={unfreeze.isPending} onClick={() => unfreeze.mutate(u.id, {
              onSuccess: () => toast.success(`${u.fullName} is active again.`), onError: (e) => toast.error(errorMessage(e)),
            })}>Unfreeze account</Button>
          ) : (
            <Button variant="danger" icon={<Snowflake className="size-4" />} onClick={() => setFreezeOpen(true)}>Freeze account</Button>
          )}
        </div>
      </div>
      <FreezeModal open={freezeOpen} onClose={() => setFreezeOpen(false)} userId={u.id} name={u.fullName} />
    </div>
  );
}

function FreezeModal({ open, onClose, userId, name }: { open: boolean; onClose: () => void; userId: string; name: string }) {
  const freeze = useFreezeUser();
  const toast = useToast();
  const [reason, setReason] = useState("");
  const [error, setError] = useState<string | null>(null);
  useEffect(() => { if (open) { setReason(""); setError(null); } }, [open]);

  async function submit(e: SyntheticEvent) {
    e.preventDefault();
    if (reason.trim().length < 5) return setError("Give a short reason. It goes in the audit log.");
    try {
      await freeze.mutateAsync({ id: userId, reason: reason.trim() });
      toast.success(`${name}'s account is frozen.`);
      onClose();
    } catch (err) { setError(errorMessage(err)); }
  }

  return (
    <Modal open={open} onClose={onClose} title={`Freeze ${name}?`} size="sm"
      description="They'll be signed out everywhere, can't sign in, and no splits will run. Money already sent isn't affected.">
      <form onSubmit={submit} className="space-y-4 pt-2">
        {error && <Alert>{error}</Alert>}
        <Input label="Reason" required value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} placeholder="e.g. Suspected fraud, under investigation" />
        <Button type="submit" variant="danger" block loading={freeze.isPending}>Freeze account</Button>
      </form>
    </Modal>
  );
}

function SimpleTable({ head, rows }: { head: string[]; rows: ReactNode[][] }) {
  return (
    <div className="overflow-x-auto">
      <table className="w-full min-w-[640px] text-left text-sm">
        <thead className="border-b border-line text-xs text-muted"><tr>{head.map((h) => <th key={h} scope="col" className="px-4 py-3 font-medium">{h}</th>)}</tr></thead>
        <tbody className="divide-y divide-line">
          {rows.map((r, i) => <tr key={i}>{r.map((c, j) => <td key={j} className="px-4 py-3">{c}</td>)}</tr>)}
        </tbody>
      </table>
    </div>
  );
}

// =====================================================================
// Transfers
// =====================================================================

const TRANSFER_FILTERS: { value: TransferStatus | "open"; label: string }[] = [
  { value: "open", label: "Not yet successful" },
  { value: "NeedsReview", label: "Under review" },
  { value: "Failed", label: "Failed" },
  { value: "Processing", label: "Processing" },
  { value: "AwaitingAuthorization", label: "Awaiting OTP" },
  { value: "Pending", label: "Pending" },
  { value: "Reversed", label: "Reversed" },
  { value: "Succeeded", label: "Successful" },
];

export function AdminTransfersPage() {
  const [params] = useSearchParams();
  const initial = params.get("status") as TransferStatus | null;
  const [status, setStatus] = useState<TransferStatus | "open">(initial ?? "open");
  const [page, setPage] = useState(1);
  const [resolving, setResolving] = useState<AdminTransfer | null>(null);
  const q = useAdminTransfers(status, page);
  const recheck = useRecheckTransfer();
  const toast = useToast();

  return (
    <div>
      <PageHeader title="Transfers" crumbs={[{ label: "Admin", to: "/admin" }, { label: "Transfers" }]} />
      <Alert tone="info">
        Transfers are sent and re-checked automatically. Use <b>Recheck</b> to ask Monnify now. <b>Resolve</b> is only for transfers under review:
        check the Monnify dashboard first. If Monnify gives a definite answer, it always wins over your choice.
      </Alert>
      <Panel className="mt-6" title="Transfers"
        actions={<Select aria-label="Filter by status" value={status} onChange={(e) => { setStatus(e.target.value as TransferStatus | "open"); setPage(1); }} className="h-9 w-56 text-sm">
          {TRANSFER_FILTERS.map((f) => <option key={f.value} value={f.value}>{f.label}</option>)}
        </Select>}
        footer={q.data && (
          <div className="flex flex-wrap items-center justify-between gap-2">
            <span>{q.data.totalCount.toLocaleString()} transfer(s)</span>
            <Pagination page={page} totalPages={q.data.totalPages} onChange={setPage} />
          </div>
        )}>
        {q.isLoading ? <SkeletonRows rows={6} /> : q.isError ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data?.items.length ? (
          <EmptyState icon={<CheckCircle2 className="size-6" />} title="Nothing here" message="No transfers match this filter." />
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[1000px] text-left text-sm">
              <thead className="border-b border-line text-xs text-muted">
                <tr>{["User", "Recipient", "Amount", "Status", "Provider ref / status", "Attempts", "Last checked", "Created", ""].map((h, i) =>
                  <th key={i} scope="col" className="px-4 py-3 font-medium">{h}</th>)}</tr>
              </thead>
              <tbody className="divide-y divide-line">
                {q.data.items.map((a) => {
                  const t = a.transfer;
                  const final = ["Succeeded", "Failed", "Reversed"].includes(t.status);
                  return (
                    <tr key={t.id} className="align-top">
                      <td className="px-4 py-3"><Link to={`/admin/users/${a.userId}`} className="font-medium text-brand-600 hover:underline">{a.userName}</Link></td>
                      <td className="px-4 py-3">{t.destinationAccountName}<p className="text-xs text-muted">{t.destinationBankName} {t.destinationAccountNumber}</p></td>
                      <td className="px-4 py-3 font-medium tabular-nums">{naira(t.amount)}</td>
                      <td className="px-4 py-3">
                        <StatusBadge status={t.statusLabel} />
                        {t.lastError && <p className="mt-1 max-w-[220px] text-xs text-muted">{t.lastError}</p>}
                      </td>
                      <td className="px-4 py-3"><span className="font-mono text-xs">{a.providerReference}</span><p className="text-xs text-muted">{a.providerStatus ?? "—"}</p></td>
                      <td className="px-4 py-3">{t.attemptNumber} <span className="text-xs text-muted">({a.sendCount} sends)</span></td>
                      <td className="whitespace-nowrap px-4 py-3 text-gray-700">{a.lastCheckedAt ? timeAgo(a.lastCheckedAt) : "—"}</td>
                      <td className="whitespace-nowrap px-4 py-3 text-gray-700">{formatDate(t.createdAt, "datetime")}</td>
                      <td className="px-4 py-3">
                        <div className="flex justify-end gap-2">
                          {!final && (
                            <Button size="sm" variant="secondary" icon={<RefreshCw className="size-3.5" />} disabled={recheck.isPending}
                              onClick={() => recheck.mutate(t.id, { onSuccess: () => toast.success("Checked with Monnify."), onError: (e) => toast.error(errorMessage(e)) })}>
                              Recheck
                            </Button>
                          )}
                          {t.status === "NeedsReview" && <Button size="sm" onClick={() => setResolving(a)}>Resolve</Button>}
                        </div>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </Panel>
      <ResolveModal transfer={resolving} onClose={() => setResolving(null)} />
    </div>
  );
}

function ResolveModal({ transfer, onClose }: { transfer: AdminTransfer | null; onClose: () => void }) {
  const resolve = useResolveTransfer();
  const toast = useToast();
  const [outcome, setOutcome] = useState<"Succeeded" | "Failed" | "">("");
  const [note, setNote] = useState("");
  const [error, setError] = useState<string | null>(null);
  useEffect(() => { if (transfer) { setOutcome(""); setNote(""); setError(null); } }, [transfer]);

  async function submit(e: SyntheticEvent) {
    e.preventDefault();
    if (!transfer) return;
    if (!outcome) return setError("Choose what the Monnify dashboard shows.");
    if (note.trim().length < 5) return setError("Add a note for the audit log.");
    try {
      await resolve.mutateAsync({ id: transfer.transfer.id, outcome, note: note.trim() });
      toast.success(outcome === "Succeeded" ? "Marked successful." : "Marked failed. The money is back in the user's account.");
      onClose();
    } catch (err) { setError(errorMessage(err)); }
  }

  return (
    <Modal open={!!transfer} onClose={onClose} title="Resolve transfer" size="sm"
      description={transfer ? `${naira(transfer.transfer.amount)} to ${transfer.transfer.destinationAccountName} · ref ${transfer.providerReference}` : undefined}>
      <form onSubmit={submit} className="space-y-4 pt-2">
        {error && <Alert>{error}</Alert>}
        <fieldset>
          <legend className="mb-2 text-sm font-medium text-gray-700">What does the Monnify dashboard show?</legend>
          <div className="grid gap-2">
            {([["Succeeded", "The money reached the recipient"], ["Failed", "It failed. Refund the user's collection account"]] as const).map(([v, label]) => (
              <label key={v} className={cn("flex cursor-pointer items-center gap-3 rounded-xl border p-3 text-sm", outcome === v ? "border-ink" : "border-line")}>
                <input type="radio" name="outcome" value={v} checked={outcome === v} onChange={() => setOutcome(v)} className="accent-brand-500" />
                <span><b>{v}</b> · {label}</span>
              </label>
            ))}
          </div>
        </fieldset>
        <Input label="Note" required value={note} onChange={(e) => setNote(e.target.value)} maxLength={500} placeholder="e.g. Confirmed on Monnify dashboard, session ID …" />
        <Button type="submit" block loading={resolve.isPending}>Resolve</Button>
      </form>
    </Modal>
  );
}

// =====================================================================
// System health
// =====================================================================

/** One-click check that the email (SMTP) settings work. */
function EmailCheck() {
  const test = useTestEmail();
  const r = test.data;
  return (
    <Card className="p-6">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h2 className="font-semibold">Email</h2>
          <p className="mt-1 max-w-2xl text-sm text-muted">
            Sends one test email to you right now. Use it after changing the SMTP settings.
          </p>
        </div>
        <Button variant="secondary" icon={<Mail className="size-4" />} loading={test.isPending} onClick={() => test.mutate()}>Send test email</Button>
      </div>
      {test.isError && <div className="mt-4"><Alert>{errorMessage(test.error)}</Alert></div>}
      {r && (r.sent ? (
        <div className={cn("mt-4 flex items-start gap-2 rounded-xl px-4 py-3 text-sm font-medium",
          r.message ? "bg-warning-50 text-warning-600" : "bg-success-50 text-success-600")}>
          <CheckCircle2 className="mt-0.5 size-5 shrink-0" aria-hidden />
          <span>{r.message ?? `Sent to ${r.to}. Check your inbox, and the spam folder too.`}</span>
        </div>
      ) : (
        <div className="mt-4"><Alert>Couldn't send ({r.mode} mode). The mail server said: {r.message}</Alert></div>
      ))}
    </Card>
  );
}

export function AdminSystemPage() {
  const ledger = useLedgerAudit();
  const [unprocessed, setUnprocessed] = useState<"all" | "unprocessed">("unprocessed");
  const [page, setPage] = useState(1);
  const hooks = useAdminWebhooks(unprocessed === "unprocessed", page);
  const retry = useRetryWebhook();
  const toast = useToast();

  return (
    <div className="space-y-6">
      <PageHeader title="System Health" crumbs={[{ label: "Admin", to: "/admin" }, { label: "System" }]} />

      <EmailCheck />

      <Card className="p-6">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <div>
            <h2 className="font-semibold">Ledger audit</h2>
            <p className="mt-1 max-w-2xl text-sm text-muted">
              Rebuilds every account balance from its entries and checks that all balances add up to zero. If this passes, no money has been created or lost.
            </p>
          </div>
          <Button variant="secondary" icon={<RefreshCw className="size-4" />} loading={ledger.isFetching} onClick={() => ledger.refetch()}>Run again</Button>
        </div>
        {ledger.isLoading ? <Skeleton className="mt-4 h-16" /> : ledger.isError ? <ErrorState error={ledger.error} /> : ledger.data && (
          ledger.data.isHealthy ? (
            <div className="mt-4 flex items-center gap-2 rounded-xl bg-success-50 px-4 py-3 text-sm font-medium text-success-600">
              <CheckCircle2 className="size-5" aria-hidden /> Healthy. Every balance matches its entries, and the ledger sums to {naira(ledger.data.totalOfAllBalances)}.
            </div>
          ) : (
            <div className="mt-4 space-y-3">
              <Alert>Problem found. Ledger total is {naira(ledger.data.totalOfAllBalances)} (should be ₦0), with {ledger.data.mismatches.length} mismatched account(s).</Alert>
              {ledger.data.mismatches.length > 0 && (
                <SimpleTable head={["Account", "Cached balance", "Sum of entries"]}
                  rows={ledger.data.mismatches.map((m) => [m.name, naira(m.cachedBalance), naira(m.entrySum)])} />
              )}
            </div>
          )
        )}
      </Card>

      <Panel title="Webhooks"
        actions={<Segmented label="Webhook filter" value={unprocessed} onChange={(v) => { setUnprocessed(v); setPage(1); }}
          options={[{ value: "unprocessed", label: "Not processed" }, { value: "all", label: "All" }]} />}
        footer={hooks.data && hooks.data.totalPages > 1 && <div className="flex justify-end"><Pagination page={page} totalPages={hooks.data.totalPages} onChange={setPage} /></div>}>
        {hooks.isLoading ? <SkeletonRows /> : hooks.isError ? <ErrorState error={hooks.error} onRetry={() => hooks.refetch()} /> : !hooks.data?.items.length ? (
          <EmptyState icon={<CheckCircle2 className="size-6" />} title={unprocessed === "unprocessed" ? "No backlog" : "No webhooks yet"}
            message={unprocessed === "unprocessed" ? "Every webhook from Monnify has been processed." : undefined} />
        ) : (
          <SimpleTable head={["Received", "Event", "Key", "Signed", "Attempts", "Processed", "Last error", ""]}
            rows={hooks.data.items.map((w) => [
              formatDate(w.receivedAt, "datetime"), <Tag key="e">{w.eventType}</Tag>, <span key="k" className="font-mono text-xs">{w.eventKey}</span>,
              w.signatureValid ? "Yes" : "No (sandbox)", w.attempts, w.processedAt ? timeAgo(w.processedAt) : <Badge key="p" tone="pending">Pending</Badge>,
              <span key="l" className="text-xs text-muted">{w.lastError ?? "—"}</span>,
              !w.processedAt ? (
                <Button key="r" size="sm" variant="secondary" disabled={retry.isPending}
                  onClick={() => retry.mutate(w.id, { onSuccess: () => toast.success("Queued for retry."), onError: (e) => toast.error(errorMessage(e)) })}>Retry</Button>
              ) : null,
            ])} />
        )}
      </Panel>
    </div>
  );
}

// =====================================================================
// Audit log
// =====================================================================

export function AdminAuditPage() {
  const [page, setPage] = useState(1);
  const q = useAdminAudit(page);
  return (
    <div>
      <PageHeader title="Audit Log" crumbs={[{ label: "Admin", to: "/admin" }, { label: "Audit log" }]} />
      <Panel title="Admin actions"
        footer={q.data && q.data.totalPages > 1 && <div className="flex justify-end"><Pagination page={page} totalPages={q.data.totalPages} onChange={setPage} /></div>}>
        {q.isLoading ? <SkeletonRows /> : q.isError ? <ErrorState error={q.error} onRetry={() => q.refetch()} /> : !q.data?.items.length ? (
          <EmptyState title="No admin actions yet" message="Freezes, transfer resolutions and retries are recorded here." />
        ) : (
          <SimpleTable head={["When", "Admin", "Action", "Target", "Details"]}
            rows={q.data.items.map((a) => [
              formatDate(a.createdAt, "datetime"), a.adminEmail, <Tag key="a">{a.action}</Tag>,
              a.targetType === "User" && a.targetId ? <Link key="t" to={`/admin/users/${a.targetId}`} className="text-brand-600 hover:underline">User</Link> : a.targetType,
              <span key="d" className="text-gray-700">{a.details ?? "—"}</span>,
            ])} />
        )}
      </Panel>
    </div>
  );
}

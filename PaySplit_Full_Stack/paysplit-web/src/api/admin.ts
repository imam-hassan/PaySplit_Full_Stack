import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, download } from "./client";
import type {
  Beneficiary, CashFlowPoint, CollectionAccount, Guid, IsoDate, Kobo, KycStatus, KycStatusDto, Paged, SplitRule,
  SplitRunSummary, Transaction, TransactionFilter, Transfer, TransferStatus, Wallet,
} from "./types";

// ---------- Types (mirror PaySplit.Api/Contracts, admin section) ----------

export interface AdminActivity {
  id: Guid; reference: string; userId: Guid; userName: string; typeLabel: string; description: string;
  amount: Kobo; status: string; createdAt: IsoDate;
}

export interface AdminOverview {
  totalUsers: number; verifiedUsers: number; frozenUsers: number; newUsersThisMonth: number;
  totalInflow: Kobo; totalPaidOut: Kobo; totalInSavings: Kobo; totalInCollection: Kobo; totalInTransit: Kobo;
  transfersPending: number; transfersFailed: number; transfersNeedingReview: number; webhooksBacklog: number;
  ledgerHealthy: boolean;
  monthlySeries: CashFlowPoint[];
  recentActivity: AdminActivity[];
  /** People who have received at least one salary payment. */
  usersPaid: number;
  recentPayIns: AdminPayIn[] | null;
}

export interface AdminPayIn {
  id: Guid; userId: Guid; userName: string; userEmail: string; payId: string; status: string; amount: Kobo; createdAt: IsoDate;
}

/** Receipt PDF for any user's transaction. */
export const downloadAdminReceipt = (id: string) => download(`/api/admin/transactions/${id}/receipt`, `paysplit-receipt-${id}.pdf`);

export interface AdminUserRow {
  id: Guid; fullName: string; email: string; phoneNumber: string | null; kycStatus: KycStatus; isFrozen: boolean;
  accountNumber: string | null; balance: Kobo; savingsTotal: Kobo; activeRules: number; createdAt: IsoDate; lastLoginAt: IsoDate | null;
  bankName: string | null; kycIdType: "BVN" | "NIN" | null; kycLiveness: boolean;
  totalPaid: Kobo; payDay: number | null; salaryAmount: Kobo | null; paidThisMonth: boolean;
}

export interface AdminUserDetail {
  user: AdminUserRow; legalName: string | null; frozenReason: string | null; frozenAt: IsoDate | null;
  kyc: KycStatusDto; collectionAccount: CollectionAccount | null; pendingOutgoing: Kobo;
  wallets: Wallet[]; beneficiaries: Beneficiary[]; rules: SplitRule[];
  recentSplits: SplitRunSummary[]; recentTransactions: Transaction[];
  totalReceived: Kobo; totalPaidOut: Kobo;
  avatarVersion: number | null;
}

export interface AdminTransfer {
  transfer: Transfer; userId: Guid; userName: string; providerReference: string; providerStatus: string | null;
  sendCount: number; nextActionAt: IsoDate; lastCheckedAt: IsoDate | null;
}

export interface AdminWebhook {
  id: Guid; provider: string; eventType: string; eventKey: string; signatureValid: boolean;
  receivedAt: IsoDate; processedAt: IsoDate | null; attempts: number; lastError: string | null;
}

export interface AdminAudit { id: Guid; adminEmail: string; action: string; targetType: string; targetId: Guid | null; details: string | null; createdAt: IsoDate; }

export interface LedgerAudit {
  totalOfAllBalances: Kobo;
  mismatches: { accountId: Guid; name: string; cachedBalance: Kobo; entrySum: Kobo }[];
  isHealthy: boolean;
}

// ---------- Hooks ----------

export const adminKeys = {
  overview: (months: number) => ["admin", "overview", months] as const,
  users: (q: object) => ["admin", "users", q] as const,
  user: (id: string) => ["admin", "user", id] as const,
  userTx: (id: string, page: number, f: TransactionFilter) => ["admin", "user", id, "tx", page, f] as const,
  transfers: (status: string, page: number) => ["admin", "transfers", status, page] as const,
  webhooks: (unprocessed: boolean, page: number) => ["admin", "webhooks", unprocessed, page] as const,
  audit: (page: number) => ["admin", "audit", page] as const,
  ledger: ["admin", "ledger"] as const,
  all: ["admin"] as const,
};

export const useAdminOverview = (months = 6) =>
  useQuery({ queryKey: adminKeys.overview(months), queryFn: () => api<AdminOverview>("/api/admin/overview", { query: { months } }), refetchInterval: 60_000 });

export interface UserQuery { search?: string; kyc?: KycStatus; frozen?: boolean; verified?: boolean; page: number }

export const useAdminUsers = (q: UserQuery) =>
  useQuery({
    queryKey: adminKeys.users(q),
    queryFn: () => api<Paged<AdminUserRow>>("/api/admin/users", { query: { ...q, pageSize: 20 } }),
    placeholderData: keepPreviousData,
  });

export const useAdminUser = (id: string) =>
  useQuery({ queryKey: adminKeys.user(id), queryFn: () => api<AdminUserDetail>(`/api/admin/users/${id}`) });

export const useAdminTransfers = (status: TransferStatus | "open", page: number) =>
  useQuery({
    queryKey: adminKeys.transfers(status, page),
    queryFn: () => api<Paged<AdminTransfer>>("/api/admin/transfers", { query: { status: status === "open" ? undefined : status, page, pageSize: 20 } }),
    placeholderData: keepPreviousData,
    refetchInterval: 20_000,
  });

export const useLedgerAudit = () => useQuery({ queryKey: adminKeys.ledger, queryFn: () => api<LedgerAudit>("/api/admin/ledger/audit") });

export const useAdminWebhooks = (unprocessedOnly: boolean, page: number) =>
  useQuery({
    queryKey: adminKeys.webhooks(unprocessedOnly, page),
    queryFn: () => api<Paged<AdminWebhook>>("/api/admin/webhooks", { query: { unprocessedOnly, page, pageSize: 20 } }),
    placeholderData: keepPreviousData,
  });

export const useAdminAudit = (page: number) =>
  useQuery({
    queryKey: adminKeys.audit(page),
    queryFn: () => api<Paged<AdminAudit>>("/api/admin/audit-log", { query: { page, pageSize: 25 } }),
    placeholderData: keepPreviousData,
  });

function useAdminMutation<TArgs, TResult>(fn: (args: TArgs) => Promise<TResult>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => qc.invalidateQueries({ queryKey: adminKeys.all }) });
}

/** One employee's activity, paged (e.g. category "wallets" for the Wallets tab). */
export const useAdminUserTransactions = (id: string, page: number, filter: TransactionFilter, pageSize = 10) =>
  useQuery({
    queryKey: adminKeys.userTx(id, page, filter),
    queryFn: () => api<Paged<Transaction>>(`/api/admin/users/${id}/transactions`,
      { query: { page, pageSize, ...(filter as Record<string, string | undefined>) } }),
    placeholderData: keepPreviousData,
  });

export const useRemoveUserBeneficiary = () =>
  useAdminMutation(({ userId, beneficiaryId }: { userId: string; beneficiaryId: string }) =>
    api<void>(`/api/admin/users/${userId}/beneficiaries/${beneficiaryId}`, { method: "DELETE" }));

export interface TestEmailResult { sent: boolean; mode: string; to: string; message: string | null }

/** Sends one email right now to the signed-in admin, to check SMTP settings. */
export const useTestEmail = () =>
  useMutation({ mutationFn: () => api<TestEmailResult>("/api/admin/system/test-email", { method: "POST" }) });

export const useFreezeUser = () =>
  useAdminMutation(({ id, reason }: { id: string; reason: string }) =>
    api<void>(`/api/admin/users/${id}/freeze`, { method: "POST", body: { reason } }));

export const useUnfreezeUser = () =>
  useAdminMutation((id: string) => api<void>(`/api/admin/users/${id}/unfreeze`, { method: "POST" }));

export const useRecheckTransfer = () =>
  useAdminMutation((id: string) => api<void>(`/api/admin/transfers/${id}/recheck`, { method: "POST" }));

export const useResolveTransfer = () =>
  useAdminMutation(({ id, outcome, note }: { id: string; outcome: "Succeeded" | "Failed"; note: string }) =>
    api<void>(`/api/admin/transfers/${id}/resolve`, { method: "POST", body: { outcome, note } }));

export const useRetryWebhook = () =>
  useAdminMutation((id: string) => api<void>(`/api/admin/webhooks/${id}/retry`, { method: "POST" }));

/** Employer pays one employee's salary. The key makes a double click pay only once. */
export const usePaySalary = () =>
  useAdminMutation(({ id, amountKobo, key }: { id: string; amountKobo: Kobo; key: string }) =>
    api<{ status: "Recorded" | "Sent"; reference: string; amount: Kobo }>(`/api/admin/users/${id}/pay-salary`,
      { method: "POST", body: { amountKobo }, headers: { "Idempotency-Key": key } }));

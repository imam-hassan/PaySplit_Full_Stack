import { useMutation, useQuery, useQueryClient, keepPreviousData } from "@tanstack/react-query";
import { api, download } from "./client";
import type {
  Analytics, AppNotification, Bank, Kobo, Beneficiary, CollectionAccount, Dashboard, KycIdType, KycStatusDto, KycVerifyResponse,
  Paged, ResolvedAccount, RulesOverview, RunSplitResponse, SplitPreview, SplitRule, SplitRuleRequest, SplitRunDetail,
  SplitRunSummary, SplitSettings, Transaction, TransactionDetail, TransactionFilter, UpcomingSplit, User, Wallet,
  WalletOptions, WalletRequest,
} from "./types";

/** One place for cache keys, so mutations can refresh exactly what changed. */
export const keys = {
  me: ["me"] as const,
  dashboard: ["dashboard"] as const,
  kyc: ["kyc"] as const,
  account: ["collection-account"] as const,
  banks: ["banks"] as const,
  beneficiaries: ["beneficiaries"] as const,
  wallets: ["wallets"] as const,
  walletOptions: ["wallet-options"] as const,
  rules: (status?: string) => ["rules", status ?? "all"] as const,
  rulesAll: ["rules"] as const,
  rulesOverview: ["rules-overview"] as const,
  preview: (income?: number) => ["preview", income ?? "baseline"] as const,
  settings: ["split-settings"] as const,
  splits: (page: number) => ["splits", page] as const,
  splitsAll: ["splits"] as const,
  split: (id: string) => ["split", id] as const,
  upcoming: ["upcoming"] as const,
  transactions: (page: number, f: TransactionFilter) => ["transactions", page, f] as const,
  transactionsAll: ["transactions"] as const,
  transaction: (id: string) => ["transaction", id] as const,
  analytics: (from?: string, to?: string, groupBy?: string) => ["analytics", from, to, groupBy] as const,
  notifications: (page: number, unreadOnly: boolean) => ["notifications", page, unreadOnly] as const,
  notificationsAll: ["notifications"] as const,
  unread: ["unread-count"] as const,
};

/** After anything that moves money, these screens may change. */
const MONEY_KEYS = [keys.dashboard, keys.splitsAll, keys.transactionsAll, keys.wallets, keys.upcoming, keys.rulesAll,
  keys.rulesOverview, keys.notificationsAll, keys.unread];

function useInvalidate() {
  const qc = useQueryClient();
  return (...groups: ReadonlyArray<readonly unknown[]>) =>
    Promise.all(groups.map((k) => qc.invalidateQueries({ queryKey: k as unknown[] })));
}

// ---------- Account ----------

export const useMe = () => useQuery({ queryKey: keys.me, queryFn: () => api<User>("/api/me") });

export function useUpdateProfile() {
  const inv = useInvalidate();
  return useMutation({
    mutationFn: (body: { firstName: string; lastName: string; phoneNumber: string | null }) => api<User>("/api/me", { method: "PUT", body }),
    onSuccess: () => inv(keys.me, keys.dashboard),
  });
}

export interface NotificationPreferences { emailSalaryAlerts: boolean; emailSplitAlerts: boolean; emailAccountAlerts: boolean; }

export const useNotificationPreferences = () =>
  useQuery({ queryKey: ["notification-preferences"], queryFn: () => api<NotificationPreferences>("/api/me/notification-preferences") });

export function useSaveNotificationPreferences() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (body: NotificationPreferences) => api<NotificationPreferences>("/api/me/notification-preferences", { method: "PUT", body }),
    onSuccess: (data) => qc.setQueryData(["notification-preferences"], data),
  });
}

export const useChangePassword = () =>
  useMutation({
    mutationFn: (body: { currentPassword: string; newPassword: string }) =>
      api<void>("/api/me/change-password", { method: "POST", body }),
  });

export const useDashboard = () =>
  useQuery({ queryKey: keys.dashboard, queryFn: () => api<Dashboard>("/api/dashboard"), refetchInterval: 30_000 });

// ---------- KYC & collection account ----------

export const useKyc = () => useQuery({ queryKey: keys.kyc, queryFn: () => api<KycStatusDto>("/api/kyc") });

export function useVerifyKyc() {
  const inv = useInvalidate();
  return useMutation({
    mutationFn: (body: { idType: KycIdType; idNumber: string; selfieImage?: string }) =>
      api<KycVerifyResponse>("/api/kyc/verify", { method: "POST", body }),
    onSuccess: () => inv(keys.kyc, keys.me, keys.dashboard, keys.account),
  });
}

export const useCollectionAccount = (enabled = true) =>
  useQuery({
    queryKey: keys.account,
    queryFn: () => api<CollectionAccount>("/api/collection-account"),
    enabled,
    retry: false,
  });

export function useCreateCollectionAccount() {
  const inv = useInvalidate();
  return useMutation({
    mutationFn: () => api<CollectionAccount>("/api/collection-account", { method: "POST" }),
    onSuccess: () => inv(keys.account, keys.dashboard, keys.me),
  });
}

/** Development-only test helper. The server says whether it's switched on. */
export function useDevStatus() {
  return useQuery({
    queryKey: ["dev-status"],
    queryFn: () => api<{ simulatePayIns: boolean }>("/api/dev/status"),
    staleTime: Infinity,
    retry: false,
  });
}

export function useSimulatePayIn() {
  const inv = useInvalidate();
  return useMutation({
    mutationFn: (body: { amountKobo: number; senderName?: string }) =>
      api<{ reference: string; amount: number }>("/api/dev/simulate-payin", { method: "POST", body }),
    onSuccess: () => inv(...MONEY_KEYS),
  });
}

export function useSyncPayments() {
  const inv = useInvalidate();
  return useMutation({
    mutationFn: () => api<{ checkedCount: number; newPayIns: number }>("/api/collection-account/sync", { method: "POST" }),
    onSuccess: () => inv(...MONEY_KEYS),
  });
}

// ---------- Banks & beneficiaries ----------

export const useBanks = () =>
  useQuery({ queryKey: keys.banks, queryFn: () => api<Bank[]>("/api/banks"), staleTime: 12 * 60 * 60 * 1000 });

export const resolveAccount = (accountNumber: string, bankCode: string, signal?: AbortSignal) =>
  api<ResolvedAccount>("/api/beneficiaries/resolve", { query: { accountNumber, bankCode }, signal });

export const useBeneficiaries = () =>
  useQuery({ queryKey: keys.beneficiaries, queryFn: () => api<Beneficiary[]>("/api/beneficiaries") });

export function useCreateBeneficiary() {
  const inv = useInvalidate();
  return useMutation({
    mutationFn: (body: { nickname: string; accountNumber: string; bankCode: string; category?: string; narration?: string | null }) =>
      api<Beneficiary>("/api/beneficiaries", { method: "POST", body }),
    onSuccess: () => inv(keys.beneficiaries, keys.dashboard),
  });
}

export function useRenameBeneficiary() {
  const inv = useInvalidate();
  return useMutation({
    mutationFn: ({ id, nickname }: { id: string; nickname: string }) =>
      api<Beneficiary>(`/api/beneficiaries/${id}`, { method: "PUT", body: { nickname } }),
    onSuccess: () => inv(keys.beneficiaries, keys.rulesAll),
  });
}

export function useDeleteBeneficiary() {
  const inv = useInvalidate();
  return useMutation({
    mutationFn: (id: string) => api<void>(`/api/beneficiaries/${id}`, { method: "DELETE" }),
    onSuccess: () => inv(keys.beneficiaries, keys.rulesAll, keys.rulesOverview, keys.dashboard),
  });
}

// ---------- Wallets ----------

export const useWallets = () => useQuery({ queryKey: keys.wallets, queryFn: () => api<Wallet[]>("/api/savings") });

export const useWallet = (id: string) =>
  useQuery({ queryKey: [...keys.wallets, id], queryFn: () => api<Wallet>(`/api/savings/${id}`) });

/** Totals for the wallet page, straight from the ledger. */
export const useWalletSummary = (id: string) =>
  useQuery({ queryKey: [...keys.wallets, id, "summary"], queryFn: () => api<{ totalAllocated: Kobo; totalMovedBack: Kobo }>(`/api/savings/${id}/summary`) });

export const useWalletOptions = () =>
  useQuery({ queryKey: keys.walletOptions, queryFn: () => api<WalletOptions>("/api/savings/options"), staleTime: Infinity });

export function useSaveWallet() {
  const inv = useInvalidate();
  return useMutation({
    mutationFn: ({ id, body }: { id?: string; body: WalletRequest }) =>
      id ? api<Wallet>(`/api/savings/${id}`, { method: "PUT", body }) : api<Wallet>("/api/savings", { method: "POST", body }),
    onSuccess: () => inv(keys.wallets, keys.dashboard, keys.rulesAll),
  });
}

export function useArchiveWallet() {
  const inv = useInvalidate();
  return useMutation({
    mutationFn: (id: string) => api<void>(`/api/savings/${id}`, { method: "DELETE" }),
    onSuccess: () => inv(keys.wallets, keys.dashboard, keys.rulesAll, keys.rulesOverview),
  });
}

export function useWithdrawSavings() {
  const inv = useInvalidate();
  return useMutation({
    mutationFn: ({ id, amount, key }: { id: string; amount: number; key: string }) =>
      api<Wallet>(`/api/savings/${id}/withdraw`, { method: "POST", body: { amount }, headers: { "Idempotency-Key": key } }),
    onSuccess: () => inv(...MONEY_KEYS),
  });
}

// ---------- Rules & settings ----------

export const useRules = (status?: "active" | "paused") =>
  useQuery({ queryKey: keys.rules(status), queryFn: () => api<SplitRule[]>("/api/split-rules", { query: { status } }) });

export const useRulesOverview = () =>
  useQuery({ queryKey: keys.rulesOverview, queryFn: () => api<RulesOverview>("/api/split-rules/overview") });

export const usePreview = (income?: number) =>
  useQuery({
    queryKey: keys.preview(income),
    queryFn: () => api<SplitPreview>("/api/split-rules/preview", { query: { income } }),
    placeholderData: keepPreviousData,
  });

export function useSaveRule() {
  const inv = useInvalidate();
  return useMutation({
    mutationFn: ({ id, body }: { id?: string; body: SplitRuleRequest }) =>
      id ? api<SplitRule>(`/api/split-rules/${id}`, { method: "PUT", body }) : api<SplitRule>("/api/split-rules", { method: "POST", body }),
    onSuccess: () => inv(keys.rulesAll, keys.rulesOverview, keys.dashboard, keys.upcoming, ["preview"]),
  });
}

export function useToggleRule() {
  const inv = useInvalidate();
  return useMutation({
    mutationFn: ({ id, active }: { id: string; active: boolean }) =>
      api<SplitRule>(`/api/split-rules/${id}/${active ? "resume" : "pause"}`, { method: "POST" }),
    onSuccess: () => inv(keys.rulesAll, keys.rulesOverview, keys.dashboard, ["preview"]),
  });
}

export function useDeleteRule() {
  const inv = useInvalidate();
  return useMutation({
    mutationFn: (id: string) => api<void>(`/api/split-rules/${id}`, { method: "DELETE" }),
    onSuccess: () => inv(keys.rulesAll, keys.rulesOverview, keys.dashboard, ["preview"]),
  });
}

export const useSettings = () => useQuery({ queryKey: keys.settings, queryFn: () => api<SplitSettings>("/api/split-settings") });

export function useSaveSettings() {
  const inv = useInvalidate();
  return useMutation({
    mutationFn: (body: SplitSettings) => api<SplitSettings>("/api/split-settings", { method: "PUT", body }),
    onSuccess: () => inv(keys.settings, keys.dashboard, keys.rulesOverview, keys.upcoming, ["preview"]),
  });
}

// ---------- Splits ----------

export const useSplits = (page: number) =>
  useQuery({
    queryKey: keys.splits(page),
    queryFn: () => api<Paged<SplitRunSummary>>("/api/splits", { query: { page, pageSize: 10 } }),
    placeholderData: keepPreviousData,
  });

export const useSplit = (id: string) =>
  useQuery({
    queryKey: keys.split(id),
    queryFn: () => api<SplitRunDetail>(`/api/splits/${id}`),
    // Transfers settle in the background: keep checking while anything is in flight.
    refetchInterval: (q) => (q.state.data?.summary.status === "Processing" ? 5_000 : false),
  });

export const useUpcoming = () => useQuery({ queryKey: keys.upcoming, queryFn: () => api<UpcomingSplit>("/api/splits/upcoming") });

export function useRunSplit() {
  const inv = useInvalidate();
  return useMutation({
    mutationFn: (args: { mode: "PendingInflows" } | { mode: "AvailableBalance"; amount?: number; key: string }) =>
      api<RunSplitResponse>("/api/splits/run", {
        method: "POST",
        body: args.mode === "AvailableBalance" ? { mode: args.mode, amount: args.amount ?? null } : { mode: args.mode },
        headers: args.mode === "AvailableBalance" ? { "Idempotency-Key": args.key } : undefined,
      }),
    onSuccess: () => inv(...MONEY_KEYS),
  });
}

// ---------- Transactions & documents ----------

function filterQuery(f: TransactionFilter) {
  return { ...f } as Record<string, string | undefined>;
}

export const useTransactions = (page: number, filter: TransactionFilter, pageSize = 10) =>
  useQuery({
    queryKey: keys.transactions(page, filter),
    queryFn: () => api<Paged<Transaction>>("/api/transactions", { query: { page, pageSize, ...filterQuery(filter) } }),
    placeholderData: keepPreviousData,
  });

export const useTransaction = (id: string | null) =>
  useQuery({
    queryKey: keys.transaction(id ?? ""),
    queryFn: () => api<TransactionDetail>(`/api/transactions/${id}`),
    enabled: !!id,
  });

export const downloadReceipt = (id: string) => download(`/api/transactions/${id}/receipt`, `paysplit-receipt-${id}.pdf`);

export const exportTransactions = (filter: TransactionFilter) =>
  download("/api/transactions/export", "paysplit-transactions.csv", filterQuery(filter));

export const downloadStatement = (from: string, to: string, format: "pdf" | "csv") =>
  download("/api/statements", `paysplit-statement.${format}`, { from, to, format });

export const useAnalytics = (from?: string, to?: string, groupBy?: string) =>
  useQuery({
    queryKey: keys.analytics(from, to, groupBy),
    queryFn: () => api<Analytics>("/api/analytics", { query: { from, to, groupBy } }),
    placeholderData: keepPreviousData,
  });

// ---------- Notifications ----------

export const useNotifications = (page: number, unreadOnly = false) =>
  useQuery({
    queryKey: keys.notifications(page, unreadOnly),
    queryFn: () => api<Paged<AppNotification>>("/api/notifications", { query: { page, pageSize: 20, unreadOnly } }),
  });

export const useUnreadCount = () =>
  useQuery({ queryKey: keys.unread, queryFn: () => api<number>("/api/notifications/unread-count"), refetchInterval: 30_000 });

export function useMarkRead() {
  const inv = useInvalidate();
  return useMutation({
    mutationFn: (id: string | "all") =>
      api<void>(id === "all" ? "/api/notifications/read-all" : `/api/notifications/${id}/read`, { method: "POST" }),
    onSuccess: () => inv(keys.notificationsAll, keys.unread, keys.dashboard),
  });
}

/** A fresh idempotency key per button press, so retries of the same press are safe. */
export const newIdempotencyKey = () => crypto.randomUUID();

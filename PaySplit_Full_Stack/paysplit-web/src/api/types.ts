// Mirrors PaySplit.Api/Contracts. All money is in KOBO (₦1 = 100). Dates are UTC ISO strings.

export type Kobo = number;
export type Guid = string;
export type IsoDate = string; // "2026-12-11T08:13:00Z"
export type DateOnly = string; // "2026-12-25"

export type KycStatus = "NotStarted" | "Verified" | "Failed";
export type KycIdType = "BVN" | "NIN";
export type RuleAmountType = "Fixed" | "Percentage";
export type RuleDestinationType = "Beneficiary" | "Savings";
export type RuleCondition = "EveryInflow" | "MinimumAmount" | "FromSender";
export type RuleExecutionMode = "AsMoneyComesIn" | "MonthlyTarget";
export type SplitTriggerMode = "OnPayIn" | "OnPayDay";
export type InsufficientFundsPolicy = "PayInPriorityOrder" | "SkipCycle";
export type SplitTrigger = "PayIn" | "Schedule" | "Manual";
export type SplitRunSource = "PayIn" | "AvailableBalance";
export type SplitRunStatus = "Processing" | "Completed" | "CompletedWithFailures" | "Skipped";
export type AllocationStatus = "Pending" | "Processing" | "Succeeded" | "Failed" | "Skipped";
export type TransferStatus =
  | "Pending" | "Submitting" | "Processing" | "AwaitingAuthorization"
  | "Succeeded" | "Failed" | "Reversed" | "NeedsReview";
export type LedgerTransactionType =
  | "PayIn" | "SavingsAllocation" | "SavingsWithdrawal" | "TransferHold"
  | "TransferSettled" | "TransferRefund" | "TransferReversal";
export type LedgerAccountType = "Collection" | "InTransit" | "Savings" | "ExternalInflow" | "ExternalPayouts";
export type NotificationType =
  | "KycVerified" | "KycFailed" | "CollectionAccountCreated" | "PayInReceived" | "SplitCompleted"
  | "SplitCompletedWithFailures" | "SplitSkipped" | "TransferSucceeded" | "TransferFailed"
  | "TransferReversed" | "SavingsWithdrawal" | "Security" | "AccountFrozen" | "AccountUnfrozen";

export interface Paged<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

/** RFC 7807 error body from the API. */
export interface Problem {
  status: number;
  title: string;
  code?: string;
  traceId?: string;
  errors?: Record<string, string[]>;
}

// ---------- Auth ----------

export interface User {
  id: Guid;
  email: string;
  emailConfirmed: boolean;
  firstName: string;
  lastName: string;
  phoneNumber: string | null;
  kycStatus: KycStatus;
  legalName: string | null;
  hasCollectionAccount: boolean;
  isFrozen: boolean;
  roles: string[];
  createdAt: IsoDate;
  /** False right after the Figma sign-up (names + email): the password is set after the email code. */
  hasPassword: boolean;
  /** Changes when the profile photo changes; null when there's no photo. */
  avatarVersion?: number | null;
  passwordChangedAt?: IsoDate | null;
}

export interface AuthResponse {
  accessToken: string;
  accessTokenExpiresAt: IsoDate;
  user: User;
}

export interface RegisterRequest {
  email: string;
  password?: string;
  firstName: string;
  lastName: string;
  phoneNumber?: string | null;
}

// ---------- KYC & account ----------

export interface KycStatusDto {
  status: KycStatus;
  idType: KycIdType | null;
  idNumberMasked: string | null;
  verifiedAt: IsoDate | null;
  lastFailureReason: string | null;
  attemptsLeftToday: number;
  /** False while the server runs NIN-only KYC (no selfie). */
  livenessRequired?: boolean;
}

export interface CollectionAccount {
  accountNumber: string;
  accountName: string;
  bankName: string;
  bankCode: string;
  createdAt: IsoDate;
}

export interface KycVerifyResponse {
  status: KycStatus;
  reason: string | null;
  collectionAccount: CollectionAccount | null;
  collectionAccountError: string | null;
}

// ---------- Destinations ----------

export interface Bank { name: string; code: string; }

export interface ResolvedAccount { accountNumber: string; accountName: string; bankCode: string; bankName: string; }

export interface Beneficiary {
  id: Guid;
  nickname: string;
  accountName: string;
  accountNumber: string;
  bankCode: string;
  bankName: string;
  activeRuleCount: number;
  totalReceived: Kobo;
  createdAt: IsoDate;
  category?: string;
  narration?: string | null;
}

export interface Wallet {
  id: Guid;
  name: string;
  category: string;
  accentColor: string;
  balance: Kobo;
  targetAmount: Kobo | null;
  progressPercent: number | null;
  activeRuleCount: number;
  isArchived: boolean;
  createdAt: IsoDate;
}

export interface WalletOptions { categories: string[]; colors: string[]; }

export interface WalletRequest { name: string; category: string; accentColor: string; targetAmount: Kobo | null; }

// ---------- Rules ----------

export interface SplitRule {
  id: Guid;
  name: string;
  destinationType: RuleDestinationType;
  beneficiaryId: Guid | null;
  savingsWalletId: Guid | null;
  destinationLabel: string;
  amountType: RuleAmountType;
  fixedAmount: Kobo | null;
  percentageBasisPoints: number | null;
  condition: RuleCondition;
  conditionMinAmount: Kobo | null;
  conditionSenderName: string | null;
  executionMode: RuleExecutionMode;
  monthlyTargetAmount: Kobo | null;
  allocatedThisMonth: Kobo;
  priority: number;
  isActive: boolean;
  status: "Active" | "Paused";
  createdAt: IsoDate;
  updatedAt: IsoDate;
}

export interface SplitRuleRequest {
  name: string;
  destinationType: RuleDestinationType;
  beneficiaryId: Guid | null;
  savingsWalletId: Guid | null;
  amountType: RuleAmountType;
  fixedAmount: Kobo | null;
  percentageBasisPoints: number | null;
  condition: RuleCondition;
  conditionMinAmount: Kobo | null;
  conditionSenderName: string | null;
  executionMode: RuleExecutionMode;
  monthlyTargetAmount: Kobo | null;
  priority: number | null;
  isActive: boolean;
}

export interface PlanLine {
  ruleId: Guid;
  ruleName: string;
  destinationLabel: string;
  destinationType: RuleDestinationType;
  amountType: RuleAmountType;
  fixedAmount: Kobo | null;
  percentageBasisPoints: number | null;
  amount: Kobo;
  willRun: boolean;
  applies: boolean;
  note: string | null;
}

export interface SplitPreview {
  baseAmount: Kobo;
  availableAmount: Kobo;
  allocatedAmount: Kobo;
  leftoverAmount: Kobo;
  allocatedPercent: number;
  nothingAllocated: boolean;
  note: string | null;
  lines: PlanLine[];
}

export interface RulesOverview {
  monthlySalaryBaseline: Kobo;
  totalAllocated: Kobo;
  remainder: Kobo;
  allocatedPercent: number;
  segments: PlanLine[];
  rules: SplitRule[];
}

export interface SplitSettings {
  autoRun: boolean;
  triggerMode: SplitTriggerMode;
  payDay: number;
  insufficientFundsPolicy: InsufficientFundsPolicy;
  expectedIncome: Kobo | null;
  /** From the setup wizard's "Employer" field. */
  employerName?: string | null;
}

// ---------- Runs ----------

export interface Transfer {
  id: Guid;
  reference: string;
  status: TransferStatus;
  statusLabel: string;
  amount: Kobo;
  destinationAccountName: string;
  destinationAccountNumber: string;
  destinationBankName: string;
  attemptNumber: number;
  lastError: string | null;
  createdAt: IsoDate;
  completedAt: IsoDate | null;
}

export interface SplitRunSummary {
  id: Guid;
  source: SplitRunSource;
  trigger: SplitTrigger;
  status: SplitRunStatus;
  cycleKey: string;
  baseAmount: Kobo;
  senderName: string | null;
  availableAmount: Kobo;
  allocatedAmount: Kobo;
  leftoverAmount: Kobo;
  allocationCount: number;
  failedCount: number;
  createdAt: IsoDate;
  completedAt: IsoDate | null;
}

export interface Allocation {
  id: Guid;
  ruleName: string;
  destinationType: RuleDestinationType;
  destinationLabel: string;
  amountType: RuleAmountType;
  fixedAmount: Kobo | null;
  percentageBasisPoints: number | null;
  executionMode: RuleExecutionMode;
  amount: Kobo;
  status: AllocationStatus;
  note: string | null;
  transfer: Transfer | null;
}

export interface SplitRunDetail { summary: SplitRunSummary; note: string | null; allocations: Allocation[]; }

export interface RunSplitResponse { started: number; alreadySplit: number; runs: SplitRunDetail[]; message: string | null; }

export interface PendingInflow { payInId: Guid; amount: Kobo; senderName: string | null; receivedAt: IsoDate; scheduledFor: DateOnly | null; }

export interface UpcomingSplit {
  triggerMode: SplitTriggerMode;
  autoRun: boolean;
  nextPayDate: DateOnly;
  fundStatus: "Available" | "Unavailable";
  pendingInflows: PendingInflow[];
  plan: SplitPreview;
}

// ---------- Transactions ----------

export interface Transaction {
  id: Guid;
  reference: string;
  type: LedgerTransactionType;
  typeLabel: string;
  category: string;
  description: string;
  amount: Kobo; // signed: + in, - out
  direction: "in" | "out" | "savings" | "internal";
  status: string; // Success | Pending | Failed | Reversed | Under review
  destinationName: string | null;
  destinationType: "Wallet" | "Beneficiary" | null;
  createdAt: IsoDate;
  splitRunId: Guid | null;
  transferId: Guid | null;
  savingsWalletId: Guid | null;
}

export interface Entry { accountName: string; accountType: LedgerAccountType; amount: Kobo; balanceAfter: Kobo | null; }

export interface PayIn { id: Guid; amount: Kobo; providerFee: Kobo; senderName: string | null; providerReference: string; paidAt: IsoDate; split: boolean; }

export interface TransactionDetail { transaction: Transaction; entries: Entry[]; transfer: Transfer | null; payIn: PayIn | null; }

export interface TransactionFilter {
  direction?: "in" | "out" | "savings";
  category?: "wallets" | "beneficiaries" | "salary" | "refunds";
  search?: string;
  from?: string;
  to?: string;
  splitRunId?: Guid;
  savingsWalletId?: Guid;
  beneficiaryId?: Guid;
}

// ---------- Dashboard & analytics ----------

export interface SetupStep { key: string; title: string; description: string; done: boolean; }

export interface Dashboard {
  user: User;
  collectionAccount: CollectionAccount | null;
  availableBalance: Kobo;
  pendingOutgoing: Kobo;
  splitAllocation: { plannedMonthly: Kobo; activeRules: number; salaryBaseline: Kobo; percentOfSalary: number };
  wallets: { total: Kobo; activeWallets: number; targetWallets: number; items: Wallet[] };
  nextSplit: UpcomingSplit;
  salaryPartition: { month: string; income: Kobo; toWallets: Kobo; toBeneficiaries: Kobo; remaining: Kobo; remainingPercent: number };
  lastRun: SplitRunSummary | null;
  recentActivity: Transaction[];
  latestNotifications: AppNotification[];
  unreadNotifications: number;
  setup: { percentComplete: number; steps: SetupStep[] };
}

export interface CashFlowPoint { period: string; start: DateOnly; inflow: Kobo; toWallets: Kobo; toBeneficiaries: Kobo; refunds: Kobo; netOut: Kobo; }

export interface Breakdown { label: string; kind: string; id: Guid | null; category: string | null; accentColor: string | null; amount: Kobo; percent: number; }

export interface Analytics {
  from: DateOnly;
  to: DateOnly;
  groupBy: "day" | "week" | "month";
  totalInflow: Kobo;
  totalToWallets: Kobo;
  totalToBeneficiaries: Kobo;
  totalRefunds: Kobo;
  inflowChangePercent: number | null;
  outflowChangePercent: number | null;
  series: CashFlowPoint[];
  byDestination: Breakdown[];
  byCategory: Breakdown[];
}

export interface AppNotification {
  id: Guid;
  type: NotificationType;
  title: string;
  message: string;
  link: string | null;
  isRead: boolean;
  createdAt: IsoDate;
}

using System.ComponentModel.DataAnnotations;
using PaySplit.Api.Domain;

namespace PaySplit.Api.Contracts;

// All money in requests and responses is in KOBO (whole numbers). ₦1,500.50 = 150050.

// ---------- Auth & account ----------

public record RegisterRequest(
    [Required, EmailAddress, MaxLength(254)] string Email,
    // Optional: the Figma sign-up asks only for names and email. The password is set after the
    // email code is confirmed (POST /api/me/set-password). Sending one here still works.
    [MinLength(8), MaxLength(128)] string? Password,
    [Required, MaxLength(80)] string FirstName,
    [Required, MaxLength(80)] string LastName,
    [Phone, MaxLength(20)] string? PhoneNumber = null);

public record LoginRequest([Required, EmailAddress] string Email, [Required] string Password, bool RememberMe = false);

/// <summary>The 6-digit code from the "Please check your email" step.</summary>
public record ConfirmEmailRequest([Required, EmailAddress] string Email, [Required, RegularExpression(@"^\d{6}$", ErrorMessage = "Enter the 6-digit code.")] string Code);

public record VerifyEmailCodeRequest([Required, RegularExpression(@"^\d{6}$", ErrorMessage = "Enter the 6-digit code.")] string Code);

public record ResendConfirmationRequest([Required, EmailAddress] string Email);

public record ForgotPasswordRequest([Required, EmailAddress] string Email);

public record ResetPasswordRequest([Required, EmailAddress] string Email, [Required] string Token,
    [Required, MinLength(8), MaxLength(128)] string NewPassword);

public record SetPasswordRequest([Required, MinLength(8), MaxLength(128)] string NewPassword);

public record ChangePasswordRequest([Required] string CurrentPassword, [Required, MinLength(8), MaxLength(128)] string NewPassword);

public record UpdateProfileRequest(
    [Required, MaxLength(80)] string FirstName,
    [Required, MaxLength(80)] string LastName,
    [Phone, MaxLength(20)] string? PhoneNumber);

public record AuthResponse(string AccessToken, DateTime AccessTokenExpiresAt, UserDto User);

public record UserDto(
    Guid Id, string Email, bool EmailConfirmed, string FirstName, string LastName, string? PhoneNumber,
    KycStatus KycStatus, string? LegalName, bool HasCollectionAccount, bool IsFrozen, IReadOnlyList<string> Roles, DateTime CreatedAt,
    bool HasPassword = true,
    // Ticks of the last photo change, for cache-busting; null when there's no photo.
    long? AvatarVersion = null,
    DateTime? PasswordChangedAt = null);

public record UpdateAvatarRequest(
    // data:image/jpeg;base64,... (JPEG, PNG or WebP). The image is checked on the server.
    [Required, MaxLength(1_000_000)] string DataUrl);

public record NotificationPreferencesDto(bool EmailSalaryAlerts, bool EmailSplitAlerts, bool EmailAccountAlerts);

// ---------- KYC & collection account ----------

public record KycVerifyRequest(
    [Required] KycIdType IdType,
    [Required, RegularExpression(@"^\d{11}$", ErrorMessage = "Must be 11 digits.")] string IdNumber,
    // Selfie from the camera, base64 or data URL (JPEG/PNG). Only needed when liveness is switched on.
    string? SelfieImage = null);

public record KycStatusDto(KycStatus Status, KycIdType? IdType, string? IdNumberMasked, DateTime? VerifiedAt,
    string? LastFailureReason, int AttemptsLeftToday, bool LivenessRequired = true);

public record KycVerifyResponse(KycStatus Status, string? Reason, CollectionAccountDto? CollectionAccount, string? CollectionAccountError);

public record CollectionAccountDto(string AccountNumber, string AccountName, string BankName, string BankCode, DateTime CreatedAt);

// ---------- Banks & beneficiaries ----------

public record BankDto(string Name, string Code);

public record ResolveAccountResponse(string AccountNumber, string AccountName, string BankCode, string BankName);

public record CreateBeneficiaryRequest(
    [Required, MaxLength(60)] string Nickname,
    [Required, RegularExpression(@"^\d{10}$", ErrorMessage = "Account number must be 10 digits.")] string AccountNumber,
    [Required, MaxLength(10)] string BankCode,
    [MaxLength(30)] string? Category = null,
    [MaxLength(100)] string? Narration = null);

public record UpdateBeneficiaryRequest([Required, MaxLength(60)] string Nickname);

public record BeneficiaryDto(Guid Id, string Nickname, string AccountName, string AccountNumber, string BankCode, string BankName,
    int ActiveRuleCount, long TotalReceived, DateTime CreatedAt, string Category = "Other", string? Narration = null);

// ---------- Savings wallets ----------

public record CreateSavingsWalletRequest(
    [Required, MaxLength(60)] string Name,
    [MaxLength(30)] string? Category,
    [MaxLength(20)] string? AccentColor,
    // Null = "No targeted amount".
    [Range(1, long.MaxValue)] long? TargetAmount);

public record UpdateSavingsWalletRequest(
    [Required, MaxLength(60)] string Name,
    [MaxLength(30)] string? Category,
    [MaxLength(20)] string? AccentColor,
    [Range(1, long.MaxValue)] long? TargetAmount);

public record WithdrawSavingsRequest([Range(1, long.MaxValue)] long Amount);

public record SavingsWalletDto(Guid Id, string Name, string Category, string AccentColor, long Balance, long? TargetAmount,
    double? ProgressPercent, int ActiveRuleCount, bool IsArchived, DateTime CreatedAt);

/// <summary>Kobo. Allocated = split into the wallet; MovedBack = withdrawn to the salary account.</summary>
public record WalletSummaryDto(long TotalAllocated, long TotalMovedBack);

public record WalletOptionsDto(IReadOnlyList<string> Categories, IReadOnlyList<string> Colors);

// ---------- Rules & settings ----------

public record SplitRuleRequest(
    [Required, MaxLength(60)] string Name,
    [Required] RuleDestinationType DestinationType,
    Guid? BeneficiaryId,
    Guid? SavingsWalletId,
    [Required] RuleAmountType AmountType,
    // Kobo. Required when AmountType is Fixed.
    [Range(1, 100_000_000_000)] long? FixedAmount,
    // 1% = 100. Required when AmountType is Percentage.
    [Range(1, 10_000)] int? PercentageBasisPoints,
    RuleCondition Condition = RuleCondition.EveryInflow,
    // Kobo. Required when Condition is MinimumAmount.
    [Range(1, 100_000_000_000)] long? ConditionMinAmount = null,
    // Required when Condition is FromSender. Must match the sender's bank account name.
    [MaxLength(120)] string? ConditionSenderName = null,
    RuleExecutionMode ExecutionMode = RuleExecutionMode.AsMoneyComesIn,
    // Kobo. Required when ExecutionMode is MonthlyTarget.
    [Range(1, 100_000_000_000)] long? MonthlyTargetAmount = null,
    int? Priority = null,
    bool IsActive = true);

public record ReorderRulesRequest([Required, MinLength(1)] List<Guid> RuleIds);

public record SplitRuleDto(
    Guid Id, string Name, RuleDestinationType DestinationType, Guid? BeneficiaryId, Guid? SavingsWalletId, string DestinationLabel,
    RuleAmountType AmountType, long? FixedAmount, int? PercentageBasisPoints,
    RuleCondition Condition, long? ConditionMinAmount, string? ConditionSenderName,
    RuleExecutionMode ExecutionMode, long? MonthlyTargetAmount,
    // Money moved (or on its way) by this rule this calendar month.
    long AllocatedThisMonth,
    int Priority, bool IsActive, string Status, DateTime CreatedAt, DateTime UpdatedAt);

public record SplitSettingsDto(bool AutoRun, SplitTriggerMode TriggerMode, int PayDay, InsufficientFundsPolicy InsufficientFundsPolicy, long? ExpectedIncome,
    string? EmployerName = null);

public record UpdateSplitSettingsRequest(
    bool AutoRun,
    SplitTriggerMode TriggerMode,
    [Range(1, 28)] int PayDay,
    InsufficientFundsPolicy InsufficientFundsPolicy,
    [Range(0, 100_000_000_000)] long? ExpectedIncome,
    // null = leave as it is (older clients don't send it); "" = clear it.
    [MaxLength(120)] string? EmployerName = null);

public record PlanLineDto(Guid RuleId, string RuleName, string DestinationLabel, RuleDestinationType DestinationType,
    RuleAmountType AmountType, long? FixedAmount, int? PercentageBasisPoints, long Amount, bool WillRun, bool Applies, string? Note);

public record SplitPreviewDto(long BaseAmount, long AvailableAmount, long AllocatedAmount, long LeftoverAmount,
    double AllocatedPercent, bool NothingAllocated, string? Note, IReadOnlyList<PlanLineDto> Lines);

/// <summary>Top of the Split Rules page: baseline, total allocated, remainder and the coloured progress bar.</summary>
public record RulesOverviewDto(long MonthlySalaryBaseline, long TotalAllocated, long Remainder, double AllocatedPercent,
    IReadOnlyList<PlanLineDto> Segments, IReadOnlyList<SplitRuleDto> Rules);

// ---------- Runs ----------

public record RunSplitRequest(
    // "PendingInflows" (default): split pay-ins that are waiting. "AvailableBalance": split money already in the account.
    string? Mode,
    // Kobo, only for AvailableBalance. Defaults to the whole balance.
    [Range(1, long.MaxValue)] long? Amount);

public record SplitRunSummaryDto(Guid Id, SplitRunSource Source, SplitTrigger Trigger, SplitRunStatus Status, string CycleKey,
    long BaseAmount, string? SenderName, long AvailableAmount, long AllocatedAmount, long LeftoverAmount,
    int AllocationCount, int FailedCount, DateTime CreatedAt, DateTime? CompletedAt);

public record AllocationDto(Guid Id, string RuleName, RuleDestinationType DestinationType, string DestinationLabel,
    RuleAmountType AmountType, long? FixedAmount, int? PercentageBasisPoints, RuleExecutionMode ExecutionMode,
    long Amount, AllocationStatus Status, string? Note, TransferDto? Transfer);

public record SplitRunDetailDto(SplitRunSummaryDto Summary, string? Note, IReadOnlyList<AllocationDto> Allocations);

public record RunSplitResponse(int Started, int AlreadySplit, IReadOnlyList<SplitRunDetailDto> Runs, string? Message);

public record PendingInflowDto(Guid PayInId, long Amount, string? SenderName, DateTime ReceivedAt, DateOnly? ScheduledFor);

public record UpcomingSplitDto(
    SplitTriggerMode TriggerMode, bool AutoRun,
    // Next pay day (always shown on the dashboard card; splits happen then for OnPayDay users).
    DateOnly NextPayDate,
    // "Available" when money is waiting or the balance covers the planned split; "Unavailable" otherwise.
    string FundStatus,
    IReadOnlyList<PendingInflowDto> PendingInflows,
    SplitPreviewDto Plan);

public record TransferDto(Guid Id, string Reference, TransferStatus Status, string StatusLabel, long Amount, string DestinationAccountName,
    string DestinationAccountNumber, string DestinationBankName, int AttemptNumber, string? LastError, DateTime CreatedAt, DateTime? CompletedAt);

// ---------- Transactions ----------

public record TransactionDto(
    Guid Id,
    // Short reference for people, e.g. PS-20261210-7KQ2M9.
    string Reference,
    LedgerTransactionType Type, string TypeLabel,
    // Salary, Savings/Emergency/... (wallet category), Beneficiary, Refund.
    string Category,
    string Description,
    // Signed from the collection account's point of view: + money in, - money out.
    long Amount,
    // in | out | savings
    string Direction,
    // Success | Pending | Failed | Reversed | Under review
    string Status,
    string? DestinationName, string? DestinationType,
    DateTime CreatedAt, Guid? SplitRunId, Guid? TransferId, Guid? SavingsWalletId);

public record TransactionDetailDto(TransactionDto Transaction, IReadOnlyList<EntryDto> Entries, TransferDto? Transfer, PayInDto? PayIn);

public record EntryDto(string AccountName, LedgerAccountType AccountType, long Amount, long? BalanceAfter);

public record PayInDto(Guid Id, long Amount, long ProviderFee, string? SenderName, string ProviderReference, DateTime PaidAt, bool Split);

// ---------- Dashboard & analytics ----------

public record DashboardDto(
    UserDto User,
    CollectionAccountDto? CollectionAccount,
    // "Salary Account Balance"
    long AvailableBalance,
    long PendingOutgoing,
    SplitAllocationCardDto SplitAllocation,
    WalletsCardDto Wallets,
    UpcomingSplitDto NextSplit,
    PartitionDto SalaryPartition,
    SplitRunSummaryDto? LastRun,
    IReadOnlyList<TransactionDto> RecentActivity,
    IReadOnlyList<NotificationDto> LatestNotifications,
    int UnreadNotifications,
    SetupChecklistDto Setup);

/// <summary>"Split Allocation" card: planned monthly split vs salary baseline.</summary>
public record SplitAllocationCardDto(long PlannedMonthly, int ActiveRules, long SalaryBaseline, double PercentOfSalary);

/// <summary>"Total in Wallets" card plus the wallet list.</summary>
public record WalletsCardDto(long Total, int ActiveWallets, int TargetWallets, IReadOnlyList<SavingsWalletDto> Items);

/// <summary>"Salary Partition" donut for the current month.</summary>
public record PartitionDto(string Month, long Income, long ToWallets, long ToBeneficiaries, long Remaining, double RemainingPercent);

public record SetupChecklistDto(int PercentComplete, IReadOnlyList<SetupStepDto> Steps);

public record SetupStepDto(string Key, string Title, string Description, bool Done);

public record CashFlowPointDto(string Period, DateOnly Start, long Inflow, long ToWallets, long ToBeneficiaries, long Refunds, long NetOut);

public record BreakdownDto(string Label, string Kind, Guid? Id, string? Category, string? AccentColor, long Amount, double Percent);

public record AnalyticsDto(
    DateOnly From, DateOnly To, string GroupBy,
    long TotalInflow, long TotalToWallets, long TotalToBeneficiaries, long TotalRefunds,
    // Change vs the previous period of the same length, in percent (null if there was nothing before).
    double? InflowChangePercent, double? OutflowChangePercent,
    IReadOnlyList<CashFlowPointDto> Series,
    IReadOnlyList<BreakdownDto> ByDestination,
    IReadOnlyList<BreakdownDto> ByCategory);

public record NotificationDto(Guid Id, NotificationType Type, string Title, string Message, string? Link, bool IsRead, DateTime CreatedAt);

// ---------- Admin ----------

public record AdminOverviewDto(
    int TotalUsers, int VerifiedUsers, int FrozenUsers, int NewUsersThisMonth,
    long TotalInflow, long TotalPaidOut, long TotalInSavings, long TotalInCollection, long TotalInTransit,
    int TransfersPending, int TransfersFailed, int TransfersNeedingReview, int WebhooksBacklog,
    bool LedgerHealthy,
    IReadOnlyList<CashFlowPointDto> MonthlySeries,
    IReadOnlyList<AdminActivityDto> RecentActivity,
    // For the Figma overview: how many people have received salary, and the latest salary payments.
    int UsersPaid = 0,
    IReadOnlyList<AdminPayInDto>? RecentPayIns = null);

public record AdminPayInDto(Guid Id, Guid UserId, string UserName, string UserEmail, string PayId, string Status, long Amount, DateTime CreatedAt);

public record AdminActivityDto(Guid Id, string Reference, Guid UserId, string UserName, string TypeLabel, string Description,
    long Amount, string Status, DateTime CreatedAt);

public record AdminUserRowDto(Guid Id, string FullName, string Email, string? PhoneNumber, KycStatus KycStatus, bool IsFrozen,
    string? AccountNumber, long Balance, long SavingsTotal, int ActiveRules, DateTime CreatedAt, DateTime? LastLoginAt,
    // For the "All Employee" table.
    string? BankName = null, KycIdType? KycIdType = null, bool KycLiveness = false,
    long TotalPaid = 0, int? PayDay = null, long? SalaryAmount = null, bool PaidThisMonth = false);

/// <summary>Kobo. The employer pays one employee's salary into their PaySplit account.</summary>
public record PaySalaryRequest([Range(10_000, 1_000_000_000, ErrorMessage = "Enter an amount between ₦100 and ₦10,000,000.")] long AmountKobo);

/// <summary>Recorded = the salary is in the employee's account (sandbox). Sent = a bank transfer is on its way.</summary>
public record PaySalaryResult(string Status, string Reference, long Amount);

public record AdminUserDetailDto(
    AdminUserRowDto User, string? LegalName, string? FrozenReason, DateTime? FrozenAt,
    KycStatusDto Kyc, CollectionAccountDto? CollectionAccount, long PendingOutgoing,
    IReadOnlyList<SavingsWalletDto> Wallets, IReadOnlyList<BeneficiaryDto> Beneficiaries, IReadOnlyList<SplitRuleDto> Rules,
    IReadOnlyList<SplitRunSummaryDto> RecentSplits, IReadOnlyList<TransactionDto> RecentTransactions,
    long TotalReceived, long TotalPaidOut,
    long? AvatarVersion = null);

public record FreezeUserRequest([Required, MaxLength(500)] string Reason);

public record AdminTransferDto(TransferDto Transfer, Guid UserId, string UserName, string ProviderReference, string? ProviderStatus,
    int SendCount, DateTime NextActionAt, DateTime? LastCheckedAt);

public record ResolveTransferRequest(
    // "Succeeded" or "Failed": what the Monnify dashboard shows for this transfer.
    [Required] string Outcome,
    [Required, MaxLength(500)] string Note);

public record AdminWebhookDto(Guid Id, string Provider, string EventType, string EventKey, bool SignatureValid,
    DateTime ReceivedAt, DateTime? ProcessedAt, int Attempts, string? LastError);

public record AdminAuditDto(Guid Id, string AdminEmail, string Action, string TargetType, Guid? TargetId, string? Details, DateTime CreatedAt);

public record TestEmailResult(bool Sent, string Mode, string To, string? Message);

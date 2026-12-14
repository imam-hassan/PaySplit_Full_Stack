using PaySplit.Api.Common;
using PaySplit.Api.Domain;
using PaySplit.Api.Services;

namespace PaySplit.Api.Contracts;

public static class Mappers
{
    public static UserDto ToDto(this AppUser u, bool hasCollectionAccount, IReadOnlyList<string>? roles = null) => new(
        u.Id, u.Email ?? "", u.EmailConfirmed, u.FirstName, u.LastName, u.PhoneNumber, u.KycStatus, u.LegalName,
        hasCollectionAccount, u.IsFrozen, roles ?? [], u.CreatedAt, !string.IsNullOrEmpty(u.PasswordHash),
        u.AvatarUpdatedAt?.Ticks, u.PasswordChangedAt);

    public static CollectionAccountDto ToDto(this CollectionAccount a) => new(a.AccountNumber, a.AccountName, a.BankName, a.BankCode, a.CreatedAt);

    public static TransferDto ToDto(this Transfer t) => new(
        t.Id, t.Reference, t.Status, TransferStatusLabel(t.Status), t.Amount, t.DestinationAccountName, Masking.Last4(t.DestinationAccountNumber),
        t.DestinationBankName, t.AttemptNumber, t.LastError, t.CreatedAt, t.CompletedAt);

    public static SplitRunSummaryDto ToSummary(this SplitRun r) => new(
        r.Id, r.Source, r.Trigger, r.Status, r.CycleKey, r.BaseAmount, r.SenderName, r.AvailableAmount, r.AllocatedAmount, r.LeftoverAmount,
        r.Allocations.Count(a => a.Status != AllocationStatus.Skipped),
        r.Allocations.Count(a => a.Status == AllocationStatus.Failed), r.CreatedAt, r.CompletedAt);

    public static SplitRuleDto ToDto(this SplitRule r, long allocatedThisMonth) => new(
        r.Id, r.Name, r.DestinationType, r.BeneficiaryId, r.SavingsWalletId, SplitService.DestinationLabel(r),
        r.AmountType, r.FixedAmount, r.PercentageBasisPoints,
        r.Condition, r.ConditionMinAmount, r.ConditionSenderName, r.ExecutionMode, r.MonthlyTargetAmount,
        allocatedThisMonth, r.Priority, r.IsActive, r.IsActive ? "Active" : "Paused", r.CreatedAt, r.UpdatedAt);

    public static PlanLineDto ToLine(this AllocationResult a) => new(a.Rule.RuleId, a.Rule.Name, a.Rule.DestinationLabel, a.Rule.DestinationType,
        a.Rule.AmountType, a.Rule.FixedAmount, a.Rule.PercentageBasisPoints, a.Amount, a.Allocated, a.Applies, a.Note);

    public static SplitPreviewDto ToDto(this SplitPlan p) => new(
        p.BaseAmount, p.AvailableAmount, p.AllocatedAmount, p.LeftoverAmount, Percent(p.AllocatedAmount, p.BaseAmount),
        p.NothingAllocated, p.Note, p.Allocations.Select(a => a.ToLine()).ToList());

    public static SavingsWalletDto ToDto(this SavingsWallet w, int activeRuleCount = 0)
    {
        var balance = w.LedgerAccount?.Balance ?? 0;
        double? progress = w.TargetAmount is > 0 ? Math.Round(Math.Min(100, balance * 100.0 / w.TargetAmount.Value), 1) : null;
        return new SavingsWalletDto(w.Id, w.Name, w.Category, w.AccentColor, balance, w.TargetAmount, progress, activeRuleCount, w.IsArchived, w.CreatedAt);
    }

    public static NotificationDto ToDto(this Notification n) => new(n.Id, n.Type, n.Title, n.Message, n.Link, n.IsRead, n.CreatedAt);

    public static double Percent(long part, long whole) => whole <= 0 ? 0 : Math.Round(part * 100.0 / whole, 1);

    public static string TransferStatusLabel(TransferStatus s) => s switch
    {
        TransferStatus.Succeeded => "Success",
        TransferStatus.Failed => "Failed",
        TransferStatus.Reversed => "Reversed",
        TransferStatus.NeedsReview => "Under review",
        _ => "Pending",
    };
}

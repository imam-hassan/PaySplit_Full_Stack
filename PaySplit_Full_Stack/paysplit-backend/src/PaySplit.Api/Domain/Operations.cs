namespace PaySplit.Api.Domain;

/// <summary>
/// An outgoing bank transfer. Reference is ours and never changes.
/// Each send to Monnify uses ProviderReference = Reference + attempt number.
/// A new attempt is only made after the previous one is confirmed failed,
/// so a beneficiary can never be paid twice.
/// </summary>
public class Transfer
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Reference { get; set; } = "";
    public int AttemptNumber { get; set; } = 1;
    public string ProviderReference { get; set; } = "";
    public Guid? SplitRunId { get; set; }
    public Guid? SplitAllocationId { get; set; }
    public Guid? BeneficiaryId { get; set; }

    // Snapshot of where the money goes.
    public string DestinationAccountName { get; set; } = "";
    public string DestinationAccountNumber { get; set; } = "";
    public string DestinationBankCode { get; set; } = "";
    public string DestinationBankName { get; set; } = "";
    public string Narration { get; set; } = "";

    public long Amount { get; set; }
    public long? ProviderFee { get; set; }
    public TransferStatus Status { get; set; }
    public string? ProviderStatus { get; set; }
    public string? ProviderTransactionReference { get; set; }
    public string? LastError { get; set; }
    /// <summary>True when the last send failed in a way that leaves the outcome unknown (timeout, 5xx).</summary>
    public bool OutcomeUnknown { get; set; }
    public int SendCount { get; set; }
    public DateTime NextActionAt { get; set; }
    public DateTime? LastCheckedAt { get; set; }
    public DateTime? FirstSubmittedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public long Version { get; set; }
}

public class Notification
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public NotificationType Type { get; set; }
    public string Title { get; set; } = "";
    public string Message { get; set; } = "";
    /// <summary>Optional link target for the frontend, e.g. "/splits/{id}".</summary>
    public string? Link { get; set; }
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>Emails are written here in the same DB transaction as the event, then sent by a worker.</summary>
public class EmailOutbox
{
    public Guid Id { get; set; }
    public string ToEmail { get; set; } = "";
    public string ToName { get; set; } = "";
    public string Subject { get; set; } = "";
    public string HtmlBody { get; set; } = "";
    public OutboxStatus Status { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTime NextAttemptAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? SentAt { get; set; }
}

/// <summary>Every webhook we receive, stored before processing. EventKey is unique, so repeats are ignored.</summary>
public class WebhookEvent
{
    public Guid Id { get; set; }
    public string Provider { get; set; } = "";
    public string EventType { get; set; } = "";
    public string EventKey { get; set; } = "";
    public string Payload { get; set; } = "";
    public bool SignatureValid { get; set; }
    public DateTime ReceivedAt { get; set; }
    public DateTime? ProcessedAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}

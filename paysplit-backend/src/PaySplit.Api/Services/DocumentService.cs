using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using PaySplit.Api.Common;
using PaySplit.Api.Data;
using PaySplit.Api.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace PaySplit.Api.Services;

public record StatementLine(DateTime At, string Reference, string Type, string Description, long Credit, long Debit, long Balance);

public record StatementData(
    string CustomerName, string AccountNumber, string BankName,
    DateOnly From, DateOnly To, long Opening, long Closing, long TotalIn, long TotalOut, long SavingsBalance,
    IReadOnlyList<StatementLine> Lines);

/// <summary>Receipts and statements (PDF and CSV), built straight from the ledger.</summary>
public class DocumentService(AppDbContext db, LedgerService ledger, TimeProvider clock)
{
    private const string Brand = "#0B5FFF";

    public async Task<byte[]> ReceiptPdfAsync(Guid userId, Guid ledgerTransactionId, CancellationToken ct)
    {
        var txn = await db.LedgerTransactions.AsNoTracking()
                      .SingleOrDefaultAsync(t => t.Id == ledgerTransactionId && t.UserId == userId, ct)
                  ?? throw AppException.NotFound("Transaction");
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId, ct);
        var account = await db.CollectionAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == userId, ct);
        var transfer = txn.TransferId is { } tid ? await db.Transfers.AsNoTracking().SingleOrDefaultAsync(t => t.Id == tid, ct) : null;
        var payIn = txn.PayInId is { } pid ? await db.PayIns.AsNoTracking().SingleOrDefaultAsync(p => p.Id == pid, ct) : null;

        var rows = new List<(string, string)>
        {
            ("Date", AppTime.ToLagos(txn.CreatedAt).ToString("dd MMM yyyy, h:mm tt", CultureInfo.InvariantCulture) + " WAT"),
            ("Type", Humanize(txn.Type)),
            ("Description", txn.Description),
            ("Amount", MoneyFormat.Ngn(txn.Amount)),
            ("Reference", txn.DisplayReference),
            ("Customer", user.LegalName ?? user.FullName),
        };
        if (account is not null) rows.Add(("Collection account", $"{account.AccountNumber} ({account.BankName})"));
        if (transfer is not null)
        {
            rows.Add(("Status", transfer.Status.ToString()));
            rows.Add(("Recipient", transfer.DestinationAccountName));
            rows.Add(("Recipient account", $"{transfer.DestinationAccountNumber} ({transfer.DestinationBankName})"));
            rows.Add(("Transfer reference", transfer.ProviderReference));
            if (transfer.ProviderTransactionReference is not null) rows.Add(("Provider reference", transfer.ProviderTransactionReference));
        }
        if (payIn is not null)
        {
            rows.Add(("Status", "Received"));
            if (payIn.SenderName is not null) rows.Add(("Sender", payIn.SenderName));
            rows.Add(("Provider reference", payIn.ProviderReference));
        }

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Margin(30);
            page.DefaultTextStyle(x => x.FontSize(10));
            page.Header().Column(c =>
            {
                c.Item().Text("PaySplit").FontSize(20).Bold().FontColor(Brand);
                c.Item().Text("Transaction receipt").FontSize(12).FontColor(Colors.Grey.Darken1);
            });
            page.Content().PaddingVertical(15).Column(col =>
            {
                col.Item().PaddingBottom(10).Text(MoneyFormat.Ngn(txn.Amount)).FontSize(22).Bold();
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(cd => { cd.RelativeColumn(2); cd.RelativeColumn(3); });
                    foreach (var (label, value) in rows)
                    {
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(5).Text(label).FontColor(Colors.Grey.Darken1);
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(5).Text(value);
                    }
                });
            });
            page.Footer().AlignCenter().Text("Sandbox receipt. No real money moved.").FontSize(8).FontColor(Colors.Grey.Medium);
        })).GeneratePdf();
    }

    public async Task<StatementData> StatementAsync(Guid userId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (to < from) throw AppException.BadRequest("invalid_range", "'to' must be on or after 'from'.");
        if (to.DayNumber - from.DayNumber > 366) throw AppException.BadRequest("invalid_range", "Statements can cover at most one year.");

        var fromUtc = AppTime.LagosToUtc(from.ToDateTime(TimeOnly.MinValue));
        var toUtc = AppTime.LagosToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue));

        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId, ct);
        var account = await db.CollectionAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == userId, ct);
        var collection = await ledger.GetUserAccountAsync(userId, LedgerAccountType.Collection, ct);

        var opening = await db.LedgerEntries.AsNoTracking()
            .Where(e => e.AccountId == collection.Id && e.CreatedAt < fromUtc)
            .OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id)
            .Select(e => (long?)e.BalanceAfter)
            .FirstOrDefaultAsync(ct) ?? 0;

        var entries = await db.LedgerEntries.AsNoTracking()
            .Include(e => e.Transaction)
            .Where(e => e.AccountId == collection.Id && e.CreatedAt >= fromUtc && e.CreatedAt < toUtc)
            .OrderBy(e => e.CreatedAt)
            .ToListAsync(ct);

        var lines = entries.Select(e => new StatementLine(
            e.CreatedAt, e.Transaction!.DisplayReference, Humanize(e.Transaction.Type), e.Transaction.Description,
            e.Amount > 0 ? e.Amount : 0, e.Amount < 0 ? -e.Amount : 0, e.BalanceAfter)).ToList();

        var savings = await db.SavingsWallets.AsNoTracking().Where(w => w.UserId == userId)
            .SumAsync(w => (long?)w.LedgerAccount!.Balance, ct) ?? 0;

        return new StatementData(user.LegalName ?? user.FullName, account?.AccountNumber ?? "-", account?.BankName ?? "-",
            from, to, opening, lines.Count > 0 ? lines[^1].Balance : opening,
            lines.Sum(l => l.Credit), lines.Sum(l => l.Debit), savings, lines);
    }

    public byte[] StatementCsv(StatementData s)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Date (WAT),Reference,Type,Description,Credit (NGN),Debit (NGN),Balance (NGN)");
        sb.AppendLine($",,,Opening balance,,,{Naira(s.Opening)}");
        foreach (var l in s.Lines)
            sb.AppendLine(string.Join(',',
                AppTime.ToLagos(l.At).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                Csv(l.Reference), Csv(l.Type), Csv(l.Description),
                l.Credit > 0 ? Naira(l.Credit) : "", l.Debit > 0 ? Naira(l.Debit) : "", Naira(l.Balance)));
        sb.AppendLine($",,,Closing balance,,,{Naira(s.Closing)}");
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    public byte[] StatementPdf(StatementData s) => Document.Create(doc => doc.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(36);
        page.DefaultTextStyle(x => x.FontSize(9));
        page.Header().Column(c =>
        {
            c.Item().Row(r =>
            {
                r.RelativeItem().Text("PaySplit").FontSize(20).Bold().FontColor(Brand);
                r.RelativeItem().AlignRight().Text("Account statement").FontSize(12);
            });
            c.Item().PaddingTop(8).Text($"{s.CustomerName}  ·  {s.AccountNumber} ({s.BankName})");
            c.Item().Text($"Period: {s.From:dd MMM yyyy} to {s.To:dd MMM yyyy}  ·  Generated {AppTime.ToLagos(clock.UtcNow()):dd MMM yyyy HH:mm} WAT");
        });
        page.Content().PaddingVertical(12).Column(col =>
        {
            col.Item().PaddingBottom(10).Row(r =>
            {
                void Stat(string label, long v) => r.RelativeItem().Column(x =>
                {
                    x.Item().Text(label).FontColor(Colors.Grey.Darken1);
                    x.Item().Text(MoneyFormat.Ngn(v)).Bold();
                });
                Stat("Opening balance", s.Opening);
                Stat("Money in", s.TotalIn);
                Stat("Money out", s.TotalOut);
                Stat("Closing balance", s.Closing);
                Stat("Savings balance", s.SavingsBalance);
            });

            col.Item().Table(table =>
            {
                table.ColumnsDefinition(cd =>
                {
                    cd.ConstantColumn(80); cd.RelativeColumn(3); cd.RelativeColumn(1.2f); cd.RelativeColumn(1.2f); cd.RelativeColumn(1.3f);
                });
                table.Header(h =>
                {
                    foreach (var title in new[] { "Date", "Description", "Credit", "Debit", "Balance" })
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text(title).Bold();
                });
                if (s.Lines.Count == 0)
                    table.Cell().ColumnSpan(5).Padding(8).Text("No transactions in this period.").FontColor(Colors.Grey.Darken1);
                foreach (var l in s.Lines)
                {
                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(AppTime.ToLagos(l.At).ToString("dd MMM yy HH:mm", CultureInfo.InvariantCulture));
                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(l.Description);
                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignRight().Text(l.Credit > 0 ? Naira(l.Credit) : "");
                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignRight().Text(l.Debit > 0 ? Naira(l.Debit) : "");
                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignRight().Text(Naira(l.Balance));
                }
            });
        });
        page.Footer().AlignCenter().Text(t =>
        {
            t.Span("Sandbox statement · Page ").FontSize(8);
            t.CurrentPageNumber().FontSize(8);
            t.Span(" of ").FontSize(8);
            t.TotalPages().FontSize(8);
        });
    })).GeneratePdf();

    public static string Humanize(LedgerTransactionType t) => t switch
    {
        LedgerTransactionType.PayIn => "Money received",
        LedgerTransactionType.SavingsAllocation => "Moved to savings",
        LedgerTransactionType.SavingsWithdrawal => "Savings withdrawal",
        LedgerTransactionType.TransferHold => "Transfer",
        LedgerTransactionType.TransferSettled => "Transfer settled",
        LedgerTransactionType.TransferRefund => "Transfer refund",
        LedgerTransactionType.TransferReversal => "Transfer reversal",
        _ => t.ToString(),
    };

    private static string Naira(long kobo) => (kobo / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    public static string Csv(string s)
    {
        // Quote, and neutralise spreadsheet formula injection.
        if (s.Length > 0 && "=+-@".Contains(s[0])) s = "'" + s;
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }
}

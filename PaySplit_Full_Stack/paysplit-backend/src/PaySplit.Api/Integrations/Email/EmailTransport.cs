using System.Net;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using PaySplit.Api.Options;

namespace PaySplit.Api.Integrations.Email;

public interface IEmailTransport
{
    Task SendAsync(string toEmail, string toName, string subject, string htmlBody, CancellationToken ct);
}

/// <summary>Development: writes emails to the log instead of sending them.</summary>
public class LogEmailTransport(ILogger<LogEmailTransport> logger) : IEmailTransport
{
    public Task SendAsync(string toEmail, string toName, string subject, string htmlBody, CancellationToken ct)
    {
        logger.LogInformation("EMAIL (not sent, Email:Mode=Log) to {To}: {Subject}\n{Body}", toEmail, subject, htmlBody);
        return Task.CompletedTask;
    }
}

/// <summary>Any SMTP server: Brevo, Mailtrap sandbox, Gmail app password, etc.</summary>
public class SmtpEmailTransport(IOptions<EmailOptions> options) : IEmailTransport
{
    private readonly EmailOptions _o = options.Value;

    public async Task SendAsync(string toEmail, string toName, string subject, string htmlBody, CancellationToken ct)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(_o.FromName, _o.FromEmail));
        message.To.Add(new MailboxAddress(toName, toEmail));
        message.Subject = subject;
        message.Body = new BodyBuilder { HtmlBody = htmlBody }.ToMessageBody();

        if (string.IsNullOrWhiteSpace(_o.SmtpHost))
            throw new InvalidOperationException("Email:SmtpHost is empty. Set it, or use Email:Mode=Log.");

        using var client = new SmtpClient { Timeout = 30_000 };
        // 465 = SSL from the first byte; 587 (and most others) = plain first, then STARTTLS.
        var security = _o.SmtpPort == 465 ? SecureSocketOptions.SslOnConnect
            : _o.SmtpUseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.Auto;
        await client.ConnectAsync(_o.SmtpHost, _o.SmtpPort, security, ct);
        if (!string.IsNullOrEmpty(_o.SmtpUser))
            await client.AuthenticateAsync(_o.SmtpUser, _o.SmtpPassword, ct);
        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
    }
}

public static class EmailTemplates
{
    public static string Encode(string s) => WebUtility.HtmlEncode(s);

    /// <summary>Simple, mobile-friendly email shell. Pass already-encoded HTML as the body.</summary>
    public static string Wrap(string title, string bodyHtml, string? buttonText = null, string? buttonUrl = null)
    {
        var button = buttonText is null || buttonUrl is null ? "" :
            $"""<p style="margin:24px 0"><a href="{Encode(buttonUrl)}" style="background:#0B5FFF;color:#fff;padding:12px 20px;border-radius:8px;text-decoration:none;font-weight:600">{Encode(buttonText)}</a></p>""";
        return $"""
            <!doctype html>
            <html><body style="margin:0;background:#F5F7FB;font-family:Arial,Helvetica,sans-serif;color:#1A1F36">
              <div style="max-width:560px;margin:0 auto;padding:24px">
                <div style="font-size:20px;font-weight:700;color:#0B5FFF;margin-bottom:16px">PaySplit</div>
                <div style="background:#fff;border-radius:12px;padding:24px">
                  <h1 style="font-size:18px;margin:0 0 12px">{Encode(title)}</h1>
                  <div style="font-size:15px;line-height:1.5">{bodyHtml}</div>
                  {button}
                </div>
                <p style="font-size:12px;color:#6B7280;margin-top:16px">This is a sandbox app. No real money moves.</p>
              </div>
            </body></html>
            """;
    }
}

using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PaySplit.Api.Jobs;
using PaySplit.Api.Services;

namespace PaySplit.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/webhooks")]
public class WebhooksController(WebhookService webhooks, WebhookQueue queue) : ControllerBase
{
    /// <summary>
    /// Set this URL as the webhook in the Monnify dashboard (Developer > Webhook URLs) for
    /// Transaction Completion and Disbursement events: https://YOUR-API/api/webhooks/monnify
    /// </summary>
    [HttpPost("monnify")]
    [RequestSizeLimit(256 * 1024)]
    public async Task<IActionResult> Monnify(CancellationToken ct)
    {
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var raw = await reader.ReadToEndAsync(ct);
        var signature = Request.Headers["monnify-signature"].FirstOrDefault();
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();

        var (receipt, eventId) = await webhooks.ReceiveMonnifyAsync(raw, signature, ip, ct);
        if (receipt == WebhookReceipt.Rejected) return Unauthorized();
        if (eventId is { } id) queue.TryEnqueue(id);
        // 200 quickly so Monnify doesn't resend; processing happens in the background.
        return Ok();
    }
}

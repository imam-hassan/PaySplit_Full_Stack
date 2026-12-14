using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PaySplit.Api.Common;
using PaySplit.Api.Services;

namespace PaySplit.Api.Controllers;

/// <summary>
/// Test helpers. Every endpoint answers 404 unless "Dev:AllowSimulatedPayIns" is true and Monnify is the
/// sandbox (see <see cref="DemoMode"/>), so they can run on a live demo but never against real money.
/// </summary>
[ApiController]
[Authorize]
[Route("api/dev")]
public class DevController(IConfiguration config, PayInService payIns) : ControllerBase
{
    private bool Enabled => DemoMode.SimulatedPayInsAllowed(config);

    [HttpGet("status")]
    public IActionResult Status() => Ok(new { simulatePayIns = Enabled });

    /// <summary>Pretend salary payment into my collection account. Runs the real ledger and split code.</summary>
    [HttpPost("simulate-payin")]
    [EnableRateLimiting("money")]
    public async Task<IActionResult> SimulatePayIn(SimulatePayInRequest req, CancellationToken ct)
    {
        if (!Enabled) return NotFound();
        var payIn = await payIns.SimulateAsync(User.GetUserId(), req.AmountKobo, req.SenderName, ct);
        return Ok(new { reference = payIn.ProviderReference, amount = payIn.Amount });
    }
}

/// <summary>Amount in kobo: from ₦100 to ₦10,000,000.</summary>
public record SimulatePayInRequest(
    [Range(10_000, 1_000_000_000, ErrorMessage = "Enter an amount between ₦100 and ₦10,000,000.")] long AmountKobo,
    [MaxLength(80)] string? SenderName = null);

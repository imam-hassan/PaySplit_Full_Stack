namespace PaySplit.Api.Common;

/// <summary>
/// The "Send test salary" box and the admin "Pay salary" shortcut record a pretend salary through the real
/// ledger and split code. They work only when Dev:AllowSimulatedPayIns is true AND Monnify is the sandbox,
/// so they can be used on a live demo but can never run against real money.
/// </summary>
public static class DemoMode
{
    public static bool SimulatedPayInsAllowed(IConfiguration config) =>
        config.GetValue("Dev:AllowSimulatedPayIns", false) && IsSandbox(config);

    public static bool IsSandbox(IConfiguration config) =>
        (config["Monnify:BaseUrl"] ?? "").Contains("sandbox", StringComparison.OrdinalIgnoreCase);
}

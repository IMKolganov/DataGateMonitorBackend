namespace DataGateMonitor.Services.Api.Auth.Registers;

/// <summary>Claims read from a validated Google ID token.</summary>
public sealed class GoogleIdentity
{
    public required string Subject { get; init; }
    public string? Email { get; init; }
    public bool EmailVerified { get; init; }
    public string? Name { get; init; }
    public string? Picture { get; init; }

    /// <summary>BCP 47 tag from the <c>locale</c> claim; Google does not always send it.</summary>
    public string? Locale { get; init; }
}

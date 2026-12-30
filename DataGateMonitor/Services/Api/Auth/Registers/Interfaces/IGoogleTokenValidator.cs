namespace DataGateMonitor.Services.Api.Auth.Registers.Interfaces;


public interface IGoogleTokenValidator
{
    Task<GoogleIdentity> ValidateAsync(string idToken, CancellationToken ct);
}

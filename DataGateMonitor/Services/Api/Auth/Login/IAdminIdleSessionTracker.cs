namespace DataGateMonitor.Services.Api.Auth.Login;

/// <summary>Tracks last activity for administrator sessions (sliding idle timeout).</summary>
public interface IAdminIdleSessionTracker
{
    void Touch(int userId);

    Task<bool> IsExpiredAsync(int userId, CancellationToken cancellationToken = default);

    void Clear(int userId);
}

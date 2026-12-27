using DataGateMonitor.Models;

namespace DataGateMonitor.Services.Api.IssuedFiles;

/// <summary>
/// Which issued files (OVPN files / Xray links) the current caller may see or act on.
/// Admin and App callers are unrestricted; other callers only reach files they own.
/// </summary>
public sealed class IssuedFileScope
{
    private readonly HashSet<string> _externalIds;

    private IssuedFileScope(bool isUnrestricted, int userId, HashSet<string> externalIds)
    {
        IsUnrestricted = isUnrestricted;
        UserId = userId;
        _externalIds = externalIds;
    }

    public static IssuedFileScope Unrestricted { get; } = new(true, 0, []);

    /// <summary>Caller without a usable identity: owns nothing.</summary>
    public static IssuedFileScope DenyAll { get; } = new(false, 0, []);

    public static IssuedFileScope ForUser(int userId, IEnumerable<string> externalIds) =>
        new(false, userId, externalIds
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .ToHashSet(StringComparer.Ordinal));

    public bool IsUnrestricted { get; }

    public int UserId { get; }

    /// <summary>
    /// A file with an owner belongs to that user only. Legacy files without an owner fall back to the
    /// external id (telegram id, google sub, ...) linked to the caller.
    /// </summary>
    public bool Owns(IOwnedIssuedFile file)
    {
        if (IsUnrestricted)
            return true;
        if (UserId <= 0)
            return false;
        if (file.OwnerUserId is { } owner)
            return owner == UserId;
        return !string.IsNullOrWhiteSpace(file.ExternalId) && _externalIds.Contains(file.ExternalId.Trim());
    }

    public bool OwnsExternalId(string externalId) =>
        IsUnrestricted
        || (UserId > 0 && !string.IsNullOrWhiteSpace(externalId) && _externalIds.Contains(externalId.Trim()));

    public List<T> Filter<T>(IEnumerable<T> files) where T : IOwnedIssuedFile =>
        IsUnrestricted ? files.ToList() : files.Where(x => Owns(x)).ToList();

    public List<(TFile File, TToken Token)> FilterWithTokens<TFile, TToken>(
        IEnumerable<(TFile File, TToken Token)> files) where TFile : IOwnedIssuedFile =>
        IsUnrestricted ? files.ToList() : files.Where(x => Owns(x.File)).ToList();
}

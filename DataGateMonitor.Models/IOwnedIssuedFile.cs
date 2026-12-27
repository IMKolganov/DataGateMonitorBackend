namespace DataGateMonitor.Models;

/// <summary>An issued client export (OVPN file or Xray link) that can belong to a user.</summary>
public interface IOwnedIssuedFile
{
    string ExternalId { get; }

    /// <summary>Null for legacy rows issued before ownership was tracked, and for node-issued files.</summary>
    int? OwnerUserId { get; }
}

using System.ComponentModel.DataAnnotations;

namespace DataGateMonitor.Models;

/// <summary>Xray (VLESS) client link record issued via DataGateXRayManager; separate from <see cref="IssuedOvpnFile"/>.</summary>
public class IssuedXrayClientLink : BaseEntity<int>, IOwnedIssuedFile
{
    [Required]
    public int VpnServerId { get; set; }

    public string ExternalId { get; set; } = string.Empty;

    /// <summary>User the link was issued for. Null for legacy rows.</summary>
    public int? OwnerUserId { get; set; }

    [Required]
    public string CommonName { get; set; } = null!;

    public string? CertId { get; set; } = string.Empty;

    public string FileName { get; set; } = null!;

    public string FilePath { get; set; } = null!;

    public DateTimeOffset IssuedAt { get; set; }

    public string IssuedTo { get; set; } = null!;

    [Required]
    public string PemFilePath { get; set; } = null!;

    [Required]
    public string CertFilePath { get; set; } = null!;

    [Required]
    public string KeyFilePath { get; set; } = null!;

    [Required]
    public string ReqFilePath { get; set; } = null!;

    [Required]
    public bool IsRevoked { get; set; } = false;

    public string Message { get; set; } = string.Empty;
}

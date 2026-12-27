using System;
using System.Collections.Generic;
using DataGateMonitor.SharedModels.DataGateXRayManager.Info;
using DataGateMonitor.SharedModels.Enums;

namespace DataGateMonitor.SharedModels.DataGateMonitor.VpnServers.Dto;

public class VpnServerDto
{
	public int Id { get; set; }

	public VpnServerType ServerType { get; set; }

	public string ServerName { get; set; } = string.Empty;

	public bool IsOnline { get; set; }

	/// <summary>
	/// Last external availability-probe result (e.g. status.rackot.ru). Owned by AvailabilityCheck only —
	/// independent of <see cref="IsOnline"/> (manager poll). Default true until the first probe.
	/// </summary>
	public bool IsAvailableByExternalProbe { get; set; } = true;

	/// <summary>
	/// When false, AvailabilityCheck skips this server and does not block Online via the probe flag.
	/// Default true.
	/// </summary>
	public bool IsAvailabilityCheckEnabled { get; set; } = true;

	public bool IsDefault { get; set; }

	public string ApiUrl { get; set; } = string.Empty;

	public double? Latitude { get; set; }

	public double? Longitude { get; set; }

    public bool IsEnableWss { get; set; }

    public bool IsPiHoleEnabled { get; set; }

	public DateTimeOffset CreateDate { get; set; }

	public DateTimeOffset LastUpdate { get; set; }

	public bool IsDeleted { get; set; }

	public bool? DcoIsEnabled { get; set; }

	public List<string> Tags { get; set; } = new List<string>();

	public int? GroupId { get; set; }

	public string? GroupName { get; set; }

	public int SortOrder { get; set; }

	public DateTimeOffset? XrayClientsPolledAt { get; set; }

	public string? XrayClientsPollError { get; set; }

	public bool IsDisabled { get; set; }

	/// <summary>Only dashboard admins see this server and may get profiles for it.</summary>
	public bool IsAdminOnly { get; set; }

	/// <summary>Service server: left out of all-server statistics; client data is shown to admins only.</summary>
	public bool IsExcludedFromStatistics { get; set; }

	/// <summary>Last reported Xray runtime configuration (transport, xHTTP, …). Null for non-Xray or older nodes.</summary>
	public XrayNodeConfigResponse? XrayNode { get; set; }

	/// <summary>When the node-reported <see cref="XrayNode"/> configuration last changed.</summary>
	public DateTimeOffset? XrayNodeConfigUpdatedAt { get; set; }
}

using DataGateMonitor.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DataGateMonitor.DataBase.ConfigurationModels;

public class AvailabilityIncidentConfiguration : BaseEntityConfiguration<AvailabilityIncident, int>
{
    public override void Configure(EntityTypeBuilder<AvailabilityIncident> entity)
    {
        base.Configure(entity);
        entity.Property(e => e.VpnServerId).IsRequired();
        entity.Property(e => e.ApiUrl).IsRequired().HasMaxLength(2048);
        entity.Property(e => e.StartedAtUtc).IsRequired();
        entity.Property(e => e.RecoveredAtUtc);
        entity.Property(e => e.Cause).IsRequired().HasMaxLength(32);
        entity.Property(e => e.Verdict).IsRequired().HasMaxLength(32);
        entity.Property(e => e.Summary).IsRequired().HasMaxLength(600);
        entity.Property(e => e.ProbeResultJson);
        entity.Property(e => e.ControlResultJson);

        entity.HasIndex(e => e.StartedAtUtc);
        entity.HasIndex(e => new { e.VpnServerId, e.RecoveredAtUtc });
    }
}

using DataGateMonitor.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DataGateMonitor.DataBase.ConfigurationModels;

public class XrayClientAppConfiguration : BaseEntityConfiguration<XrayClientApp, int>
{
    public override void Configure(EntityTypeBuilder<XrayClientApp> entity)
    {
        base.Configure(entity);
        entity.Property(e => e.CommonName).IsRequired().HasMaxLength(255);
        entity.Property(e => e.ClientName).HasMaxLength(32);
        entity.Property(e => e.ClientVersion).HasMaxLength(64);
        entity.HasIndex(e => new { e.VpnServerId, e.CommonName }).IsUnique();
        entity.HasOne<VpnServer>()
            .WithMany()
            .HasForeignKey(e => e.VpnServerId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

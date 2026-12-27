using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using DataGateMonitor.Models;

namespace DataGateMonitor.DataBase.ConfigurationModels;

public class DeviceInstalledAppConfiguration : BaseEntityConfiguration<DeviceInstalledApp, int>
{
    public override void Configure(EntityTypeBuilder<DeviceInstalledApp> entity)
    {
        base.Configure(entity);

        entity.ToTable("DeviceInstalledApps");

        entity.Property(e => e.InstallationId).IsRequired().HasMaxLength(128);
        entity.Property(e => e.PackageName).IsRequired().HasMaxLength(255);
        entity.Property(e => e.Label).HasMaxLength(256);

        // The list is personal data: it goes away together with the account.
        entity.HasOne<User>()
            .WithMany()
            .HasForeignKey(e => e.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        entity.HasIndex(e => new { e.UserId, e.InstallationId, e.PackageName }).IsUnique();
        entity.HasIndex(e => e.PackageName);
    }
}

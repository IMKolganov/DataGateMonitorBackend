using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using DataGateMonitor.Models;

namespace DataGateMonitor.DataBase.ConfigurationModels;

public class RecommendedBypassAppConfiguration : BaseEntityConfiguration<RecommendedBypassApp, int>
{
    public override void Configure(EntityTypeBuilder<RecommendedBypassApp> entity)
    {
        base.Configure(entity);

        entity.ToTable("RecommendedBypassApps");

        entity.Property(e => e.PackageName).IsRequired().HasMaxLength(255);

        entity.HasIndex(e => e.PackageName).IsUnique();
    }
}

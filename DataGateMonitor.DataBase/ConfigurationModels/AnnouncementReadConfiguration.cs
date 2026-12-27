using DataGateMonitor.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DataGateMonitor.DataBase.ConfigurationModels;

public class AnnouncementReadConfiguration : BaseEntityConfiguration<AnnouncementRead, int>
{
    public override void Configure(EntityTypeBuilder<AnnouncementRead> entity)
    {
        base.Configure(entity);

        entity.Property(e => e.ReadAt).IsRequired();

        entity.HasIndex(e => new { e.UserId, e.AnnouncementId }).IsUnique();

        // A withdrawn announcement takes its read marks with it.
        entity.HasOne<Announcement>()
            .WithMany()
            .HasForeignKey(e => e.AnnouncementId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

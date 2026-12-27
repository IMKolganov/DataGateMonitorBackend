using DataGateMonitor.Models;
using DataGateMonitor.SharedModels.DataGateMonitor.Announcements.Requests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DataGateMonitor.DataBase.ConfigurationModels;

public class AnnouncementConfiguration : BaseEntityConfiguration<Announcement, int>
{
    public override void Configure(EntityTypeBuilder<Announcement> entity)
    {
        base.Configure(entity);

        entity.Property(e => e.Title)
            .HasMaxLength(CreateAnnouncementRequest.MaxTitleLength)
            .IsRequired();

        entity.Property(e => e.Message)
            .HasMaxLength(CreateAnnouncementRequest.MaxMessageLength)
            .IsRequired();
    }
}

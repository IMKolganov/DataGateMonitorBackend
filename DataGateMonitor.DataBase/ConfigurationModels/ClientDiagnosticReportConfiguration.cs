using DataGateMonitor.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DataGateMonitor.DataBase.ConfigurationModels;

public class ClientDiagnosticReportConfiguration : IEntityTypeConfiguration<ClientDiagnosticReport>
{
    public void Configure(EntityTypeBuilder<ClientDiagnosticReport> entity)
    {
        entity.ToTable("ClientDiagnosticReports");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).ValueGeneratedOnAdd();

        entity.Property(e => e.InstallationId).HasMaxLength(64);
        entity.Property(e => e.Platform).IsRequired().HasMaxLength(32);
        entity.Property(e => e.ClientVersion).IsRequired().HasMaxLength(32);
        entity.Property(e => e.BuildNumber).HasMaxLength(32);
        entity.Property(e => e.OsVersion).HasMaxLength(64);
        entity.Property(e => e.Architecture).HasMaxLength(32);
        entity.Property(e => e.DeviceModel).HasMaxLength(64);
        entity.Property(e => e.EngineVersion).HasMaxLength(64);
        entity.Property(e => e.Protocol).HasMaxLength(32);
        entity.Property(e => e.Transport).HasMaxLength(32);
        entity.Property(e => e.SelectionMode).HasMaxLength(32);
        entity.Property(e => e.EventType).IsRequired().HasMaxLength(48);
        entity.Property(e => e.Severity).IsRequired().HasMaxLength(16);
        entity.Property(e => e.FailureStage).HasMaxLength(48);
        entity.Property(e => e.FailureReason).HasMaxLength(48);
        entity.Property(e => e.NetworkType).HasMaxLength(24);
        entity.Property(e => e.CountryCode).HasMaxLength(2).IsFixedLength();
        entity.Property(e => e.NetworkAttributionSource).HasMaxLength(32);
        entity.Property(e => e.NetworkAttributionConfidence).HasMaxLength(16);
        entity.Property(e => e.Details).HasColumnType("jsonb");

        // Idempotency: the only thing that makes concurrent duplicate ingestion safe.
        entity.HasIndex(e => e.ReportId).IsUnique();
        // Retention and "latest reports" paging.
        entity.HasIndex(e => e.ReceivedAtUtc);
        // Session timeline lookup (partial: most rows without a session do not pay for it).
        entity.HasIndex(e => new { e.ConnectionSessionId, e.SequenceNumber })
            .HasFilter("\"ConnectionSessionId\" IS NOT NULL");
        // Per-server analytics.
        entity.HasIndex(e => new { e.ServerId, e.OccurredAtUtc })
            .HasFilter("\"ServerId\" IS NOT NULL");
        // Per-version analytics.
        entity.HasIndex(e => new { e.Platform, e.ClientVersion, e.OccurredAtUtc });
        // Event / failure breakdown and time-range scans.
        entity.HasIndex(e => new { e.EventType, e.OccurredAtUtc });
        entity.HasIndex(e => new { e.FailureReason, e.OccurredAtUtc })
            .HasFilter("\"FailureReason\" IS NOT NULL");

        entity.HasMany(e => e.Attempts)
            .WithOne(a => a.Report)
            .HasForeignKey(a => a.ReportRowId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class ClientConnectionAttemptConfiguration : IEntityTypeConfiguration<ClientConnectionAttempt>
{
    public void Configure(EntityTypeBuilder<ClientConnectionAttempt> entity)
    {
        entity.ToTable("ClientConnectionAttempts");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).ValueGeneratedOnAdd();

        entity.Property(e => e.Protocol).HasMaxLength(32);
        entity.Property(e => e.Transport).HasMaxLength(32);
        entity.Property(e => e.Stage).HasMaxLength(48);
        entity.Property(e => e.Result).IsRequired().HasMaxLength(16);
        entity.Property(e => e.Reason).HasMaxLength(48);

        entity.HasIndex(e => e.ReportRowId);
        entity.HasIndex(e => new { e.ServerId, e.OccurredAtUtc })
            .HasFilter("\"ServerId\" IS NOT NULL");
        entity.HasIndex(e => e.ReceivedAtUtc);
        // Database-enforced idempotency of attempts: one row per non-null attemptId, any number of rows without one.
        entity.HasIndex(e => e.AttemptId).IsUnique().HasFilter("\"AttemptId\" IS NOT NULL");
    }
}

public class ClientDiagnosticServerAvailabilitySnapshotConfiguration : IEntityTypeConfiguration<ClientDiagnosticServerAvailabilitySnapshot>
{
    public void Configure(EntityTypeBuilder<ClientDiagnosticServerAvailabilitySnapshot> entity)
    {
        entity.ToTable("ClientDiagnosticServerAvailabilitySnapshots");
        entity.HasKey(e => e.Id);
        entity.Property(e => e.Id).ValueGeneratedOnAdd();
        // No FK on purpose: history must outlive a deleted server and the monitoring tables are never touched.
        entity.HasIndex(e => new { e.VpnServerId, e.ObservedAtUtc });
        entity.HasIndex(e => e.ObservedAtUtc);
    }
}

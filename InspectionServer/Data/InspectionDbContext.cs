using InspectionServer.Models;
using Microsoft.EntityFrameworkCore;

namespace InspectionServer.Data;

public sealed class InspectionDbContext(DbContextOptions<InspectionDbContext> options) : DbContext(options)
{
    public DbSet<Machine> Machines => Set<Machine>();
    public DbSet<HourlyReport> HourlyReports => Set<HourlyReport>();
    public DbSet<ModelChangeReport> ModelChangeReports => Set<ModelChangeReport>();
    public DbSet<MachineSnapshot> MachineSnapshots => Set<MachineSnapshot>();
    public DbSet<AgentRequest> AgentRequests => Set<AgentRequest>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Machine>(entity =>
        {
            entity.ToTable("machines");
            entity.HasKey(x => x.MachineId);
            entity.Property(x => x.MachineId).HasColumnName("machine_id").HasMaxLength(100);
            entity.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(200);
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
        });

        ConfigureReport(modelBuilder.Entity<HourlyReport>());
        modelBuilder.Entity<HourlyReport>(entity =>
        {
            entity.ToTable("hourly_reports");
            entity.Property(x => x.PeriodStart).HasColumnName("period_start");
            entity.Property(x => x.PeriodEnd).HasColumnName("period_end");
            entity.HasIndex(x => new { x.MachineId, x.PeriodStart, x.PeriodEnd }).IsUnique();
        });

        ConfigureReport(modelBuilder.Entity<ModelChangeReport>());
        modelBuilder.Entity<ModelChangeReport>(entity =>
        {
            entity.ToTable("model_change_reports");
            entity.Property(x => x.ChangeTime).HasColumnName("change_time");
            entity.Property(x => x.Model).HasColumnName("model").HasMaxLength(200);
            entity.HasIndex(x => new { x.MachineId, x.ChangeTime, x.Model }).IsUnique();
        });

        ConfigureReport(modelBuilder.Entity<MachineSnapshot>());
        modelBuilder.Entity<MachineSnapshot>(entity =>
        {
            entity.ToTable("machine_snapshots");
            entity.Property(x => x.SnapshotTime).HasColumnName("snapshot_time");
            entity.HasIndex(x => new { x.MachineId, x.SnapshotTime }).IsUnique();
        });

        modelBuilder.Entity<AgentRequest>(entity =>
        {
            entity.ToTable("agent_requests");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasColumnName("id");
            entity.Property(x => x.MachineId).HasColumnName("machine_id").HasMaxLength(100);
            entity.Property(x => x.RequestType).HasColumnName("request_type").HasMaxLength(100);
            entity.Property(x => x.PayloadJson).HasColumnName("payload").HasColumnType("jsonb");
            entity.Property(x => x.Status).HasColumnName("status").HasMaxLength(30);
            entity.Property(x => x.CreatedAt).HasColumnName("created_at");
            entity.Property(x => x.LastPolledAt).HasColumnName("last_polled_at");
            entity.Property(x => x.AcknowledgedAt).HasColumnName("acknowledged_at");
            entity.HasIndex(x => new { x.MachineId, x.Status });
        });
    }

    private static void ConfigureReport<T>(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<T> entity)
        where T : StoredReport
    {
        entity.HasKey(x => x.Id);
        entity.Property(x => x.Id).HasColumnName("id");
        entity.Property(x => x.MachineId).HasColumnName("machine_id").HasMaxLength(100);
        entity.Property(x => x.IsRegistered).HasColumnName("is_registered");
        entity.Property(x => x.ClassCountJson).HasColumnName("class_count").HasColumnType("jsonb");
        entity.Property(x => x.ClusterJson).HasColumnName("cluster").HasColumnType("jsonb");
        entity.Property(x => x.RawPayloadJson).HasColumnName("raw_payload").HasColumnType("jsonb");
        entity.Property(x => x.ReceivedAt).HasColumnName("received_at");
        entity.HasIndex(x => x.ReceivedAt);
    }
}

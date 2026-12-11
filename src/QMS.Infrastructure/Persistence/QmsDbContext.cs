using Microsoft.EntityFrameworkCore;
using QMS.Domain.Entities;
using QMS.Domain.Enums;

namespace QMS.Infrastructure.Persistence;

public sealed class QmsDbContext : DbContext
{
    public QmsDbContext(DbContextOptions<QmsDbContext> options) : base(options) { }

    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<CustomerFavoriteBranch> CustomerFavoriteBranches => Set<CustomerFavoriteBranch>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<BranchOperatingHour> BranchOperatingHours => Set<BranchOperatingHour>();
    public DbSet<ServiceType> ServiceTypes => Set<ServiceType>();
    public DbSet<BranchQueue> BranchQueues => Set<BranchQueue>();
    public DbSet<Counter> Counters => Set<Counter>();
    public DbSet<CounterAllowedService> CounterAllowedServices => Set<CounterAllowedService>();
    public DbSet<CounterDefault> CounterDefaults => Set<CounterDefault>();
    public DbSet<CounterDefaultService> CounterDefaultServices => Set<CounterDefaultService>();
    public DbSet<BranchCounterDefaultState> BranchCounterDefaultStates => Set<BranchCounterDefaultState>();
    public DbSet<Staff> StaffMembers => Set<Staff>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<QueueEntry> QueueEntries => Set<QueueEntry>();
    public DbSet<ServiceSessionLog> ServiceSessionLogs => Set<ServiceSessionLog>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<AnalyticsSummary> AnalyticsSummaries => Set<AnalyticsSummary>();
    public DbSet<MlTrainingObservation> MlTrainingObservations => Set<MlTrainingObservation>();
    public DbSet<WaitPrediction> WaitPredictions => Set<WaitPrediction>();
    public DbSet<RefreshSession> RefreshSessions => Set<RefreshSession>();
    public DbSet<CustomerPasswordResetToken> CustomerPasswordResetTokens => Set<CustomerPasswordResetToken>();
    public DbSet<QueueMovement> QueueMovements => Set<QueueMovement>();
    public DbSet<BranchClosure> BranchClosures => Set<BranchClosure>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Customer>(e =>
        {
            e.ToTable("CUSTOMERS");
            e.HasIndex(x => x.Email).IsUnique();
            e.HasIndex(x => x.EmailVerificationToken).IsUnique().HasFilter("[EmailVerificationToken] IS NOT NULL");
            e.Property(x => x.Email).HasMaxLength(256);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.EmailVerificationToken).HasMaxLength(128);
            e.Property(x => x.EmailOtpCode).HasMaxLength(6);
            e.Property(x => x.PasswordResetOtpCode).HasMaxLength(6);
            e.Property(x => x.ExpoPushToken).HasMaxLength(200);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00')");
        });

        modelBuilder.Entity<CustomerFavoriteBranch>(e =>
        {
            e.ToTable("CUSTOMER_FAVORITE_BRANCHES");
            e.HasKey(x => new { x.CustomerId, x.BranchId });
            e.HasOne(x => x.Customer)
                .WithMany(c => c.FavoriteBranches)
                .HasForeignKey(x => x.CustomerId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Branch)
                .WithMany()
                .HasForeignKey(x => x.BranchId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Branch>(e =>
        {
            e.ToTable("BRANCHES");
            e.HasIndex(x => x.BranchCode).IsUnique();
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Address).HasMaxLength(400);
            e.Property(x => x.State).HasMaxLength(80);
            e.Property(x => x.OperatingHours).HasMaxLength(200);
            e.Property(x => x.ImageUrl).HasMaxLength(800);
        });

        modelBuilder.Entity<BranchClosure>(e =>
        {
            e.ToTable("BRANCH_CLOSURES");
            e.Property(x => x.Reason).HasMaxLength(500);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00')");
            e.HasOne(x => x.Branch)
                .WithMany(b => b.Closures)
                .HasForeignKey(x => x.BranchId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BranchOperatingHour>(e =>
        {
            e.ToTable("BRANCH_OPERATING_HOURS");
            e.HasIndex(x => new { x.BranchId, x.DayOfWeek }).IsUnique();
            e.Property(x => x.DayOfWeek).HasMaxLength(20);
            e.HasOne(x => x.Branch)
                .WithMany(b => b.OperatingHoursSchedule)
                .HasForeignKey(x => x.BranchId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ServiceType>(e =>
        {
            e.ToTable("SERVICES");
            e.HasIndex(x => new { x.BranchId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(32);
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasOne(x => x.Branch).WithMany(b => b.Services).HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Queue).WithMany(q => q.Services).HasForeignKey(x => x.QueueId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<BranchQueue>(e =>
        {
            e.ToTable("SERVICE_QUEUES");
            e.HasIndex(x => new { x.BranchId, x.TicketPrefix }).IsUnique();
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.TicketPrefix).HasMaxLength(8);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00')");
            e.HasOne(x => x.Branch).WithMany(b => b.ServiceQueues).HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Counter>(e =>
        {
            e.ToTable("COUNTERS");
            e.HasIndex(x => new { x.BranchId, x.Number }).IsUnique();
            e.HasOne(x => x.Branch).WithMany(b => b.Counters).HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.AssignedStaff).WithMany().HasForeignKey(x => x.StaffId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.CurrentServiceType).WithMany().HasForeignKey(x => x.CurrentServiceTypeId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<CounterAllowedService>(e =>
        {
            e.ToTable("COUNTER_ALLOWED_SERVICES");
            e.HasKey(x => new { x.CounterId, x.ServiceTypeId });
            e.HasOne(x => x.Counter)
                .WithMany(c => c.AllowedServices)
                .HasForeignKey(x => x.CounterId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.ServiceType)
                .WithMany(s => s.CounterCapabilities)
                .HasForeignKey(x => x.ServiceTypeId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<CounterDefault>(e =>
        {
            e.ToTable("COUNTER_DEFAULTS");
            e.HasKey(x => x.CounterId);
            e.HasOne(x => x.Counter).WithOne().HasForeignKey<CounterDefault>(x => x.CounterId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Staff).WithMany().HasForeignKey(x => x.StaffId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<CounterDefaultService>(e =>
        {
            e.ToTable("COUNTER_DEFAULT_SERVICES");
            e.HasKey(x => new { x.CounterId, x.ServiceTypeId });
            e.HasOne(x => x.CounterDefault).WithMany(d => d.Services).HasForeignKey(x => x.CounterId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.ServiceType).WithMany().HasForeignKey(x => x.ServiceTypeId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<BranchCounterDefaultState>(e =>
        {
            e.ToTable("BRANCH_COUNTER_DEFAULT_STATE");
            e.HasKey(x => x.BranchId);
            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Staff>(e =>
        {
            e.ToTable("STAFF");
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(256);
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasOne(x => x.Branch).WithMany(b => b.StaffMembers).HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Booking>(e =>
        {
            e.ToTable("BOOKINGS");
            e.HasOne(x => x.Customer).WithMany(u => u.Bookings).HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.ServiceType).WithMany(s => s.Bookings).HasForeignKey(x => x.ServiceTypeId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.QueueEntry).WithOne(q => q.Booking).HasForeignKey<QueueEntry>(q => q.BookingId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<QueueEntry>(e =>
        {
            e.ToTable("QUEUE_TICKETS");
            e.HasIndex(x => x.BookingId).IsUnique().HasFilter("[BookingId] IS NOT NULL");
            // Ticket numbers reset daily; unique per branch + calendar day
            e.HasIndex(x => new { x.BranchId, x.ServiceDay, x.TicketNumber })
                .IsUnique();
            e.Property(x => x.TicketNumber).HasMaxLength(32);
            e.Property(x => x.WalkInDeviceId).HasMaxLength(64);
            e.HasIndex(x => new { x.BranchId, x.WalkInDeviceId }).HasFilter("[WalkInDeviceId] IS NOT NULL");
            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.ServiceType).WithMany(s => s.QueueEntries).HasForeignKey(x => x.ServiceTypeId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.Queue).WithMany(q => q.QueueEntries).HasForeignKey(x => x.QueueId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.Counter).WithMany().HasForeignKey(x => x.CounterId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<QueueMovement>(e =>
        {
            e.ToTable("QUEUE_MOVEMENTS");
            e.HasIndex(x => new { x.QueueEntryId, x.MovedAt });
            e.HasOne(x => x.QueueEntry)
                .WithMany(q => q.Movements)
                .HasForeignKey(x => x.QueueEntryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ServiceSessionLog>(e =>
        {
            e.ToTable("SERVICE_LOGS");
            e.HasOne(x => x.ServiceType).WithMany(s => s.ServiceLogs).HasForeignKey(x => x.ServiceTypeId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Notification>(e =>
        {
            e.ToTable("NOTIFICATIONS");
            e.Property(x => x.Message).HasMaxLength(2000);
            e.HasOne(x => x.Customer).WithMany(u => u.Notifications).HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Booking).WithMany(b => b.Notifications).HasForeignKey(x => x.BookingId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<AnalyticsSummary>(e =>
        {
            e.ToTable("ANALYTICS_SUMMARY");
            e.HasIndex(x => new { x.BranchId, x.ReportDate }).IsUnique();
            e.Property(x => x.PeakHourLabel).HasMaxLength(64);
            e.HasOne(x => x.Branch).WithMany(b => b.AnalyticsSummaries).HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MlTrainingObservation>(e =>
        {
            e.ToTable("ML_TRAINING_DATA");
            e.HasIndex(x => x.QueueEntryId); // fast lookup for target attachment
            e.HasIndex(x => x.SnapshotAt);   // time-based train/test split
            e.Property(x => x.ServiceCode).HasMaxLength(32);
            e.Property(x => x.FeatureSchemaVersion).HasMaxLength(16);
            e.Property(x => x.TicketPrefix).HasMaxLength(8);
            e.HasOne(x => x.Branch).WithMany(b => b.MlTrainingObservations).HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.ServiceType).WithMany(s => s.MlTrainingObservations).HasForeignKey(x => x.ServiceTypeId).OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<WaitPrediction>(e =>
        {
            e.ToTable("WAIT_PREDICTIONS");
            e.HasIndex(x => x.QueueEntryId); // target attachment + audit lookup
            e.Property(x => x.ModelVersion).HasMaxLength(64);
            e.Property(x => x.FeatureSchemaVersion).HasMaxLength(16);
        });

        modelBuilder.Entity<RefreshSession>(e =>
        {
            e.ToTable("REFRESH_SESSIONS");
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.Property(x => x.TokenHash).HasMaxLength(64);
        });

        modelBuilder.Entity<CustomerPasswordResetToken>(e =>
        {
            e.ToTable("CUSTOMER_PASSWORD_RESET_TOKENS");
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.Property(x => x.Email).HasMaxLength(256);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.CreatedAt).HasDefaultValueSql("TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00')");
        });
    }
}

using Microsoft.EntityFrameworkCore;
using ExchangeTest.Models;

namespace ExchangeTest.Data
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
        }

        public DbSet<Meeting> Meetings { get; set; }
        public DbSet<CompletedMeeting> CompletedMeetings { get; set; } = null!;
        public DbSet<Profile> Profiles { get; set; }
        public DbSet<ManagerSubordinate> ManagerSubordinates { get; set; }
        public DbSet<MeetingRecording> MeetingRecordings { get; set; } = null!;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // Configure Meeting entity
            modelBuilder.Entity<Meeting>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.ExchangeId).IsRequired();
                entity.Property(e => e.Subject).IsRequired().HasMaxLength(500);
                entity.Property(e => e.Location).HasMaxLength(200);
                entity.Property(e => e.Body).HasMaxLength(2000);
                entity.Property(e => e.CreatedBy).HasMaxLength(100);
                entity.Property(e => e.AttendeesJson).HasMaxLength(1000);
                entity.Property(e => e.ExchangeLocation).HasMaxLength(200);
                entity.Property(e => e.ExchangeSubject).HasMaxLength(500);

                // Index for faster queries
                entity.HasIndex(e => e.ExchangeId);
                entity.HasIndex(e => e.Start);
                entity.HasIndex(e => e.CreatedBy);
            });

            // Configure MeetingRecording entity
            modelBuilder.Entity<MeetingRecording>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.AudioBlobUrl).HasMaxLength(1000);
                entity.Property(e => e.ErrorMessage).HasMaxLength(1000);

                // Index for faster queries
                entity.HasIndex(e => e.CompletedMeetingId);
                entity.HasIndex(e => e.Status);
                entity.HasIndex(e => e.CreatedAt);
            });

            // Configure Profile entity
            modelBuilder.Entity<Profile>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Email).IsRequired().HasMaxLength(255);
                entity.Property(e => e.FirstName).HasMaxLength(100);
                entity.Property(e => e.LastName).HasMaxLength(100);

                // Unique constraint on email (primary business identifier)
                entity.HasIndex(e => e.Email).IsUnique();
            });

            // Configure ManagerSubordinate entity
            modelBuilder.Entity<ManagerSubordinate>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.Property(e => e.MeetingIntervalDays).HasDefaultValue(30);

                // Foreign key relationships
                entity.HasOne<Profile>()
                    .WithMany()
                    .HasForeignKey(e => e.ManagerId)
                    .OnDelete(DeleteBehavior.Restrict);

                entity.HasOne<Profile>()
                    .WithMany()
                    .HasForeignKey(e => e.SubordinateId)
                    .OnDelete(DeleteBehavior.Restrict);

                // Ensure a manager-subordinate pair is unique
                entity.HasIndex(e => new { e.ManagerId, e.SubordinateId }).IsUnique();
            });
        }
    }
}
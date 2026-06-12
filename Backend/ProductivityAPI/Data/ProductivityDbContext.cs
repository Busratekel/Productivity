using Microsoft.EntityFrameworkCore;
using ProductivityAPI.Models;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ProductivityAPI.Data
{
    public class ProductivityDbContext : DbContext
    {
        public ProductivityDbContext(DbContextOptions<ProductivityDbContext> options) : base(options)
        {
        }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            base.OnConfiguring(optionsBuilder);
            optionsBuilder.ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning));
        }

        // DbSets
        public DbSet<Employee> Employees { get; set; }
        public DbSet<Machine> Machines { get; set; }
        public DbSet<Shift> Shifts { get; set; }
        public DbSet<ShiftBreak> ShiftBreaks { get; set; }
        public DbSet<WorkSession> WorkSessions { get; set; }
        public DbSet<MachineSession> MachineSessions { get; set; } // YENİ: Makine çalışma seansları
        public DbSet<MachineEvent> MachineEvents { get; set; }
        public DbSet<WorkerEvent> WorkerEvents { get; set; }
        public DbSet<PLCData> PLCData { get; set; }
        public DbSet<EfficiencyReport> EfficiencyReports { get; set; }
        public DbSet<ProductionOrder> ProductionOrders { get; set; }
        public DbSet<TailoringStation> TailoringStations { get; set; }
        public DbSet<PackagingStation> PackagingStations { get; set; }
        public DbSet<EmployeeClockIn> EmployeeClockIns { get; set; }
        public DbSet<MachineGroup> MachineGroups { get; set; }
        public DbSet<MachineShiftAssignment> MachineShiftAssignments { get; set; }
        public DbSet<MachineBreakPolicy> MachineBreakPolicies { get; set; }
        public DbSet<ShiftRevision> ShiftRevisions { get; set; }
        public DbSet<ShiftRevisionBreak> ShiftRevisionBreaks { get; set; }
        public DbSet<AdminUser> AdminUsers { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<AdminUser>(entity =>
            {
                entity.HasKey(u => u.Id);
                entity.HasIndex(u => u.Username).IsUnique();
                entity.Property(u => u.Username).IsRequired().HasMaxLength(100);
                entity.Property(u => u.Password).IsRequired().HasMaxLength(200);
            });

            // Employee configuration
            modelBuilder.Entity<Employee>(entity =>
            {
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.CardNumber).IsUnique();
                entity.Property(e => e.Name).IsRequired().HasMaxLength(100);
                entity.Property(e => e.CardNumber).IsRequired().HasMaxLength(50);
                entity.Property(e => e.Password).HasMaxLength(200);
            });

            // Machine configuration
            modelBuilder.Entity<Machine>(entity =>
            {
                entity.HasKey(m => m.Id);
                entity.Property(m => m.Name).IsRequired().HasMaxLength(100);
            });

            // Shift configuration
            modelBuilder.Entity<Shift>(entity =>
            {
                entity.HasKey(s => s.Id);
                entity.Property(s => s.Name).IsRequired().HasMaxLength(100);
                entity.HasMany(s => s.ShiftBreaks)
                    .WithOne(sb => sb.Shift)
                    .HasForeignKey(sb => sb.ShiftId)
                    .OnDelete(DeleteBehavior.Cascade);
                entity.HasMany(s => s.MachineShiftAssignments)
                    .WithOne(msa => msa.Shift)
                    .HasForeignKey(msa => msa.ShiftId)
                    .OnDelete(DeleteBehavior.Cascade);
            });
            
            // ShiftBreak configuration
            modelBuilder.Entity<ShiftBreak>(entity =>
            {
                entity.HasKey(sb => sb.Id);
                entity.Property(sb => sb.Name).IsRequired().HasMaxLength(100);
                entity.HasOne(sb => sb.Shift)
                    .WithMany(s => s.ShiftBreaks)
                    .HasForeignKey(sb => sb.ShiftId)
                    .OnDelete(DeleteBehavior.Cascade);
                entity.HasMany(sb => sb.MachineBreakPolicies)
                    .WithOne(mbp => mbp.ShiftBreak)
                    .HasForeignKey(mbp => mbp.ShiftBreakId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            // MachineShiftAssignment configuration
            modelBuilder.Entity<MachineShiftAssignment>(entity =>
            {
                entity.HasKey(msa => msa.Id);
                entity.HasOne(msa => msa.Machine)
                    .WithMany(m => m.MachineShiftAssignments)
                    .HasForeignKey(msa => msa.MachineId)
                    .OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(msa => msa.Shift)
                    .WithMany(s => s.MachineShiftAssignments)
                    .HasForeignKey(msa => msa.ShiftId)
                    .OnDelete(DeleteBehavior.Cascade);
                entity.HasIndex(msa => new { msa.MachineId, msa.ShiftId, msa.StartDate, msa.EndDate });
            });

            modelBuilder.Entity<ShiftRevision>(entity =>
            {
                entity.HasKey(r => r.Id);
                entity.Property(r => r.Name).IsRequired().HasMaxLength(100);
                entity.HasOne(r => r.Shift)
                    .WithMany()
                    .HasForeignKey(r => r.ShiftId)
                    .OnDelete(DeleteBehavior.Cascade);
                entity.HasIndex(r => new { r.ShiftId, r.ValidFrom });
            });

            modelBuilder.Entity<ShiftRevisionBreak>(entity =>
            {
                entity.HasKey(b => b.Id);
                entity.Property(b => b.Name).IsRequired().HasMaxLength(100);
                entity.HasOne(b => b.ShiftRevision)
                    .WithMany(r => r.Breaks)
                    .HasForeignKey(b => b.ShiftRevisionId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            // MachineBreakPolicy configuration
            modelBuilder.Entity<MachineBreakPolicy>(entity =>
            {
                entity.HasKey(mbp => mbp.Id);
                entity.HasOne(mbp => mbp.Machine)
                    .WithMany(m => m.MachineBreakPolicies)
                    .HasForeignKey(mbp => mbp.MachineId)
                    .OnDelete(DeleteBehavior.Cascade);
                entity.HasOne(mbp => mbp.ShiftBreak)
                    .WithMany(sb => sb.MachineBreakPolicies)
                    .HasForeignKey(mbp => mbp.ShiftBreakId)
                    .OnDelete(DeleteBehavior.Cascade);
                entity.HasIndex(mbp => new { mbp.MachineId, mbp.ShiftBreakId }).IsUnique();
            });

            // WorkSession configuration
            modelBuilder.Entity<WorkSession>(entity =>
            {
                entity.HasKey(ws => ws.Id);
                entity.HasOne(ws => ws.Employee)
                    .WithMany(e => e.WorkSessions)
                    .HasForeignKey(ws => ws.EmployeeId);
                entity.HasOne(ws => ws.Machine)
                    .WithMany(m => m.WorkSessions)
                    .HasForeignKey(ws => ws.MachineId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(ws => ws.TailoringStation)
                    .WithMany(ts => ts.WorkSessions)
                    .HasForeignKey(ws => ws.TailoringStationId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(ws => ws.PackagingStation)
                    .WithMany(ps => ps.WorkSessions)
                    .HasForeignKey(ws => ws.PackagingStationId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(ws => ws.ProductionOrder)
                    .WithMany(po => po.WorkSessions)
                    .HasForeignKey(ws => ws.ProductionOrderId)
                    .OnDelete(DeleteBehavior.SetNull);
            });

            // MachineSession configuration (YENİ)
            modelBuilder.Entity<MachineSession>(entity =>
            {
                entity.HasKey(ms => ms.Id);
                entity.HasOne(ms => ms.Machine)
                    .WithMany(m => m.MachineSessions)
                    .HasForeignKey(ms => ms.MachineId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.HasOne(ms => ms.ProductionOrder)
                    .WithMany()
                    .HasForeignKey(ms => ms.ProductionOrderId)
                    .OnDelete(DeleteBehavior.SetNull);
            });

            // MachineEvent configuration (REFACTORED: Sadece duruş sebepleri)
            modelBuilder.Entity<MachineEvent>(entity =>
            {
                entity.HasKey(me => me.Id);
                entity.HasOne(me => me.Machine)
                    .WithMany(m => m.MachineEvents)
                    .HasForeignKey(me => me.MachineId)
                    .OnDelete(DeleteBehavior.Restrict);
                entity.Property(me => me.EventType).HasConversion<int>();
            });

            // WorkerEvent configuration
            modelBuilder.Entity<WorkerEvent>(entity =>
            {
                entity.HasKey(we => we.Id);
                entity.HasOne(we => we.Employee)
                    .WithMany(e => e.WorkerEvents)
                    .HasForeignKey(we => we.EmployeeId);
                entity.HasOne(we => we.WorkSession)
                    .WithMany(ws => ws.WorkerEvents)
                    .HasForeignKey(we => we.WorkSessionId);
                entity.Property(we => we.EventType).HasConversion<int>();
            });

            // PLCData configuration
            modelBuilder.Entity<PLCData>(entity =>
            {
                entity.HasKey(pd => pd.Id);
                entity.HasOne(pd => pd.Machine)
                    .WithMany(m => m.PLCData)
                    .HasForeignKey(pd => pd.MachineId);
            });

            // EfficiencyReport configuration
            modelBuilder.Entity<EfficiencyReport>(entity =>
            {
                entity.HasKey(er => er.Id);
                entity.HasOne(er => er.Employee)
                    .WithMany()
                    .HasForeignKey(er => er.EmployeeId);
                entity.HasOne(er => er.Machine)
                    .WithMany()
                    .HasForeignKey(er => er.MachineId);
            });

            // ProductionOrder configuration
            modelBuilder.Entity<ProductionOrder>(entity =>
            {
                entity.HasKey(po => po.Id);
                entity.HasIndex(po => po.OrderCode).IsUnique();
                entity.Property(po => po.OrderCode).IsRequired().HasMaxLength(50);
                entity.Property(po => po.ProductName).IsRequired().HasMaxLength(200);
                entity.HasOne(po => po.Machine)
                    .WithMany()
                    .HasForeignKey(po => po.MachineId)
                    .OnDelete(DeleteBehavior.Restrict);
            });

            // TailoringStation configuration
            modelBuilder.Entity<TailoringStation>(entity =>
            {
                entity.HasKey(ts => ts.Id);
                entity.Property(ts => ts.Name).IsRequired().HasMaxLength(100);
            });

            // PackagingStation configuration
            modelBuilder.Entity<PackagingStation>(entity =>
            {
                entity.HasKey(ps => ps.Id);
                entity.Property(ps => ps.Name).IsRequired().HasMaxLength(100);
                entity.Property(ps => ps.ProductName).HasMaxLength(100);
            });

            // EmployeeClockIn configuration
            modelBuilder.Entity<EmployeeClockIn>(entity =>
            {
                entity.HasKey(ec => ec.Id);
                entity.HasOne(ec => ec.Employee)
                    .WithMany()
                    .HasForeignKey(ec => ec.EmployeeId)
                    .OnDelete(DeleteBehavior.Restrict);
            });
            // MachineGroup configuration
                    modelBuilder.Entity<MachineGroup>(entity =>
                    {
                        entity.HasKey(g => g.Id);
                        entity.Property(g => g.Name).IsRequired().HasMaxLength(100);
                        entity.HasOne(g => g.ParentGroup)
                            .WithMany(g => g.SubGroups)
                            .HasForeignKey(g => g.ParentGroupId)
                            .OnDelete(DeleteBehavior.Restrict);
                    });

                    // Machine - MachineGroup relation
                    modelBuilder.Entity<Machine>(entity =>
                    {
                        entity.HasOne(m => m.Group)
                            .WithMany(g => g.Machines)
                            .HasForeignKey(m => m.GroupId)
                            .OnDelete(DeleteBehavior.Restrict);
                    });

            // Seed data
            SeedData(modelBuilder);
        }

        private void SeedData(ModelBuilder modelBuilder)
        {
            // Seed kaldırıldı: Migration tabanlaması sonrası güvenli tohumlama için ayrı migration kullanılıyor
        }
    }
}

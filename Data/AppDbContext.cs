using ASPDOTNET.Models;
using Microsoft.EntityFrameworkCore;

namespace ASPDOTNET.Data
{
    public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
    {

        public DbSet<AppUser> AppUsers => Set<AppUser>();

        public DbSet<HomeContent> HomeContents => Set<HomeContent>();

        public DbSet<Reminder> Reminders => Set<Reminder>();

        public DbSet<ReminderCategory> ReminderCategories => Set<ReminderCategory>();

        public DbSet<Student> Students => Set<Student>();

        public DbSet<StudentOption> StudentOptions => Set<StudentOption>();

        public DbSet<StudentChoice> StudentChoices => Set<StudentChoice>();

        public DbSet<Course> Courses => Set<Course>();

        public DbSet<CourseCategory> CourseCategories => Set<CourseCategory>();

        public DbSet<CourseItem> CourseItems => Set<CourseItem>();

        public DbSet<StudentEnrollment> StudentEnrollments => Set<StudentEnrollment>();

        public DbSet<StudentRecord> StudentRecords => Set<StudentRecord>();

        public DbSet<StudentAdmission> StudentAdmissions => Set<StudentAdmission>();

        public DbSet<StudentBatch> StudentBatches => Set<StudentBatch>();

        public DbSet<StudentLog> StudentLogs => Set<StudentLog>();

        public DbSet<StudentType> StudentTypes => Set<StudentType>();

        public DbSet<StudentVisit> StudentVisits => Set<StudentVisit>();

        public DbSet<StudentExam> StudentExams => Set<StudentExam>();

        public DbSet<StudentMark> StudentMarks => Set<StudentMark>();

        public DbSet<SiteNotice> SiteNotices => Set<SiteNotice>();

        public DbSet<NoticeRead> NoticeReads => Set<NoticeRead>();

        public DbSet<ClassRoutine> ClassRoutines => Set<ClassRoutine>();

        public DbSet<RoutineChange> RoutineChanges => Set<RoutineChange>();

        public DbSet<LibraryBook> LibraryBooks => Set<LibraryBook>();

        public DbSet<LibraryLoan> LibraryLoans => Set<LibraryLoan>();

        public DbSet<LibraryRequest> LibraryRequests => Set<LibraryRequest>();

        public DbSet<Teacher> Teachers => Set<Teacher>();

        public DbSet<TeacherRating> TeacherRatings => Set<TeacherRating>();

        public DbSet<TeacherResource> TeacherResources => Set<TeacherResource>();

        public DbSet<TeacherResourceRating> TeacherResourceRatings => Set<TeacherResourceRating>();

        public DbSet<CourseRating> CourseRatings => Set<CourseRating>();

        public DbSet<FeatureCategory> FeatureCategories => Set<FeatureCategory>();

        public DbSet<FeatureItem> FeatureItems => Set<FeatureItem>();

        public DbSet<MemoryAlbum> MemoryAlbums => Set<MemoryAlbum>();

        public DbSet<MemoryItem> MemoryItems => Set<MemoryItem>();

        public DbSet<MemoryPhoto> MemoryPhotos => Set<MemoryPhoto>();

        public DbSet<MemoryVideo> MemoryVideos => Set<MemoryVideo>();

        public DbSet<MemoryLike> MemoryLikes => Set<MemoryLike>();

        public DbSet<MemoryComment> MemoryComments => Set<MemoryComment>();

        public DbSet<ContentRating> ContentRatings => Set<ContentRating>();

        public DbSet<ActivityType> ActivityTypes => Set<ActivityType>();

        public DbSet<ActivityItem> ActivityItems => Set<ActivityItem>();

        public DbSet<ActivityPartner> ActivityPartners => Set<ActivityPartner>();

        public DbSet<ActivityRegistration> ActivityRegistrations => Set<ActivityRegistration>();

        public DbSet<ActivityPartnerKind> ActivityPartnerKinds => Set<ActivityPartnerKind>();

        public DbSet<ActivityFile> ActivityFiles => Set<ActivityFile>();

        public DbSet<ActivityNotice> ActivityNotices => Set<ActivityNotice>();

        public DbSet<PaymentFee> PaymentFees => Set<PaymentFee>();

        public DbSet<PaymentTransaction> PaymentTransactions => Set<PaymentTransaction>();

        public DbSet<PaymentLink> PaymentLinks => Set<PaymentLink>();

        public DbSet<ContactThread> ContactThreads => Set<ContactThread>();

        public DbSet<ContactMessage> ContactMessages => Set<ContactMessage>();

        public DbSet<ContactAttachment> ContactAttachments => Set<ContactAttachment>();

        public DbSet<ContactInfo> ContactInfos => Set<ContactInfo>();

        public DbSet<ContactEmail> ContactEmails => Set<ContactEmail>();

        public DbSet<ContactSocial> ContactSocials => Set<ContactSocial>();

        public DbSet<ContactSocialFile> ContactSocialFiles => Set<ContactSocialFile>();

        public DbSet<ContactReady> ContactReadies => Set<ContactReady>();

        public DbSet<ContactFaq> ContactFaqs => Set<ContactFaq>();

        public DbSet<FormField> FormFields => Set<FormField>();

        public DbSet<FormValue> FormValues => Set<FormValue>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<AppUser>(e =>
            {
                e.Property(u => u.CreatedAt)
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                e.HasIndex(u => new { u.Email, u.Role })
                    .IsUnique();
            });

            modelBuilder.Entity<HomeContent>(e =>
            {
                e.Property(h => h.CreatedAt)
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                e.Property(h => h.Layout)
                    .HasDefaultValue("Left");

                e.Property(h => h.IsPublished)
                    .HasDefaultValue(false);

                e.HasIndex(h => new { h.Layout, h.DisplayOrder });
            });

            modelBuilder.Entity<Reminder>(e =>
            {
                e.Property(r => r.CreatedAt)
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                e.HasIndex(r => r.EventAt);
            });

            modelBuilder.Entity<ReminderCategory>(e =>
            {
                e.HasIndex(c => c.Name).IsUnique();
            });

            modelBuilder.Entity<Student>(e =>
            {
                // "Students" already exists in this database (used by other pages), so this page has its own table.
                e.ToTable("StudentProfiles");

                e.Property(x => x.CreatedAt)
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                e.Property(x => x.Status)
                    .HasDefaultValue("active");

                e.HasIndex(x => x.ClassName);
                e.HasIndex(x => x.Serial);
                e.HasIndex(x => x.FullName);
            });

            modelBuilder.Entity<StudentOption>(e =>
            {
                e.HasIndex(x => x.Name).IsUnique();
            });

            modelBuilder.Entity<StudentChoice>(e =>
            {
                e.HasIndex(x => new { x.Kind, x.Name }).IsUnique();
            });

            modelBuilder.Entity<CourseItem>(e =>
            {
                e.Property(x => x.CreatedAt)
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                e.HasIndex(x => x.Category);
                e.HasIndex(x => x.TeacherId);
                e.HasIndex(x => x.DisplayOrder);
            });

            modelBuilder.Entity<Teacher>(e =>
            {
                // its own table, so nothing that may already exist in the database is touched
                e.ToTable("TeacherProfiles");

                e.Property(x => x.CreatedAt)
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                // the name is no longer unique: two teachers of the same name are told apart by the ID
                e.HasIndex(x => x.Name);
                e.HasIndex(x => x.TeacherCode);
                e.HasIndex(x => x.Subject);

                // one login account belongs to one teacher (many teachers may have no account)
                e.HasIndex(x => x.UserId).IsUnique();
                e.HasIndex(x => x.DisplayOrder);
            });

            modelBuilder.Entity<CourseRating>(e =>
            {
                e.ToTable("CourseRatings");

                e.Property(x => x.CreatedAt)
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                // one rating of a user for a course
                e.HasIndex(x => new { x.CourseItemId, x.UserId }).IsUnique();
            });

            modelBuilder.Entity<TeacherRating>(e =>
            {
                e.ToTable("TeacherRatings");

                e.Property(x => x.CreatedAt)
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                // one rating of a user for a teacher
                e.HasIndex(x => new { x.TeacherId, x.UserId }).IsUnique();
            });

            modelBuilder.Entity<TeacherResource>(e =>
            {
                e.ToTable("TeacherResources");
                e.HasIndex(x => x.TeacherId);

                // a teacher who is deleted forever takes the resources along
                e.HasOne<Teacher>().WithMany().HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.Cascade);
                e.HasMany(x => x.Ratings).WithOne().HasForeignKey(x => x.ResourceId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<TeacherResourceRating>(e =>
            {
                e.ToTable("TeacherResourceRatings");

                // one rating of a user for a resource
                e.HasIndex(x => new { x.ResourceId, x.UserId }).IsUnique();
            });

            modelBuilder.Entity<CourseCategory>(e =>
            {
                e.HasIndex(x => x.Name).IsUnique();
            });

            modelBuilder.Entity<FeatureCategory>(e =>
            {
                e.HasIndex(x => x.Name).IsUnique();
            });

            modelBuilder.Entity<MemoryAlbum>(e =>
            {
                e.HasIndex(x => x.Name).IsUnique();
            });

            modelBuilder.Entity<MemoryItem>(e =>
            {
                e.HasIndex(x => x.Album);
                e.HasIndex(x => x.DisplayOrder);
            });

            modelBuilder.Entity<MemoryPhoto>(e =>
            {
                e.HasIndex(x => x.ItemId);
            });

            modelBuilder.Entity<MemoryVideo>(e =>
            {
                e.HasIndex(x => x.ItemId);
            });

            // one rating of a person for one box of the FEATURE or the MEMORY page
            modelBuilder.Entity<ContentRating>(e =>
            {
                e.HasIndex(x => new { x.Scope, x.ItemId, x.UserName }).IsUnique();
            });

            modelBuilder.Entity<MemoryLike>(e =>
            {
                e.HasIndex(x => new { x.ItemId, x.UserName }).IsUnique();
            });

            modelBuilder.Entity<MemoryComment>(e =>
            {
                e.HasIndex(x => x.ItemId);
            });

            modelBuilder.Entity<ActivityType>(e =>
            {
                e.HasIndex(x => x.Name).IsUnique();
            });

            modelBuilder.Entity<ActivityItem>(e =>
            {
                e.HasIndex(x => x.Type);
                e.HasIndex(x => x.StartDate);
            });

            modelBuilder.Entity<ActivityPartner>(e =>
            {
                e.HasIndex(x => x.ItemId);
            });

            modelBuilder.Entity<ActivityPartnerKind>(e =>
            {
                e.HasIndex(x => x.Name).IsUnique();
            });

            modelBuilder.Entity<ActivityRegistration>(e =>
            {
                e.HasIndex(x => new { x.ItemId, x.UserName }).IsUnique();
            });

            modelBuilder.Entity<ActivityFile>(e =>
            {
                e.HasIndex(x => x.ItemId);
            });

            modelBuilder.Entity<ActivityNotice>(e =>
            {
                e.HasIndex(x => x.ItemId);
            });

            modelBuilder.Entity<PaymentFee>(e =>
            {
                e.HasIndex(x => new { x.Kind, x.RefId }).IsUnique();
                e.HasIndex(x => x.Category);
            });

            modelBuilder.Entity<PaymentTransaction>(e =>
            {
                e.HasIndex(x => x.TranId).IsUnique();
                e.HasIndex(x => x.ReceiptNo).IsUnique();
                e.HasIndex(x => x.UserId);
                e.HasIndex(x => x.FeeId);

                // one person pays one fee only once: a second Approved payment is refused by the database itself
                e.HasIndex(x => new { x.FeeId, x.UserId })
                    .IsUnique()
                    .HasFilter("\"Status\" = 'Approved'");
            });

            modelBuilder.Entity<PaymentLink>(e =>
            {
                e.HasIndex(x => x.TokenHash).IsUnique();
            });

            modelBuilder.Entity<ContactThread>(e =>
            {
                e.HasIndex(x => new { x.UserId, x.LastAt });
                e.HasIndex(x => new { x.Status, x.LastAt });
                e.HasIndex(x => x.CourseId);

                // the messages are deleted with their conversation
                e.HasMany(x => x.Messages)
                    .WithOne()
                    .HasForeignKey(m => m.ThreadId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ContactMessage>(e =>
            {
                // the rows of the files are deleted with their message (the controller deletes the files themselves)
                e.HasMany(x => x.Attachments)
                    .WithOne()
                    .HasForeignKey(a => a.MessageId)
                    .OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ContactEmail>(e =>
            {
                e.HasIndex(x => new { x.UserId, x.SentAt });
                e.HasIndex(x => new { x.Status, x.SentAt });
            });

            modelBuilder.Entity<ContactSocial>(e =>
            {
                e.HasIndex(x => x.Platform);
                e.HasMany(x => x.Files).WithOne().HasForeignKey(f => f.SocialId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ContactFaq>(e =>
            {
                e.HasIndex(x => x.DisplayOrder);
            });

            modelBuilder.Entity<FormField>(e =>
            {
                e.HasIndex(x => x.Scope);
            });

            modelBuilder.Entity<FormValue>(e =>
            {
                e.HasIndex(x => new { x.Scope, x.ItemId, x.FieldId }).IsUnique();
            });

            modelBuilder.Entity<FeatureItem>(e =>
            {
                e.HasIndex(x => x.Category);
                e.HasIndex(x => x.DisplayOrder);
            });

            modelBuilder.Entity<Course>(e =>
            {
                e.HasIndex(x => new { x.ClassName, x.Name }).IsUnique();
            });

            modelBuilder.Entity<StudentEnrollment>(e =>
            {
                e.Property(x => x.CreatedAt)
                    .HasDefaultValueSql("CURRENT_TIMESTAMP");

                e.Property(x => x.Status)
                    .HasDefaultValue("active");

                e.HasOne(x => x.Student)
                    .WithMany(s => s.Enrollments)
                    .HasForeignKey(x => x.StudentId)
                    .OnDelete(DeleteBehavior.Cascade);

                e.HasOne(x => x.Course)
                    .WithMany()
                    .HasForeignKey(x => x.CourseId)
                    .OnDelete(DeleteBehavior.Restrict);

                e.HasIndex(x => new { x.StudentId, x.CourseId }).IsUnique();
            });

            // the STUDENT page
            modelBuilder.Entity<StudentRecord>(e =>
            {
                e.HasIndex(x => x.Code).IsUnique();
                e.HasIndex(x => x.UserId).IsUnique();
                e.HasIndex(x => x.FullName);

                // two students never have the same serial; the serial of a deleted student is free again
                e.HasIndex(x => x.Serial).IsUnique().HasFilter("\"DeletedAt\" IS NULL");

                e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.SetNull);
            });

            modelBuilder.Entity<StudentAdmission>(e =>
            {
                e.HasIndex(x => new { x.StudentId, x.CourseItemId }).IsUnique();
                e.HasIndex(x => x.Status);

                e.HasOne(x => x.Student).WithMany(s => s.Admissions).HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne(x => x.CourseItem).WithMany().HasForeignKey(x => x.CourseItemId).OnDelete(DeleteBehavior.Restrict);
                e.HasOne(x => x.Batch).WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
            });

            modelBuilder.Entity<StudentBatch>(e =>
            {
                e.HasIndex(x => new { x.CourseItemId, x.Name }).IsUnique();
                e.HasOne(x => x.CourseItem).WithMany().HasForeignKey(x => x.CourseItemId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<StudentType>(e =>
            {
                e.HasIndex(x => new { x.Kind, x.Name }).IsUnique();
            });

            modelBuilder.Entity<StudentVisit>(e =>
            {
                e.HasIndex(x => new { x.Day, x.StudentId });

                // a student is never inside twice at the same time
                e.HasIndex(x => new { x.StudentId, x.Day }).IsUnique().HasFilter("\"OutAt\" IS NULL");
                e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<StudentExam>(e =>
            {
                e.Property(x => x.FullMarks).HasPrecision(7, 2);
                e.HasIndex(x => x.Day);
                e.HasOne(x => x.CourseItem).WithMany().HasForeignKey(x => x.CourseItemId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne(x => x.Batch).WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<StudentMark>(e =>
            {
                e.Property(x => x.Mark).HasPrecision(7, 2);
                e.HasIndex(x => new { x.ExamId, x.StudentId }).IsUnique();
                e.HasOne(x => x.Exam).WithMany().HasForeignKey(x => x.ExamId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<SiteNotice>(e =>
            {
                e.HasIndex(x => x.StartsOn);
                e.HasOne(x => x.CourseItem).WithMany().HasForeignKey(x => x.CourseItemId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne(x => x.Batch).WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<NoticeRead>(e =>
            {
                e.HasIndex(x => new { x.NoticeId, x.UserId }).IsUnique();
                e.HasOne(x => x.Notice).WithMany().HasForeignKey(x => x.NoticeId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<ClassRoutine>(e =>
            {
                e.HasOne(x => x.CourseItem).WithMany().HasForeignKey(x => x.CourseItemId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne(x => x.Batch).WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Cascade);
                e.HasOne(x => x.Teacher).WithMany().HasForeignKey(x => x.TeacherId).OnDelete(DeleteBehavior.SetNull);
            });

            modelBuilder.Entity<RoutineChange>(e =>
            {
                e.HasIndex(x => new { x.RoutineId, x.Day }).IsUnique();
                e.HasOne(x => x.Routine).WithMany().HasForeignKey(x => x.RoutineId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<LibraryRequest>(e =>
            {
                // no migration for this table: LibraryController makes it by itself when it is not there yet
                e.ToTable("LibraryRequests", t => t.ExcludeFromMigrations());
                e.HasIndex(x => x.UserId);

                // one waiting request for the same book and person
                e.HasIndex(x => new { x.BookId, x.UserId }).IsUnique().HasFilter("\"State\" = 'Waiting'");
                e.HasOne(x => x.Book).WithMany().HasForeignKey(x => x.BookId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<LibraryLoan>(e =>
            {
                e.HasIndex(x => x.UserId);

                // nobody has two copies of the same book at the same time
                e.HasIndex(x => new { x.BookId, x.UserId }).IsUnique().HasFilter("\"ReturnedOn\" IS NULL");
                e.HasOne(x => x.Book).WithMany().HasForeignKey(x => x.BookId).OnDelete(DeleteBehavior.Cascade);
            });

            modelBuilder.Entity<StudentLog>(e =>
            {
                e.HasIndex(x => x.StudentId);
            });
        }
    }
}
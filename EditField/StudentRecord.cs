using System.ComponentModel.DataAnnotations;

namespace ASPDOTNET.Models
{
    // A student of the STUDENT page. The student and the guardian use one login account (UserId).
    public class StudentRecord
    {
        public int Id { get; set; }

        // Student ID such as S-2026-0001: also the user ID for the login. Nobody else ever gets it.
        [Required, StringLength(20)]
        public string Code { get; set; } = "";

        // Serial number 1, 2, 3 ... The number of a deleted student is given to the next new student.
        public int Serial { get; set; }

        [Required, StringLength(100)]
        public string FullName { get; set; } = "";

        [StringLength(30)]
        public string? Phone { get; set; }

        [StringLength(150)]
        public string? Email { get; set; }

        [StringLength(100)]
        public string? Guardian { get; set; }

        [StringLength(30)]
        public string? GuardianPhone { get; set; }

        [StringLength(300)]
        public string? Address { get; set; }

        public DateOnly? BirthDate { get; set; }

        [StringLength(500)]
        public string? ImageUrl { get; set; }

        // a category of the COURSE page; a new name there is seen here at once
        public int? CategoryId { get; set; }
        public CourseCategory? Category { get; set; }

        // AppUser.Id of the login account
        public int? UserId { get; set; }

        // the first password (given by the Admin) must be changed at the first login
        public bool MustChangePassword { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // filled when the student is deleted; the student can be brought back
        public DateTime? DeletedAt { get; set; }

        public List<StudentAdmission> Admissions { get; set; } = [];
    }

    // One student in one course of the COURSE page.
    public class StudentAdmission
    {
        public int Id { get; set; }

        public int StudentId { get; set; }
        public StudentRecord? Student { get; set; }

        public int CourseItemId { get; set; }
        public CourseItem? CourseItem { get; set; }

        public int? BatchId { get; set; }
        public StudentBatch? Batch { get; set; }

        // Current, Former or Cancelled
        [Required, StringLength(20)]
        public string Status { get; set; } = "Current";

        public DateOnly AdmittedOn { get; set; }

        public DateOnly? CancelledOn { get; set; }

        [StringLength(300)]
        public string? CancelReason { get; set; }

        // an own payment type of the Admin, for example "Scholarship"; empty = Full, Half or Pending by the payments
        [StringLength(20)]
        public string? PayType { get; set; }
    }

    // A payment type (Kind = "pay") or a status type (Kind = "status") that the Admin has added.
    public class StudentType
    {
        public int Id { get; set; }

        [Required, StringLength(10)]
        public string Kind { get; set; } = "";

        [Required, StringLength(20)]
        public string Name { get; set; } = "";

        // these names belong to the page itself
        public static readonly string[] Fixed = ["All", "Full", "Half", "Pending", "None", "No fee", "Current", "Former", "Cancelled", "Deleted", "Automatic"];

        // the colour of the small box: the names of the page have their own, all others share one
        public static string Css(string name) => name == "No fee" ? "None" : Fixed.Contains(name) ? name : "Own";
    }

    // A batch of one course, for example "Batch 1" of C++ Programming.
    public class StudentBatch
    {
        public int Id { get; set; }

        public int CourseItemId { get; set; }
        public CourseItem? CourseItem { get; set; }

        [Required, StringLength(60)]
        public string Name { get; set; } = "";
    }

    // Who changed what and when.
    public class StudentLog
    {
        public int Id { get; set; }

        public int StudentId { get; set; }

        [Required, StringLength(500)]
        public string Text { get; set; } = "";

        [StringLength(100)]
        public string ByName { get; set; } = "";

        public DateTime At { get; set; } = DateTime.UtcNow;
    }

    // What is asked for in the address of the page: ?view=course&course=5&page=2
    public class StudentQuery
    {
        public string? View { get; set; }
        public string? Q { get; set; }
        public int Cat { get; set; }
        public int Course { get; set; }
        public int Batch { get; set; }
        public int Teacher { get; set; }
        public string? Pay { get; set; }
        public string? Status { get; set; }
        public int Year { get; set; }
        public string? Sort { get; set; }
        public int Size { get; set; }
        public int Page { get; set; }
        public int Id { get; set; }

        // Attendance: the day (empty = today) and in, left, came or absent
        public DateOnly? Day { get; set; }
        public string? Here { get; set; }

        // Exams: Upcoming, Pending, Unpublished or Published
        public string? Exam { get; set; }

        public StudentQuery Copy() => (StudentQuery)MemberwiseClone();

        // the address of the page with these choices (empty ones are left out)
        public string Url()
        {
            var parts = new List<string>();

            void Add(string key, string? value)
            {
                if (!string.IsNullOrEmpty(value) && value != "0") parts.Add(key + "=" + Uri.EscapeDataString(value));
            }

            if (View != "all") Add("view", View);
            Add("id", Id.ToString());
            Add("q", Q);
            Add("cat", Cat.ToString());
            Add("course", Course.ToString());
            Add("batch", Batch.ToString());
            Add("teacher", Teacher.ToString());
            Add("pay", Pay);
            Add("status", Status);
            Add("year", Year.ToString());
            Add("sort", Sort);
            Add("day", Day?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            Add("here", Here);
            Add("exam", Exam);
            if (Size != 10) Add("size", Size.ToString());
            if (Page > 1) Add("page", Page.ToString());

            return parts.Count == 0 ? "" : "?" + string.Join("&", parts);
        }
    }

    // a name to choose (category, course, batch, teacher ...) and how many students it has
    public class StudentPick
    {
        public string Value { get; set; } = "";
        public string Name { get; set; } = "";
        public int Count { get; set; }

        // the category of a course, the course of a batch
        public string Parent { get; set; } = "";
    }

    // one row of the list, or one course of a student
    public class StudentRowVm
    {
        public int Id { get; set; }
        public int Serial { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string Category { get; set; } = "";
        public bool Deleted { get; set; }

        public int AdmissionId { get; set; }
        public int CourseId { get; set; }
        public string Course { get; set; } = "";
        public int More { get; set; }
        public string Batch { get; set; } = "";
        public int BatchId { get; set; }
        public string Teacher { get; set; } = "";
        public string Payment { get; set; } = "";
        public decimal Paid { get; set; }
        public decimal Due { get; set; }
        public string Status { get; set; } = "";
        public DateOnly AdmittedOn { get; set; }
        public DateOnly? CancelledOn { get; set; }
        public string? CancelReason { get; set; }
        public string? PayType { get; set; }

        // all courses of the student: [{id, title, status}] for the cancel window
        public string CoursesJson { get; set; } = "[]";
        public bool CanCancel { get; set; }

        // a course of this student has a fee that is not paid yet
        public bool CanPay { get; set; }
        public bool HasCancelled { get; set; }
    }

    // one row of the Batch list: a batch of a course, or a course that has no batch yet (Id = 0)
    public class StudentBatchRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int CourseId { get; set; }
        public string Course { get; set; } = "";
        public string Category { get; set; } = "";
        public string Teacher { get; set; } = "";
        public int Current { get; set; }
        public int Former { get; set; }
        public int Cancelled { get; set; }

        // students with a status that the Admin has added
        public int Other { get; set; }

        // the seats of the whole course (0 = not limited) and how many are taken
        public int Seats { get; set; }
        public int Taken { get; set; }
    }

    // the fee of a course, as it stands on the PAYMENT page
    public class StudentFeeRow
    {
        public int CourseId { get; set; }
        public string Course { get; set; } = "";
        public string Category { get; set; } = "";

        // empty = no fee is declared for this course
        public decimal? Amount { get; set; }
        public DateOnly? LastDate { get; set; }

        // Open, Closed, Hidden or Not declared
        public string State { get; set; } = "Not declared";
        public int Paid { get; set; }
        public decimal Collected { get; set; }

        public string Text()
        {
            if (Amount == null) return "No fee is declared for this course on the PAYMENT page.";

            var c = System.Globalization.CultureInfo.InvariantCulture;
            string day = LastDate == null ? "no last date" : (State == "Closed" ? "closed on " : "last date ") + LastDate.Value.ToString("dd MMM yyyy", c);

            return "Fee: " + Amount.Value.ToString("#,0.##", c) + " BDT, " + day + (State == "Hidden" ? ", hidden from students" : "");
        }
    }

    // somebody who has paid for a course on the PAYMENT page but is not a student of it yet
    public class StudentPayerRow
    {
        public int UserId { get; set; }
        public string Name { get; set; } = "";
        public string Email { get; set; } = "";
        public string Role { get; set; } = "";
        public int CourseId { get; set; }
        public string Course { get; set; } = "";
        public decimal Amount { get; set; }
        public DateTime PaidAt { get; set; }

        // why this person cannot be chosen in the admission form (empty = can be chosen)
        public string Note { get; set; } = "";
    }

    public class StudentMainVm
    {
        public StudentQuery Query { get; set; } = new();
        public bool IsAdmin { get; set; }
        public bool IsStudent { get; set; }

        // the list
        public List<StudentRowVm> Rows { get; set; } = [];
        public int Total { get; set; }
        public int Pages { get; set; } = 1;
        public List<StudentPick> Chips { get; set; } = [];
        public string ChipKey { get; set; } = "";
        public List<StudentPick> BatchChips { get; set; } = [];

        // the Batch list
        public List<StudentBatchRow> BatchRows { get; set; } = [];

        // the Payment list and the admission form
        public List<StudentFeeRow> Fees { get; set; } = [];
        public List<StudentPayerRow> Payers { get; set; } = [];

        // one student (the eye button) and the form
        public StudentRecord? Student { get; set; }
        public List<StudentRowVm> Courses { get; set; } = [];
        public List<StudentLog> Logs { get; set; } = [];

        // the Attendance list, and the Attendance box of one student
        public List<StudentPresenceRow> Presence { get; set; } = [];
        public StudentPresenceVm? Now { get; set; }

        // the Exam list, and the exams of one student
        public List<StudentExamRow> Exams { get; set; } = [];
        public List<StudentResultRow> Results { get; set; } = [];

        // the lists to choose from
        public List<StudentPick> Categories { get; set; } = [];
        public List<StudentPick> CourseOptions { get; set; } = [];
        public List<StudentPick> Batches { get; set; } = [];
        public List<StudentPick> Teachers { get; set; } = [];
        public List<int> Years { get; set; } = [];
        public List<StudentType> Types { get; set; } = [];

        // the words shown when there is nothing to show
        public string Notice { get; set; } = "";
    }

    // What the admission form sends.
    public class StudentForm
    {
        public int Id { get; set; }
        public string? FullName { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public string? Guardian { get; set; }
        public string? GuardianPhone { get; set; }
        public string? Address { get; set; }
        public DateOnly? BirthDate { get; set; }
        public string? ImageUrl { get; set; }
        public int CategoryId { get; set; }
        public List<StudentCourseForm> Courses { get; set; } = [];

        // AppUser.Id of the person who has paid already (0 = nobody was chosen)
        public int PayerId { get; set; }

        // the Admin has read the warning and wants to save anyway
        public bool Force { get; set; }
    }

    public class StudentCourseForm
    {
        // 0 = a new course for this student
        public int AdmissionId { get; set; }
        public int CourseId { get; set; }
        public string? Batch { get; set; }
        public string? Status { get; set; }
        public string? PayType { get; set; }
        public DateOnly? AdmittedOn { get; set; }
    }
}
using System.ComponentModel.DataAnnotations;

namespace ASPDOTNET.Models
{
    // One notice on the NOTICE page.
    public class SiteNotice
    {
        public static readonly string[] Kinds = ["General", "Holiday", "Class", "Exam", "Fee", "Urgent"];

        // a notice of this kind stands under Routine, not under Notices
        public const string Routine = "Routine";

        public int Id { get; set; }

        [Required, StringLength(150)]
        public string Title { get; set; } = "";

        [StringLength(4000)]
        public string Body { get; set; } = "";

        [StringLength(20)]
        public string Kind { get; set; } = "General";

        // "" = everybody, else Student or Teacher
        [StringLength(20)]
        public string ForRole { get; set; } = "";

        // empty = all courses / all batches
        public int? CourseItemId { get; set; }
        public CourseItem? CourseItem { get; set; }
        public int? BatchId { get; set; }
        public StudentBatch? Batch { get; set; }

        // first and last day on which it is shown (no last day = until it is deleted)
        public DateOnly StartsOn { get; set; }
        public DateOnly? EndsOn { get; set; }

        // stands above the others
        public bool Pinned { get; set; }

        [StringLength(255)]
        public string? FileName { get; set; }

        [StringLength(80)]
        public string? StoredName { get; set; }

        [StringLength(100)]
        public string ByName { get; set; } = "";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public static string Css(string kind) => kind switch { "Holiday" => "Full", "Class" or Routine => "Blue", "Exam" => "Own", "Fee" => "Half", "Urgent" => "Cancelled", _ => "Former" };

        // Running, Scheduled (starts later) or Ended
        public string State(DateOnly today) => StartsOn > today ? "Scheduled" : EndsOn < today ? "Ended" : "Running";
    }

    // who has seen a notice: it is not counted as new any more
    public class NoticeRead
    {
        public int Id { get; set; }
        public int NoticeId { get; set; }
        public SiteNotice? Notice { get; set; }
        public int UserId { get; set; }
    }

    // The two tables below are not used at present (the Admin writes the routine as a notice). They stay, so the database need not change.

    // One class that comes every week.
    public class ClassRoutine
    {
        public int Id { get; set; }

        public int CourseItemId { get; set; }
        public CourseItem? CourseItem { get; set; }

        // empty = all batches of the course
        public int? BatchId { get; set; }
        public StudentBatch? Batch { get; set; }

        // empty = the teacher of the course
        public int? TeacherId { get; set; }
        public Teacher? Teacher { get; set; }

        public DayOfWeek Weekday { get; set; }
        public TimeOnly StartAt { get; set; }
        public TimeOnly EndAt { get; set; }

        [StringLength(50)]
        public string? Room { get; set; }

        // the class is held from this day on, to the last day (empty = no end)
        public DateOnly FromDay { get; set; }
        public DateOnly? ToDay { get; set; }
    }

    // One single class that is cancelled or held at another time.
    public class RoutineChange
    {
        public int Id { get; set; }

        public int RoutineId { get; set; }
        public ClassRoutine? Routine { get; set; }

        // the day of the class that is changed
        public DateOnly Day { get; set; }

        // empty = cancelled
        public DateOnly? NewDay { get; set; }
        public TimeOnly? NewStart { get; set; }
        public TimeOnly? NewEnd { get; set; }

        [StringLength(50)]
        public string? NewRoom { get; set; }

        [StringLength(200)]
        public string? Reason { get; set; }
    }

    // ---- what the page shows

    public class NoticeRow
    {
        public SiteNotice Notice { get; set; } = new();
        public string Course { get; set; } = "";
        public string Batch { get; set; } = "";
        public bool IsNew { get; set; }

        // for the Admin: how many people have seen it
        public int Seen { get; set; }
    }

    public class NoticeQuery
    {
        public string? View { get; set; }
        public string? Q { get; set; }
        public string? Kind { get; set; }
        public string? State { get; set; }
        public int Course { get; set; }
        public int Batch { get; set; }
        public int Page { get; set; } = 1;
    }

    public class NoticeVm
    {
        public NoticeQuery Query { get; set; } = new();
        public bool IsAdmin { get; set; }

        public List<BoardOption> Courses { get; set; } = [];
        public List<BoardOption> Batches { get; set; } = [];

        public List<NoticeRow> Notices { get; set; } = [];
        public BoardPager Pager { get; set; } = new();
        public Dictionary<string, int> StateCounts { get; set; } = [];

        // what the signed-in person has not seen yet, for the menu on the left
        public int NewNotices { get; set; }
        public int NewRoutines { get; set; }
        public DateOnly Today { get; set; }
    }
}
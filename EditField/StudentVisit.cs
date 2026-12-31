using System.ComponentModel.DataAnnotations;

namespace ASPDOTNET.Models
{
    // One stay of a student: came In, went Out. A student who goes out and comes back has two of them on that day.
    public class StudentVisit
    {
        public int Id { get; set; }

        public int StudentId { get; set; }
        public StudentRecord? Student { get; set; }

        // the day here (not UTC)
        public DateOnly Day { get; set; }

        public DateTime InAt { get; set; }

        // empty = still inside (or, on an earlier day, the Out was forgotten)
        public DateTime? OutAt { get; set; }

        [StringLength(100)]
        public string InBy { get; set; } = "";

        [StringLength(100)]
        public string? OutBy { get; set; }
    }

    // one row of the Attendance list: one In and Out, or (Visit = null) a student who has nothing written on that day
    public class StudentPresenceRow
    {
        public int Id { get; set; }
        public int No { get; set; }
        public StudentVisit? Visit { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string Course { get; set; } = "";
        public int More { get; set; }
        public string Batch { get; set; } = "";

        public StudentDayRow Day { get; set; } = new();
        public StudentRate Rate { get; set; } = new();
    }

    // one day of one student
    public class StudentDayRow
    {
        public DateOnly Date { get; set; }
        public bool IsToday { get; set; }
        public List<StudentVisit> Visits { get; set; } = [];

        private static readonly System.Globalization.CultureInfo C = System.Globalization.CultureInfo.InvariantCulture;

        public static string Clock(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("hh:mm tt", C);

        public bool Came => Visits.Count > 0;
        public bool Inside => IsToday && Visits.Any(v => v.OutAt == null);

        // Inside, Left, No Out, Not come (today) or Absent (an earlier day)
        public string State => Inside ? "Inside" : !Came ? (IsToday ? "Not come" : "Absent") : Visits[^1].OutAt == null ? "No Out" : "Left";
        public string Css => State switch { "Inside" => "Full", "Left" => "Former", "No Out" => "Half", "Absent" => "Cancelled", _ => "Pending" };

        public string In => Came ? Clock(Visits[0].InAt) : "-";
        public string Out => Came && Visits[^1].OutAt is { } o ? Clock(o) : "-";

        // the time inside, all stays of the day together; a stay without an Out counts only while it goes on today
        public string Stay
        {
            get
            {
                double m = Visits.Sum(v => v.OutAt != null ? (v.OutAt.Value - v.InAt).TotalMinutes : IsToday ? Math.Max(0, (DateTime.UtcNow - v.InAt).TotalMinutes) : 0);

                return !Came || (m < 1 && !IsToday) ? "-" : m >= 60 ? (int)m / 60 + " h " + (int)m % 60 + " min" : (int)m + " min";
            }
        }
    }

    // how often a student came in the last 30 days
    public class StudentRate
    {
        public const int Good = 75;

        public int Came { get; set; }
        public int Held { get; set; }

        public int Percent => Held == 0 ? 0 : (int)Math.Round(100.0 * Came / Held);

        // with less than 4 class days the number says nothing yet
        public string Word => Held < 4 ? "New" : Percent >= Good ? "Regular" : "Irregular";
        public string Css => Word switch { "Regular" => "Full", "Irregular" => "Cancelled", _ => "Former" };
    }

    // the Attendance box of one student (own page and the window of the eye button)
    public class StudentPresenceVm
    {
        public int StudentId { get; set; }
        public StudentDayRow Today { get; set; } = new();
        public StudentRate Rate { get; set; } = new();

        // the month of the calendar (its first day) and the months before and after it that can be opened
        public DateOnly Month { get; set; }
        public DateOnly? Before { get; set; }
        public DateOnly? After { get; set; }
        public StudentRate MonthRate { get; set; } = new();

        // the days of this month, newest first: days the student came and class days that were missed
        public List<StudentDayRow> Days { get; set; } = [];

        // open on the page of the student, closed in the window of the Admin
        public bool Open { get; set; }
    }
}
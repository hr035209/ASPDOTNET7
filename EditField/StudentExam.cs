using System.ComponentModel.DataAnnotations;

namespace ASPDOTNET.Models
{
    // One exam of a course (or of one batch of it).
    public class StudentExam
    {
        public int Id { get; set; }

        [Required, StringLength(100)]
        public string Title { get; set; } = "";

        public int CourseItemId { get; set; }
        public CourseItem? CourseItem { get; set; }

        // empty = all batches of the course
        public int? BatchId { get; set; }
        public StudentBatch? Batch { get; set; }

        public DateOnly Day { get; set; }
        public TimeOnly? StartAt { get; set; }

        public decimal FullMarks { get; set; } = 100;

        // empty = the students and the guardians do not see the marks yet
        public DateTime? PublishedAt { get; set; }

        [StringLength(100)]
        public string CreatedBy { get; set; } = "";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    // The mark of one student in one exam.
    public class StudentMark
    {
        public int Id { get; set; }

        public int ExamId { get; set; }
        public StudentExam? Exam { get; set; }

        public int StudentId { get; set; }
        public StudentRecord? Student { get; set; }

        // empty = the student was absent
        public decimal? Mark { get; set; }

        [StringLength(100)]
        public string ByName { get; set; } = "";
    }

    // the words for a mark: the same everywhere
    public static class StudentGrade
    {
        public const int Good = 70, Medium = 40;

        public static int Percent(decimal mark, decimal full) => full <= 0 ? 0 : (int)Math.Round(100 * mark / full, MidpointRounding.AwayFromZero);

        // by the mark itself, not by the rounded percent: 69.6% is not Good yet
        public static string Word(decimal mark, decimal full) => mark * 100 >= Good * full ? "Good" : mark * 100 >= Medium * full ? "Medium" : "Weak";

        public static string Css(string word) => word switch { "Good" => "Full", "Medium" => "Half", "Weak" or "Absent" => "Cancelled", _ => "Former" };

        public static string Text(decimal d) => d.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
    }

    // one row of the Exam list
    public class StudentExamRow
    {
        public StudentExam Exam { get; set; } = new();
        public int No { get; set; }
        public string Course { get; set; } = "";
        public string Batch { get; set; } = "";

        // who should have a mark, and how many have one (Absent is one too)
        public int Students { get; set; }
        public int Marked { get; set; }

        // the average in percent, without the absent ones
        public int? Average { get; set; }

        // Upcoming, Pending (marks are missing), Unpublished (all marks are there) or Published
        public string State { get; set; } = "";
        public string Css => State switch { "Published" => "Full", "Unpublished" => "Half", "Pending" => "Pending", _ => "Former" };
    }

    // one student in the window of the marks
    public class StudentMarkRow
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string Batch { get; set; } = "";
        public bool Written { get; set; }
        public decimal? Mark { get; set; }

        // 1 = the best mark; the same mark has the same place
        public int? Place { get; set; }
    }

    public class StudentMarksVm
    {
        public StudentExamRow Row { get; set; } = new();
        public List<StudentMarkRow> Rows { get; set; } = [];

        // the marks can be written now
        public bool CanWrite { get; set; }
        public string Notice { get; set; } = "";
    }

    // one exam on the page of a student
    public class StudentResultRow
    {
        public string Title { get; set; } = "";
        public string Course { get; set; } = "";
        public DateOnly Day { get; set; }
        public TimeOnly? StartAt { get; set; }
        public decimal FullMarks { get; set; }

        // Upcoming, Waiting (not published yet) or Published
        public string State { get; set; } = "";

        // filled only when the result is published
        public bool Written { get; set; }
        public decimal? Mark { get; set; }
        public int? Average { get; set; }
        public decimal? Highest { get; set; }
    }
}
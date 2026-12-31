using ASPDOTNET.Data;
using ASPDOTNET.Models;
using ASPDOTNET.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Security.Claims;

namespace ASPDOTNET.Models
{
    // The parts that the NOTICE and the LIBRARY page share.

    public class BoardOption
    {
        public string Value { get; set; } = "";
        public string Name { get; set; } = "";
        public string Parent { get; set; } = "";
    }

    // the numbers under a list
    public class BoardPager
    {
        public int Page { get; set; } = 1;
        public int Size { get; set; } = 20;
        public int Total { get; set; }
        public int Pages => Math.Max(1, (Total + Size - 1) / Size);
        public int Skip => (Page - 1) * Size;

        // the address without the page number
        public string Url { get; set; } = "";

        public BoardPager Fit()
        {
            Page = Math.Clamp(Page, 1, Pages);

            return this;
        }
    }

    // a table that is saved as a PDF or an Excel file
    public class BoardTable
    {
        public string Title { get; set; } = "";
        public string Sub { get; set; } = "";
        public string FileName { get; set; } = "Table";
        public string[] Heads { get; set; } = [];
        public double[] Widths { get; set; } = [];
        public List<object?[]> Rows { get; set; } = [];
    }
}

namespace ASPDOTNET.Controllers
{
    public abstract class BoardController(AppDbContext context) : Controller
    {
        protected static readonly CultureInfo En = CultureInfo.InvariantCulture;

        protected bool IsAdmin => User.IsInRole(Roles.Admin);
        protected bool IsTeacher => User.IsInRole(Roles.Teacher);
        protected int MyId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
        protected string MyName => Clean(User.Identity?.Name, 100) ?? "";
        protected static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

        // the page asks only for the middle part when something is chosen
        protected bool PartOnly => Request.Headers.ContainsKey("X-Part");

        protected static JsonResult Fail(string message) => new(new { ok = false, message });
        protected static JsonResult Done(string message) => new(new { ok = true, message });

        protected static string? Clean(string? s, int max)
        {
            s = s?.Trim();

            return string.IsNullOrEmpty(s) ? null : s.Length > max ? s[..max] : s;
        }

        protected static string DayText(DateOnly d) => d.ToString("dd MMM yyyy", En);

        // the letters % and _ have no special meaning in a search
        protected static string Like(string word) => "%" + word.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

        // the courses (and the batch of each) where the signed-in student goes now
        protected async Task<List<(int Course, int Batch)>> MyCourses()
        {
            int me = MyId;

            return (await context.StudentAdmissions.AsNoTracking()
                .Where(a => me > 0 && a.Student!.UserId == me && a.Student.DeletedAt == null && a.Status != "Former" && a.Status != "Cancelled")
                .Select(a => new { a.CourseItemId, a.BatchId }).ToListAsync()).Select(a => (a.CourseItemId, a.BatchId ?? 0)).ToList();
        }

        // the profile of the signed-in teacher; 0 = none
        protected async Task<int> MyTeacherId()
        {
            int me = MyId;

            return me == 0 || !IsTeacher ? 0 : await context.Teachers.Where(t => t.UserId == me && !t.IsArchived).Select(t => t.Id).FirstOrDefaultAsync();
        }

        protected Task<List<BoardOption>> CourseOptions() => context.CourseItems.AsNoTracking().Where(c => !c.IsArchived).OrderBy(c => c.Title)
            .Select(c => new BoardOption { Value = c.Id.ToString(), Name = c.Title }).ToListAsync();

        protected Task<List<BoardOption>> BatchOptions() => context.StudentBatches.AsNoTracking().Where(b => !b.CourseItem!.IsArchived).OrderBy(b => b.Name)
            .Select(b => new BoardOption { Value = b.Id.ToString(), Name = b.Name, Parent = b.CourseItemId.ToString() }).ToListAsync();

        // null = fine
        protected async Task<string?> CheckCourse(int course, int batch)
        {
            if (course > 0 && !await context.CourseItems.AnyAsync(c => c.Id == course)) return "Choose a course from the list.";
            if (batch > 0 && !await context.StudentBatches.AnyAsync(b => b.Id == batch && b.CourseItemId == course)) return "This batch does not belong to the course.";

            return null;
        }

        protected IActionResult Export(BoardTable t, string? kind)
        {
            Response.Headers.CacheControl = "no-store";

            if (kind != "xlsx") return View("BoardReport", t);

            var sheet = new List<List<object?>> { t.Heads.Cast<object?>().ToList() };

            sheet.AddRange(t.Rows.Select(r => r.ToList()));

            var book = new SimpleXlsx();

            book.AddSheet("List", sheet, t.Widths);

            return File(book.Build(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", t.FileName + ".xlsx");
        }

        // a file from the folder outside the project; the caller has checked that this person may see it
        protected IActionResult SendFile(string folder, string storedName, string name, bool download)
        {
            string path = ContactFiles.PathOf(folder, storedName);

            if (!System.IO.File.Exists(path)) return NotFound();

            // a Word file or a zip cannot be shown by the browser: to look at it is to download it
            var how = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue(download || ContactFiles.KindOf(name) == "file" ? "attachment" : "inline");

            how.SetHttpFileName(name);
            Response.Headers.XContentTypeOptions = "nosniff";
            Response.Headers.CacheControl = "private, no-cache";
            Response.Headers.ContentDisposition = how.ToString();

            return PhysicalFile(path, ContactFiles.TypeOf(name), enableRangeProcessing: true);
        }
    }
}
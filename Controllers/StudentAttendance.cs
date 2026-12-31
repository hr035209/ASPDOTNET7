using ASPDOTNET.Models;
using ASPDOTNET.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ASPDOTNET.Controllers
{
    // STUDENT page, second part: In and Out, the Attendance list and the live box of one student.
    // Only the Admin writes the attendance; a Teacher looks at the students of the own courses, a student and the guardian at the own page.
    public partial class StudentController
    {
        private const int RateDays = 30;

        private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

        // a course that has ended does not count for the attendance
        private IQueryable<StudentAdmission> Going(IQueryable<StudentAdmission> rows) => rows.Where(a => a.Status != "Former" && a.Status != "Cancelled");

        // ---------------------------------------------------------------- the list

        // Nobody comes into this list by itself: it shows only what the Admin has written for the day.
        // "Not come" is the other side: the students who have nothing written on that day.
        private async Task FillAttendance(StudentMainVm vm, int most = 0)
        {
            var q = vm.Query;
            var today = Today;
            var day = q.Day is { } asked && asked < today ? asked : today;

            q.Id = 0;
            q.Pay = q.Status = q.Sort = null;
            q.Year = q.Cat = 0;
            q.Day = day == today ? null : day;
            if (q.Here is not ("in" or "left" or "absent")) q.Here = null;
            if (!Sizes.Contains(q.Size)) q.Size = 10;

            // a PDF or an Excel file holds all pages together
            if (most > 0) (q.Page, q.Size) = (1, most);

            var found = Filter(q);
            var going = Going(found);
            var written = context.StudentVisits.AsNoTracking().Where(v => v.Day == day && found.Any(a => a.StudentId == v.StudentId));
            var absent = context.StudentRecords.AsNoTracking().Where(s => going.Any(a => a.StudentId == s.Id && a.AdmittedOn <= day) && !context.StudentVisits.Any(v => v.StudentId == s.Id && v.Day == day));
            var inside = written.Where(v => v.OutAt == null);
            var left = written.Where(v => v.OutAt != null);

            // the numbers inside the list "Presence"
            vm.ChipKey = "here";
            vm.Chips.Add(new StudentPick { Value = "", Count = await written.CountAsync() });
            vm.Chips.Add(new StudentPick { Value = "in", Count = await inside.CountAsync() });
            vm.Chips.Add(new StudentPick { Value = "left", Count = await left.CountAsync() });
            vm.Chips.Add(new StudentPick { Value = "absent", Count = await absent.CountAsync() });

            vm.Total = vm.Chips.First(c => c.Value == (q.Here ?? "")).Count;
            vm.Pages = Math.Max(1, (vm.Total + q.Size - 1) / q.Size);
            q.Page = Math.Clamp(q.Page, 1, vm.Pages);

            int skip = (q.Page - 1) * q.Size;
            var visits = new List<StudentVisit>();
            List<int> ids;

            if (q.Here == "absent") ids = await absent.OrderBy(s => s.Serial).ThenBy(s => s.Id).Skip(skip).Take(q.Size).Select(s => s.Id).ToListAsync();
            else
            {
                visits = await (q.Here == "in" ? inside : q.Here == "left" ? left : written).OrderByDescending(v => v.InAt).ThenByDescending(v => v.Id).Skip(skip).Take(q.Size).ToListAsync();
                ids = visits.Select(v => v.StudentId).ToList();
            }

            var people = await context.StudentRecords.AsNoTracking().Where(s => ids.Contains(s.Id)).Select(s => new { s.Id, s.Code, s.FullName }).ToDictionaryAsync(s => s.Id);
            var fits = (await found.Where(a => ids.Contains(a.StudentId)).Select(a => a.Id).ToListAsync()).ToHashSet();
            var courses = (await Mine().Where(a => ids.Contains(a.StudentId))
                .Select(a => new { a.Id, a.StudentId, a.Status, Course = a.CourseItem!.Title, Batch = a.Batch!.Name ?? "" }).ToListAsync()).ToLookup(a => a.StudentId);
            var rates = await Rates(ids.Distinct().ToList(), day < today ? day : today.AddDays(-1));

            for (int i = 0; i < ids.Count; i++)
            {
                var s = people[ids[i]];
                var own = courses[s.Id].OrderBy(c => fits.Contains(c.Id) ? 0 : 1).ThenBy(c => StatusOrder(c.Status)).ThenBy(c => c.Id).ToList();

                vm.Presence.Add(new StudentPresenceRow
                {
                    Id = s.Id,
                    No = skip + i + 1,
                    Visit = i < visits.Count ? visits[i] : null,
                    Code = s.Code,
                    Name = s.FullName,
                    Course = own.FirstOrDefault()?.Course ?? "",
                    Batch = own.FirstOrDefault()?.Batch ?? "",
                    More = Math.Max(0, own.Count - 1),
                    Day = new StudentDayRow { Date = day, IsToday = day == today, Visits = i < visits.Count ? [visits[i]] : [] },
                    Rate = rates[s.Id].Rate
                });
            }
        }

        // ---------------------------------------------------------------- the list as a PDF or an Excel file

        private async Task<(StudentMainVm Vm, DateOnly Day, string Chosen)> ReadReport(StudentQuery q, int most)
        {
            var vm = new StudentMainVm { Query = q, IsAdmin = true };

            q.View = "attendance";
            await FillAttendance(vm, most);

            // what was chosen above the list, so that the paper says what it shows
            var words = new List<string>();

            if (q.Course > 0) words.Add(await context.CourseItems.Where(c => c.Id == q.Course).Select(c => c.Title).FirstOrDefaultAsync() ?? "");
            if (q.Batch > 0) words.Add(await context.StudentBatches.Where(b => b.Id == q.Batch).Select(b => b.Name).FirstOrDefaultAsync() ?? "");
            if (q.Teacher > 0) words.Add(await context.Teachers.Where(t => t.Id == q.Teacher).Select(t => t.Name).FirstOrDefaultAsync() ?? "");
            if (q.Here != null) words.Add(q.Here == "in" ? "Inside" : q.Here == "left" ? "Left" : "Not come");
            if (!string.IsNullOrWhiteSpace(q.Q)) words.Add("Search: " + q.Q.Trim());

            return (vm, q.Day ?? Today, string.Join(", ", words.Where(w => w != "")));
        }

        // the paper that the script turns into a PDF file
        [HttpGet]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> AttendanceReport([FromQuery] StudentQuery asked)
        {
            var (vm, day, chosen) = await ReadReport(asked, 500);

            ViewBag.Day = day.ToString("dddd, dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
            ViewBag.Chosen = chosen;
            Response.Headers.CacheControl = "no-store";

            return View("AttendanceReport", vm);
        }

        [HttpGet]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> AttendanceExcel([FromQuery] StudentQuery asked)
        {
            var (vm, day, _) = await ReadReport(asked, 20000);
            string date = day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var sheet = new List<List<object?>> { new() { "No.", "Date", "Student", "Student ID", "Course", "Batch", "State", "In", "Out", "Time inside", "Came (last 30 days)", "Class days", "Percent", "Attendance" } };

            foreach (var r in vm.Presence)
                sheet.Add(new() { r.No, date, r.Name, r.Code, r.Course, r.Batch, r.Day.State, r.Day.In, r.Day.Inside ? "-" : r.Day.Out, r.Day.Stay, r.Rate.Came, r.Rate.Held, r.Rate.Held == 0 ? "" : r.Rate.Percent, r.Rate.Word });

            var book = new SimpleXlsx();

            book.AddSheet("Attendance", sheet, 7, 12, 26, 14, 28, 14, 11, 11, 11, 14, 20, 12, 10, 12);

            return File(book.Build(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "Attendance-" + date + ".xlsx");
        }

        // ---------------------------------------------------------------- how often a student came

        // Nobody has to write down the class days: a day is a class day of a batch when at least one third of its students came.
        // The last 30 days (or "days") up to "to" count, and only days after the admission.
        private async Task<Dictionary<int, (StudentRate Rate, HashSet<DateOnly> Held)>> Rates(List<int> ids, DateOnly to, int days = RateDays)
        {
            var start = to.AddDays(1 - days);
            var all = Going(context.StudentAdmissions.AsNoTracking()).Where(a => a.Student!.DeletedAt == null || ids.Contains(a.StudentId));
            var own = await all.Where(a => ids.Contains(a.StudentId)).Select(a => new { a.StudentId, a.CourseItemId, a.BatchId, a.AdmittedOn }).ToListAsync();
            var courseIds = own.Select(a => a.CourseItemId).Distinct().ToList();

            var sizes = (await all.Where(a => courseIds.Contains(a.CourseItemId)).GroupBy(a => new { a.CourseItemId, a.BatchId, a.AdmittedOn })
                .Select(g => new { g.Key.CourseItemId, g.Key.BatchId, g.Key.AdmittedOn, N = g.Count() }).ToListAsync()).ToLookup(x => (x.CourseItemId, x.BatchId));

            var came = await (
                from v in context.StudentVisits.AsNoTracking()
                join a in all on v.StudentId equals a.StudentId
                where v.Day >= start && v.Day <= to && a.AdmittedOn <= v.Day && courseIds.Contains(a.CourseItemId)
                group v.StudentId by new { v.Day, a.CourseItemId, a.BatchId } into g
                select new { g.Key.Day, g.Key.CourseItemId, g.Key.BatchId, N = g.Distinct().Count() }).ToListAsync();

            var classDays = came.Where(c => c.N * 3 >= sizes[(c.CourseItemId, c.BatchId)].Where(s => s.AdmittedOn <= c.Day).Sum(s => s.N))
                .ToLookup(c => (c.CourseItemId, c.BatchId), c => c.Day);

            var mine = (await context.StudentVisits.AsNoTracking().Where(v => ids.Contains(v.StudentId) && v.Day >= start && v.Day <= to)
                .Select(v => new { v.StudentId, v.Day }).Distinct().ToListAsync()).ToLookup(v => v.StudentId, v => v.Day);

            return ids.ToDictionary(id => id, id =>
            {
                var held = own.Where(a => a.StudentId == id).SelectMany(a => classDays[(a.CourseItemId, a.BatchId)].Where(d => d >= a.AdmittedOn)).ToHashSet();

                return (new StudentRate { Held = held.Count, Came = mine[id].Count(held.Contains) }, held);
            });
        }

        // ---------------------------------------------------------------- the live box of one student

        // month: "2026-12" for the calendar; anything else = this month
        private async Task<StudentPresenceVm> ReadPresence(int id, string? month = null)
        {
            var today = Today;
            var now = new DateOnly(today.Year, today.Month, 1);
            var first = await context.StudentAdmissions.Where(a => a.StudentId == id).MinAsync(a => (DateOnly?)a.AdmittedOn) ?? today;
            var oldest = new DateOnly(first.Year, first.Month, 1);

            if (!DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var open) || open > now) open = now;
            if (open < oldest && oldest <= now) open = oldest;

            var end = open.AddMonths(1).AddDays(-1);
            var visits = (await context.StudentVisits.AsNoTracking().Where(v => v.StudentId == id && (v.Day == today || (v.Day >= open && v.Day <= end))).OrderBy(v => v.InAt).ToListAsync()).ToLookup(v => v.Day);

            // today is not over yet, so it is not counted as a missed day
            var last = end < today ? end : today.AddDays(-1);
            var (rate, held) = last < open ? (new StudentRate(), new HashSet<DateOnly>()) : (await Rates([id], last, last.DayNumber - open.DayNumber + 1))[id];

            StudentDayRow Row(DateOnly d) => new() { Date = d, IsToday = d == today, Visits = visits[d].ToList() };

            return new StudentPresenceVm
            {
                StudentId = id,
                Today = Row(today),
                Rate = (await Rates([id], today.AddDays(-1)))[id].Rate,
                Month = open,
                Before = open > oldest ? open.AddMonths(-1) : null,
                After = open < now ? open.AddMonths(1) : null,
                MonthRate = rate,
                Days = visits.Select(v => v.Key).Where(d => d >= open && d <= end).Union(held).OrderByDescending(d => d).Select(Row).ToList(),
                Open = !IsAdmin && !User.IsInRole(Roles.Teacher)
            };
        }

        // The page asks for this box again and again. A student or a guardian always gets the own box, whatever number is asked for.
        [HttpGet]
        public async Task<IActionResult> Presence(int id, string? month)
        {
            if (!IsAdmin && !User.IsInRole(Roles.Teacher))
                id = await context.StudentRecords.Where(s => s.UserId == MyId && s.DeletedAt == null).Select(s => s.Id).FirstOrDefaultAsync();

            if (id <= 0 || !await Mine().AnyAsync(a => a.StudentId == id)) return NotFound();

            Response.Headers.CacheControl = "no-store";

            return PartialView("_Presence", await ReadPresence(id, month));
        }

        // ---------------------------------------------------------------- In and Out

        // the student, when this person may mark the student and the student has a course that goes on
        private async Task<(StudentRecord? Student, string Error)> Markable(IQueryable<StudentRecord> which)
        {
            var s = await which.AsNoTracking().FirstOrDefaultAsync(x => x.DeletedAt == null);

            if (s == null || !await Mine().AnyAsync(a => a.StudentId == s.Id)) return (null, "This student was not found.");
            if (!await Going(Mine()).AnyAsync(a => a.StudentId == s.Id && a.AdmittedOn <= Today)) return (null, s.FullName + " has no running course now.");

            return (s, "");
        }

        // way: "in", "out" or "" (the other one of what it is now)
        private async Task<IActionResult> MarkNow(StudentRecord s, string way)
        {
            var today = Today;

            await using var tran = await context.Database.BeginTransactionAsync();
            await context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(774412)");

            var last = await context.StudentVisits.Where(v => v.StudentId == s.Id && v.Day == today).OrderByDescending(v => v.InAt).FirstOrDefaultAsync();
            bool inside = last != null && last.OutAt == null;
            var now = DateTime.UtcNow;

            if (way == "")
            {
                // the same card shown twice by mistake
                if (last != null && now - (last.OutAt ?? last.InAt) < TimeSpan.FromSeconds(30))
                    return Fail(s.FullName + " was marked " + (inside ? "In" : "Out") + " just now. Wait half a minute.");

                way = inside ? "out" : "in";
            }

            if (way == "in" && inside) return Fail(s.FullName + " is inside already, since " + StudentDayRow.Clock(last!.InAt) + ".");
            if (way == "out" && !inside) return Fail(s.FullName + " is not inside now.");

            string by = User.Identity?.Name ?? "";

            if (by.Length > 100) by = by[..100];

            if (way == "in") context.StudentVisits.Add(new StudentVisit { StudentId = s.Id, Day = today, InAt = now, InBy = by });
            else
            {
                last!.OutAt = now;
                last.OutBy = by;
            }

            await context.SaveChangesAsync();
            await tran.CommitAsync();

            return Json(new { ok = true, name = s.FullName, code = s.Code, way, at = StudentDayRow.Clock(now) });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Mark(int id, string? way)
        {
            if (way is not ("in" or "out")) return Fail("Choose In or Out.");

            var (s, error) = await Markable(context.StudentRecords.Where(x => x.Id == id));

            return s == null ? Fail(error) : await MarkNow(s, way);
        }

        // Not used by the page now: this is the door for a fingerprint or card machine later (it sends the Student ID).
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Scan(string? code)
        {
            code = (code ?? "").Trim().ToUpperInvariant();

            if (code.Length is 0 or > 20) return Fail("Write a Student ID such as S-" + DateTime.Now.Year + "-0001.");

            var (s, error) = await Markable(context.StudentRecords.Where(x => x.Code == code));

            return s == null ? Fail(code + ": " + error) : await MarkNow(s, "");
        }

        // ---------------------------------------------------------------- written by hand: add, edit, delete

        // the students to choose from when the attendance of a day is written
        [HttpGet]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> AttendanceStudents(DateOnly day)
        {
            var rows = await Going(Mine()).Where(a => a.Student!.DeletedAt == null && a.AdmittedOn <= day).OrderBy(a => a.Student!.Serial).ThenBy(a => a.Id)
                .Select(a => new { a.StudentId, a.Student!.Code, a.Student.FullName, a.CourseItemId, a.BatchId, Course = a.CourseItem!.Title, Batch = a.Batch!.Name ?? "" }).ToListAsync();
            var written = (await context.StudentVisits.Where(v => v.Day == day).Select(v => v.StudentId).Distinct().ToListAsync()).ToHashSet();

            Response.Headers.CacheControl = "no-store";

            return Json(rows.GroupBy(r => r.StudentId).Select(g => new
            {
                id = g.Key,
                code = g.First().Code,
                name = g.First().FullName,
                courses = g.Select(r => new { course = r.CourseItemId, batch = r.BatchId ?? 0, text = r.Course + (r.Batch == "" ? "" : " (" + r.Batch + ")") }),
                written = written.Contains(g.Key)
            }));
        }

        private static string Words(DateTime a, DateTime? b) => "In " + StudentDayRow.Clock(a) + (b == null ? "" : ", Out " + StudentDayRow.Clock(b.Value));

        private void LogDay(int studentId, DateOnly day, string text) =>
            Log(studentId, "Attendance " + day.ToString("dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture) + ": " + text);

        // the two times as they are saved, or what is wrong with them
        private static (DateTime In, DateTime? Out, string? Error) ReadTimes(DateOnly day, TimeOnly? inAt, TimeOnly? outAt)
        {
            if (day > Today || day < Today.AddDays(-366)) return (default, null, "Choose a day of the last year.");
            if (inAt == null) return (default, null, "Write the In time.");

            DateTime Utc(TimeOnly t) => DateTime.SpecifyKind(day.ToDateTime(t), DateTimeKind.Local).ToUniversalTime();

            DateTime a = Utc(inAt.Value);
            DateTime? b = outAt == null ? null : Utc(outAt.Value);

            if (b != null && b <= a) return (a, b, "The Out time must be after the In time.");
            if (a > DateTime.UtcNow || b > DateTime.UtcNow) return (a, b, "This time has not come yet.");

            return (a, b, null);
        }

        // a stay without an Out goes on until the end of the day
        private static bool Meets(StudentVisit v, DateTime a, DateTime? b) => v.InAt < (b ?? DateTime.MaxValue) && a < (v.OutAt ?? DateTime.MaxValue);

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> AddVisits([FromForm] List<int> ids, DateOnly day, TimeOnly? inAt, TimeOnly? outAt)
        {
            ids = ids.Distinct().ToList();

            if (ids.Count == 0) return Fail("Choose at least one student.");
            if (ids.Count > 500) return Fail("Choose 500 students at most.");

            var (a, b, error) = ReadTimes(day, inAt, outAt);

            if (error != null) return Fail(error);

            await using var tran = await context.Database.BeginTransactionAsync();
            await context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(774412)");

            var people = await context.StudentRecords.AsNoTracking().Where(s => ids.Contains(s.Id) && s.DeletedAt == null).Select(s => new { s.Id, s.FullName }).ToListAsync();
            var may = await Going(Mine()).Where(x => ids.Contains(x.StudentId) && x.AdmittedOn <= day).Select(x => x.StudentId).Distinct().ToListAsync();

            if (people.Count != ids.Count || may.Count != ids.Count) return Fail("A chosen student has no running course on this day. Open the window again.");

            // nothing is saved halfway: when one student does not fit, the Admin sees who it is
            var same = (await context.StudentVisits.AsNoTracking().Where(v => v.Day == day && ids.Contains(v.StudentId)).ToListAsync()).Where(v => Meets(v, a, b)).Select(v => v.StudentId).ToHashSet();

            if (same.Count > 0)
                return Fail("Written already for this time: " + string.Join(", ", people.Where(p => same.Contains(p.Id)).Select(p => p.FullName).Take(5)) + (same.Count > 5 ? " and " + (same.Count - 5) + " more" : "") + ". Untick, or edit the row in the list.");

            string by = User.Identity?.Name ?? "";

            if (by.Length > 100) by = by[..100];

            foreach (int id in ids)
            {
                context.StudentVisits.Add(new StudentVisit { StudentId = id, Day = day, InAt = a, OutAt = b, InBy = by, OutBy = b == null ? null : by });
                LogDay(id, day, "added, " + Words(a, b));
            }

            await context.SaveChangesAsync();
            await tran.CommitAsync();

            return Json(new { ok = true, count = ids.Count });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> EditVisit(int id, TimeOnly? inAt, TimeOnly? outAt)
        {
            await using var tran = await context.Database.BeginTransactionAsync();
            await context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(774412)");

            var v = await context.StudentVisits.FirstOrDefaultAsync(x => x.Id == id);

            if (v == null) return Fail("This attendance no longer exists.");

            var (a, b, error) = ReadTimes(v.Day, inAt, outAt);

            if (error != null) return Fail(error);

            var others = await context.StudentVisits.AsNoTracking().Where(x => x.StudentId == v.StudentId && x.Day == v.Day && x.Id != id).ToListAsync();

            if (others.FirstOrDefault(x => Meets(x, a, b)) is { } other) return Fail("This student has another row for this time: " + Words(other.InAt, other.OutAt) + ".");

            string was = Words(v.InAt, v.OutAt), by = User.Identity?.Name ?? "";

            v.InAt = a;
            v.OutAt = b;
            v.OutBy = b == null ? null : by.Length > 100 ? by[..100] : by;
            LogDay(v.StudentId, v.Day, "changed to " + Words(a, b) + " (before: " + was + ")");
            await context.SaveChangesAsync();
            await tran.CommitAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> DeleteVisit(int id)
        {
            var v = await context.StudentVisits.FirstOrDefaultAsync(x => x.Id == id);

            if (v == null) return Fail("This attendance no longer exists.");

            context.StudentVisits.Remove(v);
            LogDay(v.StudentId, v.Day, "deleted, " + Words(v.InAt, v.OutAt));
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }
    }
}
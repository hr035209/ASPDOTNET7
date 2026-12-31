using ASPDOTNET.Models;
using ASPDOTNET.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace ASPDOTNET.Controllers
{
    // STUDENT page, third part: exams and results.
    // An Admin makes the exams, writes marks and publishes. A Teacher writes the marks of the own courses until the result is published.
    // A student and the guardian see the own exams, and a mark only after it is published (the server does not send it before).
    public partial class StudentController
    {
        private static readonly string[] ExamStates = ["Upcoming", "Pending", "Unpublished", "Published"];

        // the exams this person may see on the list
        private IQueryable<StudentExam> MyExams()
        {
            var exams = context.StudentExams.AsNoTracking();

            if (IsAdmin) return exams;

            int me = MyId;

            return exams.Where(e => context.Teachers.Any(t => t.UserId == me && me > 0 && !t.IsArchived && t.Id == e.CourseItem!.TeacherId));
        }

        // The numbers behind the exams. Who belongs to an exam: everybody with a mark, and everybody
        // who goes on in the course (and batch) and was admitted on or before the day of the exam.
        private async Task<List<StudentExamRow>> ReadExams(IQueryable<StudentExam> which)
        {
            var today = Today;
            var exams = await which.Select(e => new { Exam = e, Course = e.CourseItem!.Title, Batch = e.Batch!.Name ?? "" }).ToListAsync();
            var ids = exams.Select(e => e.Exam.Id).ToList();
            var courseIds = exams.Select(e => e.Exam.CourseItemId).Distinct().ToList();
            var marks = (await context.StudentMarks.AsNoTracking().Where(m => ids.Contains(m.ExamId) && m.Student!.DeletedAt == null).Select(m => new { m.ExamId, m.StudentId, m.Mark }).ToListAsync()).ToLookup(m => m.ExamId);
            var people = (await Going(context.StudentAdmissions.AsNoTracking()).Where(a => courseIds.Contains(a.CourseItemId) && a.Student!.DeletedAt == null)
                .Select(a => new { a.CourseItemId, a.BatchId, a.StudentId, a.AdmittedOn }).ToListAsync()).ToLookup(a => a.CourseItemId);

            return exams.Select(e =>
            {
                var own = marks[e.Exam.Id].ToList();
                var real = own.Where(m => m.Mark != null).Select(m => m.Mark!.Value).ToList();
                int students = people[e.Exam.CourseItemId].Where(a => (e.Exam.BatchId == null || a.BatchId == e.Exam.BatchId) && a.AdmittedOn <= e.Exam.Day)
                    .Select(a => a.StudentId).Union(own.Select(m => m.StudentId)).Count();

                return new StudentExamRow
                {
                    Exam = e.Exam,
                    Course = e.Course,
                    Batch = e.Batch,
                    Students = students,
                    Marked = own.Count,
                    Average = real.Count == 0 ? null : StudentGrade.Percent(real.Average(), e.Exam.FullMarks),
                    State = e.Exam.PublishedAt != null ? "Published" : e.Exam.Day > today ? "Upcoming" : own.Count == 0 || own.Count < students ? "Pending" : "Unpublished"
                };
            }).ToList();
        }

        private async Task FillExams(StudentMainVm vm)
        {
            var q = vm.Query;

            q.Id = 0;
            q.Pay = q.Status = q.Sort = q.Here = null;
            q.Year = q.Cat = 0;
            q.Day = null;
            if (!ExamStates.Contains(q.Exam)) q.Exam = null;
            if (!Sizes.Contains(q.Size)) q.Size = 10;

            var exams = MyExams();

            if (q.Course > 0) exams = exams.Where(e => e.CourseItemId == q.Course);
            // an exam of all batches is an exam of this batch too
            if (q.Batch > 0) exams = exams.Where(e => e.BatchId == q.Batch || (e.BatchId == null && context.StudentBatches.Any(b => b.Id == q.Batch && b.CourseItemId == e.CourseItemId)));
            if (q.Teacher > 0) exams = exams.Where(e => e.CourseItem!.TeacherId == q.Teacher);

            foreach (var word in (q.Q ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(6))
            {
                string like = "%" + word.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

                exams = exams.Where(e => EF.Functions.ILike(e.Title, like, "\\") || EF.Functions.ILike(e.CourseItem!.Title, like, "\\") || EF.Functions.ILike(e.Batch!.Name, like, "\\"));
            }

            var rows = await ReadExams(exams);

            // the numbers inside the list "State"
            vm.ChipKey = "exam";
            vm.Chips.Add(new StudentPick { Value = "", Count = rows.Count });
            foreach (var s in ExamStates) vm.Chips.Add(new StudentPick { Value = s, Count = rows.Count(r => r.State == s) });

            if (q.Exam != null) rows = rows.Where(r => r.State == q.Exam).ToList();

            vm.Total = rows.Count;
            vm.Pages = Math.Max(1, (vm.Total + q.Size - 1) / q.Size);
            q.Page = Math.Clamp(q.Page, 1, vm.Pages);

            int skip = (q.Page - 1) * q.Size;

            vm.Exams = rows.OrderByDescending(r => r.Exam.Day).ThenByDescending(r => r.Exam.StartAt).ThenByDescending(r => r.Exam.Id).Skip(skip).Take(q.Size).ToList();
            for (int i = 0; i < vm.Exams.Count; i++) vm.Exams[i].No = skip + i + 1;
        }

        // ---------------------------------------------------------------- the exam itself (only the Admin)

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> SaveExam(int id, string? title, int course, int batch, DateOnly? day, TimeOnly? startAt, string? full)
        {
            title = (title ?? "").Trim();

            if (title.Length is < 2 or > 100) return Fail("Write the name of the exam (2 to 100 letters).");
            if (!await context.CourseItems.AnyAsync(c => c.Id == course)) return Fail("Choose a course.");
            if (batch > 0 && !await context.StudentBatches.AnyAsync(b => b.Id == batch && b.CourseItemId == course)) return Fail("This batch does not belong to the course.");
            if (day == null) return Fail("Choose the date of the exam.");
            if (day < Today.AddYears(-3) || day > Today.AddYears(2)) return Fail("Check the year of the date.");
            if (!ReadNumber(full, out var marks) || marks <= 0 || marks > 1000) return Fail("Write the full marks (a number up to 1000).");

            int? batchId = batch > 0 ? batch : null;
            var exam = id == 0 ? new StudentExam { CreatedBy = Clean(User.Identity?.Name, 100) ?? "" } : await context.StudentExams.FirstOrDefaultAsync(e => e.Id == id);

            if (exam == null) return Fail("This exam no longer exists.");
            if (exam.PublishedAt != null) return Fail("The result is published. Take it back first.");

            if (await context.StudentExams.AnyAsync(e => e.Id != id && e.CourseItemId == course && e.BatchId == batchId && e.Day == day && e.Title.ToLower() == title.ToLower()))
                return Fail("This exam is in the list already.");

            if (id > 0 && await context.StudentMarks.AnyAsync(m => m.ExamId == id))
            {
                if (exam.CourseItemId != course || exam.BatchId != batchId) return Fail("Marks are written already, so the course and the batch cannot be changed.");
                if (await context.StudentMarks.MaxAsync(m => m.ExamId == id ? m.Mark : null) > marks) return Fail("A student has a higher mark than these full marks.");
                if (day > Today) return Fail("Marks are written already, so the date cannot be in the future.");
            }

            exam.Title = title;
            exam.CourseItemId = course;
            exam.BatchId = batchId;
            exam.Day = day.Value;
            exam.StartAt = startAt;
            exam.FullMarks = marks;
            if (id == 0) context.StudentExams.Add(exam);

            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> DeleteExam(int id)
        {
            var exam = await context.StudentExams.FirstOrDefaultAsync(e => e.Id == id);

            if (exam == null) return Fail("This exam no longer exists.");
            if (exam.PublishedAt != null) return Fail("The result is published. Take it back first.");

            context.StudentExams.Remove(exam);
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> PublishExam(int id, bool on)
        {
            var row = (await ReadExams(context.StudentExams.AsNoTracking().Where(e => e.Id == id))).FirstOrDefault();

            if (row == null) return Fail("This exam no longer exists.");

            if (on)
            {
                if (row.State == "Upcoming") return Fail("The exam has not taken place yet.");
                if (row.Students == 0) return Fail("This exam has no student.");
                if (row.Marked < row.Students) return Fail((row.Students - row.Marked) + " of " + row.Students + " students have no mark yet. Write the mark, or tick Absent.");
            }

            await context.StudentExams.Where(e => e.Id == id).ExecuteUpdateAsync(x => x.SetProperty(e => e.PublishedAt, on ? DateTime.UtcNow : (DateTime?)null));

            return Json(new { ok = true });
        }

        // ---------------------------------------------------------------- the marks (Admin, and the Teacher of the course)

        // "45", "45.5" or "45,5"
        private static bool ReadNumber(string? text, out decimal value) =>
            decimal.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && value == Math.Round(value, 2);

        private async Task<StudentMarksVm?> ReadMarks(int id)
        {
            var row = (await ReadExams(MyExams().Where(e => e.Id == id))).FirstOrDefault();

            if (row == null) return null;

            var e = row.Exam;
            var marks = await context.StudentMarks.AsNoTracking().Where(m => m.ExamId == id && m.Student!.DeletedAt == null).ToDictionaryAsync(m => m.StudentId);
            var marked = marks.Keys.ToList();
            var going = Going(context.StudentAdmissions.AsNoTracking()).Where(a => a.CourseItemId == e.CourseItemId && (e.BatchId == null || a.BatchId == e.BatchId) && a.AdmittedOn <= e.Day);
            var people = await context.StudentRecords.AsNoTracking().Where(s => s.DeletedAt == null && (marked.Contains(s.Id) || going.Any(a => a.StudentId == s.Id))).OrderBy(s => s.Serial)
                .Select(s => new { s.Id, s.Code, s.FullName, Batch = context.StudentAdmissions.Where(a => a.StudentId == s.Id && a.CourseItemId == e.CourseItemId).Select(a => a.Batch!.Name).FirstOrDefault() ?? "" }).ToListAsync();

            return new StudentMarksVm
            {
                Row = row,
                Rows = people.Select(s =>
                {
                    marks.TryGetValue(s.Id, out var m);

                    return new StudentMarkRow
                    {
                        Id = s.Id,
                        Code = s.Code,
                        Name = s.FullName,
                        Batch = s.Batch,
                        Written = m != null,
                        Mark = m?.Mark,
                        Place = m?.Mark == null ? null : marks.Values.Count(x => x.Mark > m.Mark) + 1
                    };
                }).ToList(),
                CanWrite = row.State is "Pending" or "Unpublished",
                Notice = row.State == "Upcoming" ? "The marks can be written from the day of the exam." : row.State != "Published" ? ""
                    : IsAdmin ? "The result is published. To change a mark, take the result back first." : "The result is published. Only the Admin can take it back."
            };
        }

        [HttpGet]
        [Authorize(Roles = Roles.Admin + "," + Roles.Teacher)]
        public async Task<IActionResult> ExamMarks(int id)
        {
            var vm = await ReadMarks(id);

            if (vm == null) return NotFound();

            Response.Headers.CacheControl = "no-store";

            return PartialView("ExamMarks", vm);
        }

        // marks[i] belongs to students[i]: a number, "absent" or empty (not written yet)
        [HttpPost]
        [Authorize(Roles = Roles.Admin + "," + Roles.Teacher)]
        public async Task<IActionResult> SaveMarks(int id, [FromForm] List<int> students, [FromForm] List<string?> marks)
        {
            if (students.Count == 0 || students.Count != marks.Count || students.Distinct().Count() != students.Count) return Fail("Nothing was saved. Open the window again.");

            await using var tran = await context.Database.BeginTransactionAsync();
            await context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(774413)");

            var vm = await ReadMarks(id);

            if (vm == null) return Fail("This exam no longer exists.");
            if (!vm.CanWrite) return Fail(vm.Notice);

            var exam = vm.Row.Exam;
            var people = vm.Rows.ToDictionary(r => r.Id);
            var old = await context.StudentMarks.Where(m => m.ExamId == id).ToDictionaryAsync(m => m.StudentId);
            string by = Clean(User.Identity?.Name, 100) ?? "";
            string Say(decimal? m) => m == null ? "Absent" : StudentGrade.Text(m.Value) + " of " + StudentGrade.Text(exam.FullMarks);

            for (int i = 0; i < students.Count; i++)
            {
                if (!people.TryGetValue(students[i], out var s)) return Fail("A student does not belong to this exam any more. Open the window again.");

                string text = (marks[i] ?? "").Trim();
                old.TryGetValue(s.Id, out var was);

                if (text == "")
                {
                    if (was != null)
                    {
                        context.StudentMarks.Remove(was);
                        Log(s.Id, "Exam " + exam.Title + ": mark removed (before: " + Say(was.Mark) + ")");
                    }

                    continue;
                }

                decimal? mark = null;

                if (text != "absent")
                {
                    if (!ReadNumber(text, out var m)) return Fail(s.Name + ": write a number with at most 2 digits after the point.");
                    if (m > exam.FullMarks) return Fail(s.Name + ": the mark is higher than " + StudentGrade.Text(exam.FullMarks) + ".");
                    mark = m;
                }

                if (was == null) context.StudentMarks.Add(new StudentMark { ExamId = id, StudentId = s.Id, Mark = mark, ByName = by });
                else if (was.Mark != mark)
                {
                    // a changed mark leaves a trace in the history of the student
                    Log(s.Id, "Exam " + exam.Title + ": " + Say(mark) + " (before: " + Say(was.Mark) + ")");
                    was.Mark = mark;
                    was.ByName = by;
                }
            }

            await context.SaveChangesAsync();
            await tran.CommitAsync();

            return Json(new { ok = true });
        }

        // ---------------------------------------------------------------- the result sheet as a PDF or an Excel file

        [HttpGet]
        [Authorize(Roles = Roles.Admin + "," + Roles.Teacher)]
        public async Task<IActionResult> ExamReport(int id)
        {
            var vm = await ReadMarks(id);

            if (vm == null) return NotFound();

            Response.Headers.CacheControl = "no-store";

            return View("ExamReport", vm);
        }

        [HttpGet]
        [Authorize(Roles = Roles.Admin + "," + Roles.Teacher)]
        public async Task<IActionResult> ExamExcel(int id)
        {
            var vm = await ReadMarks(id);

            if (vm == null) return NotFound();

            var e = vm.Row.Exam;
            string date = e.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var sheet = new List<List<object?>> { new() { "No.", "Exam", "Date", "Course", "Batch", "Student", "Student ID", "Mark", "Full marks", "Percent", "Result", "Place" } };
            int no = 0;

            foreach (var r in vm.Rows)
                sheet.Add(new()
                {
                    ++no, e.Title, date, vm.Row.Course, r.Batch, r.Name, r.Code, r.Mark == null ? "" : r.Mark.Value, e.FullMarks,
                    r.Mark == null ? "" : StudentGrade.Percent(r.Mark.Value, e.FullMarks), !r.Written ? "" : r.Mark == null ? "Absent" : StudentGrade.Word(r.Mark.Value, e.FullMarks), r.Place == null ? "" : r.Place.Value
                });

            var book = new SimpleXlsx();

            book.AddSheet("Result", sheet, 7, 26, 12, 26, 14, 26, 14, 9, 11, 9, 11, 8);

            return File(book.Build(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "Result-" + id + "-" + date + ".xlsx");
        }

        // ---------------------------------------------------------------- the exams of one student

        private async Task<List<StudentResultRow>> ReadResults(int id)
        {
            var today = Today;
            var own = await Mine().Where(a => a.StudentId == id).Select(a => new { a.CourseItemId, a.BatchId, a.AdmittedOn, a.Status }).ToListAsync();
            var courseIds = own.Select(a => a.CourseItemId).ToList();
            var exams = await context.StudentExams.AsNoTracking().Where(e => courseIds.Contains(e.CourseItemId)).Select(e => new { Exam = e, Course = e.CourseItem!.Title }).ToListAsync();
            var examIds = exams.Select(e => e.Exam.Id).ToList();
            var marks = await context.StudentMarks.AsNoTracking().Where(m => m.StudentId == id && examIds.Contains(m.ExamId)).ToDictionaryAsync(m => m.ExamId);

            // the numbers of the whole class only for published results
            var classes = await context.StudentMarks.AsNoTracking().Where(m => examIds.Contains(m.ExamId) && m.Exam!.PublishedAt != null && m.Mark != null && m.Student!.DeletedAt == null)
                .GroupBy(m => m.ExamId).Select(g => new { g.Key, Average = g.Average(m => m.Mark), Highest = g.Max(m => m.Mark) }).ToDictionaryAsync(g => g.Key);

            var rows = new List<StudentResultRow>();

            foreach (var x in exams)
            {
                var e = x.Exam;
                var a = own.First(o => o.CourseItemId == e.CourseItemId);
                bool goes = a.Status is not ("Former" or "Cancelled") && (e.BatchId == null || e.BatchId == a.BatchId) && a.AdmittedOn <= e.Day;

                marks.TryGetValue(e.Id, out var m);

                if (m == null && !goes) continue;

                bool open = e.PublishedAt != null;

                classes.TryGetValue(e.Id, out var c);
                rows.Add(new StudentResultRow
                {
                    Title = e.Title,
                    Course = x.Course,
                    Day = e.Day,
                    StartAt = e.StartAt,
                    FullMarks = e.FullMarks,
                    State = open ? "Published" : e.Day >= today && m == null ? "Upcoming" : "Waiting",
                    Written = open && m != null,
                    Mark = open ? m?.Mark : null,
                    Average = open && c?.Average != null ? StudentGrade.Percent(c.Average.Value, e.FullMarks) : null,
                    Highest = open ? c?.Highest : null
                });
            }

            // the next exam first, then the newest results
            return rows.Where(r => r.State == "Upcoming").OrderBy(r => r.Day).ThenBy(r => r.StartAt)
                .Concat(rows.Where(r => r.State != "Upcoming").OrderByDescending(r => r.Day).ThenByDescending(r => r.StartAt)).ToList();
        }

        // The page asks for this box again and again, so a published result comes by itself.
        // A student or a guardian always gets the own box, whatever number is asked for.
        [HttpGet]
        public async Task<IActionResult> Results(int id)
        {
            if (!IsAdmin && !User.IsInRole(Roles.Teacher))
                id = await context.StudentRecords.Where(s => s.UserId == MyId && s.DeletedAt == null).Select(s => s.Id).FirstOrDefaultAsync();

            if (id <= 0 || !await Mine().AnyAsync(a => a.StudentId == id)) return NotFound();

            Response.Headers.CacheControl = "no-store";

            return PartialView("ExamResults", await ReadResults(id));
        }
    }
}
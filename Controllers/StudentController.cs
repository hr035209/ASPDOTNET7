using ASPDOTNET.Data;
using ASPDOTNET.Models;
using ASPDOTNET.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;

namespace ASPDOTNET.Controllers
{
    // STUDENT page. An Admin sees and changes everything, a Teacher sees the students of the own courses,
    // a Student (the guardian uses the same account) sees only the own page. The server checks this on every request.
    [AutoValidateAntiforgeryToken]
    public partial class StudentController(AppDbContext context) : Controller
    {
        public const string NoMail = "@student.local";

        private static readonly string[] Lists = ["all", "category", "course", "batch", "payment", "teacher", "status", "attendance", "exam"];
        private static readonly int[] Sizes = [10, 25, 50, 100];

        private bool IsAdmin => User.IsInRole(Roles.Admin);
        private int MyId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

        // ---------------------------------------------------------------- the page

        [HttpGet]
        public async Task<IActionResult> Index([FromQuery] StudentQuery asked)
        {
            var q = asked;
            var vm = new StudentMainVm { Query = q, IsAdmin = IsAdmin, IsStudent = !IsAdmin && !User.IsInRole(Roles.Teacher) };

            q.View = (q.View ?? "all").Trim().ToLowerInvariant();

            if (vm.IsStudent)
            {
                q.View = "one";
                q.Id = await context.StudentRecords.Where(s => s.UserId == MyId && s.DeletedAt == null).Select(s => s.Id).FirstOrDefaultAsync();
                await FillOne(vm);

                if (vm.Student == null) vm.Notice = "This account has no student yet. Please ask the office to connect it.";
            }
            else if (q.View == "one")
            {
                await FillOne(vm);

                if (vm.Student == null) vm.Notice = "This student was not found.";
            }
            else if (q.View == "form" && IsAdmin)
            {
                await FillPicks(vm);
                await FillFees(vm);

                if (q.Id == 0) await FillPayers(vm);

                if (q.Id > 0)
                {
                    await FillOne(vm);

                    if (vm.Student == null) vm.Notice = "This student was not found.";
                    else if (vm.Student.DeletedAt != null) vm.Notice = "This student is deleted. Bring the student back first.";
                }
            }
            else
            {
                if (!Lists.Contains(q.View)) q.View = "all";

                // old courses get the number of their teacher (does nothing once filled)
                await TeacherLinker.EnsureAsync(context);

                if (q.View == "batch") await FillBatches(vm);
                else if (q.View == "attendance") await FillAttendance(vm);
                else if (q.View == "exam") await FillExams(vm);
                else await FillList(vm);

                if (q.View == "payment")
                {
                    await FillFees(vm);
                    await FillPayers(vm);
                }
            }

            // the script asks only for the middle part
            if (Request.Headers["X-Part"] == "1")
            {
                Response.Headers.CacheControl = "no-store";
                return PartialView("_Main", vm);
            }

            if (!vm.IsStudent && q.View != "form") await FillPicks(vm);

            return View(vm);
        }

        // The courses of the students this person may see.
        private IQueryable<StudentAdmission> Mine()
        {
            var rows = context.StudentAdmissions.AsNoTracking();

            if (IsAdmin) return rows;

            int me = MyId;

            if (User.IsInRole(Roles.Teacher))
                return rows.Where(a => a.Student!.DeletedAt == null && context.Teachers.Any(t => t.UserId == me && me > 0 && !t.IsArchived && t.Id == a.CourseItem!.TeacherId));

            return rows.Where(a => a.Student!.DeletedAt == null && me > 0 && a.Student.UserId == me);
        }

        // All choices of the page together. "skip" leaves one out (to count the students of every choice of it).
        private IQueryable<StudentAdmission> Filter(StudentQuery q, string skip = "")
        {
            bool deleted = q.Status == "Deleted" && IsAdmin && skip != "status";
            var rows = Mine().Where(a => deleted ? a.Student!.DeletedAt != null : a.Student!.DeletedAt == null);

            if (q.Cat > 0 && skip != "cat") rows = rows.Where(a => a.Student!.CategoryId == q.Cat);
            if (q.Course > 0 && skip != "course") rows = rows.Where(a => a.CourseItemId == q.Course);
            if (q.Batch > 0 && skip != "batch" && skip != "course") rows = rows.Where(a => a.BatchId == q.Batch);
            if (q.Teacher > 0 && skip != "teacher") rows = rows.Where(a => a.CourseItem!.TeacherId == q.Teacher);
            if (q.Year > 0) rows = rows.Where(a => a.AdmittedOn.Year == q.Year);
            if (!deleted && !string.IsNullOrEmpty(q.Status) && skip != "status") rows = rows.Where(a => a.Status == q.Status);
            if (!string.IsNullOrEmpty(q.Pay) && skip != "pay") rows = WherePaid(rows, q.Pay);

            foreach (var word in (q.Q ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(6))
            {
                string like = "%" + word.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

                rows = rows.Where(a =>
                    EF.Functions.ILike(a.Student!.FullName, like, "\\") ||
                    EF.Functions.ILike(a.Student.Code, like, "\\") ||
                    EF.Functions.ILike(a.Student.Phone ?? "", like, "\\") ||
                    EF.Functions.ILike(a.Student.Guardian ?? "", like, "\\") ||
                    EF.Functions.ILike(a.Student.GuardianPhone ?? "", like, "\\") ||
                    EF.Functions.ILike(a.Student.Category!.Name ?? "", like, "\\") ||
                    EF.Functions.ILike(a.CourseItem!.Title, like, "\\") ||
                    EF.Functions.ILike(a.CourseItem.Teacher ?? "", like, "\\") ||
                    EF.Functions.ILike(a.Batch!.Name ?? "", like, "\\"));
            }

            return rows;
        }

        // Full, Half or Pending come from the fee of the course and the approved payments on the PAYMENT page.
        private IQueryable<StudentAdmission> WherePaid(IQueryable<StudentAdmission> rows, string pay)
        {
            // an own type of the Admin
            if (pay is not ("Full" or "Half" or "Pending" or "None")) return rows.Where(a => a.PayType == pay);

            var sums = rows.Where(a => a.PayType == null).Select(a => new
            {
                Row = a,
                Due = context.PaymentFees.Where(f => f.Kind == "course" && f.RefId == a.CourseItemId).Sum(f => (decimal?)f.Amount) ?? 0,
                Paid = context.PaymentTransactions.Where(t => t.Status == "Approved" && t.UserId == a.Student!.UserId &&
                    context.PaymentFees.Any(f => f.Id == t.FeeId && f.Kind == "course" && f.RefId == a.CourseItemId)).Sum(t => (decimal?)t.Amount) ?? 0
            });

            return pay switch
            {
                "Full" => sums.Where(x => x.Due > 0 && x.Paid >= x.Due).Select(x => x.Row),
                "Half" => sums.Where(x => x.Due > 0 && x.Paid > 0 && x.Paid < x.Due).Select(x => x.Row),
                "Pending" => sums.Where(x => x.Due > 0 && x.Paid <= 0).Select(x => x.Row),
                "None" => sums.Where(x => x.Due <= 0).Select(x => x.Row),
                _ => rows
            };
        }

        private static string PayText(decimal due, decimal paid) => due <= 0 ? "No fee" : paid >= due ? "Full" : paid > 0 ? "Half" : "Pending";

        private async Task<List<StudentRowVm>> ReadRows(IQueryable<StudentAdmission> rows) => (await rows.Select(a => new StudentRowVm
        {
            Id = a.StudentId,
            Serial = a.Student!.Serial,
            Code = a.Student.Code,
            Name = a.Student.FullName,
            Category = a.Student.Category!.Name ?? "",
            Deleted = a.Student.DeletedAt != null,
            AdmissionId = a.Id,
            CourseId = a.CourseItemId,
            Course = a.CourseItem!.Title,
            Batch = a.Batch!.Name ?? "",
            BatchId = a.BatchId ?? 0,
            Teacher = context.Teachers.Where(t => t.Id == a.CourseItem.TeacherId).Select(t => t.Name).FirstOrDefault() ?? a.CourseItem.Teacher ?? "",
            Status = a.Status,
            AdmittedOn = a.AdmittedOn,
            CancelledOn = a.CancelledOn,
            CancelReason = a.CancelReason,
            PayType = a.PayType,
            Due = context.PaymentFees.Where(f => f.Kind == "course" && f.RefId == a.CourseItemId).Sum(f => (decimal?)f.Amount) ?? 0,
            Paid = context.PaymentTransactions.Where(t => t.Status == "Approved" && t.UserId == a.Student.UserId &&
                context.PaymentFees.Any(f => f.Id == t.FeeId && f.Kind == "course" && f.RefId == a.CourseItemId)).Sum(t => (decimal?)t.Amount) ?? 0
        }).ToListAsync()).Select(r => { r.Payment = r.PayType ?? PayText(r.Due, r.Paid); return r; }).ToList();

        private static int StatusOrder(string s) => s == "Current" ? 0 : s == "Cancelled" ? 3 : s == "Former" ? 2 : 1;

        private async Task FillList(StudentMainVm vm)
        {
            var q = vm.Query;

            q.Id = 0;
            if (!Sizes.Contains(q.Size)) q.Size = 10;

            var found = Filter(q);
            var students = context.StudentRecords.AsNoTracking().Where(s => found.Any(a => a.StudentId == s.Id));

            vm.Total = await students.CountAsync();
            vm.Pages = Math.Max(1, (vm.Total + q.Size - 1) / q.Size);
            q.Page = Math.Clamp(q.Page, 1, vm.Pages);

            students = q.Sort switch
            {
                "name" => students.OrderBy(s => s.FullName).ThenBy(s => s.Id),
                "new" => students.OrderByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id),
                "old" => students.OrderBy(s => s.CreatedAt).ThenBy(s => s.Id),
                _ => students.OrderBy(s => s.Serial).ThenBy(s => s.Id)
            };

            // only the students of this page are read from the database
            var ids = await students.Skip((q.Page - 1) * q.Size).Take(q.Size).Select(s => s.Id).ToListAsync();
            var fits = (await found.Where(a => ids.Contains(a.StudentId)).Select(a => a.Id).ToListAsync()).ToHashSet();
            var all = (await ReadRows(Mine().Where(a => ids.Contains(a.StudentId)))).ToLookup(r => r.Id);

            foreach (int id in ids)
            {
                // the course that fits the choices is shown; a course that goes on comes before an old one
                var own = all[id].OrderBy(r => fits.Contains(r.AdmissionId) ? 0 : 1).ThenBy(r => StatusOrder(r.Status)).ThenBy(r => r.AdmissionId).ToList();

                if (own.Count == 0) continue;

                var row = own[0];

                row.More = own.Count - 1;
                row.CanCancel = own.Any(r => r.Status is not ("Former" or "Cancelled"));
                row.CanPay = own.Any(r => r.Status != "Cancelled" && r.Due > 0 && r.Paid <= 0);
                row.HasCancelled = own.Any(r => r.Status == "Cancelled");
                row.CoursesJson = JsonSerializer.Serialize(own.Select(r => new { id = r.AdmissionId, title = r.Course, status = r.Status, on = r.AdmittedOn.ToString("yyyy-MM-dd"), course = r.CourseId, left = r.Status != "Cancelled" && r.Paid <= 0 ? r.Due : 0 }));
                vm.Rows.Add(row);
            }

            await FillChips(vm);
        }

        // The courses of the COURSE page this person may see: an Admin all, a Teacher the own ones.
        // An archived course stays as long as it has students.
        private IQueryable<CourseItem> MyCourses()
        {
            var mine = Mine();
            var courses = context.CourseItems.AsNoTracking().Where(c => !c.IsArchived || mine.Any(a => a.CourseItemId == c.Id));

            if (IsAdmin) return courses;

            int me = MyId;

            return courses.Where(c => context.Teachers.Any(t => t.UserId == me && me > 0 && !t.IsArchived && t.Id == c.TeacherId));
        }

        // The fee of every course, from the PAYMENT page.
        private async Task FillFees(StudentMainVm vm)
        {
            int only = vm.Query.View == "payment" ? vm.Query.Course : 0;
            var today = DateOnly.FromDateTime(DateTime.Now);
            var courses = await MyCourses().Where(c => only == 0 || c.Id == only).OrderBy(c => c.Category).ThenBy(c => c.Title).Select(c => new { c.Id, c.Title, c.Category }).ToListAsync();
            var ids = courses.Select(c => (int?)c.Id).ToList();
            var fees = await context.PaymentFees.AsNoTracking().Where(f => f.Kind == "course" && ids.Contains(f.RefId)).ToListAsync();
            var feeIds = fees.Select(f => f.Id).ToList();
            var paid = await context.PaymentTransactions.AsNoTracking().Where(t => t.Status == "Approved" && feeIds.Contains(t.FeeId))
                .GroupBy(t => t.FeeId).Select(g => new { g.Key, N = g.Select(t => t.UserId).Distinct().Count(), Sum = g.Sum(t => t.Amount) }).ToListAsync();

            foreach (var c in courses)
            {
                var row = new StudentFeeRow { CourseId = c.Id, Course = c.Title, Category = c.Category ?? "" };

                if (fees.FirstOrDefault(f => f.RefId == c.Id) is { } fee)
                {
                    var p = paid.FirstOrDefault(x => x.Key == fee.Id);

                    row.Amount = fee.Amount;
                    row.LastDate = fee.LastDate;
                    row.State = !fee.IsActive ? "Hidden" : fee.LastDate < today ? "Closed" : "Open";
                    row.Paid = p?.N ?? 0;
                    row.Collected = p?.Sum ?? 0;
                }

                vm.Fees.Add(row);
            }
        }

        // Who has paid for a course but is not a student of it (only the Admin sees this).
        private async Task FillPayers(StudentMainVm vm)
        {
            if (!IsAdmin) return;

            int only = vm.Query.View == "payment" ? vm.Query.Course : 0;

            vm.Payers = await (
                from t in context.PaymentTransactions.AsNoTracking()
                join f in context.PaymentFees on t.FeeId equals f.Id
                join c in context.CourseItems on f.RefId equals c.Id
                join u in context.AppUsers on t.UserId equals u.Id
                where t.Status == "Approved" && f.Kind == "course" && (only == 0 || c.Id == only) &&
                    !context.StudentAdmissions.Any(a => a.CourseItemId == c.Id && a.Student!.UserId == t.UserId && a.Student.DeletedAt == null)
                orderby t.Id descending
                select new StudentPayerRow
                {
                    UserId = u.Id,
                    Name = u.FullName,
                    Email = u.Email,
                    Role = u.Role,
                    CourseId = c.Id,
                    Course = c.Title,
                    Amount = t.Amount,
                    PaidAt = t.PaidAt ?? t.CreatedAt
                }).Take(200).ToListAsync();

            var userIds = vm.Payers.Select(p => (int?)p.UserId).ToList();
            var known = await context.StudentRecords.AsNoTracking().Where(s => userIds.Contains(s.UserId)).Select(s => new { s.UserId, s.Code, s.DeletedAt }).ToListAsync();

            foreach (var p in vm.Payers)
            {
                var s = known.FirstOrDefault(x => x.UserId == p.UserId);

                p.Note = p.Role != Roles.Student ? "Paid with a login of type " + p.Role + ", so it cannot be joined to a student."
                    : s == null ? ""
                    : s.DeletedAt != null ? "Deleted student " + s.Code + ". Bring the student back first."
                    : "Is student " + s.Code + " already. Add this course with the pencil button.";
            }
        }

        // The Batch list: every course of the COURSE page is here by itself, with its category and its batches.
        private async Task FillBatches(StudentMainVm vm)
        {
            var q = vm.Query;

            q.Id = 0;
            if (!Sizes.Contains(q.Size)) q.Size = 10;

            var courses = await MyCourses().Select(c => new
            {
                c.Id,
                c.Title,
                Category = c.Category ?? "",
                c.TeacherId,
                Teacher = context.Teachers.Where(t => t.Id == c.TeacherId).Select(t => t.Name).FirstOrDefault() ?? c.Teacher ?? "",
                Seats = c.TotalSeats ?? 0
            }).ToListAsync();

            var ids = courses.Select(c => c.Id).ToList();
            var batches = (await context.StudentBatches.AsNoTracking().Where(b => ids.Contains(b.CourseItemId)).ToListAsync()).ToLookup(b => b.CourseItemId);
            var counts = await context.StudentAdmissions.AsNoTracking().Where(a => a.Student!.DeletedAt == null && ids.Contains(a.CourseItemId))
                .GroupBy(a => new { a.CourseItemId, a.BatchId, a.Status }).Select(g => new { g.Key.CourseItemId, g.Key.BatchId, g.Key.Status, N = g.Count() }).ToListAsync();
            var rows = new List<StudentBatchRow>();

            foreach (var c in courses)
            {
                var of = counts.Where(x => x.CourseItemId == c.Id).ToList();

                StudentBatchRow Row(int? batchId, string name)
                {
                    int N(string status) => of.Where(x => x.BatchId == batchId && x.Status == status).Sum(x => x.N);

                    return new StudentBatchRow
                    {
                        Id = batchId ?? 0,
                        Name = name,
                        CourseId = c.Id,
                        Course = c.Title,
                        Category = c.Category,
                        Teacher = c.Teacher,
                        Current = N("Current"),
                        Former = N("Former"),
                        Cancelled = N("Cancelled"),
                        Other = of.Where(x => x.BatchId == batchId && x.Status is not ("Current" or "Former" or "Cancelled")).Sum(x => x.N),
                        Seats = c.Seats,
                        Taken = of.Where(x => x.Status == "Current").Sum(x => x.N)
                    };
                }

                rows.AddRange(batches[c.Id].Select(b => Row(b.Id, b.Name)));

                // students who were admitted without a batch, or a course that has no batch yet
                if (of.Any(x => x.BatchId == null)) rows.Add(Row(null, "Without batch"));
                else if (!batches[c.Id].Any()) rows.Add(Row(null, "No batch yet"));
            }

            if (q.Cat > 0)
            {
                string cat = await context.CourseCategories.Where(c => c.Id == q.Cat).Select(c => c.Name).FirstOrDefaultAsync() ?? "";
                rows = rows.Where(r => string.Equals(r.Category, cat, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            if (q.Course > 0) rows = rows.Where(r => r.CourseId == q.Course).ToList();
            if (q.Batch > 0) rows = rows.Where(r => r.Id == q.Batch).ToList();

            if (q.Teacher > 0)
            {
                var own = courses.Where(c => c.TeacherId == q.Teacher).Select(c => c.Id).ToHashSet();
                rows = rows.Where(r => own.Contains(r.CourseId)).ToList();
            }

            foreach (var word in (q.Q ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(6))
                rows = rows.Where(r => (r.Name + " " + r.Course + " " + r.Category + " " + r.Teacher).Contains(word, StringComparison.OrdinalIgnoreCase)).ToList();

            // "Batch 2" comes before "Batch 10"
            static string Natural(string s) => System.Text.RegularExpressions.Regex.Replace(s.ToLowerInvariant(), "[0-9]+", m => m.Value.PadLeft(9, '0'));

            vm.Total = rows.Count;
            vm.Pages = Math.Max(1, (vm.Total + q.Size - 1) / q.Size);
            q.Page = Math.Clamp(q.Page, 1, vm.Pages);
            vm.BatchRows = rows.OrderBy(r => r.Category == "" ? 1 : 0).ThenBy(r => r.Category, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Course, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.CourseId).ThenBy(r => r.Id == 0 ? 1 : 0).ThenBy(r => Natural(r.Name)).Skip((q.Page - 1) * q.Size).Take(q.Size).ToList();
        }

        // The buttons above the list: the kinds of the open list and how many students each has.
        private async Task FillChips(StudentMainVm vm)
        {
            var q = vm.Query;

            vm.ChipKey = q.View switch { "category" => "cat", "course" => "course", "payment" => "pay", "teacher" => "teacher", "status" => "status", _ => "" };

            if (vm.ChipKey == "") return;

            async Task<int> Count(IQueryable<StudentAdmission> rows) => await rows.Select(a => a.StudentId).Distinct().CountAsync();

            var rest = Filter(q, vm.ChipKey);

            // another category clears the course and the batch, so they do not change the numbers of the categories
            if (q.View == "category")
            {
                var wide = q.Copy();
                wide.Course = wide.Batch = 0;
                rest = Filter(wide, "cat");
            }

            vm.Chips.Add(new StudentPick { Name = "All", Count = await Count(rest) });

            if (q.View == "category")
            {
                var n = await rest.GroupBy(a => a.Student!.CategoryId).Select(g => new { g.Key, N = g.Select(a => a.StudentId).Distinct().Count() }).ToListAsync();

                foreach (var c in await context.CourseCategories.AsNoTracking().OrderBy(c => c.Name).ToListAsync())
                    vm.Chips.Add(new StudentPick { Value = c.Id.ToString(), Name = c.Name, Count = n.FirstOrDefault(x => x.Key == c.Id)?.N ?? 0 });
            }
            else if (q.View == "course")
            {
                var n = await rest.GroupBy(a => new { a.CourseItemId, a.CourseItem!.Title }).Select(g => new { g.Key.CourseItemId, g.Key.Title, N = g.Select(a => a.StudentId).Distinct().Count() }).ToListAsync();

                vm.Chips.AddRange(n.OrderBy(x => x.Title).Select(x => new StudentPick { Value = x.CourseItemId.ToString(), Name = x.Title, Count = x.N }));

                if (q.Course > 0)
                {
                    var used = await Filter(q, "batch").Where(a => a.BatchId != null).GroupBy(a => a.BatchId).Select(g => new { g.Key, N = g.Select(a => a.StudentId).Distinct().Count() }).ToListAsync();

                    foreach (var b in await context.StudentBatches.AsNoTracking().Where(b => b.CourseItemId == q.Course).OrderBy(b => b.Name).ToListAsync())
                        vm.BatchChips.Add(new StudentPick { Value = b.Id.ToString(), Name = b.Name, Count = used.FirstOrDefault(x => x.Key == b.Id)?.N ?? 0 });
                }
            }
            else if (q.View == "teacher")
            {
                var n = await rest.Where(a => a.CourseItem!.TeacherId != null).GroupBy(a => a.CourseItem!.TeacherId).Select(g => new { g.Key, N = g.Select(a => a.StudentId).Distinct().Count() }).ToListAsync();
                var ids = n.Select(x => x.Key).ToList();

                foreach (var t in await context.Teachers.AsNoTracking().Where(t => ids.Contains(t.Id)).OrderBy(t => t.Name).ToListAsync())
                    vm.Chips.Add(new StudentPick { Value = t.Id.ToString(), Name = t.Name, Count = n.First(x => x.Key == t.Id).N });
            }
            else if (q.View == "payment")
            {
                foreach (var p in new[] { "Full", "Half", "Pending", "None" })
                    vm.Chips.Add(new StudentPick { Value = p, Name = p == "None" ? "No fee" : p, Count = await Count(WherePaid(rest, p)) });

                var n = await rest.Where(a => a.PayType != null).GroupBy(a => a.PayType).Select(g => new { g.Key, N = g.Select(a => a.StudentId).Distinct().Count() }).ToListAsync();

                vm.Chips.AddRange(n.Select(x => new StudentPick { Value = x.Key!, Name = x.Key!, Count = x.N }));
            }
            else
            {
                var n = await rest.GroupBy(a => a.Status).Select(g => new { g.Key, N = g.Select(a => a.StudentId).Distinct().Count() }).ToListAsync();

                vm.Chips.AddRange(n.Select(x => new StudentPick { Value = x.Key, Name = x.Key, Count = x.N }));

                if (IsAdmin)
                {
                    var d = q.Copy();
                    d.Status = "Deleted";
                    vm.Chips.Add(new StudentPick { Value = "Deleted", Name = "Deleted", Count = await Count(Filter(d)) });
                }
            }
        }

        private async Task FillOne(StudentMainVm vm)
        {
            int id = vm.Query.Id;
            var rows = Mine().Where(a => a.StudentId == id);

            // no course that this person may see = no student
            if (id <= 0 || !await rows.AnyAsync()) return;

            vm.Student = await context.StudentRecords.AsNoTracking().Include(s => s.Category).FirstOrDefaultAsync(s => s.Id == id);
            vm.Courses = (await ReadRows(rows)).OrderBy(r => StatusOrder(r.Status)).ThenBy(r => r.AdmissionId).ToList();

            if (IsAdmin) vm.Logs = await context.StudentLogs.AsNoTracking().Where(l => l.StudentId == id).OrderByDescending(l => l.Id).Take(30).ToListAsync();

            if (vm.Query.View == "one")
            {
                vm.Now = await ReadPresence(id);
                vm.Results = await ReadResults(id);
            }
        }

        private async Task FillPicks(StudentMainVm vm)
        {
            var mine = Mine();

            // a new course can be chosen as soon as it stands on the COURSE page
            var list = await MyCourses().OrderBy(c => c.Title).Select(c => new { c.Id, c.Title, c.Category, c.IsArchived, c.TeacherId }).ToListAsync();
            var cats = await context.CourseCategories.AsNoTracking().OrderBy(c => c.Name).ToListAsync();
            var ids = list.Select(c => c.Id).ToList();
            var teacherIds = list.Where(c => c.TeacherId != null).Select(c => c.TeacherId!.Value).Distinct().ToList();

            vm.Categories = cats.Select(c => new StudentPick { Value = c.Id.ToString(), Name = c.Name }).ToList();
            vm.CourseOptions = list.Select(c => new StudentPick
            {
                Value = c.Id.ToString(),
                Name = c.Title,
                Count = c.IsArchived ? 1 : 0,
                Parent = cats.FirstOrDefault(x => string.Equals(x.Name, c.Category, StringComparison.OrdinalIgnoreCase))?.Id.ToString() ?? ""
            }).ToList();
            vm.Batches = await context.StudentBatches.AsNoTracking().Where(b => ids.Contains(b.CourseItemId)).OrderBy(b => b.Name)
                .Select(b => new StudentPick { Value = b.Id.ToString(), Name = b.Name, Parent = b.CourseItemId.ToString() }).ToListAsync();
            vm.Teachers = await context.Teachers.AsNoTracking().Where(t => teacherIds.Contains(t.Id)).OrderBy(t => t.Name)
                .Select(t => new StudentPick { Value = t.Id.ToString(), Name = t.Name }).ToListAsync();
            vm.Types = await context.StudentTypes.AsNoTracking().OrderBy(t => t.Name).ToListAsync();
            vm.Years = await mine.Select(a => a.AdmittedOn.Year).Distinct().OrderByDescending(y => y).ToListAsync();
        }

        // ---------------------------------------------------------------- changes (only the Admin)

        private JsonResult Fail(string message) => Json(new { ok = false, message });

        private void Log(int studentId, string text) =>
            context.StudentLogs.Add(new StudentLog { StudentId = studentId, Text = text.Length > 500 ? text[..500] : text, ByName = User.Identity?.Name ?? "" });

        private static string? Clean(string? s, int max)
        {
            s = s?.Trim();
            return string.IsNullOrEmpty(s) ? null : s.Length > max ? s[..max] : s;
        }

        // Two admissions at the same moment wait for each other, so they never get the same number.
        private Task OneAtATime() => context.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(774411)");

        // the smallest number that nobody has now
        private async Task<int> FreeSerial()
        {
            int n = 1;

            foreach (int s in await context.StudentRecords.Where(x => x.DeletedAt == null).OrderBy(x => x.Serial).Select(x => x.Serial).ToListAsync())
            {
                if (s == n) n++;
                else if (s > n) break;
            }

            return n;
        }

        // the next Student ID of this year; the ID of a deleted student is not used again
        private async Task<string> NextCode()
        {
            string start = "S-" + DateTime.Now.Year + "-";
            int max = (await context.StudentRecords.Where(x => x.Code.StartsWith(start)).Select(x => x.Code).ToListAsync())
                .Select(c => int.TryParse(c.AsSpan(start.Length), out var n) ? n : 0).DefaultIfEmpty(0).Max();

            return start + (max + 1).ToString("0000");
        }

        // the words for a full course, or null when there is a seat
        private async Task<string?> NoSeat(int courseId, int studentId)
        {
            var course = await context.CourseItems.AsNoTracking().Where(c => c.Id == courseId).Select(c => new { c.Title, c.TotalSeats }).FirstOrDefaultAsync();

            if (course?.TotalSeats is not > 0) return null;

            int used = await context.StudentAdmissions.CountAsync(a => a.CourseItemId == courseId && a.StudentId != studentId && a.Status == "Current" && a.Student!.DeletedAt == null);

            return used >= course.TotalSeats ? course.Title + " is full (" + course.TotalSeats + " seats)." : null;
        }

        private async Task<StudentBatch?> BatchOf(int courseId, string? name)
        {
            name = Clean(name, 60);

            if (name == null) return null;

            string low = name.ToLower();
            var batch = context.StudentBatches.Local.FirstOrDefault(b => b.CourseItemId == courseId && b.Name.ToLower() == low)
                ?? await context.StudentBatches.FirstOrDefaultAsync(b => b.CourseItemId == courseId && b.Name.ToLower() == low);

            if (batch == null)
            {
                batch = new StudentBatch { CourseItemId = courseId, Name = name };
                context.StudentBatches.Add(batch);
            }

            return batch;
        }

        // easy to read out: no 0/O and 1/l
        private static string NewPassword() => RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 10);

        private static void SetPassword(AppUser user, StudentRecord s, string password)
        {
            user.PasswordHash = new PasswordHasher<AppUser>().HashPassword(user, password);
            s.MustChangePassword = true;
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Save([FromForm] StudentForm form)
        {
            string? name = Clean(form.FullName, 100), phone = Clean(form.Phone, 30), guardianPhone = Clean(form.GuardianPhone, 30);
            string? email = Clean(form.Email, 150)?.ToLowerInvariant();
            var today = DateOnly.FromDateTime(DateTime.Now);

            if (name == null || name.Length < 2) return Fail("Write the full name.");
            if (phone != null && !IsPhone(phone)) return Fail("The phone number is not right.");
            if (guardianPhone != null && !IsPhone(guardianPhone)) return Fail("The phone number of the guardian is not right.");
            if (email != null && (!System.Text.RegularExpressions.Regex.IsMatch(email, @"^[^\s@]+@[^\s@]+\.[^\s@]+$") || email.EndsWith(NoMail))) return Fail("The email address is not right.");
            if (form.BirthDate > today) return Fail("The birth date is in the future.");

            string? image = Clean(form.ImageUrl, 500);
            if (image != null && !System.Text.RegularExpressions.Regex.IsMatch(image, @"^/uploads/media/[a-z0-9]+\.(jpg|png|gif|webp)$")) return Fail("Choose the photo again.");

            var category = await context.CourseCategories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == form.CategoryId);
            if (category == null) return Fail("Choose a category.");

            await using var tran = await context.Database.BeginTransactionAsync();
            await OneAtATime();

            StudentRecord? s;

            if (form.Id > 0)
            {
                s = await context.StudentRecords.Include(x => x.Category).Include(x => x.Admissions).ThenInclude(a => a.CourseItem)
                    .Include(x => x.Admissions).ThenInclude(a => a.Batch).FirstOrDefaultAsync(x => x.Id == form.Id && x.DeletedAt == null);
                if (s == null) return Fail("This student no longer exists.");
            }
            else s = new StudentRecord();

            if (form.Courses.Count + s.Admissions.Count == 0) return Fail("Add at least one course.");

            // ---- questions to the Admin before saving
            if (!form.Force)
            {
                var ask = new List<string>();

                if (phone != null && phone != s.Phone)
                {
                    var same = await context.StudentRecords.Where(x => x.Id != s.Id && x.DeletedAt == null && x.Phone == phone).Select(x => x.FullName + " (" + x.Code + ")").FirstOrDefaultAsync();
                    if (same != null) ask.Add("This phone number belongs to " + same + " already.");
                }

                if (form.Id == 0 && await context.StudentRecords.Where(x => x.DeletedAt == null && x.FullName.ToLower() == name.ToLower() && x.BirthDate == form.BirthDate && x.BirthDate != null).Select(x => x.Code).FirstOrDefaultAsync() is { } twin)
                    ask.Add("A student with this name and birth date is here already (" + twin + ").");

                if (form.Id == 0 && form.PayerId == 0 && email != null && await context.AppUsers.AnyAsync(u => u.Email.ToLower() == email && u.Role == Roles.Student && !context.StudentRecords.Any(x => x.UserId == u.Id)))
                    ask.Add("A login account with this email is here already. The student will use that account, and it gets a new password.");

                if (ask.Count > 0) return Json(new { ok = false, ask = true, message = string.Join(" ", ask) });
            }

            // ---- the login account
            AppUser? user = s.UserId > 0 ? await context.AppUsers.FirstOrDefaultAsync(u => u.Id == s.UserId) : null;

            // the person who has paid already goes on with the own account and the own password, so the payment is found by itself
            bool payer = form.Id == 0 && form.PayerId > 0;

            if (payer)
            {
                user = await context.AppUsers.FirstOrDefaultAsync(u => u.Id == form.PayerId && u.Role == Roles.Student);

                if (user == null || await context.StudentRecords.AnyAsync(x => x.UserId == form.PayerId)) return Fail("This person cannot be chosen any more. Open the form again.");
            }

            if (email != null)
            {
                int uid = user?.Id ?? 0;
                var other = await context.AppUsers.FirstOrDefaultAsync(u => u.Email.ToLower() == email && u.Role == Roles.Student && u.Id != uid);

                if (other != null)
                {
                    var owner = await context.StudentRecords.Where(x => x.UserId == other.Id && x.Id != s.Id).Select(x => x.FullName + " (" + x.Code + ")").FirstOrDefaultAsync();

                    if (owner != null) return Fail("This email is used by " + owner + ". Every student needs an own email, or leave it empty.");
                    if (user != null) return Fail("Another login account has this email already.");

                    user = other;
                }
            }

            bool isNew = form.Id == 0;
            string? password = null;
            var changes = new List<string>();
            var types = await context.StudentTypes.AsNoTracking().ToListAsync();

            // only a type that is in the list of the Admin is taken
            string? PayOf(StudentCourseForm c) => types.FirstOrDefault(t => t.Kind == "pay" && t.Name == c.PayType)?.Name;

            void Note(string what, string? before, string? after)
            {
                if ((before ?? "") != (after ?? "")) changes.Add(what + ": " + (string.IsNullOrEmpty(before) ? "-" : before) + " to " + (string.IsNullOrEmpty(after) ? "-" : after));
            }

            if (!isNew)
            {
                Note("Name", s.FullName, name);
                Note("Category", s.Category?.Name, category.Name);
                Note("Phone", s.Phone, phone);
                Note("Email", s.Email, email);
                Note("Guardian", s.Guardian, Clean(form.Guardian, 100));
                Note("Guardian phone", s.GuardianPhone, guardianPhone);
                Note("Address", s.Address, Clean(form.Address, 300));
                Note("Birth date", s.BirthDate?.ToString("yyyy-MM-dd"), form.BirthDate?.ToString("yyyy-MM-dd"));
                if (s.ImageUrl != image) changes.Add("Photo changed");
            }

            s.FullName = name;
            s.Phone = phone;
            s.Email = email;
            s.Guardian = Clean(form.Guardian, 100);
            s.GuardianPhone = guardianPhone;
            s.Address = Clean(form.Address, 300);
            s.BirthDate = form.BirthDate;
            s.ImageUrl = image;
            s.CategoryId = category.Id;

            if (isNew)
            {
                s.Serial = await FreeSerial();
                s.Code = await NextCode();
                context.StudentRecords.Add(s);
            }

            if (user == null)
            {
                user = new AppUser { Role = Roles.Student };
                context.AppUsers.Add(user);
            }

            user.FullName = name;
            user.Email = email ?? (payer ? user.Email : s.Code.ToLowerInvariant() + NoMail);
            if (payer && email == null) s.Email = user.Email;

            if (!payer && (s.UserId != user.Id || user.Id == 0))
            {
                password = NewPassword();
                SetPassword(user, s, password);
            }

            // ---- the courses
            foreach (var c in form.Courses)
            {
                var old = c.AdmissionId > 0 ? s.Admissions.FirstOrDefault(a => a.Id == c.AdmissionId) : null;

                if (c.AdmissionId > 0 && old == null) return Fail("This course is no longer in the list of the student. Open the form again.");

                var on = c.AdmittedOn ?? today;

                if (on > today.AddYears(1) || on < new DateOnly(1990, 1, 1)) return Fail("The admission date is not right.");

                if (old != null)
                {
                    // a cancelled course is changed only with "Admit again"
                    if (old.Status == "Cancelled") continue;

                    var status = c.Status == "Former" ? "Former" : types.FirstOrDefault(t => t.Kind == "status" && t.Name == c.Status)?.Name ?? "Current";

                    if (status == "Current" && old.Status != "Current" && await NoSeat(old.CourseItemId, s.Id) is { } full) return Fail(full);

                    var batch = await BatchOf(old.CourseItemId, c.Batch);
                    string title = old.CourseItem?.Title ?? "Course";

                    Note(title + " batch", old.Batch?.Name, batch?.Name);
                    Note(title + " status", old.Status, status);
                    Note(title + " payment", old.PayType ?? "Automatic", PayOf(c) ?? "Automatic");
                    Note(title + " admission date", old.AdmittedOn.ToString("yyyy-MM-dd"), on.ToString("yyyy-MM-dd"));
                    old.Batch = batch;
                    if (batch == null) old.BatchId = null;
                    old.Status = status;
                    old.PayType = PayOf(c);
                    old.AdmittedOn = on;
                }
                else
                {
                    var course = await context.CourseItems.FirstOrDefaultAsync(x => x.Id == c.CourseId && !x.IsArchived);

                    if (course == null) return Fail("Choose a course.");
                    if (s.Admissions.Any(a => a.CourseItemId == course.Id)) return Fail(course.Title + " is in the list of this student already.");
                    if (await NoSeat(course.Id, s.Id) is { } full) return Fail(full);

                    s.Admissions.Add(new StudentAdmission { CourseItem = course, CourseItemId = course.Id, Batch = await BatchOf(course.Id, c.Batch), AdmittedOn = on, PayType = PayOf(c) });
                    if (!isNew) changes.Add("New course: " + course.Title);
                }
            }

            await context.SaveChangesAsync();

            if (s.UserId != user.Id) s.UserId = user.Id;
            if (isNew) Log(s.Id, "Admission: " + string.Join(", ", s.Admissions.Select(a => a.CourseItem?.Title)));
            else if (changes.Count > 0) Log(s.Id, string.Join("; ", changes));

            await context.SaveChangesAsync();
            await tran.CommitAsync();

            return Json(new { ok = true, id = s.Id, code = s.Code, serial = s.Serial, name = s.FullName, password });
        }

        private static bool IsPhone(string s) => System.Text.RegularExpressions.Regex.IsMatch(s, @"^\+?[0-9][0-9 \-]{5,18}$");

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Cancel(int id, [FromForm] List<int> courses, DateOnly? on, string? reason)
        {
            var rows = await context.StudentAdmissions.Include(a => a.CourseItem)
                .Where(a => a.StudentId == id && courses.Contains(a.Id) && a.Status != "Former" && a.Status != "Cancelled" && a.Student!.DeletedAt == null).ToListAsync();
            var day = on ?? DateOnly.FromDateTime(DateTime.Now);

            if (rows.Count == 0) return Fail("Choose the course to cancel.");
            if (day > DateOnly.FromDateTime(DateTime.Now)) return Fail("The cancel date is in the future.");
            if (rows.Any(a => a.AdmittedOn > day)) return Fail("The cancel date is before the admission date.");

            foreach (var a in rows)
            {
                a.Status = "Cancelled";
                a.CancelledOn = day;
                a.CancelReason = Clean(reason, 300);
            }

            Log(id, "Admission cancelled: " + string.Join(", ", rows.Select(a => a.CourseItem?.Title)) + (Clean(reason, 300) is { } why ? ". Reason: " + why : ""));
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> AdmitAgain(int id, [FromForm] List<int> courses)
        {
            await using var tran = await context.Database.BeginTransactionAsync();
            await OneAtATime();

            var rows = await context.StudentAdmissions.Include(a => a.CourseItem)
                .Where(a => a.StudentId == id && courses.Contains(a.Id) && a.Status == "Cancelled" && a.Student!.DeletedAt == null).ToListAsync();

            if (rows.Count == 0) return Fail("Choose the course.");

            foreach (var a in rows)
            {
                if (await NoSeat(a.CourseItemId, id) is { } full) return Fail(full);

                a.Status = "Current";
                a.CancelledOn = null;
                a.CancelReason = null;
            }

            Log(id, "Admitted again: " + string.Join(", ", rows.Select(a => a.CourseItem?.Title)));
            await context.SaveChangesAsync();
            await tran.CommitAsync();

            return Json(new { ok = true });
        }

        // The office got the money of a student: it is written on the PAYMENT page in the name of the student, approved, with a receipt.
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> TakePayment(int id, [FromForm] List<int> courses, string? method, string? note)
        {
            var s = await context.StudentRecords.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null);

            if (s == null) return Fail("This student no longer exists.");
            if (s.UserId is not > 0) return Fail("This student has no login account. Open Edit and save once, then try again.");
            if (method is not ("Cash" or "bKash" or "Nagad" or "Rocket" or "Upay" or "Card" or "Net banking")) return Fail("Choose how the money was given.");

            var mine = await context.StudentAdmissions.Where(a => a.StudentId == id && courses.Contains(a.CourseItemId)).Select(a => (int?)a.CourseItemId).ToListAsync();
            var fees = await context.PaymentFees.AsNoTracking().Where(f => f.Kind == "course" && mine.Contains(f.RefId)).ToListAsync();

            if (fees.Count == 0) return Fail("Choose the course.");

            await using var tran = await context.Database.BeginTransactionAsync();
            await OneAtATime();

            var receipts = new List<string>();

            foreach (var fee in fees)
            {
                if (await context.PaymentTransactions.AnyAsync(t => t.FeeId == fee.Id && t.UserId == s.UserId && t.Status == "Approved"))
                    return Fail(fee.Title + " is paid already.");

                // a try of the student that was never finished is closed
                foreach (var old in await context.PaymentTransactions.Where(t => t.FeeId == fee.Id && t.UserId == s.UserId && t.Status == "Pending").ToListAsync())
                {
                    old.Status = "Cancelled";
                    old.Note = "Paid at the office";
                }

                var row = new PaymentTransaction
                {
                    FeeId = fee.Id,
                    FeeTitle = fee.Title,
                    UserId = s.UserId.Value,
                    UserName = s.FullName,
                    Amount = fee.Amount,
                    Status = "Approved",
                    Source = "cash",
                    TranId = "CASH-" + Guid.NewGuid().ToString("N")[..20],
                    Method = method,
                    ReceiptNo = await PaymentService.NextReceiptAsync(context),
                    Note = Clean(note, 200),
                    RecordedBy = User.Identity?.Name,
                    PaidAt = DateTime.UtcNow
                };

                context.PaymentTransactions.Add(row);
                receipts.Add(row.ReceiptNo);

                // a payment type that was chosen by hand no longer hides the real payment
                await context.StudentAdmissions.Where(a => a.StudentId == id && a.CourseItemId == fee.RefId && a.PayType != null)
                    .ExecuteUpdateAsync(x => x.SetProperty(a => a.PayType, (string?)null));

                Log(id, "Payment: " + fee.Title + ", " + fee.Amount.ToString("#,0.##", System.Globalization.CultureInfo.InvariantCulture) + " BDT (" + method + "), receipt " + row.ReceiptNo);

                try { await context.SaveChangesAsync(); }
                catch (DbUpdateException) { return Fail("Another payment was saved at the same moment. Try again."); }
            }

            await tran.CommitAsync();

            return Json(new { ok = true, receipt = string.Join(", ", receipts) });
        }

        // Money that was written by mistake is taken back. The payment stays on the PAYMENT page as Cancelled, with the reason.
        // An online payment is not cancelled here: that money is with the gateway.
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> CancelPayment(int id, int course, string? reason)
        {
            reason = Clean(reason, 150);

            if (reason == null || reason.Length < 3) return Fail("Write why the payment is cancelled.");

            var s = await context.StudentRecords.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null);

            if (s?.UserId is not > 0) return Fail("This student no longer exists.");

            var rows = await context.PaymentTransactions.Where(t => t.Status == "Approved" && t.UserId == s.UserId &&
                context.PaymentFees.Any(f => f.Id == t.FeeId && f.Kind == "course" && f.RefId == course)).ToListAsync();

            if (rows.Count == 0) return Fail("There is no payment for this course any more.");
            if (rows.Any(t => t.Source == "online")) return Fail("This was paid online. Give the money back at the gateway first.");

            foreach (var t in rows)
            {
                t.Status = "Cancelled";
                t.Note = Clean((string.IsNullOrEmpty(t.Note) ? "" : t.Note + " | ") + "Cancelled by " + (User.Identity?.Name ?? "Admin") + ": " + reason, 200);
                Log(id, "Payment cancelled: " + t.FeeTitle + ", receipt " + t.ReceiptNo + ". Reason: " + reason);
            }

            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Delete(int id)
        {
            var s = await context.StudentRecords.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null);

            if (s == null) return Fail("This student no longer exists.");

            s.DeletedAt = DateTime.UtcNow;
            Log(id, "Deleted. Serial " + s.Serial + " is free");
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Restore(int id)
        {
            await using var tran = await context.Database.BeginTransactionAsync();
            await OneAtATime();

            var s = await context.StudentRecords.Include(x => x.Admissions).FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt != null);

            if (s == null) return Fail("This student is not in the deleted list.");

            foreach (var a in s.Admissions.Where(a => a.Status == "Current"))
                if (await NoSeat(a.CourseItemId, id) is { } full) return Fail(full);

            // the old number when it is still free, else the next free one
            if (await context.StudentRecords.AnyAsync(x => x.DeletedAt == null && x.Serial == s.Serial)) s.Serial = await FreeSerial();

            s.DeletedAt = null;
            Log(id, "Brought back with serial " + s.Serial);
            await context.SaveChangesAsync();
            await tran.CommitAsync();

            return Json(new { ok = true, serial = s.Serial });
        }

        // The Admin gives a new first password (shown once, never kept as text).
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> ResetPassword(int id)
        {
            var s = await context.StudentRecords.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null);
            var user = s?.UserId > 0 ? await context.AppUsers.FirstOrDefaultAsync(u => u.Id == s.UserId) : null;

            if (s == null || user == null) return Fail("This student has no login account.");

            string password = NewPassword();

            SetPassword(user, s, password);
            Log(id, "New password given");
            await context.SaveChangesAsync();

            return Json(new { ok = true, id = s.Id, code = s.Code, serial = s.Serial, name = s.FullName, password });
        }

        // ---- payment types and status types

        private async Task<string?> WrongType(int id, string kind, string? name)
        {
            if (kind is not ("pay" or "status")) return "This list has no own types.";
            if (name == null) return "Write a name.";
            if (name.Length > 20) return "The name is too long (20 letters at most).";
            if (StudentType.Fixed.Contains(name, StringComparer.OrdinalIgnoreCase)) return name + " is in the list already.";
            if (await context.StudentTypes.AnyAsync(t => t.Id != id && t.Kind == kind && t.Name.ToLower() == name.ToLower())) return name + " is in the list already.";

            return null;
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> AddType(string kind, string? name)
        {
            name = Clean(name, 60);

            if (await WrongType(0, kind, name) is { } wrong) return Fail(wrong);

            context.StudentTypes.Add(new StudentType { Kind = kind, Name = name! });
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> RenameType(int id, string? name)
        {
            var t = await context.StudentTypes.FirstOrDefaultAsync(x => x.Id == id);
            name = Clean(name, 60);

            if (t == null) return Fail("This type no longer exists.");
            if (await WrongType(id, t.Kind, name) is { } wrong) return Fail(wrong);

            string old = t.Name;

            await using var tran = await context.Database.BeginTransactionAsync();

            // the students with this type get the new name too
            if (t.Kind == "pay") await context.StudentAdmissions.Where(a => a.PayType == old).ExecuteUpdateAsync(x => x.SetProperty(a => a.PayType, name));
            else await context.StudentAdmissions.Where(a => a.Status == old).ExecuteUpdateAsync(x => x.SetProperty(a => a.Status, name!));

            t.Name = name!;
            await context.SaveChangesAsync();
            await tran.CommitAsync();

            return Json(new { ok = true, name });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> DeleteType(int id)
        {
            var t = await context.StudentTypes.FirstOrDefaultAsync(x => x.Id == id);

            if (t == null) return Fail("This type no longer exists.");

            int used = await context.StudentAdmissions.Where(a => t.Kind == "pay" ? a.PayType == t.Name : a.Status == t.Name).Select(a => a.StudentId).Distinct().CountAsync();

            if (used > 0) return Fail(used + " student(s) have this type (deleted ones are counted too). Give them another one first.");

            context.StudentTypes.Remove(t);
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> AddBatch(int courseId, string? name)
        {
            name = Clean(name, 60);

            if (name == null) return Fail("Write the name of the batch.");
            if (!await context.CourseItems.AnyAsync(c => c.Id == courseId)) return Fail("This course no longer exists.");
            if (await context.StudentBatches.AnyAsync(b => b.CourseItemId == courseId && b.Name.ToLower() == name.ToLower())) return Fail("This course has a batch with this name already.");

            context.StudentBatches.Add(new StudentBatch { CourseItemId = courseId, Name = name });
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> RenameBatch(int id, string? name)
        {
            var b = await context.StudentBatches.FirstOrDefaultAsync(x => x.Id == id);
            name = Clean(name, 60);

            if (b == null) return Fail("This batch no longer exists.");
            if (name == null) return Fail("Write the name of the batch.");
            if (await context.StudentBatches.AnyAsync(x => x.Id != id && x.CourseItemId == b.CourseItemId && x.Name.ToLower() == name.ToLower())) return Fail("This course has a batch with this name already.");

            b.Name = name;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> DeleteBatch(int id)
        {
            var b = await context.StudentBatches.FirstOrDefaultAsync(x => x.Id == id);

            if (b == null) return Fail("This batch no longer exists.");

            int used = await context.StudentAdmissions.CountAsync(a => a.BatchId == id && a.Student!.DeletedAt == null);

            if (used > 0) return Fail("This batch has " + used + " student(s). Move them to another batch first.");
            if (await context.StudentExams.AnyAsync(e => e.BatchId == id)) return Fail("This batch has an exam. Delete the exam first.");

            await context.StudentAdmissions.Where(a => a.BatchId == id).ExecuteUpdateAsync(x => x.SetProperty(a => a.BatchId, (int?)null));
            context.StudentBatches.Remove(b);
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }
    }
}
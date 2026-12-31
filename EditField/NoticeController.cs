using ASPDOTNET.Data;
using ASPDOTNET.Models;
using ASPDOTNET.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ASPDOTNET.Controllers
{
    // NOTICE page: the notices, and the routines (a notice of the kind "Routine", with the text or the file of the routine).
    // The Admin writes; everybody else sees only the running notices that are meant for him or her.
    [Authorize]
    [AutoValidateAntiforgeryToken]
    public class NoticeController(AppDbContext context, IWebHostEnvironment env, IConfiguration config) : BoardController(context)
    {
        // the field is used below, so the value is not kept twice
        private readonly AppDbContext context = context;

        private string Folder
        {
            get
            {
                string place = Path.Combine(ContactFiles.Folder(env, config), "Notices");

                Directory.CreateDirectory(place);

                return place;
            }
        }

        [HttpGet]
        public async Task<IActionResult> Index([FromQuery] NoticeQuery asked)
        {
            var q = asked;
            var vm = new NoticeVm { Query = q, IsAdmin = IsAdmin, Today = Today };

            q.View = q.View == "routine" ? "routine" : "notice";

            await FillNotices(vm, 10);
            (vm.NewNotices, vm.NewRoutines) = await CountNew();

            Response.Headers.CacheControl = "no-store";

            if (PartOnly) return PartialView("NoticeList", vm);

            vm.Courses = await CourseOptions();
            vm.Batches = await BatchOptions();

            return View(vm);
        }

        // ---------------------------------------------------------------- who sees which notice

        private async Task<IQueryable<SiteNotice>> Seen()
        {
            var all = context.SiteNotices.AsNoTracking();

            if (IsAdmin) return all;

            var today = Today;
            var now = all.Where(n => n.StartsOn <= today && (n.EndsOn == null || n.EndsOn >= today));

            if (IsTeacher)
            {
                int teacher = await MyTeacherId();

                // a notice for one course goes to the teacher of the course
                return now.Where(n => n.ForRole != Roles.Student && (n.CourseItemId == null || (teacher > 0 && n.CourseItem!.TeacherId == teacher)));
            }

            int me = MyId;

            return now.Where(n => n.ForRole != Roles.Teacher && (n.CourseItemId == null || context.StudentAdmissions.Any(a =>
                me > 0 && a.Student!.UserId == me && a.Student.DeletedAt == null && a.Status != "Former" && a.Status != "Cancelled" &&
                a.CourseItemId == n.CourseItemId && (n.BatchId == null || a.BatchId == n.BatchId))));
        }

        private async Task FillNotices(NoticeVm vm, int size)
        {
            var q = vm.Query;
            var today = Today;
            int me = MyId;
            bool routine = q.View == "routine";
            var rows = (await Seen()).Where(n => (n.Kind == SiteNotice.Routine) == routine);

            if (routine || !SiteNotice.Kinds.Contains(q.Kind)) q.Kind = null;
            if (!IsAdmin || q.State is not ("Running" or "Scheduled" or "Ended")) q.State = null;

            if (q.Kind != null) rows = rows.Where(n => n.Kind == q.Kind);
            if (q.Course > 0) rows = rows.Where(n => n.CourseItemId == q.Course || n.CourseItemId == null);
            if (q.Batch > 0) rows = rows.Where(n => n.BatchId == q.Batch || n.BatchId == null);

            foreach (var word in (q.Q ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(6))
            {
                string like = Like(word);

                rows = rows.Where(n => EF.Functions.ILike(n.Title, like, "\\") || EF.Functions.ILike(n.Body, like, "\\") || EF.Functions.ILike(n.CourseItem!.Title, like, "\\"));
            }

            IQueryable<SiteNotice> Only(string? state) => state switch
            {
                "Running" => rows.Where(n => n.StartsOn <= today && (n.EndsOn == null || n.EndsOn >= today)),
                "Scheduled" => rows.Where(n => n.StartsOn > today),
                "Ended" => rows.Where(n => n.EndsOn < today),
                _ => rows
            };

            if (IsAdmin)
                foreach (var s in new[] { "", "Running", "Scheduled", "Ended" }) vm.StateCounts[s] = await Only(s).CountAsync();

            vm.Pager = new BoardPager { Page = q.Page, Size = size, Total = await Only(q.State).CountAsync(), Url = UrlOf(q) }.Fit();
            vm.Notices = await Only(q.State).OrderByDescending(n => n.Pinned && (n.EndsOn == null || n.EndsOn >= today)).ThenByDescending(n => n.StartsOn).ThenByDescending(n => n.Id)
                .Skip(vm.Pager.Skip).Take(vm.Pager.Size)
                .Select(n => new NoticeRow
                {
                    Notice = n,
                    Course = n.CourseItem!.Title ?? "",
                    Batch = n.Batch!.Name ?? "",
                    IsNew = !context.NoticeReads.Any(r => r.NoticeId == n.Id && r.UserId == me),
                    Seen = context.NoticeReads.Count(r => r.NoticeId == n.Id)
                }).ToListAsync();
        }

        private string UrlOf(NoticeQuery q)
        {
            var parts = new List<string>();

            void Add(string key, string? value) { if (!string.IsNullOrWhiteSpace(value) && value != "0") parts.Add(key + "=" + Uri.EscapeDataString(value.Trim())); }

            Add("view", q.View == "routine" ? "routine" : null);
            Add("q", q.Q);
            Add("kind", q.Kind);
            Add("state", q.State);
            Add("course", q.Course.ToString());
            Add("batch", q.Batch.ToString());

            return Url.Action("Index", "Notice") + "?" + string.Join("&", parts);
        }

        // the red number on the menu button; the Admin wrote the notices, so there is nothing new for the Admin
        [HttpGet]
        public async Task<IActionResult> Unread()
        {
            var (notices, routines) = await CountNew();

            Response.Headers.CacheControl = "no-store";

            return Json(new { count = notices + routines });
        }

        private async Task<(int Notices, int Routines)> CountNew()
        {
            int me = MyId;

            if (IsAdmin || me == 0) return (0, 0);

            var kinds = await (await Seen()).Where(n => !context.NoticeReads.Any(r => r.NoticeId == n.Id && r.UserId == me)).Select(n => n.Kind).ToListAsync();
            int routines = kinds.Count(k => k == SiteNotice.Routine);

            return (kinds.Count - routines, routines);
        }

        // the notices that stood on the screen are not new any more
        [HttpPost]
        public async Task<IActionResult> MarkSeen([FromForm] List<int> ids)
        {
            int me = MyId;

            if (IsAdmin || me == 0 || ids.Count is 0 or > 50) return Json(new { ok = true });

            var mine = await (await Seen()).Where(n => ids.Contains(n.Id) && !context.NoticeReads.Any(r => r.NoticeId == n.Id && r.UserId == me)).Select(n => n.Id).ToListAsync();

            // two open pages may send the same notice at the same moment
            foreach (int id in mine)
                await context.Database.ExecuteSqlAsync($"""INSERT INTO "NoticeReads" ("NoticeId", "UserId") VALUES ({id}, {me}) ON CONFLICT DO NOTHING""");

            var (notices, routines) = await CountNew();

            return Json(new { ok = true, notice = notices, routine = routines });
        }

        // for the Admin: who has seen a notice and who has not
        [HttpGet]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Readers(int id)
        {
            var n = await context.SiteNotices.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.ForRole, x.CourseItemId, x.BatchId, Teacher = x.CourseItem!.TeacherId }).FirstOrDefaultAsync();

            if (n == null) return NotFound();

            // the same rules as in Seen(), but for everybody
            var people = await context.AppUsers.AsNoTracking().Where(u =>
                    (u.Role == Roles.Student && n.ForRole != Roles.Teacher && (n.CourseItemId == null || context.StudentAdmissions.Any(a => a.Student!.UserId == u.Id && a.Student.DeletedAt == null &&
                        a.Status != "Former" && a.Status != "Cancelled" && a.CourseItemId == n.CourseItemId && (n.BatchId == null || a.BatchId == n.BatchId)))) ||
                    (u.Role == Roles.Teacher && n.ForRole != Roles.Student && (n.CourseItemId == null || context.Teachers.Any(t => t.UserId == u.Id && !t.IsArchived && t.Id == n.Teacher))))
                .Select(u => new
                {
                    u.FullName,
                    u.Role,
                    Record = context.StudentRecords.Where(s => s.UserId == u.Id && s.DeletedAt == null).Select(s => new { s.FullName, s.Code }).FirstOrDefault(),
                    Saw = context.NoticeReads.Any(r => r.NoticeId == id && r.UserId == u.Id)
                }).ToListAsync();
            var rows = people.Select(p => new { name = p.Record?.FullName ?? p.FullName, about = p.Role == Roles.Teacher ? "Teacher" : p.Record?.Code ?? "Student", saw = p.Saw }).OrderBy(p => p.name).ToList();

            Response.Headers.CacheControl = "no-store";

            return Json(new { seen = rows.Where(p => p.saw), not = rows.Where(p => !p.saw) });
        }

        [HttpGet]
        public async Task<IActionResult> File(int id, bool download = false)
        {
            var n = await (await Seen()).Where(x => x.Id == id).Select(x => new { x.StoredName, x.FileName }).FirstOrDefaultAsync();

            return n?.StoredName == null ? NotFound() : SendFile(Folder, n.StoredName, n.FileName ?? "file", download);
        }

        // ---------------------------------------------------------------- add, edit, delete

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        [RequestSizeLimit(ContactFiles.MaxRequestBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = ContactFiles.MaxRequestBytes)]
        public async Task<IActionResult> Save(int id, string? title, string? body, string? kind, string? forRole, int course, int batch, DateOnly? startsOn, DateOnly? endsOn, bool pinned, bool removeFile, IFormFile? file)
        {
            title = (title ?? "").Trim();
            body = (body ?? "").Trim().Replace("\r\n", "\n");

            if (title.Length is < 2 or > 150) return Fail("Write a title (2 to 150 letters).");
            if (body.Length > 4000) return Fail("The notice is too long (4000 letters at most).");
            if (kind != SiteNotice.Routine && !SiteNotice.Kinds.Contains(kind)) return Fail("Choose the kind of the notice.");
            if (forRole is not (null or "" or Roles.Student or Roles.Teacher)) return Fail("Choose who sees the notice.");
            if (await CheckCourse(course, batch) is { } wrong) return Fail(wrong);
            if (startsOn == null) return Fail("Choose the first day.");
            if (endsOn < startsOn) return Fail("The last day cannot be before the first day.");
            if (file != null && ContactFiles.Check([file]) is { } problem) return Fail(problem);

            string word = kind == SiteNotice.Routine ? "routine" : "notice";
            var n = id == 0 ? new SiteNotice { ByName = MyName } : await context.SiteNotices.FirstOrDefaultAsync(x => x.Id == id);

            if (n == null) return Fail("This notice no longer exists.");

            n.Title = title;
            n.Body = body;
            n.Kind = kind!;
            n.ForRole = forRole ?? "";
            n.CourseItemId = course > 0 ? course : null;
            n.BatchId = batch > 0 ? batch : null;
            n.StartsOn = startsOn.Value;
            n.EndsOn = endsOn;
            n.Pinned = pinned;

            string? old = null, added = null;

            if (file != null)
            {
                var saved = (await ContactFiles.SaveAsync(Folder, [file]))[0];

                old = n.StoredName;
                added = saved.StoredName;
                (n.FileName, n.StoredName) = (saved.FileName, saved.StoredName);
            }
            else if (removeFile)
            {
                old = n.StoredName;
                (n.FileName, n.StoredName) = (null, null);
            }

            if (id == 0) context.SiteNotices.Add(n);

            try { await context.SaveChangesAsync(); }
            catch
            {
                if (added != null) ContactFiles.Delete(Folder, [added]);
                throw;
            }

            if (old != null) ContactFiles.Delete(Folder, [old]);

            return Done("The " + word + (id == 0 ? " is added." : " is saved."));
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Delete(int id)
        {
            var n = await context.SiteNotices.FirstOrDefaultAsync(x => x.Id == id);

            if (n == null) return Fail("This notice no longer exists.");

            context.SiteNotices.Remove(n);
            await context.SaveChangesAsync();
            if (n.StoredName != null) ContactFiles.Delete(Folder, [n.StoredName]);

            return Done(n.Kind == SiteNotice.Routine ? "The routine is deleted." : "The notice is deleted.");
        }

        // ---------------------------------------------------------------- the list as a PDF or an Excel file

        [HttpGet]
        public async Task<IActionResult> Export([FromQuery] NoticeQuery asked, string? file)
        {
            var vm = new NoticeVm { Query = asked, IsAdmin = IsAdmin, Today = Today };
            string name = asked.View == "routine" ? "Routine" : "Notice";
            int no = 0;

            asked.Page = 1;
            await FillNotices(vm, file == "xlsx" ? 5000 : 200);

            return Export(new BoardTable
            {
                Title = name,
                Sub = vm.Notices.Count + " in the list",
                FileName = name + "-" + Today.ToString("yyyy-MM-dd", En),
                Heads = ["No.", "Title", "Text", "Course", "Batch", "First day", "Last day", "File"],
                Widths = [7, 32, 60, 24, 14, 13, 13, 24],
                Rows = vm.Notices.Select(r => new object?[]
                {
                    ++no, r.Notice.Title, r.Notice.Body, r.Course == "" ? "All courses" : r.Course, r.Batch == "" ? "All batches" : r.Batch,
                    DayText(r.Notice.StartsOn), r.Notice.EndsOn is { } last ? DayText(last) : "", r.Notice.FileName ?? ""
                }).ToList()
            }, file);
        }
    }
}
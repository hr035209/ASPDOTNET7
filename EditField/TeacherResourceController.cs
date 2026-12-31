using ASPDOTNET.Data;
using ASPDOTNET.Models;
using ASPDOTNET.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using System.Security.Claims;

namespace ASPDOTNET.Controllers
{
    // The resources of the teachers (TEACHER page). The teacher whose resource it is may do everything with it.
    // Everybody else, the Admin too, gets only what that teacher has switched on for the resource; every action here checks it again.
    [Authorize]
    [AutoValidateAntiforgeryToken]
    public class TeacherResourceController(AppDbContext context, IWebHostEnvironment env, IConfiguration config) : Controller
    {
        private const int MaxResources = 300;

        // the files are kept beside the files of CONTACT, outside the project
        private string Folder
        {
            get
            {
                string place = Path.Combine(ContactFiles.Folder(env, config), "TeacherResources");

                Directory.CreateDirectory(place);

                return place;
            }
        }

        private int MyId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

        private string MyName => User.Identity?.Name is { Length: > 0 } n ? n[..Math.Min(n.Length, 150)] : "Somebody";

        private static JsonResult Fail(string message) => new(new { ok = false, message });

        // the teachers whose resources this user may look at
        private IQueryable<Teacher> Seen()
        {
            int me = MyId;
            bool admin = User.IsInRole(Roles.Admin);

            return context.Teachers.AsNoTracking().Where(t => !t.IsArchived && (admin || !t.IsInactive || (me > 0 && t.UserId == me)));
        }

        // the profile of the signed-in teacher; 0 = not a teacher, not linked or archived
        private async Task<int> MyTeacherId()
        {
            int me = MyId;

            if (me == 0 || !User.IsInRole(Roles.Teacher)) return 0;

            return await context.Teachers.Where(t => t.UserId == me && !t.IsArchived).Select(t => t.Id).FirstOrDefaultAsync();
        }

        private static string KindOf(TeacherResource r) => r.StoredName == null ? "link" : ContactFiles.KindOf(r.FileName ?? "");

        // ---------- the list ----------

        // for the search bar: every teacher and the number of resources
        [HttpGet]
        public async Task<IActionResult> Teachers()
        {
            var rows = await Seen().OrderBy(t => t.Name).ThenBy(t => t.Id)
                .Select(t => new
                {
                    id = t.Id,
                    name = t.Name,
                    code = t.TeacherCode,
                    subject = t.Subject,
                    count = context.TeacherResources.Count(r => r.TeacherId == t.Id && r.DeletedAt == null)
                }).ToListAsync();

            return Json(new { ok = true, mine = await MyTeacherId(), rows });
        }

        [HttpGet]
        public async Task<IActionResult> List(int teacherId, bool deleted = false)
        {
            var teacher = await Seen().Where(t => t.Id == teacherId).Select(t => new { t.Id, t.Name }).FirstOrDefaultAsync();

            if (teacher == null) return Fail("This teacher is not available.");

            bool own = await MyTeacherId() == teacherId;

            if (deleted && !own) return Fail("Only the teacher sees the deleted resources.");

            int me = MyId;
            var all = context.TeacherResources.AsNoTracking().Where(r => r.TeacherId == teacherId);

            var rows = await all.Where(r => deleted ? r.DeletedAt != null : r.DeletedAt == null)
                .OrderByDescending(r => r.Id)
                .Select(r => new
                {
                    R = r,
                    Votes = r.Ratings.Count,
                    Avg = r.Ratings.Average(x => (double?)x.Stars) ?? 0,
                    Mine = r.Ratings.Where(x => x.UserId == me).Select(x => x.Stars).FirstOrDefault()
                }).ToListAsync();

            return Json(new
            {
                ok = true,
                own,
                deleted,
                name = teacher.Name,
                trash = own ? await all.CountAsync(r => r.DeletedAt != null) : 0,
                items = rows.Select(x => new
                {
                    id = x.R.Id,
                    title = x.R.Title,
                    note = x.R.Note,
                    kind = KindOf(x.R),
                    ext = x.R.StoredName == null ? "LINK" : Path.GetExtension(x.R.FileName ?? "").TrimStart('.').ToUpperInvariant(),
                    fileName = x.R.FileName,
                    size = x.R.Size,

                    // the address of a link is told only to those who may open it
                    link = own || x.R.LetView ? x.R.Link : null,
                    at = x.R.CreatedAt,
                    updatedAt = x.R.UpdatedAt,
                    updatedBy = x.R.UpdatedBy,
                    deletedAt = x.R.DeletedAt,
                    deletedBy = x.R.DeletedBy,
                    avg = Math.Round(x.Avg, 1),
                    votes = x.Votes,
                    mine = x.Mine,
                    can = new
                    {
                        view = own || x.R.LetView,
                        download = x.R.StoredName != null && (own || x.R.LetDownload),
                        edit = own || x.R.LetEdit,
                        delete = own || x.R.LetDelete,
                        rate = !own && x.R.LetRate
                    },

                    // what the teacher has switched on
                    let = new { view = x.R.LetView, download = x.R.LetDownload, edit = x.R.LetEdit, delete = x.R.LetDelete, rate = x.R.LetRate }
                })
            });
        }

        // the resource and whether it is the own one; null = there is none that this user may see
        private async Task<(TeacherResource Row, bool Own)?> Find(int id)
        {
            var row = await context.TeacherResources.FirstOrDefaultAsync(r => r.Id == id);

            if (row == null) return null;

            bool own = await MyTeacherId() == row.TeacherId;

            if (own) return (row, true);

            return row.DeletedAt == null && await Seen().AnyAsync(t => t.Id == row.TeacherId) ? (row, false) : null;
        }

        // ---------- the file ----------

        [HttpGet]
        public async Task<IActionResult> File(int id, bool download = false)
        {
            if (await Find(id) is not { } found || found.Row.StoredName == null) return NotFound();

            var (r, own) = found;
            string name = r.FileName ?? "file";

            // a Word file or a zip cannot be shown by the browser: to look at it is to download it
            bool saves = download || ContactFiles.KindOf(name) == "file";

            if (!own && !(saves ? r.LetDownload : r.LetView)) return NotFound();

            string path = ContactFiles.PathOf(Folder, r.StoredName!);

            if (!System.IO.File.Exists(path)) return NotFound();

            // asked again every time, so a button that the teacher switches off stops at once
            Response.Headers.XContentTypeOptions = "nosniff";
            Response.Headers.CacheControl = "private, no-cache";

            var how = new ContentDispositionHeaderValue(saves ? "attachment" : "inline");

            how.SetHttpFileName(name);
            Response.Headers.ContentDisposition = how.ToString();

            return PhysicalFile(path, ContactFiles.TypeOf(name), enableRangeProcessing: true);
        }

        // ---------- add and edit ----------

        [HttpPost]
        [RequestSizeLimit(ContactFiles.MaxRequestBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = ContactFiles.MaxRequestBytes)]
        public async Task<IActionResult> Save(TeacherResourceForm form)
        {
            string title = (form.Title ?? "").Trim(), note = (form.Note ?? "").Trim();

            if (title.Length == 0) return Fail("Write a title.");
            if (title.Length > 150) return Fail("The title is too long (maximum 150 letters).");
            if (note.Length > 500) return Fail("The note is too long (maximum 500 letters).");

            TeacherResource row;
            bool own;

            if (form.Id > 0)
            {
                if (await Find(form.Id) is not { } found || found.Row.DeletedAt != null) return Fail("This resource no longer exists.");

                (row, own) = found;

                if (!own && !row.LetEdit) return Fail("The teacher does not let others edit this resource.");
            }
            else
            {
                int mine = await MyTeacherId();

                if (mine == 0) return Fail("Only a teacher with a linked profile can add a resource.");
                if (await context.TeacherResources.CountAsync(r => r.TeacherId == mine) >= MaxResources) return Fail("You have " + MaxResources + " resources already. Delete some of them forever first.");

                row = new TeacherResource { TeacherId = mine };
                own = true;
            }

            row.Title = title;
            row.Note = note.Length == 0 ? null : note;

            string? oldFile = null, newFile = null;

            // the file, the link and the switches belong to the teacher; others change only the words
            if (own)
            {
                if (form.Kind == "link")
                {
                    string? link = CleanLink(form.Link);

                    if (link == null) return Fail("Write a full web link, for example https://example.com/notes");

                    oldFile = row.StoredName;
                    (row.Link, row.FileName, row.StoredName, row.Size) = (link, null, null, 0);
                }
                else if (form.File != null)
                {
                    if (ContactFiles.Check([form.File]) is { } problem) return Fail(problem);

                    var saved = (await ContactFiles.SaveAsync(Folder, [form.File]))[0];

                    oldFile = row.StoredName;
                    newFile = saved.StoredName;
                    (row.Link, row.FileName, row.StoredName, row.Size) = (null, saved.FileName, saved.StoredName, saved.Size);
                }
                else if (row.StoredName == null)
                {
                    return Fail("Choose a file.");
                }

                (row.LetView, row.LetDownload, row.LetEdit, row.LetDelete, row.LetRate) = (form.LetView, form.LetDownload, form.LetEdit, form.LetDelete, form.LetRate);
            }

            if (row.Id == 0)
            {
                context.TeacherResources.Add(row);
            }
            else
            {
                row.UpdatedAt = DateTime.UtcNow;
                row.UpdatedBy = MyName;
            }

            try
            {
                await context.SaveChangesAsync();
            }
            catch
            {
                if (newFile != null) ContactFiles.Delete(Folder, [newFile]);
                throw;
            }

            if (oldFile != null) ContactFiles.Delete(Folder, [oldFile]);

            return Json(new { ok = true, teacherId = row.TeacherId });
        }

        private static string? CleanLink(string? raw)
        {
            string link = (raw ?? "").Trim();

            if (link.Length == 0) return null;
            if (!link.Contains("://")) link = "https://" + link;

            return link.Length <= 500 && Uri.TryCreate(link, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) && u.Host.Contains('.') ? link : null;
        }

        // ---------- delete and bring back ----------

        [HttpPost]
        public async Task<IActionResult> Delete(int id)
        {
            if (await Find(id) is not { } found || found.Row.DeletedAt != null) return Fail("This resource no longer exists.");
            if (!found.Own && !found.Row.LetDelete) return Fail("The teacher does not let others delete this resource.");

            found.Row.DeletedAt = DateTime.UtcNow;
            found.Row.DeletedBy = MyName;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        public async Task<IActionResult> Restore(int id)
        {
            if (await Find(id) is not { Own: true } found) return Fail("Only the teacher can bring it back.");

            found.Row.DeletedAt = null;
            found.Row.DeletedBy = null;
            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        public async Task<IActionResult> DeleteForever(int id)
        {
            if (await Find(id) is not { Own: true } found) return Fail("Only the teacher can delete it forever.");
            if (found.Row.DeletedAt == null) return Fail("Delete it first.");

            context.TeacherResources.Remove(found.Row);
            await context.SaveChangesAsync();

            if (found.Row.StoredName != null) ContactFiles.Delete(Folder, [found.Row.StoredName]);

            return Json(new { ok = true });
        }

        // ---------- the stars ----------

        [HttpPost]
        public async Task<IActionResult> Rate(int id, int stars)
        {
            if (stars is < 1 or > 5) return Fail("Choose 1 to 5 stars.");
            if (MyId == 0) return Fail("Sign in again, then rate.");
            if (await Find(id) is not { } found || found.Row.DeletedAt != null) return Fail("This resource no longer exists.");
            if (found.Own) return Fail("You cannot rate your own resource.");
            if (!found.Row.LetRate) return Fail("The teacher has switched the rating off.");

            int me = MyId;
            var vote = await context.TeacherResourceRatings.FirstOrDefaultAsync(r => r.ResourceId == id && r.UserId == me);

            if (vote == null) context.TeacherResourceRatings.Add(new TeacherResourceRating { ResourceId = id, UserId = me, Stars = stars });
            else vote.Stars = stars;

            try
            {
                await context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                return Fail("Could not save the rating. Try again.");
            }

            var all = await context.TeacherResourceRatings.Where(r => r.ResourceId == id).Select(r => r.Stars).ToListAsync();

            return Json(new { ok = true, avg = Math.Round(all.Average(), 1), votes = all.Count, mine = stars });
        }
    }
}
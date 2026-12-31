using System.Security.Claims;
using System.Text.RegularExpressions;
using ASPDOTNET.Data;
using ASPDOTNET.Models;
using ASPDOTNET.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;

namespace ASPDOTNET.Controllers
{
    // The CONTACT page. A student or a teacher writes to the Admin and reads the answers; the Admin has the inbox and edits the contact info.
    // A person can only reach his or her own conversations; a teacher also reaches the messages about the own courses.
    [AutoValidateAntiforgeryToken]
    [Authorize]
    public class ContactController(AppDbContext context, IWebHostEnvironment env, IConfiguration config) : Controller
    {
        private const int MaxNewPerHour = 5;
        private const int MaxRepliesPerHour = 30;
        private const int MaxAnswersPerHour = 60;
        private const int MaxFilesPerHour = 20;
        private const int MaxEmailsPerHour = 10;

        private static JsonResult Fail(string message) => new(new { ok = false, message });

        private int MyId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

        private string Folder => ContactFiles.Folder(env, config);

        private bool IsAdmin => User.IsInRole(Roles.Admin);

        private bool IsTeacher => User.IsInRole(Roles.Teacher);

        // the courses of the signed-in teacher: the profile on the TEACHER page is linked to the login account
        private IQueryable<int> MyCourseIds()
        {
            int me = MyId;

            return context.CourseItems.Where(c => c.TeacherId != null && context.Teachers.Any(t => t.Id == c.TeacherId && t.UserId == me && !t.IsArchived)).Select(c => c.Id);
        }

        // the messages of other people about these courses
        private IQueryable<ContactThread> CourseThreads()
        {
            int me = MyId;
            var mine = MyCourseIds();

            return context.ContactThreads.Where(t => t.Topic == "Course" && t.CourseId != null && t.UserId != me && mine.Contains(t.CourseId.Value));
        }

        private string MyName => Cut(User.Identity?.Name ?? "User", 100);

        private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];

        // a browser sends a new line as \r\n: count it as one letter, like the counter of the page
        private static string Clean(string? s) => (s ?? "").Replace("\r\n", "\n").Trim();

        // a student who was admitted without an email has only an inner address, and that is not an email
        private string MyEmail => User.FindFirstValue(ClaimTypes.Email) is { } mail && !mail.EndsWith("@student.local", StringComparison.OrdinalIgnoreCase) ? mail : "";

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            // makes the folder of the files ready (and moves the files of the first version out of the project)
            _ = Folder;

            var info = await context.ContactInfos.AsNoTracking().OrderBy(i => i.Id).FirstOrDefaultAsync();

            return View(new ContactPageVm
            {
                IsAdmin = IsAdmin,
                IsTeacher = IsTeacher,
                Name = MyName,
                Email = MyEmail,
                Info = info ?? new ContactInfo()
            });
        }


        // ---------------------------------------------------------------- lists and one conversation (the page asks again and again, so they stay up to date)

        // view: "inbox" or "closed" for the Admin, "course" for a teacher; everybody else always gets only the own conversations
        [HttpGet]
        public async Task<IActionResult> Threads(string? view)
        {
            bool admin = IsAdmin, teaching = view == "course" && IsTeacher;
            int me = MyId;

            var q = teaching ? CourseThreads().AsNoTracking() : context.ContactThreads.AsNoTracking().AsQueryable();

            if (admin) q = view == "closed" ? q.Where(t => t.Status == "Closed") : q.Where(t => t.Status != "Closed");
            else if (!teaching) q = q.Where(t => t.UserId == me);

            var rows = await q.OrderByDescending(t => t.LastAt).Take(300)
                .Select(t => new
                {
                    t.Id,
                    t.UserName,
                    t.UserRole,
                    t.Topic,
                    t.Category,
                    t.ItemName,
                    t.Subject,
                    t.Status,
                    t.UserUnread,
                    t.LastAt,
                    Last = t.Messages.OrderByDescending(m => m.Id).Select(m => m.IsDeleted ? "Message deleted" : m.Body != "" ? m.Body : "File: " + m.Attachments.OrderBy(a => a.Id).Select(a => a.FileName).FirstOrDefault()).FirstOrDefault()
                }).ToListAsync();

            int unread = await CountUnread();
            int emails = await CountEmails();

            return Json(new
            {
                unread,
                emails,
                course = await CountCourse(),
                courses = teaching ? await MyCourseIds().CountAsync() : 0,
                items = rows.Select(t => new
                {
                    id = t.Id,
                    name = t.UserName,
                    role = t.UserRole,
                    topic = t.Topic,
                    category = t.Category ?? "",
                    item = t.ItemName ?? "",
                    subject = t.Subject,
                    status = t.Status,
                    fresh = admin || teaching ? t.Status == "New" : t.UserUnread,
                    lastAt = t.LastAt,
                    last = Cut(t.Last ?? "", 90)
                })
            });
        }

        // The red number of the CONTACT menu. The Admin: messages that wait for an answer; everybody else: new answers.
        [HttpGet]
        public async Task<IActionResult> Unread() => Json(new { count = await CountUnread() + await CountEmails() + await CountCourse() });

        // the Admin: emails to look for; everybody else: emails that the Admin answered
        private async Task<int> CountEmails()
        {
            if (IsAdmin) return await context.ContactEmails.CountAsync(e => e.Status == "Waiting" && !e.IsDeleted);

            int me = MyId;

            return await context.ContactEmails.CountAsync(e => e.UserId == me && e.UserUnread && !e.IsDeleted);
        }

        // a teacher: messages about the own courses that wait for an answer
        private async Task<int> CountCourse() => IsTeacher ? await CourseThreads().CountAsync(t => t.Status == "New") : 0;

        private async Task<int> CountUnread()
        {
            if (IsAdmin) return await context.ContactThreads.CountAsync(t => t.Status == "New");

            int me = MyId;

            return await context.ContactThreads.CountAsync(t => t.UserId == me && t.UserUnread);
        }

        [HttpGet]
        public async Task<IActionResult> Conversation(int id)
        {
            var t = await Find(id, false);

            if (t == null) return Fail("This conversation does not exist any more.");

            var rows = await context.ContactMessages.AsNoTracking().Include(m => m.Attachments).Where(m => m.ThreadId == id).OrderBy(m => m.Id).ToListAsync();

            bool admin = IsAdmin;
            int me = MyId;

            var messages = rows.Select(m => new
            {
                id = m.Id,
                admin = m.FromAdmin,
                teacher = m.TeacherUserId != null,
                mine = m.FromAdmin ? (admin ? m.TeacherUserId == null : m.TeacherUserId == me) : !admin && t.UserId == me,
                name = m.SenderName,
                body = m.Body,
                at = m.CreatedAt,
                edited = m.EditedAt,
                deleted = m.IsDeleted,
                files = m.Attachments.OrderBy(a => a.Id).Select(a => new { id = a.Id, name = a.FileName, size = a.Size, kind = ContactFiles.KindOf(a.FileName) })
            });

            return Json(new
            {
                ok = true,
                id = t.Id,
                name = t.UserName,

                // a teacher answers here and does not need the address
                email = admin || t.UserId == me ? t.UserEmail : "",
                role = t.UserRole,
                topic = t.Topic,
                category = t.Category ?? "",
                item = t.ItemName ?? "",
                subject = t.Subject,
                status = t.Status,
                messages
            });
        }

        // One file of a message. Only the Admin and the person of that conversation get it. Pictures, sound, video and PDF open in the browser, everything else is downloaded.
        [HttpGet]
        public async Task<IActionResult> Attachment(int id, bool download = false)
        {
            var file = await context.ContactAttachments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);

            if (file == null) return NotFound();

            int threadId = await context.ContactMessages.Where(m => m.Id == file.MessageId).Select(m => m.ThreadId).FirstOrDefaultAsync();

            if (await Find(threadId, false) == null) return NotFound();

            return GiveFile(file.FileName, file.StoredName, download);
        }

        private IActionResult GiveFile(string fileName, string storedName, bool download)
        {
            string path = ContactFiles.PathOf(Folder, storedName);

            if (!System.IO.File.Exists(path)) return NotFound();

            // the browser must not guess another type
            Response.Headers.XContentTypeOptions = "nosniff";
            Response.Headers.CacheControl = "private, max-age=3600";

            var how = new ContentDispositionHeaderValue(download || ContactFiles.KindOf(fileName) == "file" ? "attachment" : "inline");

            how.SetHttpFileName(fileName);
            Response.Headers.ContentDisposition = how.ToString();

            return PhysicalFile(path, ContactFiles.TypeOf(fileName), enableRangeProcessing: true);
        }

        // The person has opened the answer: the red number goes away.
        [HttpPost]
        public async Task<IActionResult> Seen(int id)
        {
            int me = MyId;

            await context.ContactThreads.Where(t => t.Id == id && t.UserId == me && t.UserUnread)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.UserUnread, false));

            return Json(new { ok = true });
        }

        // a conversation that this person may open (the Admin: every one; a teacher: also the ones about the own courses)
        private async Task<ContactThread?> Find(int id, bool track)
        {
            var q = track ? context.ContactThreads.AsQueryable() : context.ContactThreads.AsNoTracking();

            if (!IsAdmin)
            {
                int me = MyId;

                if (IsTeacher)
                {
                    var course = CourseThreads().Select(t => t.Id);

                    q = q.Where(t => t.UserId == me || course.Contains(t.Id));
                }
                else
                {
                    q = q.Where(t => t.UserId == me);
                }
            }

            return await q.FirstOrDefaultAsync(t => t.Id == id);
        }


        // ---------------------------------------------------------------- writing

        // The category and the course (or the type and the event) of a message. The names are read from the database, never taken from the browser.
        private async Task<(string? Error, string? Category, string? ItemName, int? CourseId)> ReadAbout(string topic, string? category, int itemId)
        {
            category = Clean(category);

            bool admin = IsAdmin, activity = topic == "Activity";

            if (topic != "Course" && topic != "Payment" && !activity) return (null, null, null, null);

            if (itemId > 0)
            {
                var item = activity
                    ? await context.ActivityItems.AsNoTracking().Where(i => i.Id == itemId && !i.IsArchived && (admin || i.IsPublished)).Select(i => new { Name = i.Title, Category = i.Type }).FirstOrDefaultAsync()
                    : await context.CourseItems.AsNoTracking().Where(c => c.Id == itemId && !c.IsArchived && (admin || c.IsPublished)).Select(c => new { Name = c.Title, c.Category }).FirstOrDefaultAsync();

                if (item == null) return (activity ? "This event is not on the page any more. Choose another one." : "This course is not on the page any more. Choose another one.", null, null, null);

                return (null, OrNull(item.Category ?? ""), item.Name, topic == "Course" ? itemId : null);
            }

            if (category.Length > 0)
            {
                bool known = activity
                    ? await context.ActivityTypes.AnyAsync(t => t.Name == category)
                    : await context.CourseCategories.AnyAsync(c => c.Name == category);

                return known ? (null, category, null, null) : ("Choose a category from the list.", null, null, null);
            }

            if (topic == "Payment") return (null, null, null, null);

            bool any = activity ? await context.ActivityTypes.AnyAsync() : await context.CourseCategories.AnyAsync();

            return any ? ("Choose a category.", null, null, null) : (null, null, null, null);
        }

        // What can be chosen in the form and in the lists: the categories with their courses, and the activity types with their events (the Admin also gets the drafts).
        [HttpGet]
        public async Task<IActionResult> Choices()
        {
            bool admin = IsAdmin;
            var courseCats = await context.CourseCategories.AsNoTracking().OrderBy(c => c.Name).Select(c => c.Name).ToListAsync();
            var courses = await context.CourseItems.AsNoTracking().Where(c => !c.IsArchived && (admin || c.IsPublished)).OrderBy(c => c.Title)
                .Select(c => new
                {
                    id = c.Id,
                    name = c.Title,
                    category = c.Category ?? "",

                    // true = the teacher of this course has a login account and reads the messages too
                    taught = context.Teachers.Any(t => t.Id == c.TeacherId && t.UserId != null && !t.IsArchived)
                }).ToListAsync();

            var eventCats = await context.ActivityTypes.AsNoTracking().OrderBy(t => t.Name).Select(t => t.Name).ToListAsync();
            var events = await context.ActivityItems.AsNoTracking().Where(i => !i.IsArchived && (admin || i.IsPublished)).OrderBy(i => i.Title)
                .Select(i => new { id = i.Id, name = i.Title, category = i.Type ?? "" }).ToListAsync();

            return Json(new
            {
                course = new { categories = courseCats, items = courses },
                activity = new { categories = eventCats, items = events }
            });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Student + "," + Roles.Teacher)]
        [RequestSizeLimit(ContactFiles.MaxRequestBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = ContactFiles.MaxRequestBytes)]
        public async Task<IActionResult> Send(string? topic, string? category, int itemId, string? subject, string? body, List<IFormFile>? files)
        {
            files ??= new();

            subject = Clean(subject);
            body = Clean(body);

            if (!ContactTopics.All.Contains(topic)) return Fail("Choose what the message is about.");

            if (subject.Length < 3 || subject.Length > 120) return Fail("Write a subject of 3 to 120 letters.");

            if (body.Length < 5 || body.Length > 1000) return Fail("Write a message of 5 to 1000 letters.");

            var about = await ReadAbout(topic!, category, itemId);

            if (about.Error != null) return Fail(about.Error);

            int me = MyId;
            var hourAgo = DateTime.UtcNow.AddHours(-1);

            if (await context.ContactThreads.CountAsync(t => t.UserId == me && t.CreatedAt > hourAgo) >= MaxNewPerHour)
                return Fail("You sent " + MaxNewPerHour + " messages in one hour. Please wait a little, or write in one of your open messages.");

            string? fileError = ContactFiles.Check(files) ?? await TooManyFiles(files.Count);

            if (fileError != null) return Fail(fileError);

            var now = DateTime.UtcNow;

            var thread = new ContactThread
            {
                UserId = me,
                UserName = MyName,
                UserEmail = Cut(MyEmail, 150),
                UserRole = User.IsInRole(Roles.Teacher) ? Roles.Teacher : Roles.Student,
                Topic = topic!,
                Category = about.Category,
                ItemName = about.ItemName,
                CourseId = about.CourseId,
                Subject = subject,
                Status = "New",
                CreatedAt = now,
                LastAt = now
            };

            var message = new ContactMessage { FromAdmin = false, SenderName = MyName, Body = body, CreatedAt = now };

            thread.Messages.Add(message);
            context.ContactThreads.Add(thread);
            await SaveWithFiles(message, files);

            return Json(new { ok = true, id = thread.Id });
        }

        // An answer of the Admin or of the teacher of the course makes the conversation Replied; a new message of the person makes it New again (also when it was Closed).
        [HttpPost]
        [RequestSizeLimit(ContactFiles.MaxRequestBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = ContactFiles.MaxRequestBytes)]
        public async Task<IActionResult> Reply(int id, string? body, List<IFormFile>? files)
        {
            files ??= new();
            body = Clean(body);

            if (body.Length == 0 && files.Count == 0) return Fail("Write a message or choose a file.");

            if (body.Length > 1000) return Fail("Write a message of 1000 letters at most.");

            string? fileError = ContactFiles.Check(files) ?? await TooManyFiles(files.Count);

            if (fileError != null) return Fail(fileError);

            var thread = await Find(id, true);

            if (thread == null) return Fail("This conversation does not exist any more.");

            int me = MyId;
            bool teacher = !IsAdmin && thread.UserId != me, admin = IsAdmin || teacher;
            var now = DateTime.UtcNow;

            if (teacher)
            {
                var hourAgo = now.AddHours(-1);

                if (await context.ContactMessages.CountAsync(m => m.TeacherUserId == me && m.CreatedAt > hourAgo) >= MaxAnswersPerHour) return Fail("You wrote many answers in one hour. Please wait a little.");
            }
            else if (!admin)
            {
                var hourAgo = now.AddHours(-1);

                int sent = await context.ContactThreads.Where(t => t.UserId == me)
                    .SelectMany(t => t.Messages).CountAsync(m => !m.FromAdmin && m.CreatedAt > hourAgo);

                if (sent >= MaxRepliesPerHour) return Fail("You wrote many messages in one hour. Please wait a little.");
            }

            var message = new ContactMessage { ThreadId = id, FromAdmin = admin, TeacherUserId = teacher ? me : null, SenderName = MyName, Body = body, CreatedAt = now };

            context.ContactMessages.Add(message);

            thread.Status = admin ? "Replied" : "New";
            thread.UserUnread = admin;
            thread.LastAt = now;

            await SaveWithFiles(message, files);

            return Json(new { ok = true });
        }

        // The writer changes the words of a sent message. The page shows "edited" next to it.
        [HttpPost]
        public async Task<IActionResult> EditMessage(int id, string? body)
        {
            body = Clean(body);

            if (body.Length > 1000) return Fail("Write a message of 1000 letters at most.");

            var message = await MyMessage(id);

            if (message == null) return Fail("You cannot change this message any more.");

            if (body.Length == 0 && message.Attachments.Count == 0) return Fail("Write a message, or delete it.");

            if (message.Body != body)
            {
                message.Body = body;
                message.EditedAt = DateTime.UtcNow;

                await context.SaveChangesAsync();
            }

            return Json(new { ok = true });
        }

        // The writer deletes a sent message with its files.
        [HttpPost]
        public async Task<IActionResult> DeleteMessage(int id)
        {
            var message = await MyMessage(id);

            if (message == null) return Fail("You cannot delete this message any more.");

            var stored = message.Attachments.Select(a => a.StoredName).ToList();

            context.ContactAttachments.RemoveRange(message.Attachments);
            message.Body = "";
            message.IsDeleted = true;

            await context.SaveChangesAsync();

            ContactFiles.Delete(Folder, stored);

            return Json(new { ok = true });
        }

        // a message that this person wrote: the Admin the answers of the Admin, a teacher the own answers, everybody else the own messages of the own conversations
        private async Task<ContactMessage?> MyMessage(int id)
        {
            var message = await context.ContactMessages.Include(m => m.Attachments).FirstOrDefaultAsync(m => m.Id == id && !m.IsDeleted);

            if (message == null) return null;

            var thread = await Find(message.ThreadId, false);

            if (thread == null) return null;

            bool mine = message.FromAdmin ? (IsAdmin ? message.TeacherUserId == null : message.TeacherUserId == MyId) : !IsAdmin && thread.UserId == MyId;

            return mine ? message : null;
        }

        // a student or a teacher cannot fill the disk of the server
        private async Task<string?> TooManyFiles(int count)
        {
            if (count == 0 || IsAdmin) return null;

            int me = MyId;
            var hourAgo = DateTime.UtcNow.AddHours(-1);

            int sent = await context.ContactThreads.Where(t => t.UserId == me)
                .SelectMany(t => t.Messages).Where(m => !m.FromAdmin && m.CreatedAt > hourAgo).SelectMany(m => m.Attachments).CountAsync();

            sent += await context.ContactMessages.Where(m => m.TeacherUserId == me && m.CreatedAt > hourAgo).SelectMany(m => m.Attachments).CountAsync();

            return sent + count > MaxFilesPerHour ? "You can send " + MaxFilesPerHour + " files in one hour. Please wait a little." : null;
        }

        // the files go to the disk first; when the database then refuses the message, they are deleted again
        private async Task SaveWithFiles(ContactMessage message, List<IFormFile> files)
        {
            message.Attachments = await ContactFiles.SaveAsync(Folder, files);

            try
            {
                await context.SaveChangesAsync();
            }
            catch
            {
                ContactFiles.Delete(Folder, message.Attachments.Select(a => a.StoredName));
                throw;
            }
        }


        // ---------------------------------------------------------------- Admin only

        // the Admin writes or corrects the category and the course of a message (an old message has none)
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> SetAbout(int id, string? category, int itemId)
        {
            var thread = await Find(id, true);

            if (thread == null) return Fail("This conversation does not exist any more.");

            var about = await ReadAbout(thread.Topic, category, itemId);

            if (about.Error != null) return Fail(about.Error);

            thread.Category = about.Category;
            thread.ItemName = about.ItemName;
            thread.CourseId = about.CourseId;

            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> SetClosed(int id, bool closed)
        {
            var thread = await Find(id, true);

            if (thread == null) return Fail("This conversation does not exist any more.");

            if (closed)
            {
                thread.Status = "Closed";
            }
            else if (thread.Status == "Closed")
            {
                bool lastIsAdmin = await context.ContactMessages.Where(m => m.ThreadId == id).OrderByDescending(m => m.Id).Select(m => m.FromAdmin).FirstOrDefaultAsync();

                thread.Status = lastIsAdmin ? "Replied" : "New";
            }

            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        // the messages of the conversation are deleted with it (cascade)
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Delete(int id)
        {
            var stored = await context.ContactMessages.Where(m => m.ThreadId == id).SelectMany(m => m.Attachments).Select(a => a.StoredName).ToListAsync();

            int n = await context.ContactThreads.Where(t => t.Id == id).ExecuteDeleteAsync();

            if (n > 0) ContactFiles.Delete(Folder, stored);

            return n == 0 ? Fail("This conversation does not exist any more.") : Json(new { ok = true });
        }

        // ---------------------------------------------------------------- statistics (the page counts; from here come only the facts, no words of a message)

        // days = 0: everything
        [HttpGet]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Stats(int days)
        {
            var from = days > 0 ? DateTime.UtcNow.AddDays(-Math.Min(days, 3660)) : DateTime.MinValue.ToUniversalTime();

            var threads = await context.ContactThreads.AsNoTracking().Where(t => t.CreatedAt >= from).OrderByDescending(t => t.Id).Take(20000)
                .Select(t => new
                {
                    at = t.CreatedAt,
                    topic = t.Topic,
                    category = t.Category ?? "",
                    item = t.ItemName ?? "",
                    status = t.Status,
                    answer = t.Messages.Where(m => m.FromAdmin).OrderBy(m => m.Id).Select(m => new { at = m.CreatedAt, teacher = m.TeacherUserId != null }).FirstOrDefault()
                }).ToListAsync();

            var emails = await context.ContactEmails.AsNoTracking().Where(e => !e.IsDeleted && e.CreatedAt >= from).GroupBy(e => e.Status).Select(g => new { status = g.Key, count = g.Count() }).ToListAsync();

            return Json(new { threads, emails });
        }


        // ---------------------------------------------------------------- email (sent from the mailbox of the person; here is only the record and the decision of the Admin)

        private static string RefCode(int id) => "REF-" + id.ToString("0000");

        [HttpGet]
        public async Task<IActionResult> Emails()
        {
            bool admin = IsAdmin;
            int me = MyId;

            var q = context.ContactEmails.AsNoTracking().AsQueryable();

            if (!admin) q = q.Where(e => e.UserId == me && !e.IsDeleted);

            var rows = await q.OrderByDescending(e => e.SentAt).Take(300).ToListAsync();

            return Json(new
            {
                gmail = admin ? new { on = ContactGmail.IsOn(config), address = ContactGmail.Address(config), at = ContactGmail.LastAt, error = ContactGmail.LastError ?? "" } : null,
                items = rows.Select(e => new
                {
                    id = e.Id,
                    code = RefCode(e.Id),
                    name = e.UserName,
                    role = e.UserRole,
                    from = e.FromEmail,
                    to = e.ToEmail,
                    provider = e.Provider,
                    subject = e.Subject,
                    body = e.Body,
                    status = e.Status,
                    note = e.AdminNote ?? "",
                    tries = e.Tries,
                    sentAt = e.SentAt,
                    checkedAt = e.CheckedAt,
                    deleted = e.IsDeleted,
                    foundAt = e.FoundAt,
                    foundFrom = admin ? e.FoundFrom ?? "" : "",
                    fresh = !admin && e.UserUnread
                })
            });
        }

        // id = 0: a new email. Otherwise the person corrects an email that is not approved yet and sends it again (the code stays the same).
        [HttpPost]
        [Authorize(Roles = Roles.Student + "," + Roles.Teacher)]
        public async Task<IActionResult> SaveEmail(int id, string? fromEmail, string? provider, string? subject, string? body)
        {
            fromEmail = Clean(fromEmail);
            subject = Clean(subject);
            body = Clean(body);

            if (fromEmail.Length > 150 || !Regex.IsMatch(fromEmail, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")) return Fail("Write your correct email address.");

            if (provider != "gmail" && provider != "outlook" && provider != "yahoo" && provider != "app") return Fail("Choose where you send the email from.");

            if (subject.Length < 3 || subject.Length > 120) return Fail("Write a subject of 3 to 120 letters.");

            if (body.Length > 1000) return Fail("Write a message of 1000 letters at most.");

            string? to = await context.ContactInfos.AsNoTracking().OrderBy(i => i.Id).Select(i => i.Email).FirstOrDefaultAsync();

            if (string.IsNullOrEmpty(to)) return Fail("The email address of the institution is not written yet. Please ask the Admin.");

            int me = MyId;
            var now = DateTime.UtcNow;
            ContactEmail? email;

            if (id == 0)
            {
                var hourAgo = now.AddHours(-1);

                if (await context.ContactEmails.CountAsync(e => e.UserId == me && e.CreatedAt > hourAgo) >= MaxEmailsPerHour)
                    return Fail("You sent " + MaxEmailsPerHour + " emails in one hour. Please wait a little.");

                email = new ContactEmail { UserId = me, UserName = MyName, UserRole = User.IsInRole(Roles.Teacher) ? Roles.Teacher : Roles.Student, CreatedAt = now };
                context.ContactEmails.Add(email);
            }
            else
            {
                email = await context.ContactEmails.FirstOrDefaultAsync(e => e.Id == id && e.UserId == me && !e.IsDeleted);

                if (email == null) return Fail("This email does not exist any more.");

                if (email.Status == "Approved") return Fail("This email is approved already.");

                email.Tries++;
            }

            email.FromEmail = fromEmail;
            email.ToEmail = to;
            email.Provider = provider;
            email.Subject = subject;
            email.Body = body;
            email.Status = "Waiting";
            email.UserUnread = false;
            email.SentAt = now;
            email.FoundAt = null;
            email.FoundFrom = null;

            await context.SaveChangesAsync();

            return Json(new { ok = true, id = email.Id, code = RefCode(email.Id), to });
        }

        // the Admin does not want to wait for the check of every 5 minutes
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> CheckGmail()
        {
            if (!ContactGmail.IsOn(config)) return Fail("Reading Gmail is off. Write ContactGmail in appsettings.Development.json first.");

            try
            {
                int found = await ContactGmail.CheckAsync(context, config, HttpContext.RequestAborted);

                return Json(new { ok = true, found });
            }
            catch (Exception e) when (e is ImapLoginException or IOException)
            {
                return Fail(ContactGmail.LastError ?? "Gmail could not be read.");
            }
        }

        // The person takes back an email that is not approved (for example it was never sent): the record is removed.
        // The Admin puts an email to Deleted first; deleting it there once more removes it for good.
        [HttpPost]
        public async Task<IActionResult> DeleteEmail(int id)
        {
            int me = MyId;
            int n;

            if (IsAdmin)
            {
                n = await context.ContactEmails.Where(e => e.Id == id && !e.IsDeleted).ExecuteUpdateAsync(s => s.SetProperty(e => e.IsDeleted, true));

                if (n == 0) n = await context.ContactEmails.Where(e => e.Id == id && e.IsDeleted).ExecuteDeleteAsync();
            }
            else
            {
                n = await context.ContactEmails.Where(e => e.Id == id && e.UserId == me && !e.IsDeleted && e.Status != "Approved").ExecuteDeleteAsync();
            }

            return n == 0 ? Fail("This email cannot be deleted.") : Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> RestoreEmail(int id)
        {
            int n = await context.ContactEmails.Where(e => e.Id == id && e.IsDeleted).ExecuteUpdateAsync(s => s.SetProperty(e => e.IsDeleted, false));

            return n == 0 ? Fail("This email is not in Deleted any more.") : Json(new { ok = true });
        }

        [HttpPost]
        public async Task<IActionResult> EmailsSeen()
        {
            int me = MyId;

            await context.ContactEmails.Where(e => e.UserId == me && e.UserUnread).ExecuteUpdateAsync(s => s.SetProperty(e => e.UserUnread, false));

            return Json(new { ok = true });
        }

        // The Admin sets the status, as often as needed: Approved (found in the mailbox), Again (with a message for the person) or back to Waiting.
        // tries = what the Admin was looking at, so an email that was sent again in the meantime is not decided by mistake.
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> DecideEmail(int id, string? status, string? note, int tries)
        {
            note = Clean(note);

            if (note.Length > 500) return Fail("Write a message of 500 letters at most.");

            if (status != "Approved" && status != "Waiting" && status != "Again") return Fail("Choose a status.");

            if (status == "Again" && note.Length < 5) return Fail("Write what is wrong, so the person can send it correctly.");

            var email = await context.ContactEmails.FirstOrDefaultAsync(e => e.Id == id && !e.IsDeleted);

            if (email == null) return Fail("This email does not exist any more.");

            if (email.Tries != tries) return Fail("The person has sent this email again just now. Look at it once more.");

            // back to Waiting is not a decision: there is nothing new to read for the person
            bool decided = status != "Waiting";

            email.Status = status;
            email.AdminNote = status == "Again" ? note : null;
            email.UserUnread = decided;
            email.CheckedAt = decided ? DateTime.UtcNow : null;

            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }


        // ---------------------------------------------------------------- social media (boxes with a link to join a group; the group itself is managed on its own site)

        // everybody sees the shown boxes, the Admin also the hidden ones
        [HttpGet]
        public async Task<IActionResult> Socials()
        {
            var q = context.ContactSocials.AsNoTracking().AsQueryable();

            if (!IsAdmin) q = q.Where(x => x.IsPublished);

            var rows = await q.Include(x => x.Files).OrderBy(x => x.DisplayOrder).ThenBy(x => x.Id).ToListAsync();

            var items = rows.Select(x => new
            {
                id = x.Id,
                platform = x.Platform,
                name = x.Name,
                about = x.Description ?? "",
                url = x.Url,
                shown = x.IsPublished,
                files = x.Files.OrderBy(f => f.Id).Select(f => new { id = f.Id, name = f.FileName, kind = ContactFiles.KindOf(f.FileName) })
            });

            return Json(new { items });
        }

        // One picture or video of a box. The files of a hidden box are only for the Admin.
        [HttpGet]
        public async Task<IActionResult> SocialFile(int id, bool download = false)
        {
            bool admin = IsAdmin;
            var file = await context.ContactSocialFiles.AsNoTracking()
                .FirstOrDefaultAsync(f => f.Id == id && (admin || context.ContactSocials.Any(x => x.Id == f.SocialId && x.IsPublished)));

            return file == null ? NotFound() : GiveFile(file.FileName, file.StoredName, download);
        }

        // id = 0 makes a new box; files = new pictures and videos, remove = the ids of the ones to take away ("3,8")
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        [RequestSizeLimit(ContactFiles.MaxRequestBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = ContactFiles.MaxRequestBytes)]
        public async Task<IActionResult> SaveSocial(int id, string? platform, string? name, string? about, string? url, bool shown, string? remove, List<IFormFile>? files)
        {
            files ??= new();
            name = Clean(name);
            about = Clean(about);

            if (!ContactPlatforms.All.Contains(platform)) return Fail("Choose the social media.");

            if (name.Length < 2 || name.Length > 100) return Fail("Write the name of the group (2 to 100 letters).");

            if (about.Length > 300) return Fail("Write 300 letters at most about the group.");

            if (!WebLink(url, 300, out var link) || link == null) return Fail("Write the link of the group. It must start with https://");

            if (await context.ContactSocials.AnyAsync(x => x.Id != id && x.Url == link)) return Fail("There is a box with this link already.");

            ContactSocial? box;

            if (id == 0)
            {
                box = new ContactSocial();
                context.ContactSocials.Add(box);
            }
            else
            {
                box = await context.ContactSocials.Include(x => x.Files).FirstOrDefaultAsync(x => x.Id == id);

                if (box == null) return Fail("This box does not exist any more.");
            }

            // a new box, and a box that moves to another platform, goes to the end there
            if (id == 0 || box.Platform != platform)
                box.DisplayOrder = (await context.ContactSocials.Where(x => x.Platform == platform && x.Id != id).MaxAsync(x => (int?)x.DisplayOrder) ?? 0) + 1;

            box.Platform = platform!;
            box.Name = name;
            box.Description = OrNull(about);
            box.Url = link;
            box.IsPublished = shown;
            box.UpdatedAt = DateTime.UtcNow;

            var ids = (remove ?? "").Split(',').Select(t => int.TryParse(t, out int n) ? n : 0).ToHashSet();
            var gone = box.Files.Where(f => ids.Contains(f.Id)).ToList();

            if (box.Files.Count - gone.Count + files.Count > ContactFiles.MaxFiles) return Fail("One box can have " + ContactFiles.MaxFiles + " images and videos at most.");

            if (files.Any(f => ContactFiles.KindOf(f.FileName) is not ("image" or "video"))) return Fail("Choose an image (jpg, png, gif, webp) or a video (mp4, webm, mov).");

            string? fileError = ContactFiles.Check(files);

            if (fileError != null) return Fail(fileError);

            // the new files go to the disk first, the old ones leave it only after the database has agreed
            var saved = await ContactFiles.SaveAsync(Folder, files);

            try
            {
                context.ContactSocialFiles.RemoveRange(gone);
                box.Files.AddRange(saved.Select(a => new ContactSocialFile { FileName = a.FileName, StoredName = a.StoredName, Size = a.Size }));

                await context.SaveChangesAsync();
            }
            catch
            {
                ContactFiles.Delete(Folder, saved.Select(a => a.StoredName));
                throw;
            }

            ContactFiles.Delete(Folder, gone.Select(f => f.StoredName));

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> ShowSocial(int id, bool shown)
        {
            int n = await context.ContactSocials.Where(x => x.Id == id).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsPublished, shown));

            return n == 0 ? Fail("This box does not exist any more.") : Json(new { ok = true });
        }

        // one place forward or back among the boxes of the same platform; they get the numbers 1, 2, 3 ... again
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> MoveSocial(int id, bool up)
        {
            string? platform = await context.ContactSocials.Where(x => x.Id == id).Select(x => x.Platform).FirstOrDefaultAsync();

            if (platform == null) return Fail("This box does not exist any more.");

            var list = await context.ContactSocials.Where(x => x.Platform == platform).OrderBy(x => x.DisplayOrder).ThenBy(x => x.Id).ToListAsync();
            int at = list.FindIndex(x => x.Id == id), to = up ? at - 1 : at + 1;

            if (at >= 0 && to >= 0 && to < list.Count) (list[at], list[to]) = (list[to], list[at]);

            for (int i = 0; i < list.Count; i++) list[i].DisplayOrder = i + 1;

            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> DeleteSocial(int id)
        {
            var stored = await context.ContactSocialFiles.Where(f => f.SocialId == id).Select(f => f.StoredName).ToListAsync();
            int n = await context.ContactSocials.Where(x => x.Id == id).ExecuteDeleteAsync();

            if (n > 0) ContactFiles.Delete(Folder, stored);

            return n == 0 ? Fail("This box does not exist any more.") : Json(new { ok = true });
        }


        // ---------------------------------------------------------------- ready replies (only the Admin sees and uses them)

        [HttpGet]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> Readies()
        {
            var items = await context.ContactReadies.AsNoTracking().OrderBy(r => r.Title).ThenBy(r => r.Id)
                .Select(r => new { id = r.Id, title = r.Title, body = r.Body }).ToListAsync();

            return Json(new { items });
        }

        // id = 0 makes a new one
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> SaveReady(int id, string? title, string? body)
        {
            title = Clean(title);
            body = Clean(body);

            if (title.Length < 2 || title.Length > 80) return Fail("Write a short name of 2 to 80 letters.");

            if (body.Length < 2 || body.Length > 1000) return Fail("Write a reply of 2 to 1000 letters.");

            ContactReady? ready;

            if (id == 0)
            {
                if (await context.ContactReadies.CountAsync() >= 100) return Fail("There are 100 ready replies already. Delete one first.");

                ready = new ContactReady();
                context.ContactReadies.Add(ready);
            }
            else
            {
                ready = await context.ContactReadies.FirstOrDefaultAsync(r => r.Id == id);

                if (ready == null) return Fail("This ready reply does not exist any more.");
            }

            ready.Title = title;
            ready.Body = body;
            ready.UpdatedAt = DateTime.UtcNow;

            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> DeleteReady(int id)
        {
            int n = await context.ContactReadies.Where(r => r.Id == id).ExecuteDeleteAsync();

            return n == 0 ? Fail("This ready reply does not exist any more.") : Json(new { ok = true });
        }


        // ---------------------------------------------------------------- FAQ

        // everybody reads the shown questions; the Admin also gets the hidden ones (the page lists them only in Edit FAQ)
        [HttpGet]
        public async Task<IActionResult> Faqs()
        {
            var q = context.ContactFaqs.AsNoTracking().AsQueryable();

            if (!IsAdmin) q = q.Where(f => f.IsPublished);

            var items = await q.OrderBy(f => f.DisplayOrder).ThenBy(f => f.Id)
                .Select(f => new { id = f.Id, topic = f.Topic, question = f.Question, answer = f.Answer, shown = f.IsPublished }).ToListAsync();

            return Json(new { items });
        }

        // id = 0 makes a new question at the end of the list
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> SaveFaq(int id, string? topic, string? question, string? answer, bool shown)
        {
            question = Clean(question);
            answer = Clean(answer);

            if (!ContactTopics.All.Contains(topic)) return Fail("Choose a type.");

            if (question.Length < 5 || question.Length > 200) return Fail("Write a question of 5 to 200 letters.");

            if (answer.Length < 2 || answer.Length > 1500) return Fail("Write an answer of 2 to 1500 letters.");

            ContactFaq? faq;

            if (id == 0)
            {
                int last = await context.ContactFaqs.MaxAsync(f => (int?)f.DisplayOrder) ?? 0;

                faq = new ContactFaq { DisplayOrder = last + 1 };
                context.ContactFaqs.Add(faq);
            }
            else
            {
                faq = await context.ContactFaqs.FirstOrDefaultAsync(f => f.Id == id);

                if (faq == null) return Fail("This question does not exist any more.");
            }

            faq.Topic = topic!;
            faq.Question = question;
            faq.Answer = answer;
            faq.IsPublished = shown;
            faq.UpdatedAt = DateTime.UtcNow;

            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> ShowFaq(int id, bool shown)
        {
            int n = await context.ContactFaqs.Where(f => f.Id == id).ExecuteUpdateAsync(s => s.SetProperty(f => f.IsPublished, shown));

            return n == 0 ? Fail("This question does not exist any more.") : Json(new { ok = true });
        }

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> DeleteFaq(int id)
        {
            int n = await context.ContactFaqs.Where(f => f.Id == id).ExecuteDeleteAsync();

            return n == 0 ? Fail("This question does not exist any more.") : Json(new { ok = true });
        }

        // one step up or down; the whole list gets the numbers 1, 2, 3 ... again
        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> MoveFaq(int id, bool up)
        {
            var list = await context.ContactFaqs.OrderBy(f => f.DisplayOrder).ThenBy(f => f.Id).ToListAsync();
            int at = list.FindIndex(f => f.Id == id);

            if (at < 0) return Fail("This question does not exist any more.");

            int to = up ? at - 1 : at + 1;

            if (to >= 0 && to < list.Count) (list[at], list[to]) = (list[to], list[at]);

            for (int i = 0; i < list.Count; i++) list[i].DisplayOrder = i + 1;

            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }


        // ---------------------------------------------------------------- contact info

        [HttpPost]
        [Authorize(Roles = Roles.Admin)]
        public async Task<IActionResult> SaveInfo(string? address, string? phone, string? email, string? officeHours, string? facebookUrl, string? whatsAppUrl, string? mapUrl)
        {
            address = Clean(address);
            phone = Clean(phone);
            email = Clean(email);
            officeHours = Clean(officeHours);

            if (address.Length > 300) return Fail("The address is too long (300 letters at most).");

            if (phone.Length > 100 || !Regex.IsMatch(phone, @"^[0-9+()\-,/ ]*$")) return Fail("Write the phone with numbers only. Put a comma between two numbers.");

            if (email.Length > 150 || (email.Length > 0 && !Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))) return Fail("Write a correct email.");

            if (officeHours.Length > 200) return Fail("The office time is too long (200 letters at most).");

            // only a web link is accepted, so nothing else can run when somebody clicks it
            if (!WebLink(facebookUrl, 300, out var facebook)) return Fail("The Facebook link must start with https://");

            if (!WebLink(WhatsAppLink(whatsAppUrl), 300, out var whatsApp)) return Fail("Write the WhatsApp number (01XXXXXXXXX) or a link that starts with https://");

            if (!WebLink(mapUrl, 500, out var map)) return Fail("The map link must start with https://");

            var info = await context.ContactInfos.OrderBy(i => i.Id).FirstOrDefaultAsync();

            if (info == null)
            {
                info = new ContactInfo();
                context.ContactInfos.Add(info);
            }

            info.Address = OrNull(address);
            info.Phone = OrNull(phone);
            info.Email = OrNull(email);
            info.OfficeHours = OrNull(officeHours);
            info.FacebookUrl = facebook;
            info.WhatsAppUrl = whatsApp;
            info.MapUrl = map;
            info.UpdatedAt = DateTime.UtcNow;

            await context.SaveChangesAsync();

            return Json(new { ok = true });
        }

        private static string? OrNull(string s) => s.Length == 0 ? null : s;

        private static bool WebLink(string? text, int max, out string? link)
        {
            text = Clean(text);
            link = null;

            if (text.Length == 0) return true;

            if (text.Length > max || !Uri.TryCreate(text, UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http")) return false;

            link = text;

            return true;
        }

        // 01712345678 or +8801712345678 -> https://wa.me/8801712345678 (a link stays as it is)
        private static string WhatsAppLink(string? text)
        {
            text = Clean(text);

            string digits = Regex.Replace(text, @"[\s\-+]", "");

            if (Regex.IsMatch(digits, @"^01[3-9]\d{8}$")) return "https://wa.me/88" + digits;

            return Regex.IsMatch(digits, @"^\d{10,15}$") ? "https://wa.me/" + digits : text;
        }
    }
}
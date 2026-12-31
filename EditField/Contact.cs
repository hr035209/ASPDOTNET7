using System.ComponentModel.DataAnnotations;
using ASPDOTNET.Models;

namespace ASPDOTNET.Models
{
    // One conversation of a student or a teacher with the Admin. Status: New (waits for the Admin), Replied, Closed.
    public class ContactThread
    {
        public int Id { get; set; }

        // the login account that wrote it (AppUser.Id); the name and the role are kept as they were on that day
        public int UserId { get; set; }

        [Required, StringLength(100)]
        public string UserName { get; set; } = "";

        [Required, StringLength(150)]
        public string UserEmail { get; set; } = "";

        [Required, StringLength(20)]
        public string UserRole { get; set; } = "";

        [Required, StringLength(20)]
        public string Topic { get; set; } = "Other";

        // what the message is about: the category of the COURSE page (or the type of the ACTIVITY page) and the name of the course or the event,
        // written as they were on that day, so an old message stays clear when a course is renamed or deleted
        [StringLength(60)]
        public string? Category { get; set; }

        [StringLength(150)]
        public string? ItemName { get; set; }

        // the course of the COURSE page (only for the topic Course): its teacher reads and answers the message too
        public int? CourseId { get; set; }

        [Required, StringLength(120)]
        public string Subject { get; set; } = "";

        [Required, StringLength(10)]
        public string Status { get; set; } = "New";

        // the Admin answered and the person has not opened it yet
        public bool UserUnread { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime LastAt { get; set; } = DateTime.UtcNow;

        public List<ContactMessage> Messages { get; set; } = new();
    }

    // One message inside a conversation.
    public class ContactMessage
    {
        public int Id { get; set; }

        public int ThreadId { get; set; }

        // true = an answer (of the Admin or of the teacher of the course), false = written by the person who asked
        public bool FromAdmin { get; set; }

        // the login account of the teacher who answered (null = the Admin)
        public int? TeacherUserId { get; set; }

        [Required, StringLength(100)]
        public string SenderName { get; set; } = "";

        // may be empty when a file is sent without words
        [Required, StringLength(1000)]
        public string Body { get; set; } = "";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // the writer changed the words later
        public DateTime? EditedAt { get; set; }

        // the writer deleted it: the words and the files are gone, only "This message was deleted" stays in the conversation
        public bool IsDeleted { get; set; }

        public List<ContactAttachment> Attachments { get; set; } = new();
    }

    // A file sent with a message. The file itself is in a folder outside the project (see ContactFiles.Folder), so it opens only through ContactController, which checks who asks.
    public class ContactAttachment
    {
        public int Id { get; set; }

        public int MessageId { get; set; }

        // the name that the person sees
        [Required, StringLength(200)]
        public string FileName { get; set; } = "";

        // the name on the disk (made by the server)
        [Required, StringLength(60)]
        public string StoredName { get; set; } = "";

        public long Size { get; set; }
    }

    // The address, phone and links of the institution (one row, written by the Admin). An empty field is not shown on the page.
    public class ContactInfo
    {
        public int Id { get; set; }

        [StringLength(300)]
        public string? Address { get; set; }

        [StringLength(100)]
        public string? Phone { get; set; }

        [StringLength(150)]
        public string? Email { get; set; }

        [StringLength(200)]
        public string? OfficeHours { get; set; }

        [StringLength(300)]
        public string? FacebookUrl { get; set; }

        [StringLength(300)]
        public string? WhatsAppUrl { get; set; }

        [StringLength(500)]
        public string? MapUrl { get; set; }

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }

    // An email that a student or a teacher sends from the own mailbox (Gmail, Outlook ...) to the institution. The page only keeps the record:
    // the Admin looks into the mailbox, then approves it or asks to send it again. Status: Waiting, Approved, Again.
    public class ContactEmail
    {
        public int Id { get; set; }

        public int UserId { get; set; }

        [Required, StringLength(100)]
        public string UserName { get; set; } = "";

        [Required, StringLength(20)]
        public string UserRole { get; set; } = "";

        [Required, StringLength(150)]
        public string FromEmail { get; set; } = "";

        // the address of the institution on that day
        [Required, StringLength(150)]
        public string ToEmail { get; set; } = "";

        // gmail, outlook, yahoo or app
        [Required, StringLength(10)]
        public string Provider { get; set; } = "gmail";

        [Required, StringLength(120)]
        public string Subject { get; set; } = "";

        [Required, StringLength(1000)]
        public string Body { get; set; } = "";

        [Required, StringLength(10)]
        public string Status { get; set; } = "Waiting";

        // what the Admin wrote (why the email must be sent again)
        [StringLength(500)]
        public string? AdminNote { get; set; }

        // how many times it was sent
        public int Tries { get; set; } = 1;

        // the Admin decided and the person has not seen it yet
        public bool UserUnread { get; set; }

        // the Admin put it to Deleted: it can be restored, and the person does not see it
        public bool IsDeleted { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime SentAt { get; set; } = DateTime.UtcNow;

        public DateTime? CheckedAt { get; set; }

        // filled by ContactGmail: when the email arrived in the mailbox, and who sent it
        public DateTime? FoundAt { get; set; }

        [StringLength(150)]
        public string? FoundFrom { get; set; }
    }

    // One box on the Social media list: a group or a page that people can join. One platform can have many boxes.
    public class ContactSocial
    {
        public int Id { get; set; }

        [Required, StringLength(20)]
        public string Platform { get; set; } = "Other";

        [Required, StringLength(100)]
        public string Name { get; set; } = "";

        [StringLength(300)]
        public string? Description { get; set; }

        [Required, StringLength(300)]
        public string Url { get; set; } = "";

        // the place among the boxes of the same platform
        public int DisplayOrder { get; set; }

        public bool IsPublished { get; set; } = true;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        public List<ContactSocialFile> Files { get; set; } = new();
    }

    // One picture or video of a social media box. The file itself is in the same folder as the files of the messages.
    public class ContactSocialFile
    {
        public int Id { get; set; }

        public int SocialId { get; set; }

        [Required, StringLength(200)]
        public string FileName { get; set; } = "";

        [Required, StringLength(60)]
        public string StoredName { get; set; } = "";

        public long Size { get; set; }
    }

    public static class ContactPlatforms
    {
        // the order of the list on the page
        public static readonly string[] All = { "Facebook", "LinkedIn", "Twitter / X", "WhatsApp", "Telegram", "Instagram", "YouTube", "Discord", "Other" };
    }

    // An answer that the Admin has written once and uses again. {name} becomes the name of the person who asked.
    public class ContactReady
    {
        public int Id { get; set; }

        [Required, StringLength(80)]
        public string Title { get; set; } = "";

        [Required, StringLength(1000)]
        public string Body { get; set; } = "";

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }

    // One question with its answer on the FAQ list. A hidden one is seen only by the Admin.
    public class ContactFaq
    {
        public int Id { get; set; }

        [Required, StringLength(20)]
        public string Topic { get; set; } = "Other";

        [Required, StringLength(200)]
        public string Question { get; set; } = "";

        [Required, StringLength(1500)]
        public string Answer { get; set; } = "";

        public int DisplayOrder { get; set; }

        public bool IsPublished { get; set; } = true;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }

    public static class ContactTopics
    {
        public static readonly string[] All = { "Course", "Payment", "Activity", "Technical", "Other" };
    }

    public class ContactPageVm
    {
        public bool IsAdmin { get; set; }

        public bool IsTeacher { get; set; }

        public string Name { get; set; } = "";

        public string Email { get; set; } = "";

        public ContactInfo Info { get; set; } = new();
    }
}

namespace ASPDOTNET.Services
{
    // The files of the CONTACT messages: what may be sent, and saving / deleting on the disk.
    public static class ContactFiles
    {
        public const int MaxFiles = 5;
        public const long MaxFileBytes = 50L * 1024 * 1024;
        public const long MaxTotalBytes = 100L * 1024 * 1024;

        // the whole request: the files, the words and the form itself
        public const long MaxRequestBytes = MaxTotalBytes + 1024 * 1024;

        // extension -> (how the page shows it, content type). Programs and web pages (exe, bat, js, html, svg ...) are not in the list, so they cannot be sent.
        private static readonly Dictionary<string, (string Kind, string Type)> Known = new(StringComparer.OrdinalIgnoreCase)
        {
            [".jpg"] = ("image", "image/jpeg"),
            [".jpeg"] = ("image", "image/jpeg"),
            [".png"] = ("image", "image/png"),
            [".gif"] = ("image", "image/gif"),
            [".webp"] = ("image", "image/webp"),
            [".mp3"] = ("audio", "audio/mpeg"),
            [".wav"] = ("audio", "audio/wav"),
            [".m4a"] = ("audio", "audio/mp4"),
            [".aac"] = ("audio", "audio/aac"),
            [".ogg"] = ("audio", "audio/ogg"),
            [".opus"] = ("audio", "audio/ogg"),

            // a voice that was recorded on the page
            [".weba"] = ("audio", "audio/webm"),
            [".mp4"] = ("video", "video/mp4"),
            [".webm"] = ("video", "video/webm"),
            [".mov"] = ("video", "video/quicktime"),
            [".pdf"] = ("pdf", "application/pdf"),
            [".heic"] = ("file", "application/octet-stream"),
            [".amr"] = ("file", "application/octet-stream"),
            [".3gp"] = ("file", "application/octet-stream"),
            [".mkv"] = ("file", "application/octet-stream"),
            [".avi"] = ("file", "application/octet-stream"),
            [".doc"] = ("file", "application/msword"),
            [".docx"] = ("file", "application/vnd.openxmlformats-officedocument.wordprocessingml.document"),
            [".xls"] = ("file", "application/vnd.ms-excel"),
            [".xlsx"] = ("file", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"),
            [".ppt"] = ("file", "application/vnd.ms-powerpoint"),
            [".pptx"] = ("file", "application/vnd.openxmlformats-officedocument.presentationml.presentation"),
            [".txt"] = ("file", "application/octet-stream"),
            [".csv"] = ("file", "application/octet-stream"),
            [".zip"] = ("file", "application/zip"),
            [".rar"] = ("file", "application/octet-stream"),
            [".7z"] = ("file", "application/octet-stream")
        };

        // for the "choose a file" window of the browser
        public static string Accept => string.Join(",", Known.Keys);

        public static string KindOf(string fileName) => Known.TryGetValue(Path.GetExtension(fileName), out var k) ? k.Kind : "file";

        public static string TypeOf(string fileName) => Known.TryGetValue(Path.GetExtension(fileName), out var k) ? k.Type : "application/octet-stream";

        private static readonly object FolderLock = new();
        private static string? folder;

        // Where the sent files are kept: outside the project, so Visual Studio never shows them.
        // Normally C:\Users\<name>\AppData\Local\ASPDOTNET\ContactFiles; another place can be written in appsettings as Contact:FilesFolder.
        public static string Folder(IWebHostEnvironment env, IConfiguration config)
        {
            lock (FolderLock)
            {
                if (folder != null) return folder;

                string place = (config["Contact:FilesFolder"] ?? "").Trim();

                if (place.Length == 0)
                {
                    string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);

                    place = local.Length > 0 ? Path.Combine(local, "ASPDOTNET", "ContactFiles") : Path.Combine(env.ContentRootPath, "..", "ASPDOTNET-ContactFiles");
                }

                place = Path.GetFullPath(place);
                Directory.CreateDirectory(place);
                MoveOld(Path.Combine(env.ContentRootPath, "App_Data", "contact"), place);

                return folder = place;
            }
        }

        // the first version kept the files inside the project: they move to the new folder once
        private static void MoveOld(string old, string place)
        {
            if (!Directory.Exists(old) || string.Equals(Path.GetFullPath(old), place, StringComparison.OrdinalIgnoreCase)) return;

            foreach (string file in Directory.GetFiles(old))
            {
                string to = Path.Combine(place, Path.GetFileName(file));

                if (!System.IO.File.Exists(to)) System.IO.File.Move(file, to);
            }

            if (Directory.GetFileSystemEntries(old).Length > 0) return;

            Directory.Delete(old);

            string parent = Path.GetDirectoryName(old)!;

            if (Directory.GetFileSystemEntries(parent).Length == 0) Directory.Delete(parent);
        }

        public static string PathOf(string folder, string storedName) => Path.Combine(folder, Path.GetFileName(storedName));

        // null = everything is fine
        public static string? Check(IReadOnlyCollection<IFormFile> files)
        {
            if (files.Count > MaxFiles) return "Send " + MaxFiles + " files at most in one message.";

            foreach (var f in files)
            {
                string name = NiceName(f.FileName);

                if (!Known.ContainsKey(Path.GetExtension(name))) return "This kind of file cannot be sent: " + name;

                if (f.Length == 0) return "This file is empty: " + name;

                if (f.Length > MaxFileBytes) return "This file is bigger than " + MaxFileBytes / 1024 / 1024 + " MB: " + name;
            }

            return files.Sum(f => f.Length) > MaxTotalBytes ? "The files are bigger than " + MaxTotalBytes / 1024 / 1024 + " MB together." : null;
        }

        // writes the files; when one fails, the ones that were already written are deleted again
        public static async Task<List<ContactAttachment>> SaveAsync(string folder, IReadOnlyCollection<IFormFile> files)
        {
            var saved = new List<ContactAttachment>();

            if (files.Count == 0) return saved;

            try
            {
                foreach (var f in files)
                {
                    string name = NiceName(f.FileName);
                    var a = new ContactAttachment { FileName = name, StoredName = Guid.NewGuid().ToString("N") + Path.GetExtension(name).ToLowerInvariant(), Size = f.Length };

                    saved.Add(a);

                    await using var to = new FileStream(PathOf(folder, a.StoredName), FileMode.CreateNew);
                    await f.CopyToAsync(to);
                }
            }
            catch
            {
                Delete(folder, saved.Select(a => a.StoredName));
                throw;
            }

            return saved;
        }

        public static void Delete(string folder, IEnumerable<string> storedNames)
        {
            foreach (string name in storedNames)
            {
                try
                {
                    System.IO.File.Delete(PathOf(folder, name));
                }
                catch (IOException)
                {
                    // somebody is reading the file right now: it stays on the disk, but no page shows it any more
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }

        // only the name (no folder, no control letters), 200 letters at most, the extension is kept
        private static string NiceName(string? raw)
        {
            string name = (raw ?? "").Replace('\\', '/');

            name = name[(name.LastIndexOf('/') + 1)..];
            name = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();

            string ext = Path.GetExtension(name);
            string stem = Path.GetFileNameWithoutExtension(name);

            if (stem.Length == 0) stem = "file";

            if (ext.Length > 10) ext = "";

            return (stem.Length + ext.Length <= 200 ? stem : stem[..(200 - ext.Length)]) + ext;
        }
    }
}
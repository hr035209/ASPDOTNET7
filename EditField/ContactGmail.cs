using System.Globalization;
using System.Net.Mail;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.RegularExpressions;
using ASPDOTNET.Data;
using ASPDOTNET.Models;
using Microsoft.EntityFrameworkCore;

namespace ASPDOTNET.Services
{
    // Looks into the Gmail inbox of the institution for the emails of the CONTACT page (by their REF code) and approves the ones that arrived.
    // It only reads: nothing in the mailbox is changed, marked as read or deleted, and no other email is opened.
    //
    // It works only when these two are written in appsettings.Development.json (or user-secrets), never in the database or on a page:
    //   "ContactGmail": { "Address": "name@gmail.com", "AppPassword": "the 16 letters from Google" }
    public class ContactGmailReader(IServiceScopeFactory scopes, IConfiguration config, ILogger<ContactGmailReader> log) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stop)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(20), stop);

                do
                {
                    try
                    {
                        if (ContactGmail.IsOn(config))
                        {
                            using var scope = scopes.CreateScope();

                            await ContactGmail.CheckAsync(scope.ServiceProvider.GetRequiredService<AppDbContext>(), config, stop);
                        }
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        // a problem here never stops the site; the next try is in 5 minutes
                        log.LogWarning("The Gmail check of the CONTACT page failed: {Kind}", e.GetType().Name);
                    }
                }
                while (await timer.WaitForNextTickAsync(stop));
            }
            catch (OperationCanceledException)
            {
                // the site is closing
            }
        }
    }

    public static class ContactGmail
    {
        private static readonly SemaphoreSlim One = new(1, 1);

        // the last check, for the line on the Email page
        public static DateTime? LastAt { get; private set; }
        public static string? LastError { get; private set; }

        public static string Address(IConfiguration config) => (config["ContactGmail:Address"] ?? "").Trim();

        // Google shows the App Password in groups of four letters; the spaces do not count
        private static string Password(IConfiguration config) => (config["ContactGmail:AppPassword"] ?? "").Replace(" ", "").Trim();

        public static bool IsOn(IConfiguration config) => Address(config).Length > 0 && Password(config).Length > 0;

        // how many emails were found and approved now
        public static async Task<int> CheckAsync(AppDbContext db, IConfiguration config, CancellationToken stop)
        {
            await One.WaitAsync(stop);

            try
            {
                var since = DateTime.UtcNow.AddDays(-30);

                // FoundAt is written only once for each sending, so an email that the Admin puts back to Waiting stays there
                var waiting = await db.ContactEmails.AsNoTracking()
                    .Where(e => e.Status == "Waiting" && !e.IsDeleted && e.FoundAt == null && e.SentAt > since)
                    .OrderByDescending(e => e.SentAt).Take(50).ToListAsync(stop);

                int found = 0;

                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(TimeSpan.FromSeconds(60));

                await using var box = await ImapBox.OpenAsync(config["ContactGmail:Host"] ?? "imap.gmail.com", config.GetValue("ContactGmail:Port", 993), Address(config), Password(config), limit.Token);

                foreach (var e in waiting)
                {
                    string code = "REF-" + e.Id.ToString("0000");
                    var mails = (await box.FindAsync(code, e.SentAt.AddDays(-1), limit.Token))

                        // an older email with the same code is from the sending before; 5 minutes, because two clocks are never the same
                        .Where(m => m.At > e.SentAt.AddMinutes(-5) && Regex.IsMatch(m.Subject, "(?<![A-Za-z0-9])" + code + "(?![0-9])", RegexOptions.IgnoreCase))
                        .ToList();

                    var good = mails.FirstOrDefault(m => !m.IsFake && SameAddress(m.From, e.FromEmail));
                    var same = db.ContactEmails.Where(x => x.Id == e.Id && x.Status == "Waiting" && x.Tries == e.Tries && !x.IsDeleted);

                    if (good != null)
                    {
                        var now = DateTime.UtcNow;

                        found += await same.ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Approved").SetProperty(x => x.AdminNote, (string?)null).SetProperty(x => x.UserUnread, true)
                            .SetProperty(x => x.CheckedAt, now).SetProperty(x => x.FoundAt, good.At).SetProperty(x => x.FoundFrom, Cut(good.From)), limit.Token);
                    }
                    else if (mails.Count > 0 && e.FoundFrom != Cut(mails[0].From))
                    {
                        // the code is right but the sender is another one: the Admin looks at it
                        await same.ExecuteUpdateAsync(s => s.SetProperty(x => x.FoundFrom, Cut(mails[0].From)), limit.Token);
                    }
                }

                LastError = null;
                LastAt = DateTime.UtcNow;

                return found;
            }
            catch (ImapLoginException)
            {
                LastError = "Gmail did not accept the address or the App Password.";
                throw;
            }
            catch (Exception e) when (e is IOException or SocketException or AuthenticationException or InvalidDataException || (e is OperationCanceledException && !stop.IsCancellationRequested))
            {
                LastError = "Gmail could not be reached. It is tried again in 5 minutes.";
                throw new IOException(LastError, e);
            }
            finally
            {
                One.Release();
            }
        }

        private static string Cut(string s) => s.Length <= 150 ? s : s[..150];

        // for Gmail the dots before @ do not count: a.b@gmail.com and ab@gmail.com are one mailbox
        private static bool SameAddress(string a, string b)
        {
            static string Plain(string s)
            {
                s = s.Trim().ToLowerInvariant().Replace("@googlemail.com", "@gmail.com");

                return s.EndsWith("@gmail.com") ? s[..^10].Replace(".", "") + "@gmail.com" : s;
            }

            return a.Length > 0 && Plain(a) == Plain(b);
        }
    }

    public class ImapLoginException : Exception;

    public record FoundMail(DateTime At, string From, string Subject, bool IsFake);

    // The few commands of the mail protocol (IMAP) that are needed here, so the project needs no extra package.
    public sealed class ImapBox : IAsyncDisposable
    {
        private readonly TcpClient tcp = new();
        private Stream net = Stream.Null;
        private readonly byte[] buffer = new byte[8192];
        private int at, size, tag;

        public static async Task<ImapBox> OpenAsync(string host, int port, string user, string password, CancellationToken stop)
        {
            var box = new ImapBox();

            try
            {
                await box.tcp.ConnectAsync(host, port, stop);

                var tls = new SslStream(box.tcp.GetStream());

                box.net = tls;
                await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, stop);
                await box.ReadLineAsync(stop);

                if (!(await box.SendAsync("LOGIN " + Quote(user) + " " + Quote(password), stop)).Ok) throw new ImapLoginException();

                // EXAMINE = open for reading only
                if (!(await box.SendAsync("EXAMINE INBOX", stop)).Ok) throw new InvalidDataException("The inbox could not be opened.");

                return box;
            }
            catch
            {
                await box.DisposeAsync();
                throw;
            }
        }

        public async Task<List<FoundMail>> FindAsync(string code, DateTime since, CancellationToken stop)
        {
            var search = await SendAsync("UID SEARCH SINCE " + since.ToString("d-MMM-yyyy", CultureInfo.InvariantCulture) + " SUBJECT " + Quote(code), stop);
            var ids = search.Lines.Where(l => l.StartsWith("* SEARCH", StringComparison.OrdinalIgnoreCase)).SelectMany(l => l[8..].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Where(x => x.All(char.IsAsciiDigit)).TakeLast(20).ToList();

            if (ids.Count == 0) return [];

            var fetch = await SendAsync("UID FETCH " + string.Join(",", ids) + " (INTERNALDATE BODY.PEEK[HEADER.FIELDS (FROM SUBJECT AUTHENTICATION-RESULTS)])", stop);
            var mails = new List<FoundMail>();

            foreach (string l in fetch.Lines)
            {
                var date = Regex.Match(l, "INTERNALDATE \"([^\"]+)\"");

                if (!date.Success || !DateTimeOffset.TryParseExact(date.Groups[1].Value.Trim(), "d-MMM-yyyy HH:mm:ss zzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out var when)) continue;

                // a long header goes on in the next line, which then starts with a space
                string head = Regex.Replace(l, "\r\n[ \t]+", " ");
                string from = MailAddress.TryCreate(Header(head, "From"), out var a) ? a.Address : "";

                // the first result is the one that Gmail itself wrote; dmarc=fail = somebody used the address of another person
                mails.Add(new FoundMail(when.UtcDateTime, from, Decode(Header(head, "Subject")), Header(head, "Authentication-Results").Contains("dmarc=fail", StringComparison.OrdinalIgnoreCase)));
            }

            return mails.OrderByDescending(m => m.At).ToList();
        }

        private static string Header(string head, string name) => Regex.Match(head, "^" + name + ":[ \t]*([^\r\n]*)", RegexOptions.IgnoreCase | RegexOptions.Multiline).Groups[1].Value;

        // =?UTF-8?B?...?= : the way a subject with Bangla letters is written in an email
        public static string Decode(string s)
        {
            s = Regex.Replace(s, @"\?=\s+=\?", "?==?");

            return Regex.Replace(s, @"=\?([^?]+)\?([bBqQ])\?([^?]*)\?=", m =>
            {
                try
                {
                    byte[] bytes = m.Groups[2].Value is "b" or "B"
                        ? Convert.FromBase64String(m.Groups[3].Value)
                        : Encoding.Latin1.GetBytes(Regex.Replace(m.Groups[3].Value.Replace('_', ' '), "=([0-9A-Fa-f]{2})", h => ((char)Convert.ToInt32(h.Groups[1].Value, 16)).ToString()));

                    return Encoding.GetEncoding(m.Groups[1].Value).GetString(bytes);
                }
                catch (Exception e) when (e is FormatException or ArgumentException)
                {
                    return m.Value;
                }
            });
        }

        private static string Quote(string s) => "\"" + s.Replace("\r", "").Replace("\n", "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        private async Task<(bool Ok, List<string> Lines)> SendAsync(string command, CancellationToken stop)
        {
            string id = "a" + ++tag;
            var lines = new List<string>();

            await net.WriteAsync(Encoding.UTF8.GetBytes(id + " " + command + "\r\n"), stop);
            await net.FlushAsync(stop);

            while (true)
            {
                string line = await ReadLineAsync(stop);

                if (line.StartsWith(id + " ", StringComparison.Ordinal)) return (line[(id.Length + 1)..].StartsWith("OK", StringComparison.OrdinalIgnoreCase), lines);

                if (lines.Count >= 5000) throw new InvalidDataException("The answer is too long.");

                lines.Add(line);
            }
        }

        // one answer; a part that is announced with {n} is n bytes long and may have line ends inside
        private async Task<string> ReadLineAsync(CancellationToken stop)
        {
            var all = new List<byte>();
            int start = 0;

            while (true)
            {
                byte b = await ReadByteAsync(stop);

                all.Add(b);

                if (all.Count > 1_000_000) throw new InvalidDataException("The answer is too long.");

                if (b != '\n') continue;

                string line = Encoding.Latin1.GetString([.. all.Skip(start)]).TrimEnd('\r', '\n');
                var more = Regex.Match(line, @"\{(\d{1,7})\}$");

                if (!more.Success) return Encoding.UTF8.GetString([.. all]).TrimEnd('\r', '\n');

                int n = int.Parse(more.Groups[1].Value);

                if (n > 500_000) throw new InvalidDataException("The answer is too long.");

                for (int i = 0; i < n; i++) all.Add(await ReadByteAsync(stop));

                start = all.Count;
            }
        }

        private async ValueTask<byte> ReadByteAsync(CancellationToken stop)
        {
            if (at == size)
            {
                size = await net.ReadAsync(buffer, stop);
                at = 0;

                if (size == 0) throw new IOException("The connection was closed.");
            }

            return buffer[at++];
        }

        public async ValueTask DisposeAsync()
        {
            await net.DisposeAsync();
            tcp.Dispose();
        }
    }
}
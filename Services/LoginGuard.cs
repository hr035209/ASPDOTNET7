using System.Collections.Concurrent;

namespace ASPDOTNET.Services
{
    // After 5 wrong passwords for one account from one place, that login waits 10 minutes.
    public static class LoginGuard
    {
        private const int MaxWrong = 5;
        private static readonly TimeSpan Wait = TimeSpan.FromMinutes(10);
        private static readonly ConcurrentDictionary<string, (int Wrong, DateTime Last)> Seen = new();

        public static string Key(string login, string role, string? ip) => role + "|" + login.ToLowerInvariant() + "|" + ip;

        // minutes that are left, 0 = the login is open
        public static int MinutesLeft(string key)
        {
            if (!Seen.TryGetValue(key, out var x) || x.Wrong < MaxWrong) return 0;

            var left = x.Last + Wait - DateTime.UtcNow;

            return left <= TimeSpan.Zero ? 0 : (int)Math.Ceiling(left.TotalMinutes);
        }

        public static void Wrong(string key)
        {
            var now = DateTime.UtcNow;

            Seen.AddOrUpdate(key, (1, now), (_, x) => now - x.Last > Wait ? (1, now) : (x.Wrong + 1, now));

            // old entries are thrown away, so the list never grows without end
            if (Seen.Count > 5000)
                foreach (var old in Seen.Where(x => now - x.Value.Last > Wait).Select(x => x.Key).ToList())
                    Seen.TryRemove(old, out var _);
        }

        public static void Clear(string key) => Seen.TryRemove(key, out _);
    }
}
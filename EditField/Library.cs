using System.ComponentModel.DataAnnotations;

namespace ASPDOTNET.Models
{
    // One book of the library: on the shelf, as a file to read here, or both.
    public class LibraryBook
    {
        public int Id { get; set; }

        [Required, StringLength(200)]
        public string Title { get; set; } = "";

        [StringLength(150)]
        public string? Author { get; set; }

        [StringLength(60)]
        public string? Category { get; set; }

        // the number on the book (ISBN or a number of your own)
        [StringLength(30)]
        public string? Code { get; set; }

        [StringLength(30)]
        public string? Shelf { get; set; }

        // printed copies in the library (0 = only a file)
        public int Copies { get; set; }

        [StringLength(500)]
        public string? Note { get; set; }

        [StringLength(255)]
        public string? FileName { get; set; }

        [StringLength(80)]
        public string? StoredName { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // a deleted book leaves the list, but who had borrowed it stays known
        public DateTime? DeletedAt { get; set; }
    }

    // One copy that was given to a student or a teacher.
    public class LibraryLoan
    {
        public int Id { get; set; }

        public int BookId { get; set; }
        public LibraryBook? Book { get; set; }

        // the account of the borrower; the name and the Student ID are kept as they were
        public int UserId { get; set; }

        [StringLength(100)]
        public string UserName { get; set; } = "";

        [StringLength(20)]
        public string UserCode { get; set; } = "";

        public DateOnly GivenOn { get; set; }
        public DateOnly DueOn { get; set; }
        public DateOnly? ReturnedOn { get; set; }

        [StringLength(100)]
        public string ByName { get; set; } = "";

        public string State(DateOnly today) => ReturnedOn != null ? "Returned" : DueOn < today ? "Late" : "Borrowed";
        public static string Css(string state) => state switch { "Returned" => "Full", "Late" => "Cancelled", _ => "Half" };
    }

    // A student or a teacher asks for a book; the Admin gives it or says no.
    public class LibraryRequest
    {
        public int Id { get; set; }

        public int BookId { get; set; }
        public LibraryBook? Book { get; set; }

        public int UserId { get; set; }

        [StringLength(100)]
        public string UserName { get; set; } = "";

        [StringLength(20)]
        public string UserCode { get; set; } = "";

        public DateOnly AskedOn { get; set; }

        // Waiting, Given, Refused or Cancelled (by the person who asked)
        [StringLength(20)]
        public string State { get; set; } = "Waiting";

        // why not
        [StringLength(200)]
        public string? Answer { get; set; }

        // the person has seen the answer
        public bool Seen { get; set; }

        public static readonly string[] States = ["Waiting", "Given", "Refused", "Cancelled"];
        public static string Css(string state) => state switch { "Given" => "Full", "Refused" => "Cancelled", "Waiting" => "Half", _ => "Former" };
    }

    public class LibraryRequestRow
    {
        public LibraryRequest Request { get; set; } = new();
        public string Title { get; set; } = "";
        public string Code { get; set; } = "";
        public int Free { get; set; }
    }

    public class LibraryBookRow
    {
        public LibraryBook Book { get; set; } = new();
        public int Out { get; set; }
        public int Free => Math.Max(0, Book.Copies - Out);

        // the signed-in person has it at home until this day
        public DateOnly? MineUntil { get; set; }

        // the signed-in person waits for it
        public bool Asked { get; set; }
    }

    public class LibraryLoanRow
    {
        public LibraryLoan Loan { get; set; } = new();
        public string Title { get; set; } = "";
        public string Code { get; set; } = "";
    }

    public class LibraryQuery
    {
        public string? View { get; set; }
        public string? Q { get; set; }
        public string? Category { get; set; }

        // books: free, out or file; borrowed books: Borrowed, Late or Returned; requests: Waiting, Given, Refused or Cancelled
        public string? State { get; set; }

        // statistics: how many months are counted (6, 12 or 24)
        public int Months { get; set; }
        public int Page { get; set; } = 1;
    }

    // one bar of the statistics
    public class LibraryBar
    {
        public string Name { get; set; } = "";
        public string About { get; set; } = "";
        public int Number { get; set; }
        public int Number2 { get; set; }
    }

    public class LibraryStats
    {
        public int Books { get; set; }
        public int CategoryCount { get; set; }
        public int Copies { get; set; }
        public int OnShelf { get; set; }
        public int Borrowed { get; set; }
        public int Late { get; set; }
        public int Files { get; set; }

        // for the chosen months
        public int Given { get; set; }
        public int Returned { get; set; }

        // of the returned ones: how many came back until the last day, and how many days a book was kept
        public int InTime { get; set; }
        public double DaysKept { get; set; }

        // Number = given, Number2 = returned
        public List<LibraryBar> Months { get; set; } = [];
        public List<LibraryBar> TopBooks { get; set; } = [];
        public List<LibraryBar> TopPeople { get; set; } = [];

        // now
        public List<LibraryBar> Categories { get; set; } = [];
        public List<LibraryLoanRow> LateNow { get; set; } = [];
    }

    public class LibraryVm
    {
        public LibraryQuery Query { get; set; } = new();
        public bool IsAdmin { get; set; }
        public DateOnly Today { get; set; }
        public List<string> Categories { get; set; } = [];
        public List<LibraryBookRow> Books { get; set; } = [];
        public List<LibraryLoanRow> Loans { get; set; } = [];
        public List<LibraryRequestRow> Requests { get; set; } = [];

        // the red numbers on the left. Admin: late books and waiting requests; others: own books to bring back and new answers
        public int NewLoans { get; set; }
        public int NewRequests { get; set; }

        // own books that must be back within two days or are late
        public List<LibraryLoanRow> BringBack { get; set; } = [];
        public LibraryStats Stats { get; set; } = new();
        public BoardPager Pager { get; set; } = new();
        public Dictionary<string, int> StateCounts { get; set; } = [];
    }
}
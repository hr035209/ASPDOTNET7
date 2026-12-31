using System.ComponentModel.DataAnnotations;

namespace ASPDOTNET.Models
{
    // One resource of a teacher (TEACHER page, the Resource button): a file or a link.
    // Only this teacher adds it and decides which buttons the other people get. The Admin is one of the other people here.
    public class TeacherResource
    {
        public int Id { get; set; }

        public int TeacherId { get; set; }

        [Required, StringLength(150)]
        public string Title { get; set; } = "";

        [StringLength(500)]
        public string? Note { get; set; }

        // a link, or a file (never both)
        [StringLength(500)]
        public string? Link { get; set; }

        [StringLength(200)]
        public string? FileName { get; set; }

        // the name on the disk
        [StringLength(80)]
        public string? StoredName { get; set; }

        public long Size { get; set; }

        // the buttons that the other people get; the teacher always has all of them
        public bool LetView { get; set; }

        public bool LetDownload { get; set; }

        public bool LetEdit { get; set; }

        public bool LetDelete { get; set; }

        public bool LetRate { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }

        [StringLength(150)]
        public string? UpdatedBy { get; set; }

        // a deleted resource is only hidden: the teacher can bring it back or delete it forever
        public DateTime? DeletedAt { get; set; }

        [StringLength(150)]
        public string? DeletedBy { get; set; }

        public List<TeacherResourceRating> Ratings { get; set; } = [];
    }

    // one vote (1 to 5 stars) of one user for one resource
    public class TeacherResourceRating
    {
        public int Id { get; set; }

        public int ResourceId { get; set; }

        public int UserId { get; set; }

        public int Stars { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    // the "Add resource" / "Edit resource" form
    public class TeacherResourceForm
    {
        public int Id { get; set; }

        public string? Title { get; set; }

        public string? Note { get; set; }

        // "file" or "link"
        public string? Kind { get; set; }

        public string? Link { get; set; }

        public IFormFile? File { get; set; }

        public bool LetView { get; set; }

        public bool LetDownload { get; set; }

        public bool LetEdit { get; set; }

        public bool LetDelete { get; set; }

        public bool LetRate { get; set; }
    }
}
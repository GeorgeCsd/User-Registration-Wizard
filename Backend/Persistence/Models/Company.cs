using System.Collections.Generic;

namespace Backend.Persistence.Models
{
    public class Company
    {
        public int Id { get; set; }
        public string Name { get; set; } = default!;
        public int IndustryId { get; set; }
        public Industry Industry { get; set; } = default!;
        public ICollection<AppUser> Users { get; set; } = new List<AppUser>();
    }
}

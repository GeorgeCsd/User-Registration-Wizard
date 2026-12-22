using Microsoft.AspNetCore.Identity;

namespace Backend.Persistence.Models
{
    public class AppUser : IdentityUser
    {
        public string Name { get; set; } = default!;
        public string FirstName { get; set; } = default!;
        public int CompanyId { get; set; }
        public Company Company { get; set; } = default!;
    }
}

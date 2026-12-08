using Microsoft.AspNetCore.Identity;

namespace Konta.Infrastructure.Persistence;

public sealed class KontaUser : IdentityUser<Guid>
{
    public bool IsAdministrator { get; set; }
}

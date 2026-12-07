namespace Konta.Application.Authentication;

public sealed class RequestAccountAccess
{
    public Guid? UserId { get; private set; }
    public IReadOnlySet<Guid> Readable { get; private set; } = new HashSet<Guid>();
    public IReadOnlySet<Guid> Writable { get; private set; } = new HashSet<Guid>();

    public void Set(Guid userId, IReadOnlySet<Guid> readable, IReadOnlySet<Guid> writable)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("Un utilisateur est requis.", nameof(userId));
        }

        if (!writable.IsSubsetOf(readable))
        {
            throw new ArgumentException("Les comptes modifiables doivent être accessibles en lecture.", nameof(writable));
        }

        UserId = userId;
        Readable = readable.ToHashSet();
        Writable = writable.ToHashSet();
    }
}

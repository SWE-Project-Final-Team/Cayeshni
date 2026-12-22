namespace Cayeshni.Infrastructure.Identity;

/// <summary>One signed-in browser or phone.</summary>
public class UserSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }

    /// <summary>SHA-256 of the refresh token, so the database never holds a token that works.</summary>
    public string TokenHash { get; set; } = string.Empty;

    /// <summary>
    /// The user's stamp at sign-in. Identity changes the stamp together with the password,
    /// so a new password ends every session that still has the old one.
    /// </summary>
    public string SecurityStamp { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
}

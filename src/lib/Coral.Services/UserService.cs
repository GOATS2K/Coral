using Coral.Database;
using Coral.Database.Models;
using Coral.Services.Exceptions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services;

public enum SetRoleOutcome
{
    Updated,
    NotFound,
    /// <summary>The user is the last admin: demoting them would leave nobody able to manage the server.</summary>
    LastAdmin
}

public interface IUserService
{
    /// <summary>Creates a user. The first user is always an admin; later ones get `role`, or User.</summary>
    Task<User> CreateUserAsync(string username, string password, UserRole? role = null);
    Task<List<User>> GetUsersAsync();
    Task<SetRoleOutcome> SetRoleAsync(Guid userId, UserRole role);
    Task<User?> GetUserByIdAsync(Guid userId);
    Task<User?> GetUserByUsernameAsync(string username);
    Task<bool> IsFirstUserAsync();
    PasswordVerificationResult ValidatePassword(User user, string password);
    Task<bool> ChangePasswordAsync(Guid userId, string? currentPassword, string newPassword);

    /// <summary>
    /// Creates the server's owner (an admin) with no password, for Coral Desktop's built-in server. Null when the
    /// username is taken (another call made the owner at the same time).
    /// </summary>
    Task<User?> CreateOwnerWithoutPasswordAsync(string username);

    /// <summary>Sets the first password of a user who has none. False when the user has a password (or is unknown).</summary>
    Task<bool> SetFirstPasswordAsync(Guid userId, string newPassword);
}

public class UserService : IUserService
{
    private readonly CoralDbContext _context;
    private readonly IPasswordHasher<User> _passwordHasher;

    public UserService(CoralDbContext context, IPasswordHasher<User> passwordHasher)
    {
        _context = context;
        _passwordHasher = passwordHasher;
    }

    public async Task<User> CreateUserAsync(string username, string password, UserRole? role = null)
    {
        if (!RegexPatterns.Username().IsMatch(username))
        {
            throw new InvalidUsernameException();
        }

        var isFirstUser = !await _context.Users.AnyAsync();

        var user = new User
        {
            Username = username,
            PasswordHash = _passwordHasher.HashPassword(null!, password),
            Role = isFirstUser ? UserRole.Admin : role ?? UserRole.User
        };

        _context.Users.Add(user);
        await _context.SaveChangesAsync();

        return user;
    }

    public async Task<List<User>> GetUsersAsync()
    {
        return await _context.Users.AsNoTracking().OrderBy(u => u.Username).ToListAsync();
    }

    public async Task<SetRoleOutcome> SetRoleAsync(Guid userId, UserRole role)
    {
        var user = await _context.Users.FindAsync(userId);
        if (user == null)
        {
            return SetRoleOutcome.NotFound;
        }

        if (user.Role == UserRole.Admin && role != UserRole.Admin
            && await _context.Users.CountAsync(u => u.Role == UserRole.Admin) == 1)
        {
            return SetRoleOutcome.LastAdmin;
        }

        user.Role = role;
        await _context.SaveChangesAsync();
        return SetRoleOutcome.Updated;
    }

    public async Task<User?> GetUserByIdAsync(Guid userId)
    {
        return await _context.Users.FindAsync(userId);
    }

    public async Task<User?> GetUserByUsernameAsync(string username)
    {
        return await _context.Users
            .FirstOrDefaultAsync(u => u.Username == username);
    }

    public async Task<bool> IsFirstUserAsync()
    {
        return !await _context.Users.AnyAsync();
    }

    public PasswordVerificationResult ValidatePassword(User user, string password)
    {
        // A user without a password never signs in with one, whatever is typed
        if (!user.HasPassword)
            return PasswordVerificationResult.Failed;
        return _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);
    }

    public async Task<bool> ChangePasswordAsync(Guid userId, string? currentPassword, string newPassword)
    {
        var user = await _context.Users.FindAsync(userId);
        if (user == null || currentPassword == null)
        {
            return false;
        }

        var result = ValidatePassword(user, currentPassword);
        if (result == PasswordVerificationResult.Failed)
        {
            return false;
        }

        user.PasswordHash = _passwordHasher.HashPassword(user, newPassword);
        await _context.SaveChangesAsync();

        return true;
    }

    public async Task<User?> CreateOwnerWithoutPasswordAsync(string username)
    {
        if (!RegexPatterns.Username().IsMatch(username))
            throw new InvalidUsernameException();

        var owner = new User { Username = username, PasswordHash = "", Role = UserRole.Admin };
        _context.Users.Add(owner);
        try
        {
            await _context.SaveChangesAsync();
            return owner;
        }
        catch (DbUpdateException)
        {
            // The unique username index: another call made the owner first
            _context.Entry(owner).State = EntityState.Detached;
            return null;
        }
    }

    public async Task<bool> SetFirstPasswordAsync(Guid userId, string newPassword)
    {
        var hash = _passwordHasher.HashPassword(null!, newPassword);
        // One statement, so two calls at once can't both set it
        var updated = await _context.Users
            .Where(u => u.Id == userId && u.PasswordHash == "")
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.PasswordHash, hash));
        return updated == 1;
    }
}

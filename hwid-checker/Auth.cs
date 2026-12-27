using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HwidChecker;

public class UserAccount
{
    public string Username { get; set; }
    public string Salt { get; set; }            // base64, 16 bytes
    public string Hash { get; set; }            // base64 PBKDF2-SHA256
    public int Iterations { get; set; }
    public string RecoverySalt { get; set; }
    public string RecoveryHash { get; set; }
    public string SessionHash { get; set; }     // SHA-256 of the remember-me token (token itself is DPAPI-protected on disk)
    public DateTime SessionExpires { get; set; }
    public DateTime Created { get; set; }
    public DateTime? LastLogin { get; set; }
    public int FailedAttempts { get; set; }
    public DateTime? LockedUntil { get; set; }
}

/// <summary>
/// Local accounts for this PC. Passwords and recovery codes are stored only as salted PBKDF2-SHA256 hashes
/// (310,000 iterations); comparisons are constant-time; repeated failures lock the account temporarily.
/// The optional remember-me token is encrypted with Windows DPAPI for the current Windows user.
/// </summary>
public static class Auth
{
    const int Iter = 310_000, MaxFails = 5;
    static readonly TimeSpan LockFor = TimeSpan.FromMinutes(5), SessionFor = TimeSpan.FromDays(30);
    static string UsersPath => Path.Combine(Store.Dir, "users.json");
    static string SessionPath => Path.Combine(Store.Dir, "session.bin");
    static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };

    public static List<UserAccount> Users = new();
    public static UserAccount Current;
    public static bool Persist = true;

    public static void Load()
    {
        try { Users = File.Exists(UsersPath) ? JsonSerializer.Deserialize<List<UserAccount>>(File.ReadAllText(UsersPath)) ?? new() : new(); }
        catch { Users = new(); try { File.Copy(UsersPath, UsersPath + ".damaged", true); } catch { } } // keep a damaged file instead of overwriting it
    }

    static void Save()
    {
        if (!Persist) return;
        Directory.CreateDirectory(Store.Dir);
        Store.WriteSafe(UsersPath, JsonSerializer.Serialize(Users, Opt));
    }

    public static UserAccount Find(string name) =>
        Users.FirstOrDefault(u => string.Equals(u.Username, name?.Trim(), StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------ validation
    public static string ValidateUsername(string u)
    {
        u = u?.Trim() ?? "";
        if (u.Length < 3 || u.Length > 32) return "Username must be 3 to 32 characters.";
        if (!Regex.IsMatch(u, "^[A-Za-z0-9_.-]+$")) return "Username can use letters, numbers, dot, dash and underscore.";
        return null;
    }

    public static string ValidatePassword(string p, string confirm)
    {
        if (string.IsNullOrEmpty(p) || p.Length < 8) return "Password must be at least 8 characters.";
        if (p.Length > 128) return "Password is too long.";
        if (!p.Any(char.IsLetter) || !p.Any(char.IsDigit)) return "Password needs at least one letter and one number.";
        if (p != confirm) return "Passwords don't match.";
        return null;
    }

    // ------------------------------------------------------------ operations (return error text, or null on success)
    public static string SignUp(string username, string password, string confirm, out string recoveryCode)
    {
        recoveryCode = null;
        var e = ValidateUsername(username) ?? ValidatePassword(password, confirm);
        if (e != null) return e;
        if (Find(username) != null) return "That username is already taken on this PC.";
        var u = new UserAccount { Username = username.Trim(), Created = DateTime.Now, LastLogin = DateTime.Now, Iterations = Iter };
        SetPassword(u, password);
        recoveryCode = NewRecoveryCode(u);
        Users.Add(u);
        Save();
        Current = u;
        return null;
    }

    public static string SignIn(string username, string password)
    {
        var u = Find(username);
        if (u == null) { HashPassword(password ?? "", RandomNumberGenerator.GetBytes(16), Iter); return "Wrong username or password."; } // same cost as a real attempt
        if (u.LockedUntil > DateTime.Now)
            return $"Too many failed attempts. Try again in {Math.Max(1, (int)Math.Ceiling((u.LockedUntil.Value - DateTime.Now).TotalMinutes))} min.";
        if (!Verify(password ?? "", u.Salt, u.Hash, u.Iterations))
        {
            u.FailedAttempts++;
            string msg = "Wrong username or password.";
            if (u.FailedAttempts >= MaxFails) { u.LockedUntil = DateTime.Now + LockFor; u.FailedAttempts = 0; msg = $"Too many failed attempts. Account locked for {LockFor.TotalMinutes:0} minutes."; }
            Save();
            return msg;
        }
        u.FailedAttempts = 0; u.LockedUntil = null; u.LastLogin = DateTime.Now;
        if (u.Iterations < Iter) SetPassword(u, password); // upgrade work factor transparently
        Save();
        Current = u;
        return null;
    }

    public static string ResetWithRecovery(string username, string code, string password, string confirm, out string newCode)
    {
        newCode = null;
        var u = Find(username);
        var normalized = (code ?? "").Replace("-", "").Replace(" ", "").ToUpperInvariant();
        if (u == null || u.RecoveryHash == null) { HashPassword(normalized, RandomNumberGenerator.GetBytes(16), Iter); return "Username or recovery code is incorrect."; }
        if (u.LockedUntil > DateTime.Now) return "Too many failed attempts. Try again in a few minutes.";
        if (!Verify(normalized, u.RecoverySalt, u.RecoveryHash, Iter))
        {
            if (++u.FailedAttempts >= MaxFails) { u.LockedUntil = DateTime.Now + LockFor; u.FailedAttempts = 0; }
            Save();
            return "Username or recovery code is incorrect.";
        }
        var e = ValidatePassword(password, confirm);
        if (e != null) return e;
        SetPassword(u, password);
        newCode = NewRecoveryCode(u); // recovery codes are single-use
        u.FailedAttempts = 0; u.LockedUntil = null; u.SessionHash = null;
        Save();
        Current = u;
        return null;
    }

    public static string ChangePassword(string current, string password, string confirm)
    {
        if (Current == null) return "Not signed in.";
        if (!Verify(current ?? "", Current.Salt, Current.Hash, Current.Iterations)) return "Current password is incorrect.";
        var e = ValidatePassword(password, confirm);
        if (e != null) return e;
        if (password == current) return "New password must be different.";
        SetPassword(Current, password);
        Current.SessionHash = null; // invalidate remembered sessions
        Save();
        ClearSessionFile();
        return null;
    }

    public static string RegenerateRecovery(string password, out string code)
    {
        code = null;
        if (Current == null) return "Not signed in.";
        if (!Verify(password ?? "", Current.Salt, Current.Hash, Current.Iterations)) return "Password is incorrect.";
        code = NewRecoveryCode(Current);
        Save();
        return null;
    }

    public static void SignOut()
    {
        if (Current != null) { Current.SessionHash = null; Save(); }
        ClearSessionFile();
        Current = null;
    }

    // ------------------------------------------------------------ remember me (DPAPI)
    public static void Remember()
    {
        if (Current == null || !Persist) return;
        try
        {
            var token = RandomNumberGenerator.GetBytes(32);
            Current.SessionHash = Convert.ToBase64String(SHA256.HashData(token));
            Current.SessionExpires = DateTime.Now + SessionFor;
            Save();
            var payload = Encoding.UTF8.GetBytes(Current.Username + "\n" + Convert.ToBase64String(token));
            File.WriteAllBytes(SessionPath, ProtectedData.Protect(payload, null, DataProtectionScope.CurrentUser));
        }
        catch { }
    }

    public static bool IsRemembered => Current?.SessionHash != null && Current.SessionExpires > DateTime.Now;

    public static void Forget()
    {
        if (Current != null) { Current.SessionHash = null; Save(); }
        ClearSessionFile();
    }

    public static bool TryRestoreSession()
    {
        try
        {
            if (!File.Exists(SessionPath)) return false;
            var data = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(SessionPath), null, DataProtectionScope.CurrentUser)).Split('\n');
            var u = Find(data[0]);
            if (u?.SessionHash == null || u.SessionExpires < DateTime.Now) return false;
            var h = SHA256.HashData(Convert.FromBase64String(data[1]));
            if (!CryptographicOperations.FixedTimeEquals(h, Convert.FromBase64String(u.SessionHash))) return false;
            u.LastLogin = DateTime.Now; Save();
            Current = u;
            return true;
        }
        catch { return false; }
    }

    static void ClearSessionFile() { try { if (File.Exists(SessionPath)) File.Delete(SessionPath); } catch { } }

    // ------------------------------------------------------------ crypto helpers
    static void SetPassword(UserAccount u, string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        u.Salt = Convert.ToBase64String(salt);
        u.Iterations = Iter;
        u.Hash = Convert.ToBase64String(HashPassword(password, salt, Iter));
    }

    static string NewRecoveryCode(UserAccount u)
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; // no 0/O/1/I
        var raw = new string(Enumerable.Range(0, 16).Select(_ => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]).ToArray());
        var salt = RandomNumberGenerator.GetBytes(16);
        u.RecoverySalt = Convert.ToBase64String(salt);
        u.RecoveryHash = Convert.ToBase64String(HashPassword(raw, salt, Iter));
        return $"{raw[..4]}-{raw[4..8]}-{raw[8..12]}-{raw[12..]}";
    }

    static byte[] HashPassword(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, 32);

    static bool Verify(string password, string salt, string hash, int iterations)
    {
        if (salt == null || hash == null) return false;
        var h = HashPassword(password, Convert.FromBase64String(salt), iterations <= 0 ? Iter : iterations);
        return CryptographicOperations.FixedTimeEquals(h, Convert.FromBase64String(hash));
    }
}

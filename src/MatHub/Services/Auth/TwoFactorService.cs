using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MatHub.Data;
using MatHub.Localization;
using MatHub.Services.Access;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using QRCoder;

namespace MatHub.Services;

/// <summary>
/// The second factor of a local sign-in: the codes of an authenticator app (TOTP, RFC 6238: SHA-1, 6 digits, 30 seconds) and ten recovery codes. A person who comes
/// through MatIdentity has the second factor there.
/// </summary>
public sealed class TwoFactorService(AppDbContext db, IDataProtectionProvider protection)
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const int MaxFailures = 8;

    private IDataProtector Secrets => protection.CreateProtector("MatHub.Totp");

    private ITimeLimitedDataProtector Steps => protection.CreateProtector("MatHub.TotpStep").ToTimeLimitedDataProtector();

    // ---- the codes -----------------------------------------------------------------------------------------------------------------

    public static string NewSecret()
    {
        var bytes = RandomNumberGenerator.GetBytes(20);
        var sb = new StringBuilder(32);
        for (var bit = 0; bit < 160; bit += 5)
        {
            var value = ((bytes[bit / 8] << 8) | (bit / 8 + 1 < 20 ? bytes[(bit / 8) + 1] : 0)) >> (11 - (bit % 8)) & 31;
            sb.Append(Alphabet[value]);
        }

        return sb.ToString();
    }

    private static byte[] Decode(string secret)
    {
        var result = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in secret)
        {
            buffer = ((buffer << 5) | Alphabet.IndexOf(c)) & 0xFFFF;
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                result.Add((byte)(buffer >> bits));
            }
        }

        return [.. result];
    }

    public static string Code(string secret, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var hash = HMACSHA1.HashData(Decode(secret), counter);
        var number = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 15)) & 0x7FFFFFFF;
        return (number % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    public static long StepOf(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds() / 30;

    /// <summary>The step a code belongs to (now, or one before or after: clocks differ), newer than the last one used; null = wrong.</summary>
    public static long? Verify(string secret, string code, long lastStep, DateTime utc)
    {
        var typed = Encoding.ASCII.GetBytes(Clean(code));
        var now = StepOf(utc);
        long? found = null;
        for (var step = now - 1; step <= now + 1; step++)
        {
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(secret, step)), typed) && step > lastStep)
            {
                found = step;
            }
        }

        return found;
    }

    private static string Clean(string? code) => new((code ?? string.Empty).Where(char.IsAsciiLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private static string Hash(string code) => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(Clean(code))));

    // ---- the sign-in ---------------------------------------------------------------------------------------------------------------

    /// <summary>The password was right: what the second step of the sign-in needs, sealed and good for five minutes.</summary>
    public string BeginStep(User user) => Steps.Protect(user.Id.ToString(CultureInfo.InvariantCulture), TimeSpan.FromMinutes(5));

    /// <summary>The second step: a code of the app or a recovery code (it is used up). Wrong ones count towards the lockout like wrong passwords.</summary>
    public async Task<SignInResult> FinishStepAsync(string ticket, string code, CancellationToken ct = default)
    {
        long id;
        try
        {
            id = long.Parse(Steps.Unprotect(ticket), CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return new SignInResult(null, null);
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id && u.IsActive, ct);
        if (user is null)
        {
            return new SignInResult(null, null);
        }

        var now = DateTime.UtcNow;
        if (user.LockoutUntil is { } until && until > now)
        {
            return new SignInResult(null, Text.T("Account.LockedOut"));
        }

        if (!await UseCodeAsync(user, code, now, ct))
        {
            user.FailedLogins++;
            if (user.FailedLogins >= MaxFailures)
            {
                user.LockoutUntil = now.AddMinutes(10);
                user.FailedLogins = 0;
            }

            await db.SaveChangesAsync(ct);
            return new SignInResult(null, Text.T("TwoFactor.Wrong"));
        }

        user.FailedLogins = 0;
        user.LockoutUntil = null;
        user.LastLoginDate = now;
        await db.SaveChangesAsync(ct);
        return new SignInResult(user, null);
    }

    private async Task<bool> UseCodeAsync(User user, string code, DateTime now, CancellationToken ct)
    {
        if (Open(user) is { } secret && Verify(secret, code, user.TotpLastStep, now) is { } step)
        {
            // claimed in the database: two sign-ins with the same code at the same moment, only one gets in
            var claimed = await db.Users.Where(u => u.Id == user.Id && u.TotpLastStep < step).ExecuteUpdateAsync(s => s.SetProperty(u => u.TotpLastStep, step), ct) == 1;
            user.TotpLastStep = step;
            return claimed;
        }

        var codes = (user.RecoveryCodes ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (codes.Remove(Hash(code)))
        {
            var before = user.RecoveryCodes;
            var after = string.Join(',', codes);
            var claimed = await db.Users.Where(u => u.Id == user.Id && u.RecoveryCodes == before).ExecuteUpdateAsync(s => s.SetProperty(u => u.RecoveryCodes, after), ct) == 1;
            user.RecoveryCodes = after;
            return claimed;
        }

        return false;
    }

    private string? Open(User user)
    {
        try
        {
            return user.TotpSecretProtected is { } p ? Secrets.Unprotect(p) : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    // ---- the settings of a person ----------------------------------------------------------------------------------------------------

    /// <summary>On, and how many recovery codes are left.</summary>
    public async Task<(bool On, int CodesLeft, bool Local)> StateAsync(long userId, CancellationToken ct = default)
    {
        var u = await db.Users.AsNoTracking().FirstAsync(x => x.Id == userId, ct);
        return (u.TotpSecretProtected is not null, (u.RecoveryCodes ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries).Length, u.PasswordHash.Length > 0);
    }

    /// <summary>The secret of a set-up that is not confirmed yet, sealed (the form keeps it, the database does not).</summary>
    public string Seal(string secret) => Steps.Protect("setup:" + secret, TimeSpan.FromMinutes(30));

    public string? Unseal(string ticket)
    {
        try
        {
            return Steps.Unprotect(ticket) is var t && t.StartsWith("setup:", StringComparison.Ordinal) ? t[6..] : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>The QR code of a secret as a picture for the page (an SVG in a data address).</summary>
    public static string Picture(string secret, string email)
    {
        var uri = $"otpauth://totp/{Uri.EscapeDataString("MatHub:" + email)}?secret={secret}&issuer=MatHub";
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(uri, QRCodeGenerator.ECCLevel.M);
        return "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(new SvgQRCode(data).GetGraphic(4)));
    }

    /// <summary>Switches it on after a first right code; answers the recovery codes (shown once), null for a wrong code.</summary>
    /// <param name="sessionId">The session of the person who just typed a code; every other one started with the password alone and ends.</param>
    public async Task<IReadOnlyList<string>?> EnableAsync(Actor actor, string secret, string code, long? sessionId = null, CancellationToken ct = default)
    {
        if (Verify(secret, code, 0, DateTime.UtcNow) is not { } step || await db.Users.FirstOrDefaultAsync(u => u.Id == actor.UserId, ct) is not { TotpSecretProtected: null } user)
        {
            return null;
        }

        var codes = Enumerable.Range(0, 10).Select(_ => RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 10)).Select(c => c[..5] + "-" + c[5..]).ToList();
        user.TotpSecretProtected = Secrets.Protect(secret);
        user.TotpLastStep = step;
        user.RecoveryCodes = string.Join(',', codes.Select(Hash));
        ActivityLog.Add(db, actor, "user", "two-factor-on", user.Email);
        await db.SaveChangesAsync(ct);
        await db.Sessions.Where(s => s.UserId == user.Id && s.Id != sessionId && s.IdentityToken == null && s.IdentitySessionId == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsRevoked, true), ct);
        SessionService.Invalidate();
        return codes;
    }

    /// <summary>Switches it off: the person with a code, or an administrator for somebody who lost the phone.</summary>
    public async Task<bool> DisableAsync(Actor actor, long userId, string? code, CancellationToken ct = default)
    {
        if (await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct) is not { TotpSecretProtected: not null } user)
        {
            return false;
        }

        if (actor.UserId == userId ? !await UseCodeAsync(user, code ?? string.Empty, DateTime.UtcNow, ct) : !actor.IsAdmin)
        {
            return false;
        }

        user.TotpSecretProtected = null;
        user.RecoveryCodes = null;
        ActivityLog.Add(db, actor, "user", "two-factor-off", user.Email);
        await db.SaveChangesAsync(ct);
        SessionService.Invalidate();
        return true;
    }
}

/// <summary>When the installation asks everybody for a second factor: a person without one gets to its page and nowhere else.</summary>
public sealed class TwoFactorGate(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context, CurrentUser me)
    {
        if (me.Snapshot is not { TwoFactorDue: true })
        {
            return next(context);
        }

        var path = context.Request.Path;
        if (path.StartsWithSegments("/Account") || path.StartsWithSegments("/language") || path.StartsWithSegments("/api") || path.StartsWithSegments("/Error"))
        {
            return next(context);
        }

        if (HttpMethods.IsGet(context.Request.Method) && !path.StartsWithSegments("/live"))
        {
            context.Response.Redirect("/Account/TwoFactor");
        }
        else
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
        }

        return Task.CompletedTask;
    }
}

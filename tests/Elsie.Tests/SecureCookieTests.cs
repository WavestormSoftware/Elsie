using Elsie.Security;
using Xunit;

namespace Elsie.Tests;

public class SecureCookieTests
{
    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now;

        public ManualTimeProvider(DateTimeOffset start) => _now = start;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }

    private static byte[] MasterKey() => Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();

    private static (ElsieSecureCookie Cookie, ManualTimeProvider Clock, ElsieDataProtector Protector) Create()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        var protector = new ElsieDataProtector(new ElsieDataProtectionOptions { MasterKey = MasterKey() });
        return (new ElsieSecureCookie(protector, clock), clock, protector);
    }

    [Fact]
    public void Encrypted_cookie_roundtrips()
    {
        var (cookie, _, _) = Create();
        var value = cookie.Write("user-42", "session", TimeSpan.FromMinutes(30));

        var result = cookie.Read(value, "session");

        Assert.True(result.Succeeded);
        Assert.Equal(ElsieCookieReadStatus.Success, result.Status);
        Assert.Equal("user-42", result.Value);
        Assert.StartsWith("c1.", value, StringComparison.Ordinal);
    }

    [Fact]
    public void Signed_only_cookie_roundtrips()
    {
        var (cookie, _, _) = Create();
        var value = cookie.Write("user-42", "remember-me", TimeSpan.FromDays(7), encrypt: false);

        var result = cookie.Read(value, "remember-me");

        Assert.True(result.Succeeded);
        Assert.Equal("user-42", result.Value);
        Assert.StartsWith("s1.", value, StringComparison.Ordinal);
    }

    [Fact]
    public void Tampered_cookie_is_rejected_without_throwing()
    {
        var (cookie, _, _) = Create();
        var encrypted = cookie.Write("user-42", "session", TimeSpan.FromMinutes(30));
        var signed = cookie.Write("user-42", "session", TimeSpan.FromMinutes(30), encrypt: false);

        static string Flip(string value)
        {
            // Flip a significant base64 character (not the last one, whose padding bits can decode identically).
            var dot = value.IndexOf('.');
            var index = dot >= 0 && dot + 1 < value.Length ? dot + 1 : 0;
            return value[..index] + (value[index] == 'A' ? 'B' : 'A') + value[(index + 1)..];
        }

        Assert.Equal(ElsieCookieReadStatus.Tampered, cookie.Read(Flip(encrypted), "session").Status);
        Assert.Equal(ElsieCookieReadStatus.Tampered, cookie.Read(Flip(signed), "session").Status);
    }

    [Fact]
    public void Expired_cookie_is_rejected()
    {
        var (cookie, clock, _) = Create();
        var value = cookie.Write("user-42", "session", TimeSpan.FromMinutes(10));

        clock.Advance(TimeSpan.FromMinutes(9));
        Assert.True(cookie.Read(value, "session").Succeeded);

        clock.Advance(TimeSpan.FromMinutes(2));
        var expired = cookie.Read(value, "session");
        Assert.False(expired.Succeeded);
        Assert.Equal(ElsieCookieReadStatus.Expired, expired.Status);
        Assert.Null(expired.Value);
    }

    [Fact]
    public void Purpose_mismatch_is_rejected()
    {
        var (cookie, _, _) = Create();
        var encrypted = cookie.Write("user-42", "password-reset", TimeSpan.FromMinutes(30));
        var signed = cookie.Write("user-42", "password-reset", TimeSpan.FromMinutes(30), encrypt: false);

        Assert.Equal(ElsieCookieReadStatus.PurposeMismatch, cookie.Read(encrypted, "email-confirmation").Status);
        Assert.Equal(ElsieCookieReadStatus.PurposeMismatch, cookie.Read(signed, "email-confirmation").Status);
    }

    [Fact]
    public void Missing_and_malformed_cookies_return_status()
    {
        var (cookie, _, _) = Create();

        Assert.Equal(ElsieCookieReadStatus.Missing, cookie.Read(null, "session").Status);
        Assert.Equal(ElsieCookieReadStatus.Missing, cookie.Read("", "session").Status);
        Assert.Equal(ElsieCookieReadStatus.Malformed, cookie.Read("garbage", "session").Status);
        Assert.Equal(ElsieCookieReadStatus.Tampered, cookie.Read("c1.not-base64!!", "session").Status);
        Assert.Equal(ElsieCookieReadStatus.Tampered, cookie.Read("s1.tampered", "session").Status);
    }

    [Fact]
    public void Foreign_key_cannot_read_cookie()
    {
        var (cookie, _, _) = Create();
        var value = cookie.Write("user-42", "session", TimeSpan.FromMinutes(30));
        var other = new ElsieSecureCookie(
            new ElsieDataProtector(new ElsieDataProtectionOptions
            {
                MasterKey = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray()
            }));

        Assert.Equal(ElsieCookieReadStatus.Tampered, other.Read(value, "session").Status);
    }

    [Fact]
    public void Write_validates_arguments()
    {
        var (cookie, _, _) = Create();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            cookie.Write("v", "p", TimeSpan.Zero));
        Assert.Throws<ArgumentException>(() => cookie.Write("v", " ", TimeSpan.FromMinutes(1)));
        Assert.Throws<ArgumentNullException>(() => cookie.Write(null!, "p", TimeSpan.FromMinutes(1)));
    }
}

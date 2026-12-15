using System.Security.Cryptography;
using System.Text;
using Elsie.Auth;
using Xunit;

namespace Elsie.Auth.Tests;

public class PasswordHasherTests
{
    private static ElsiePasswordHasher Fast(int iterations = 1000) =>
        new(new ElsiePasswordHasherOptions { Iterations = iterations });

    [Fact]
    public void Correct_password_verifies_and_wrong_password_fails()
    {
        var hasher = Fast();
        var hash = hasher.Hash("correct horse battery staple");

        Assert.True(hasher.Verify("correct horse battery staple", hash));
        Assert.False(hasher.Verify("correct horse battery stapl", hash));
        Assert.False(hasher.Verify("", hash));
    }

    [Fact]
    public void Default_work_factor_is_strong_and_versioned()
    {
        var options = new ElsiePasswordHasherOptions();
        Assert.Equal(600_000, options.Iterations);

        var hasher = new ElsiePasswordHasher();
        var hash = hasher.Hash("password");

        Assert.StartsWith(ElsiePasswordHasher.FormatPrefix + "$600000$", hash, StringComparison.Ordinal);
        Assert.Equal(4, hash.Split('$').Length);
        Assert.True(hasher.Verify("password", hash));
    }

    [Fact]
    public void Same_password_gets_a_fresh_salt_and_hash()
    {
        var hasher = Fast();
        var first = hasher.Hash("same-password");
        var second = hasher.Hash("same-password");

        Assert.NotEqual(first, second);
        Assert.NotEqual(first.Split('$')[2], second.Split('$')[2]);
        Assert.True(hasher.Verify("same-password", first));
        Assert.True(hasher.Verify("same-password", second));
    }

    [Fact]
    public void Unicode_passwords_roundtrip()
    {
        var hasher = Fast();
        const string password = "pässwörd-密码-🔐-пароль";
        var hash = hasher.Hash(password);

        Assert.True(hasher.Verify(password, hash));
        Assert.False(hasher.Verify("password-密码-🔐-пароль", hash));
    }

    [Fact]
    public void Long_passwords_roundtrip()
    {
        var hasher = Fast();
        var password = new string('a', 100_000);
        var hash = hasher.Hash(password);

        Assert.True(hasher.Verify(password, hash));
        Assert.False(hasher.Verify(password + "b", hash));
    }

    [Fact]
    public void Old_work_factor_reports_needs_rehash()
    {
        var oldHasher = Fast(1000);
        var newHasher = Fast(2000);
        var oldHash = oldHasher.Hash("secret");

        Assert.True(newHasher.Verify("secret", oldHash, out var needsRehash));
        Assert.True(needsRehash);
        Assert.True(newHasher.NeedsRehash(oldHash));
        Assert.True(oldHasher.Verify("secret", oldHash, out var oldNeedsRehash));
        Assert.False(oldNeedsRehash);
        Assert.False(oldHasher.NeedsRehash(oldHash));

        var newHash = newHasher.Hash("secret");
        Assert.True(newHasher.Verify("secret", newHash, out var newNeedsRehash));
        Assert.False(newNeedsRehash);
        Assert.False(newHasher.NeedsRehash(newHash));
    }

    [Fact]
    public void Malformed_and_unknown_formats_fail_without_throwing()
    {
        var hasher = Fast();
        var valid = hasher.Hash("secret");
        var parts = valid.Split('$');

        var malformed = new[]
        {
            null,
            "",
            "not-a-hash",
            "Elsie.PBKDF2-SHA256.v1$1000$only-three-parts",
            "Elsie.PBKDF2-SHA256.v1$abc$" + parts[2] + "$" + parts[3],
            "Elsie.PBKDF2-SHA256.v1$0$" + parts[2] + "$" + parts[3],
            "Elsie.PBKDF2-SHA256.v1$-5$" + parts[2] + "$" + parts[3],
            "Elsie.PBKDF2-SHA256.v1$999999999$" + parts[2] + "$" + parts[3],
            "Elsie.PBKDF2-SHA256.v1$1000$!!!$" + parts[3],
            "Elsie.PBKDF2-SHA256.v1$1000$" + parts[2] + "$!!!",
            "Elsie.PBKDF2-SHA256.v2$1000$" + parts[2] + "$" + parts[3],
            "Other.Algorithm$1000$" + parts[2] + "$" + parts[3]
        };

        foreach (var candidate in malformed)
        {
            Assert.False(hasher.Verify("secret", candidate));
            Assert.False(hasher.NeedsRehash(candidate));
        }
    }

    [Fact]
    public void Tampered_hash_is_rejected()
    {
        var hasher = Fast();
        var hash = hasher.Hash("secret");
        var parts = hash.Split('$');
        var hashBytes = Convert.FromBase64String(
            parts[3].Replace('-', '+').Replace('_', '/').PadRight(parts[3].Length + (4 - parts[3].Length % 4) % 4, '='));
        hashBytes[0] ^= 0x01;
        var tampered = string.Join('$', parts[0], parts[1], parts[2],
            Convert.ToBase64String(hashBytes).TrimEnd('=').Replace('+', '-').Replace('/', '_'));

        Assert.False(hasher.Verify("secret", tampered));
        Assert.False(hasher.NeedsRehash(tampered));
    }

    [Fact]
    public void Dummy_verify_runs_safely_for_any_input()
    {
        var hasher = Fast();
        hasher.VerifyDummy("anything");
        hasher.VerifyDummy("");
        Assert.Throws<ArgumentNullException>(() => hasher.VerifyDummy(null!));
    }
}

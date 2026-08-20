using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AppLock.Core.Abstractions;
using AppLock.Core.Models;

namespace AppLock.Core.Security;

/// <summary>Rules about what a valid PIN looks like. Separate so the UI can reuse them.</summary>
public static class PinPolicy
{
    public const int PinLength = 4;

    private static readonly string[] BlacklistedPins =
    {
        "0000", "1111", "2222", "3333", "4444", "5555", "6666", "7777", "8888", "9999",
        "1234", "4321", "1212", "2121", "0123", "9876", "1122", "6969", "1004", "2000",
    };

    public static bool IsWellFormed(string? pin) =>
        pin is { Length: PinLength } && pin.All(char.IsAsciiDigit);

    /// <summary>Heuristic used to warn during setup. Never blocks: it is the user's PIN.</summary>
    public static bool IsWeak(string pin)
    {
        if (!IsWellFormed(pin))
            return true;

        if (BlacklistedPins.Contains(pin, StringComparer.Ordinal))
            return true;

        // Straight runs, up or down (2345, 8765).
        var ascending = true;
        var descending = true;
        for (var i = 1; i < pin.Length; i++)
        {
            if (pin[i] != pin[i - 1] + 1) ascending = false;
            if (pin[i] != pin[i - 1] - 1) descending = false;
        }

        return ascending || descending;
    }
}

/// <summary>
/// PIN storage and verification.
///
/// - The PIN is never persisted, in plaintext or otherwise. Only a PBKDF2-SHA256 derived key is.
/// - Comparison is constant-time (CryptographicOperations.FixedTimeEquals).
/// - Failed attempts and the lockout deadline are persisted, so killing and restarting AppLock
///   does not reset the throttle.
/// - Backoff is exponential: after MaxAttempts failures the wait doubles from 30 s up to 15 min.
/// </summary>
public sealed class PinService : IPinService
{
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    /// <summary>OWASP 2023 guidance for PBKDF2-HMAC-SHA256.</summary>
    public const int DefaultIterations = 210_000;

    private static readonly TimeSpan BaseLockout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxLockout = TimeSpan.FromMinutes(15);

    private readonly IConfigurationService _configuration;
    private readonly IAuditLog _audit;
    private readonly object _gate = new();

    public PinService(IConfigurationService configuration, IAuditLog audit)
    {
        _configuration = configuration;
        _audit = audit;
    }

    public bool IsConfigured
    {
        get
        {
            lock (_gate)
                return GetVault() is { Hash.Length: > 0 };
        }
    }

    public void CreatePin(string pin)
    {
        if (!PinPolicy.IsWellFormed(pin))
            throw new ArgumentException("The PIN must be exactly 4 digits.", nameof(pin));

        lock (_gate)
        {
            if (IsConfiguredUnlocked())
                throw new InvalidOperationException("A PIN already exists. Use ChangePin instead.");

            WriteVault(BuildVault(pin));
        }

        _audit.Record(AuditEventType.PinCreated);
    }

    public PinVerificationResult Verify(string pin)
    {
        lock (_gate)
        {
            var vault = GetVault();
            if (vault is null)
                return new PinVerificationResult(false, 0, TimeSpan.Zero);

            var lockout = ComputeLockoutRemaining(vault);
            if (lockout > TimeSpan.Zero)
                return new PinVerificationResult(false, 0, lockout);

            var success = PinPolicy.IsWellFormed(pin) && Matches(vault, pin);

            if (success)
            {
                if (vault.FailedAttempts != 0 || vault.LockoutUntilUtc is not null)
                {
                    vault.FailedAttempts = 0;
                    vault.LockoutUntilUtc = null;
                    WriteVault(vault);
                }

                _audit.Record(AuditEventType.PinAccepted);
                return new PinVerificationResult(true, MaxAttempts, TimeSpan.Zero);
            }

            vault.FailedAttempts++;
            var maxAttempts = MaxAttempts;
            var remaining = Math.Max(0, maxAttempts - vault.FailedAttempts);

            if (remaining == 0)
            {
                var penalty = ComputePenalty(vault.FailedAttempts, maxAttempts);
                vault.LockoutUntilUtc = DateTimeOffset.UtcNow + penalty;
                WriteVault(vault);
                _audit.Record(AuditEventType.LockoutStarted,
                    $"{penalty.TotalSeconds.ToString("F0", CultureInfo.InvariantCulture)}s after "
                    + $"{vault.FailedAttempts} failed attempts");
                return new PinVerificationResult(false, 0, penalty);
            }

            WriteVault(vault);
            _audit.Record(AuditEventType.PinRejected, $"{remaining} attempt(s) left");
            return new PinVerificationResult(false, remaining, TimeSpan.Zero);
        }
    }

    public PinVerificationResult ChangePin(string currentPin, string newPin)
    {
        if (!PinPolicy.IsWellFormed(newPin))
            throw new ArgumentException("The new PIN must be exactly 4 digits.", nameof(newPin));

        var check = Verify(currentPin);
        if (!check.Success)
            return check;

        lock (_gate)
            WriteVault(BuildVault(newPin));

        _audit.Record(AuditEventType.PinChanged);
        return new PinVerificationResult(true, MaxAttempts, TimeSpan.Zero);
    }

    public TimeSpan GetLockoutRemaining()
    {
        lock (_gate)
        {
            var vault = GetVault();
            return vault is null ? TimeSpan.Zero : ComputeLockoutRemaining(vault);
        }
    }

    // --- internals ---------------------------------------------------------

    private int MaxAttempts => Math.Clamp(_configuration.Settings.MaxAttemptsBeforeLockout, 3, 10);

    private bool IsConfiguredUnlocked() => GetVault() is { Hash.Length: > 0 };

    private PinVault? GetVault() => _configuration.GetPinVault();

    private void WriteVault(PinVault vault)
    {
        vault.UpdatedUtc = DateTimeOffset.UtcNow;
        _configuration.SetPinVault(vault);
    }

    private static PinVault BuildVault(string pin)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Derive(pin, salt, DefaultIterations);

        return new PinVault
        {
            Algorithm = "PBKDF2-SHA256",
            Iterations = DefaultIterations,
            Salt = Convert.ToBase64String(salt),
            Hash = Convert.ToBase64String(hash),
            FailedAttempts = 0,
            LockoutUntilUtc = null,
        };
    }

    private static bool Matches(PinVault vault, string pin)
    {
        byte[] salt;
        byte[] expected;
        try
        {
            salt = Convert.FromBase64String(vault.Salt);
            expected = Convert.FromBase64String(vault.Hash);
        }
        catch (FormatException)
        {
            return false;
        }

        var actual = Derive(pin, salt, vault.Iterations <= 0 ? DefaultIterations : vault.Iterations);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static byte[] Derive(string pin, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, iterations, HashAlgorithmName.SHA256, HashBytes);

    private static TimeSpan ComputeLockoutRemaining(PinVault vault)
    {
        if (vault.LockoutUntilUtc is not { } until)
            return TimeSpan.Zero;

        var remaining = until - DateTimeOffset.UtcNow;
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    /// <summary>30 s, 60 s, 120 s ... capped at 15 minutes.</summary>
    private static TimeSpan ComputePenalty(int failedAttempts, int maxAttempts)
    {
        var overflow = Math.Max(0, (failedAttempts - maxAttempts) / Math.Max(1, maxAttempts));
        var multiplier = Math.Min(1L << Math.Min(overflow, 10), 60);
        var penalty = BaseLockout * multiplier;
        return penalty > MaxLockout ? MaxLockout : penalty;
    }
}

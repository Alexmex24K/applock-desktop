using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AppLock.Core.Abstractions;
using AppLock.Core.Diagnostics;
using AppLock.Core.Hosting;
using AppLock.Core.Models;

namespace AppLock.Core.Configuration;

/// <summary>
/// Persists <see cref="AppLockState"/> as DPAPI-protected JSON.
///
/// Two properties matter here:
///  - Atomicity. A power cut mid-save must never leave an unreadable file, or the user is locked
///    out of their own apps. We write a temp file, fsync it, then File.Replace with a backup.
///  - Recoverability. If the primary blob is corrupt we transparently fall back to the backup.
/// </summary>
public sealed class StateStore : IStateStore
{
    private const string Category = "StateStore";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly ISecretProtector _protector;
    private readonly ILogger _logger;
    private readonly object _gate = new();

    public StateStore(ISecretProtector protector, ILogger logger)
    {
        _protector = protector;
        _logger = logger;
        AppPaths.EnsureDirectories();
    }

    public string DataDirectory => AppPaths.DataDirectory;

    public string IconDirectory => AppPaths.IconDirectory;

    public AppLockState Load()
    {
        lock (_gate)
        {
            var state = TryLoad(AppPaths.StateFile);
            if (state is not null)
                return state;

            state = TryLoad(AppPaths.BackupStateFile);
            if (state is not null)
            {
                _logger.Warn(Category, "Primary state file unreadable; recovered from backup.");
                return state;
            }

            if (File.Exists(AppPaths.StateFile))
            {
                // Do not silently discard a file we could not read: keep it for forensics.
                var quarantine = AppPaths.StateFile + ".corrupt-"
                    + DateTime.Now.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture);
                try
                {
                    File.Move(AppPaths.StateFile, quarantine);
                    _logger.Error(Category, $"State file could not be decrypted; quarantined at {quarantine}.");
                }
                catch (IOException ex)
                {
                    _logger.Error(Category, "State file could not be decrypted or quarantined.", ex);
                }
            }

            return new AppLockState();
        }
    }

    private AppLockState? TryLoad(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;

            var protectedBytes = File.ReadAllBytes(path);
            if (protectedBytes.Length == 0)
                return null;

            var json = Encoding.UTF8.GetString(_protector.Unprotect(protectedBytes));
            var state = JsonSerializer.Deserialize<AppLockState>(json, JsonOptions);
            if (state is null)
                return null;

            state.Settings ??= new AppSettings();
            state.Apps ??= new System.Collections.Generic.List<ProtectedApp>();
            return Migrate(state);
        }
        catch (JsonException ex)
        {
            _logger.Warn(Category, $"Malformed state in '{Path.GetFileName(path)}'.", ex);
            return null;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            // DPAPI failure: wrong user account, or the profile's master key is gone.
            _logger.Warn(Category, $"DPAPI could not decrypt '{Path.GetFileName(path)}'.", ex);
            return null;
        }
        catch (IOException ex)
        {
            _logger.Warn(Category, $"Could not read '{Path.GetFileName(path)}'.", ex);
            return null;
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.Warn(Category, $"Access denied reading '{Path.GetFileName(path)}'.", ex);
            return null;
        }
    }

    private static AppLockState Migrate(AppLockState state)
    {
        // Only one schema so far; the hook exists so future versions never break existing installs.
        if (state.SchemaVersion < AppLockState.CurrentSchemaVersion)
            state.SchemaVersion = AppLockState.CurrentSchemaVersion;
        return state;
    }

    public void Save(AppLockState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        lock (_gate)
        {
            AppPaths.EnsureDirectories();

            var json = JsonSerializer.Serialize(state, JsonOptions);
            var blob = _protector.Protect(Encoding.UTF8.GetBytes(json));

            try
            {
                using (var stream = new FileStream(AppPaths.TempStateFile, FileMode.Create,
                           FileAccess.Write, FileShare.None))
                {
                    stream.Write(blob, 0, blob.Length);
                    stream.Flush(flushToDisk: true);
                }

                if (File.Exists(AppPaths.StateFile))
                {
                    File.Replace(AppPaths.TempStateFile, AppPaths.StateFile, AppPaths.BackupStateFile,
                        ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(AppPaths.TempStateFile, AppPaths.StateFile);
                }
            }
            catch (IOException ex)
            {
                _logger.Error(Category, "Could not persist state.", ex);
                throw;
            }
            catch (UnauthorizedAccessException ex)
            {
                _logger.Error(Category, "Access denied persisting state.", ex);
                throw;
            }
        }
    }
}

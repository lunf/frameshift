namespace FrameShift.Core;

public sealed record AccessKeyResult(string? Key, string? Warning = null);

public interface IAccessKeyStore
{
    string? Load();
    void Save(string key);
}

public static class AccessKeyConfiguration
{
    public static AccessKeyResult Load(string appDirectory, string workingDirectory, string? environmentKey,
        IAccessKeyStore? keyStore = null)
    {
        if (keyStore is null) return LoadFromFiles(appDirectory, workingDirectory, environmentKey);
        try
        {
            var saved = keyStore.Load();
            if (!string.IsNullOrWhiteSpace(saved)) return new(saved.Trim());
        }
        catch (Exception ex) when (IsStorageFailure(ex))
        {
            var fallback = LoadFromFiles(appDirectory, workingDirectory, environmentKey);
            return fallback with { Warning = fallback.Warning ?? "The saved API key could not be read. Check Settings → Configure API. Any available environment or file key will be used." };
        }

        var configuration = LoadFromFiles(appDirectory, workingDirectory, environmentKey);
        if (!string.IsNullOrWhiteSpace(configuration.Key))
        {
            try { keyStore.Save(configuration.Key); }
            catch (Exception ex) when (IsStorageFailure(ex))
            {
                return configuration with { Warning = "The API key was loaded, but Windows could not remember it for future launches. Try saving it in Settings → Configure API." };
            }
        }
        return configuration;
    }

    private static bool IsStorageFailure(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException or
        System.ComponentModel.Win32Exception or System.Security.SecurityException or ArgumentException;

    private static AccessKeyResult LoadFromFiles(string appDirectory, string workingDirectory, string? environmentKey)
    {
        if (!string.IsNullOrWhiteSpace(environmentKey)) return new(environmentKey.Trim());

        foreach (var directory in new[] { appDirectory, workingDirectory }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var path = Path.Combine(directory, ".env.local");
            try
            {
                if (!File.Exists(path)) continue;
                foreach (var rawLine in File.ReadLines(path))
                {
                    var line = rawLine.Trim();
                    if (line.Length == 0 || line.StartsWith('#')) continue;
                    var separator = line.IndexOf('=');
                    if (separator < 0 || line[..separator].Trim() != "UNSPLASH_ACCESS_KEY") continue;
                    var value = line[(separator + 1)..].Trim();
                    if (value.StartsWith('\'') || value.StartsWith('"'))
                    {
                        if (value.Length < 2 || value[^1] != value[0])
                            return new(null, "The UNSPLASH_ACCESS_KEY value in .env.local has mismatched quotes. Correct it and restart Frame Shift.");
                        value = value[1..^1].Trim();
                    }
                    if (!string.IsNullOrWhiteSpace(value)) return new(value);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { return new(null, "Could not read .env.local. Check its file permissions, or save a key using Settings → Configure API."); }
        }
        return new(null);
    }
}

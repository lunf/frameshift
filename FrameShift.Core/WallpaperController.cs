namespace FrameShift.Core;

/// <summary>One screen to fill. A null Id means every screen, all showing the same picture.</summary>
public sealed record Display(string? Id, int Width, int Height);

public sealed record WallpaperImage(Photo Photo, string Path, Display Display);

public interface IWallpaperTarget
{
    /// <summary>Decodes the image and crops it in place to the given size. Does not change the desktop.</summary>
    void Prepare(string imagePath, int width, int height);

    /// <summary>Shows each prepared image on its display. Returns a warning if some displays could not be
    /// changed, and throws if none could.</summary>
    string? Apply(IReadOnlyList<WallpaperImage> images);
}

public sealed record RefreshResult(IReadOnlyList<WallpaperImage> Images, string? Warning);

public sealed class WallpaperController(SettingsStore store, Settings initial, IWallpaperTarget target)
{
    private const int CachedImages = 10;
    private readonly SemaphoreSlim gate = new(1, 1);
    public Settings CurrentSettings { get; private set; } = initial;
    public RefreshResult? Current { get; private set; }
    public string CacheDirectory => Path.Combine(store.DirectoryPath, "cache");

    public void SetInterval(int minutes)
    {
        if (!Settings.AllowedIntervals.Contains(minutes)) throw new ArgumentOutOfRangeException(nameof(minutes));
        SaveSettings(CurrentSettings with { IntervalMinutes = minutes });
    }

    public void SetSamePictureOnAllMonitors(bool same) =>
        SaveSettings(CurrentSettings with { SamePictureOnAllMonitors = same });

    private void SaveSettings(Settings updated)
    {
        store.Save(updated);
        CurrentSettings = updated;
    }

    /// <summary>Gets a photo for each display, then changes them together, so a failed photo leaves every
    /// display as it was. With keepOthers, displays that are not listed keep their current photo.</summary>
    public async Task<RefreshResult?> RefreshAsync(IPhotoSource source, Settings candidate, IReadOnlyList<Display> displays,
        CancellationToken token, bool keepOthers = false)
    {
        if (displays.Count == 0) throw new ArgumentException("At least one display is required.", nameof(displays));
        if (!await gate.WaitAsync(0, token)) return null;
        var unclaimed = new List<string>(); // Files to delete unless they become the current wallpaper.
        try
        {
            var kept = keepOthers && Current is not null
                ? Current.Images.Where(image => image.Display.Id is not null && displays.All(display => display.Id != image.Display.Id)).ToList()
                : [];
            var images = new List<WallpaperImage>();
            var topics = new Queue<string>(Settings.SplitTopics(candidate.Topic).DefaultIfEmpty("").Shuffle());
            foreach (var display in displays)
            {
                var used = kept.Concat(images).Select(image => image.Photo.Id).ToHashSet();
                var photo = await FetchNextTopicAsync(source, topics, display, token, used);
                Directory.CreateDirectory(CacheDirectory);
                var name = $"{DateTime.UtcNow:yyyyMMdd_HHmmss_fffffff}_{Guid.NewGuid():N}";
                var staged = Path.Combine(CacheDirectory, name + ".partial");
                unclaimed.Add(staged);
                await source.DownloadAsync(photo, staged, token);
                token.ThrowIfCancellationRequested();
                var final = Path.ChangeExtension(staged, ".jpg");
                unclaimed.Add(final);
                File.Move(staged, final);
                await Task.Run(() => target.Prepare(final, display.Width, display.Height), token);
                images.Add(new(photo, final, display));
            }
            token.ThrowIfCancellationRequested();
            var warning = target.Apply(images);
            unclaimed.Clear(); // Now owned by the cache; never delete the active wallpaper on failure.
            CurrentSettings = candidate;
            try { store.Save(candidate); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { warning = "Wallpaper changed, but settings could not be saved. Check that your app data folder is writable."; }
            Current = new([.. kept, .. images], warning);
            try { PruneCache(Current.Images.Select(image => image.Path).ToHashSet(StringComparer.OrdinalIgnoreCase)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { Current = Current with { Warning = "Wallpaper changed, but old cached images could not be removed." }; }
            return Current;
        }
        finally
        {
            foreach (var file in unclaimed) TryDelete(file);
            gate.Release();
        }
    }

    /// <summary>Takes the next topic in the shuffled order, so displays get different topics when there are
    /// enough. A topic without photos is skipped while others are left to try.</summary>
    private static async Task<Photo> FetchNextTopicAsync(IPhotoSource source, Queue<string> topics, Display display,
        CancellationToken token, IReadOnlySet<string> used)
    {
        for (var left = topics.Count; ; left--)
        {
            var topic = topics.Dequeue();
            topics.Enqueue(topic);
            try { return await source.FetchAsync(topic, display.Width, display.Height, token, used); }
            catch (PhotoSourceException ex) when (ex.NoMatch && left > 1) { }
        }
    }

    private void PruneCache(HashSet<string> current)
    {
        foreach (var file in new DirectoryInfo(CacheDirectory).GetFiles("*.jpg")
                     .Where(f => !current.Contains(f.FullName))
                     .OrderByDescending(f => f.Name, StringComparer.Ordinal)
                     .Skip(Math.Max(0, CachedImages - current.Count))) file.Delete();
        foreach (var file in new DirectoryInfo(CacheDirectory).GetFiles("*.partial")) file.Delete();
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

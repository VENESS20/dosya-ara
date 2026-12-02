using System.IO;
using DosyaAra.Core.Index;

namespace DosyaAra.App.Services;

public static class IndexPreferences
{
    public static string[] DefaultRoots()
    {
        // Development/test runs must opt into their own project fixture, never the user's drives.
        if (Environment.GetEnvironmentVariable("DOSYAARA_INDEX_ROOTS") is { } roots)
            return roots.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(Path.GetFullPath).ToArray();
        return DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.RootDirectory.FullName).ToArray();
    }
    public static IndexBuildOptions BuildOptions(WindowSettings settings) => new()
    {
        Roots = Environment.GetEnvironmentVariable("DOSYAARA_INDEX_ROOTS") is not null ? DefaultRoots() : settings.IndexRoots?.ToArray() ?? DefaultRoots(),
        ExcludedDirectories = settings.IndexExclusions.ToArray()
    };
    public static string CacheKey(IndexBuildOptions options) => string.Join('\n', options.Roots.Order(StringComparer.Ordinal)) + "\n--exclusions--\n" + string.Join('\n', options.ExcludedDirectories.Order(StringComparer.Ordinal));
}

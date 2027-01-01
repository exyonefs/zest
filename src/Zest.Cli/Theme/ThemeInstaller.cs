using System.IO.Compression;

namespace Zest.Cli.Theme;

/// <summary>
/// Installs validated theme packages into a site's <c>_themes</c> directory.
/// Installation is deliberately local and explicit: no ambient search path,
/// network source or lock file is involved, so committing the installed
/// directory reproduces the same theme for every checkout.
/// </summary>
public static class ThemeInstaller
{
    public static string Add(string projectRoot, string source, bool replace)
    {
        var root = Path.GetFullPath(projectRoot);
        var sourceFull = Path.GetFullPath(source);
        var themesRoot = Path.Combine(root, ThemePackage.InstallDirectory);
        Directory.CreateDirectory(themesRoot);

        var staging = Path.Combine(themesRoot, $".stage-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(staging);
            if (Directory.Exists(sourceFull))
                CopyDirectory(sourceFull, staging);
            else if (File.Exists(sourceFull) && Path.GetExtension(sourceFull).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                ExtractZip(sourceFull, staging);
            else
                throw new ThemeException($"Theme source must be a directory or a .zip file: '{sourceFull}'.");

            var package = ThemePackage.Read(staging);
            var target = Path.Combine(themesRoot, package.Name);
            if (Directory.Exists(target) && !replace)
                throw new ThemeException(
                    $"Theme '{package.Name}' is already installed. Use --replace to install this package instead.");

            Publish(staging, target);
            return target;
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
        }
    }

    public static string Remove(string projectRoot, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Contains('/') || name.Contains('\\') || name.StartsWith('.'))
            throw new ThemeException($"Invalid theme name '{name}'.");

        var target = Path.Combine(Path.GetFullPath(projectRoot), ThemePackage.InstallDirectory, name);
        if (!Directory.Exists(target))
            throw new ThemeException($"Theme '{name}' is not installed.");
        Directory.Delete(target, recursive: true);
        return target;
    }

    public static IReadOnlyList<ThemePackage> List(string projectRoot)
    {
        var themesRoot = Path.Combine(Path.GetFullPath(projectRoot), ThemePackage.InstallDirectory);
        if (!Directory.Exists(themesRoot)) return [];
        var packages = new List<ThemePackage>();
        foreach (var directory in Directory.EnumerateDirectories(themesRoot).Order())
        {
            if (Path.GetFileName(directory).StartsWith('.')) continue;
            packages.Add(ThemePackage.Read(directory));
        }
        return packages;
    }

    private static void Publish(string staging, string target)
    {
        var backup = target + $".old-{Guid.NewGuid():N}";
        var hadTarget = Directory.Exists(target);
        try
        {
            if (hadTarget) Directory.Move(target, backup);
            Directory.Move(staging, target);
            if (hadTarget) Directory.Delete(backup, recursive: true);
        }
        catch
        {
            if (!Directory.Exists(target) && Directory.Exists(backup))
                Directory.Move(backup, target);
            throw;
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, entry);
            if (relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(part => part is ".git" or ".hg" or ".svn"))
                continue;

            var info = File.GetAttributes(entry);
            if ((info & FileAttributes.ReparsePoint) != 0)
                throw new ThemeException($"A theme source may not contain links: '{entry}'.");

            var target = Path.Combine(destination, relative);
            if (Directory.Exists(entry))
            {
                Directory.CreateDirectory(target);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(entry, target);
            }
        }
    }

    private static void ExtractZip(string archivePath, string destination)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        // Zipping a folder normally adds one wrapper directory. Strip it only
        // when every entry lives under it; a package whose manifest is at the
        // archive root is already in canonical shape.
        var names = archive.Entries
            .Select(entry => entry.FullName.Replace('\\', '/'))
            .Where(name => name.Length > 0)
            .ToArray();
        var first = names.FirstOrDefault()?.Split('/')[0];
        var wrapper = first is not null
            && names.All(name => name == first + "/" || name.StartsWith(first + "/", StringComparison.Ordinal))
            ? first + "/"
            : "";

        foreach (var entry in archive.Entries)
        {
            var originalName = entry.FullName.Replace('\\', '/');
            if (Path.IsPathRooted(originalName) || originalName.Split('/').Any(part => part == ".."))
                throw new ThemeException($"Theme archive entry escapes the package: '{entry.FullName}'.");

            var name = originalName;
            if (name.Length == 0) continue;
            if (wrapper.Length > 0 && name.StartsWith(wrapper, StringComparison.Ordinal))
                name = name[wrapper.Length..];
            if (name.Length == 0) continue;

            // Unix symlinks are stored as a regular entry whose mode marks the
            // link target as its body. Copying one would let the package point
            // at files outside itself when BuildRunner reads it.
            var unixMode = (entry.ExternalAttributes >> 16) & 0xF000;
            if (unixMode == 0xA000)
                throw new ThemeException($"Theme archive may not contain links: '{entry.FullName}'.");

            var target = Path.Combine(destination, name.Replace('/', Path.DirectorySeparatorChar));
            if (entry.FullName.EndsWith('/'))
            {
                Directory.CreateDirectory(target);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: false);
        }
    }
}

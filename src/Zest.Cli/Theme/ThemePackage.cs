using System.Text.RegularExpressions;
using Tomlyn;
using Tomlyn.Model;

namespace Zest.Cli.Theme;

/// <summary>
/// A validated, installed theme. The package is data only: it can supply
/// templates, declared assets, data fallbacks and presentation defaults, but
/// cannot add executable hooks or change how the site is built.
/// </summary>
public sealed record ThemePackage(
    string Name,
    string Version,
    string Root,
    TomlTable Defaults)
{
    public const string ManifestName = "theme.toml";
    public const string InstallDirectory = "_themes";
    public const int SupportedFormat = 1;

    public static readonly string[] AllowedDirectories = ["_layouts", "_includes", "assets", "_data"];

    private static readonly Regex NamePattern = new(@"^[a-z0-9][a-z0-9-]*$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> SiteDefaults =
        ["title", "description", "language", "author", "default_layout"];

    /// <summary>
    /// Read and validate a package rooted at an installed or staged directory.
    /// Every failure describes the offending entry so an archive downloaded
    /// from elsewhere can be repaired without opening Zest's source.
    /// </summary>
    public static ThemePackage Read(string root)
    {
        var rootFull = Path.GetFullPath(root);
        if (!Directory.Exists(rootFull))
            throw new ThemeException($"Theme directory not found: '{rootFull}'.");

        EnsureNoLinks(rootFull);

        foreach (var entry in Directory.EnumerateFileSystemEntries(rootFull))
        {
            var entryName = Path.GetFileName(entry);
            if (entryName.Equals(ManifestName, StringComparison.Ordinal))
                continue;
            if (!AllowedDirectories.Contains(entryName, StringComparer.Ordinal))
                throw new ThemeException(
                    $"A theme may only contain {ManifestName}, {string.Join(", ", AllowedDirectories)}; " +
                    $"found '{entryName}'.");
            if (File.Exists(entry))
                throw new ThemeException($"Theme entry '{entryName}' must be a directory.");
        }

        foreach (var file in Directory.EnumerateFiles(rootFull, "*", SearchOption.AllDirectories))
        {
            var extension = Path.GetExtension(file);
            if (extension.Equals(".fsx", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".fsi", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".dll", StringComparison.OrdinalIgnoreCase))
                throw new ThemeException(
                    $"A theme may not contain executable build input '{Path.GetRelativePath(rootFull, file)}'.");
        }

        var manifestPath = Path.Combine(rootFull, ManifestName);
        if (!File.Exists(manifestPath))
            throw new ThemeException($"Theme manifest not found: '{manifestPath}'.");

        TomlTable model;
        try
        {
            model = Toml.ToModel(File.ReadAllText(manifestPath)) as TomlTable
                ?? throw new ThemeException("Theme manifest is empty.");
        }
        catch (Exception ex) when (ex is not ThemeException)
        {
            throw new ThemeException($"Cannot parse '{manifestPath}': {ex.Message}", ex);
        }

        if (model.TryGetValue("format", out var formatValue) is false || formatValue is not long format)
            throw new ThemeException("Theme manifest requires an integer 'format'.");
        if (format != SupportedFormat)
            throw new ThemeException(
                $"Theme format {format} is not supported; this Zest reads format {SupportedFormat}.");

        if (model.TryGetValue("theme", out var themeValue) is false || themeValue is not TomlTable theme)
            throw new ThemeException("Theme manifest requires a [theme] table.");

        var name = RequiredString(theme, "name", "theme.name");
        var version = RequiredString(theme, "version", "theme.version");
        if (!NamePattern.IsMatch(name))
            throw new ThemeException(
                $"Theme name '{name}' must contain only lowercase letters, digits and hyphens.");

        var defaults = new TomlTable();
        if (model.TryGetValue("defaults", out var defaultsValue))
        {
            defaults = defaultsValue as TomlTable
                ?? throw new ThemeException("'defaults' must be a table.");
            ValidateDefaults(defaults);
        }

        RejectUnknownManifestKeys(model);
        return new ThemePackage(name, version, rootFull, defaults);
    }

    private static void RejectUnknownManifestKeys(TomlTable model)
    {
        foreach (var key in model.Keys)
        {
            if (key is not ("format" or "theme" or "defaults"))
                throw new ThemeException($"Unknown theme manifest key '{key}'.");
        }
    }

    private static void EnsureNoLinks(string root)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories))
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new ThemeException($"A theme may not contain links or reparse points: '{entry}'.");
        }
    }

    /// <summary>
    /// Defaults are deliberately narrower than site configuration. They can
    /// choose how the site looks, but not where it is read from, written to,
    /// served, cached or hooked into.
    /// </summary>
    public static void ValidateDefaults(TomlTable defaults)
    {
        foreach (var key in defaults.Keys)
        {
            switch (key)
            {
                case "site":
                    var site = defaults[key] as TomlTable
                        ?? throw new ThemeException("Theme defaults.site must be a table.");
                    foreach (var siteKey in site.Keys)
                        if (!SiteDefaults.Contains(siteKey))
                            throw new ThemeException(
                                $"Theme setting 'site.{siteKey}' is not allowed. " +
                                $"A theme may only default {string.Join(", ", SiteDefaults.Select(k => "site." + k))}.");
                    break;

                case "taxonomies":
                case "defaults":
                    if (defaults[key] is not TomlTableArray)
                        throw new ThemeException($"Theme defaults.{key} must be an array of tables.");
                    break;

                case "menu":
                case "params":
                    if (defaults[key] is not TomlTable)
                        throw new ThemeException($"Theme defaults.{key} must be a table.");
                    break;

                default:
                    throw new ThemeException(
                        $"Theme setting '{key}' is not allowed. A theme cannot change build behaviour.");
            }
        }
    }

    private static string RequiredString(TomlTable table, string key, string displayName)
    {
        if (table.TryGetValue(key, out var value) is false || value is not string text ||
            string.IsNullOrWhiteSpace(text))
            throw new ThemeException($"Theme manifest requires a non-empty '{displayName}'.");
        return text.Trim();
    }
}

public sealed class ThemeException(string message, Exception? inner = null) : Exception(message, inner);

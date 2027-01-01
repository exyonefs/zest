using Zest.Cli.Runtime;
using Zest.Cli.Theme;

namespace Zest.Cli.Command;

/// <summary>
/// Manages themes vendored into the current site. Adding copies a validated
/// package into <c>_themes/&lt;name&gt;</c>; selecting it remains an explicit
/// <c>theme</c> setting in <c>_config.toml</c>.
/// </summary>
public static class ThemeCommand
{
    public static int Execute(string[] args)
    {
        if (args.Length < 2 || args[1] is "--help" or "-h")
        {
            CliParser.PrintCommandHelp("theme");
            return 0;
        }

        try
        {
            switch (args[1].ToLowerInvariant())
            {
                case "add":
                    return Add(args[2..]);
                case "remove":
                    return Remove(args[2..]);
                case "list":
                    return List();
                default:
                    LogWriter.WriteError($"  Unknown theme command: '{args[1]}'");
                    return 1;
            }
        }
        catch (ThemeException ex)
        {
            LogWriter.WriteError($"  Theme error: {ex.Message}");
            return 1;
        }
    }

    private static int Add(string[] args)
    {
        string? source = null;
        var replace = false;
        foreach (var arg in args)
        {
            if (arg == "--replace") replace = true;
            else if (arg.StartsWith('-'))
            {
                LogWriter.WriteError($"  Unknown option: {arg}");
                return 1;
            }
            else if (source is null) source = arg;
            else
            {
                LogWriter.WriteError($"  Unexpected argument: {arg}");
                return 1;
            }
        }

        if (source is null)
        {
            LogWriter.WriteError("  Usage: zest theme add <directory|archive.zip> [--replace]");
            return 1;
        }

        var target = ThemeInstaller.Add(Directory.GetCurrentDirectory(), source, replace);
        var package = ThemePackage.Read(target);
        Console.WriteLine($"  Installed theme {package.Name} {package.Version} at {target}");
        return 0;
    }

    private static int Remove(string[] args)
    {
        if (args.Length != 1)
        {
            LogWriter.WriteError("  Usage: zest theme remove <name>");
            return 1;
        }

        var target = ThemeInstaller.Remove(Directory.GetCurrentDirectory(), args[0]);
        Console.WriteLine($"  Removed theme at {target}");
        return 0;
    }

    private static int List()
    {
        var packages = ThemeInstaller.List(Directory.GetCurrentDirectory());
        if (packages.Count == 0)
        {
            Console.WriteLine("  No themes installed.");
            return 0;
        }

        foreach (var package in packages)
            Console.WriteLine($"  {package.Name} {package.Version}  {package.Root}");
        return 0;
    }
}

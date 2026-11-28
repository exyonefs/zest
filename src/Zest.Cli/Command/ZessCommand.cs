using System;
using System.IO;
using Zest.Cli.Runtime;
using Zest.Compiler.Zess;

namespace Zest.Cli.Command;

/// <summary>
/// Standalone Zess compiler. Useful for checking a stylesheet without
/// building a whole site: <c>zest zess input.zess -o output.css --map</c>.
/// </summary>
internal static class ZessCommand
{
    public static int Execute(string[] args)
    {
        string? input = null;
        string? output = null;
        var withMap = false;

        for (var i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "-o" or "--output":
                    if (i + 1 >= args.Length)
                        throw new ArgumentException("--output requires a value");
                    output = args[++i];
                    break;
                case "--map":
                    withMap = true;
                    break;
                default:
                    if (args[i].StartsWith('-'))
                        throw new ArgumentException($"Unknown option: {args[i]}");
                    if (input != null)
                        throw new ArgumentException($"Unexpected argument: {args[i]}");
                    input = args[i];
                    break;
            }
        }

        if (input == null)
            throw new ArgumentException("Usage: zest zess <input.zess> [-o output.css] [--map]");
        if (!File.Exists(input))
            throw new FileNotFoundException($"Zess source not found: {input}");

        var source = File.ReadAllText(input);
        var target = output ?? Path.ChangeExtension(input, ".css");
        string css;

        if (withMap)
        {
            var compiled = global::Zest.Compiler.Zess.Zess.processTextWithMap(Path.GetFileName(input), source);
            css = compiled.Item1;
            var mapPath = target + ".map";
            File.WriteAllText(mapPath, compiled.Item2);
            LogWriter.Info("Zess", $"Source map written to {mapPath}");
        }
        else
        {
            css = global::Zest.Compiler.Zess.Zess.processText(source);
        }

        var dir = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(target, css);
        LogWriter.Info("Zess", $"Compiled {input} -> {target}");
        return 0;
    }
}

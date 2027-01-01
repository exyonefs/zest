using Tomlyn.Model;

namespace Zest.Cli.Theme;

/// <summary>
/// Builds the configuration tree the build parses. Tables merge so a project
/// can change one parameter without repeating the theme's other parameters;
/// scalars and arrays replace as a whole so clearing a list is possible and
/// cannot be mistaken for "not set".
/// </summary>
public static class ThemeConfigMerger
{
    public static TomlTable Merge(TomlTable themeDefaults, TomlTable project)
    {
        var result = CloneTable(themeDefaults);
        Apply(result, project);
        return result;
    }

    private static void Apply(TomlTable target, TomlTable source)
    {
        foreach (var (key, value) in source)
        {
            if (value is TomlTable sourceTable &&
                target.TryGetValue(key, out var existing) && existing is TomlTable targetTable)
            {
                Apply(targetTable, sourceTable);
            }
            else
            {
                target[key] = Clone(value);
            }
        }
    }

    private static TomlTable CloneTable(TomlTable table)
    {
        var clone = new TomlTable();
        foreach (var (key, value) in table)
            clone[key] = Clone(value);
        return clone;
    }

    private static object Clone(object? value) => value switch
    {
        TomlTable table => CloneTable(table),
        TomlTableArray tables => CloneArray(tables),
        TomlArray array => CloneArray(array),
        _ => value!
    };

    private static TomlTableArray CloneArray(TomlTableArray source)
    {
        var clone = new TomlTableArray();
        foreach (var table in source)
            clone.Add(CloneTable(table));
        return clone;
    }

    private static TomlArray CloneArray(TomlArray source)
    {
        var clone = new TomlArray();
        foreach (var value in source)
            clone.Add(Clone(value));
        return clone;
    }
}

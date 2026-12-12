namespace Zest.Zeta

open System
open System.IO

/// Path helpers for resolving include/extends references.
module ZetaPaths =

    /// Resolve a template-relative path against the working directory and
    /// reject paths that escape it (path-traversal guard for include/extends).
    /// A leading '/' or '\' means "site-root-relative" in template syntax, so
    /// it resolves against the working directory rather than the drive root.
    let resolveWithinRoot (path: string) : Result<string, string> =
        let cwd = Directory.GetCurrentDirectory()
        let root = Path.GetFullPath(cwd)
        let trimmed = path.Trim().TrimStart('/', '\\')
        let full = Path.GetFullPath(Path.Combine(cwd, trimmed))
        if full.Equals(root, StringComparison.OrdinalIgnoreCase)
           || full.StartsWith(root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar.ToString(),
                              StringComparison.OrdinalIgnoreCase) then
            Ok full
        else
            Error(sprintf "Template path escapes the site root: %s" path)

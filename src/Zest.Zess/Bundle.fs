namespace Zest.Zess

open System
open System.IO
open System.Threading
open System.Threading.Tasks

/// Batch compilation for a directory tree of `.zess` stylesheets.
///
/// This is a convenience layer over `Zess.processFileTo` for hosts that keep
/// their sources in one directory and want the CSS beside the output tree.
/// It is deliberately independent of any output layout: relative paths are
/// preserved and only the extension changes.
module Bundle =

    /// Compile every `.zess` file under `sourceRoot` into `outputRoot`,
    /// preserving the relative directory structure and replacing `.zess`
    /// with `.css`. Partial stylesheets (`_name.zess`) are skipped because
    /// they only exist to be inlined by `@use`.
    ///
    /// The compilation cache is loaded from `outputRoot/.zess-cache.log`
    /// before and persisted after the run, so unchanged files are not
    /// recompiled across process restarts. A file that fails to compile is
    /// reported to stderr and does not abort the rest of the batch.
    ///
    /// Returns the number of stylesheets compiled.
    let compileDirectory (sourceRoot: string) (outputRoot: string) : int =
        if not (Directory.Exists sourceRoot) then 0
        else
            let files =
                Directory.GetFiles(sourceRoot, "*.zess", SearchOption.AllDirectories)
                |> Array.filter (fun file ->
                    not (Path.GetFileName(file).StartsWith("_", StringComparison.Ordinal)))
            if files.Length = 0 then 0
            else
                Directory.CreateDirectory(outputRoot) |> ignore
                let cacheFile = Path.Combine(outputRoot, ".zess-cache.log")
                CompilationCache.load cacheFile
                let mutable count = 0
                Parallel.ForEach(files, fun file ->
                    try
                        let relative = Path.GetRelativePath(sourceRoot, file)
                        let target = Path.Combine(outputRoot, Path.ChangeExtension(relative, ".css"))
                        Zess.processFileTo file target |> ignore
                        Interlocked.Increment(&count) |> ignore
                    with ex ->
                        eprintfn "[Zess ERROR] '%s': %s" file ex.Message) |> ignore
                CompilationCache.save cacheFile
                count

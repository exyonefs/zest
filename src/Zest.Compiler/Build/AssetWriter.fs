namespace Zest.Compiler.Build
open Zest.Compiler.Model
open System
open System.Collections.Concurrent
open System.Collections.Generic
open System.IO
open System.Threading.Tasks
open Zest.Zess

/// Asset (assets/) copying and Zess compilation — fully parallelized.
module AssetWriter =

    /// Copy assets/ to the output directory, compiling .zess to .css on the way.
    let internal copyAssetsWith (force: bool) (projectRoot: string) (outputDir: string) =
        let src = Path.Combine(projectRoot, "assets")
        if not (Directory.Exists src) then 0
        else
            let dst = Path.Combine(outputDir, "assets")
            Directory.CreateDirectory(dst) |> ignore
            // A stylesheet compiles to CSS that depends on the files it `@use`s,
            // so the compile cache has to survive between runs. Keep it beside
            // the build cache, not in the published output tree.
            let cssCacheFile = Path.Combine(projectRoot, ".zest", "cache", "v1", "zess.log")
            CompilationCache.load cssCacheFile
            let createdDirs = ConcurrentDictionary<string, byte>()
            let ensureDir (target: string) =
                let dir = Path.GetDirectoryName(target)
                if dir <> null then
                    createdDirs.GetOrAdd(dir, fun _ ->
                        Directory.CreateDirectory(dir) |> ignore
                        1uy) |> ignore
            let mutable n = 0
            // Single file system traversal, parallel processing.
            // Directory.GetFiles(AllDirectories) throws on an unreadable
            // sub-directory (and would follow symlinks out of the tree), which
            // would abort the whole asset copy. Walk manually, skipping
            // reparse points and swallowing per-directory failures.
            let enumerateFiles (root: string) =
                let results = ResizeArray<string>()
                let rec walk (dir: string) =
                    try
                        for f in Directory.EnumerateFiles dir do
                            let info = FileInfo f
                            if not (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) then
                                results.Add f
                    with _ -> ()
                    try
                        for d in Directory.EnumerateDirectories dir do
                            let info = DirectoryInfo d
                            if not (info.Attributes.HasFlag(FileAttributes.ReparsePoint)) then walk d
                    with _ -> ()
                walk root
                results.ToArray()
            let files = enumerateFiles src
            Parallel.ForEach(files, fun (file: string) ->
                let ext = Path.GetExtension(file).ToLowerInvariant()
                // `_name.zess` is a partial: it reaches the output only inlined
                // into the entry sheet that imports it with `@use`. Skipping it
                // keeps `_name.css` out of the published assets.
                let isPartial = ext = FileTypes.Zess && FileTypes.isZessPartial file
                if not isPartial then
                    let rel = Path.GetRelativePath(src, file)
                    let srcLastWrite = File.GetLastWriteTimeUtc(file)
                    if ext = FileTypes.Zess then
                        let target = Path.Combine(dst, Path.ChangeExtension(rel, FileTypes.Css))
                        ensureDir target
                        let stale =
                            force
                            || not (File.Exists target)
                            || srcLastWrite > File.GetLastWriteTimeUtc(target)
                            || CompilationCache.dependenciesChanged file
                        if stale then
                            Zess.processFileTo file target |> ignore
                    else
                        let target = Path.Combine(dst, rel)
                        ensureDir target
                        if force || not (File.Exists target) || srcLastWrite > File.GetLastWriteTimeUtc(target) then
                            try File.Copy(file, target, overwrite = true)
                            with ex -> eprintfn "[Zest] WARN: failed to copy asset '%s': %s" file ex.Message
                    System.Threading.Interlocked.Increment(&n) |> ignore) |> ignore
            // Persist the dependency timestamps so the next run can tell a
            // changed partial from an untouched one.
            CompilationCache.save cssCacheFile
            n

    let internal copyAssets (projectRoot: string) (outputDir: string) =
        copyAssetsWith false projectRoot outputDir

    /// Compile the effective assets tree. Theme and project sources are first
    /// combined in a temporary source view so an overridden project Zess
    /// module is also what a theme stylesheet imports. Ownership of a final
    /// output path is decided before that view is built: a project main.css
    /// removes a theme main.zess even though their source names differ.
    let internal copyLayeredAssets (projectRoot: string) (themeRoot: string) (outputDir: string) =
        let projectAssets = Path.Combine(projectRoot, "assets")
        let themeAssets = Path.Combine(themeRoot, "assets")
        if not (Directory.Exists projectAssets) && not (Directory.Exists themeAssets) then 0
        else
            let outputRelative (root: string) (file: string) =
                let rel = Path.GetRelativePath(root, file)
                if Path.GetExtension(rel).Equals(FileTypes.Zess, StringComparison.OrdinalIgnoreCase) then
                    Path.ChangeExtension(rel, FileTypes.Css)
                else rel
            let filesIn root =
                if Directory.Exists root then
                    Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                    |> Seq.sortBy id
                    |> Seq.toArray
                else [||]
            let projectFiles = filesIn projectAssets
            let projectOutputs =
                projectFiles
                |> Seq.filter (fun f ->
                    not (Path.GetExtension(f).Equals(FileTypes.Zess, StringComparison.OrdinalIgnoreCase)
                         && FileTypes.isZessPartial f))
                |> Seq.map (fun f -> Path.GetFullPath(Path.Combine(outputDir, "assets", outputRelative projectAssets f)))
                |> HashSet<string>
            let stageRoot = Path.Combine(projectRoot, ".zest", "tmp", "assets-" + Guid.NewGuid().ToString("N"))
            let stageAssets = Path.Combine(stageRoot, "assets")
            try
                Directory.CreateDirectory(stageAssets) |> ignore
                let chosen = Dictionary<string, string>(StringComparer.Ordinal)
                let includeLayer (root: string) (files: string[]) (isTheme: bool) =
                    for file in files do
                        let rel = Path.GetRelativePath(root, file)
                        let isPartial =
                            Path.GetExtension(file).Equals(FileTypes.Zess, StringComparison.OrdinalIgnoreCase)
                            && FileTypes.isZessPartial file
                        let shadowed =
                            isTheme && not isPartial
                            && projectOutputs.Contains(Path.GetFullPath(Path.Combine(outputDir, "assets", outputRelative root file)))
                        if not shadowed then chosen.[rel] <- file
                if Directory.Exists themeAssets then includeLayer themeAssets (filesIn themeAssets) true
                includeLayer projectAssets projectFiles false
                for kv in chosen do
                    let target = Path.Combine(stageAssets, kv.Key)
                    Directory.CreateDirectory(Path.GetDirectoryName target) |> ignore
                    File.Copy(kv.Value, target, overwrite = true)
                copyAssetsWith true stageRoot outputDir
            finally
                try if Directory.Exists stageRoot then Directory.Delete(stageRoot, recursive = true) with _ -> ()


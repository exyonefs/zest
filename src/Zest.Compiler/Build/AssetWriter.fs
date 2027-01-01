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
    let internal copyAssetsWithCache (force: bool) (projectRoot: string) (cacheRoot: string) (outputDir: string) =
        let src = Path.Combine(projectRoot, "assets")
        if not (Directory.Exists src) then 0
        else
            let dst = Path.Combine(outputDir, "assets")
            Directory.CreateDirectory(dst) |> ignore
            let createdDirs = ConcurrentDictionary<string, byte>()
            let ensureDir (target: string) =
                let dir = Path.GetDirectoryName(target)
                if dir <> null then
                    createdDirs.GetOrAdd(dir, fun _ ->
                        Directory.CreateDirectory(dir) |> ignore
                        1uy) |> ignore
            let n = ref 0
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
            let isZess (file: string) =
                Path.GetExtension(file).Equals(FileTypes.Zess, StringComparison.OrdinalIgnoreCase)
            let isPartial (file: string) =
                isZess file && FileTypes.isZessPartial file
            let zessEntries =
                files
                |> Array.filter (fun f -> isZess f && not (isPartial f))
            let plainAssets = files |> Array.filter (fun f -> not (isZess f))

            // Non-Zess assets keep their byte-identical copy path. Zess entries
            // go through the bundling engine so @use/@bundle, content hashing
            // and the persistent artifact cache apply to real site builds too.
            Parallel.ForEach(plainAssets, fun (file: string) ->
                let rel = Path.GetRelativePath(src, file)
                let target = Path.Combine(dst, rel)
                ensureDir target
                let srcLastWrite = File.GetLastWriteTimeUtc(file)
                if force || not (File.Exists(target)) || srcLastWrite > File.GetLastWriteTimeUtc(target) then
                    try File.Copy(file, target, overwrite = true)
                    with ex -> eprintfn "[Zest] WARN: failed to copy asset '%s': %s" file ex.Message
                System.Threading.Interlocked.Increment(n) |> ignore) |> ignore

            if zessEntries.Length > 0 then
                let options = {
                    ZessBuildOptions.Create(src) with
                        CacheDirectory = Some(Path.Combine(cacheRoot, ".zest", "cache", "v2", "zess"))
                        MaxDegreeOfParallelism = Environment.ProcessorCount
                }
                let result = (ZessBuilder options).BuildTo(zessEntries, dst)
                for diagnostic in result.Diagnostics do
                    if diagnostic.Severity = ZessSeverity.Failure then
                        eprintfn "[Zess %s] %s:%d %s" diagnostic.Code diagnostic.File diagnostic.Line diagnostic.Message
                n.Value <- n.Value + result.Outputs.Length
            n.Value

    let internal copyAssetsWith (force: bool) (projectRoot: string) (outputDir: string) =
        copyAssetsWithCache force projectRoot projectRoot outputDir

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
                copyAssetsWithCache true stageRoot projectRoot outputDir
            finally
                try if Directory.Exists stageRoot then Directory.Delete(stageRoot, recursive = true) with _ -> ()


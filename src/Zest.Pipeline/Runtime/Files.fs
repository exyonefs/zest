namespace Zest.Pipeline

open System
open System.IO
open System.Text

/// Rooted file helpers used by pipeline stages. Every function takes its root
/// explicitly, so the library never relies on the process's current directory
/// or on a particular site generator's layout.
module Files =

    let private resolve (root: string) (path: string) =
        if Path.IsPathRooted path then Path.GetFullPath path
        else Path.GetFullPath(Path.Combine(root, path))

    /// Read a UTF-8 text file whose relative path resolves under `root`.
    let readFile (root: string) (path: string) : string =
        File.ReadAllText(resolve root path)

    /// True when the resolved path is an existing file or directory.
    let exists (root: string) (path: string) : bool =
        let full = resolve root path
        File.Exists full || Directory.Exists full

    /// Recursively list files under `path`, as sorted forward-slash paths
    /// relative to that directory.
    let listFiles (root: string) (path: string) : string list =
        let full = resolve root path
        if not (Directory.Exists full) then []
        else
            Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories)
            |> Seq.map (fun file -> Path.GetRelativePath(full, file).Replace('\\', '/'))
            |> Seq.sort
            |> Seq.toList

    /// Total byte size of a file, or of every file below a directory. A
    /// missing path reports zero so callers can report incomplete output
    /// without a separate existence check.
    let sizeOf (root: string) (path: string) : int64 =
        let full = resolve root path
        if File.Exists full then (FileInfo full).Length
        elif Directory.Exists full then
            Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories)
            |> Seq.sumBy (fun file -> (FileInfo file).Length)
        else 0L

    /// Write UTF-8 text under `root`. The resolved target must be strictly
    /// inside the root; this is the boundary that prevents a stage from
    /// editing project sources or files elsewhere on disk.
    let writeFile (root: string) (path: string) (content: string) : unit =
        let outRoot = Path.GetFullPath root
        let full = resolve outRoot path
        let prefix = outRoot.TrimEnd(Path.DirectorySeparatorChar) + string Path.DirectorySeparatorChar
        if not (full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) then
            failwithf "A pipeline write must stay inside its root (%s); refused: %s" outRoot full
        let dir = Path.GetDirectoryName full
        if not (String.IsNullOrEmpty dir) then Directory.CreateDirectory dir |> ignore
        File.WriteAllText(full, content, UTF8Encoding(false))

    /// Apply `transform` to every file with the given extension under `root`.
    /// Files whose text is unchanged are not written, so a no-op transform
    /// preserves modification times.
    let rewriteFiles (root: string) (extension: string) (transform: string -> string) : unit =
        let outRoot = Path.GetFullPath root
        let ext = if extension.StartsWith "." then extension else "." + extension
        if Directory.Exists outRoot then
            for file in Directory.EnumerateFiles(outRoot, "*", SearchOption.AllDirectories) do
                if Path.GetExtension(file).Equals(ext, StringComparison.OrdinalIgnoreCase) then
                    let text = File.ReadAllText file
                    let updated = transform text
                    if updated <> text then File.WriteAllText(file, updated, UTF8Encoding(false))

namespace Zest.Zess

open System
open System.IO
open System.Text
open System.Text.RegularExpressions

/// Small, dependency-free path glob used by @bundle. Matching happens on
/// slash-normalised paths relative to the file containing the directive.
module ZessGlob =

    let private normalise (path: string) =
        let p = path.Replace('\\', '/')
        if p.StartsWith("./", StringComparison.Ordinal) then p.Substring(2) else p

    let private patternRegex (pattern: string) =
        let p = normalise pattern
        let sb = StringBuilder("^")
        let mutable i = 0
        while i < p.Length do
            match p.[i] with
            | '*' when i + 1 < p.Length && p.[i + 1] = '*' ->
                i <- i + 2
                if i < p.Length && p.[i] = '/' then
                    sb.Append("(?:.*/)?") |> ignore
                    i <- i + 1
                else
                    sb.Append(".*") |> ignore
            | '*' ->
                sb.Append("[^/]*") |> ignore
                i <- i + 1
            | '?' ->
                sb.Append("[^/]") |> ignore
                i <- i + 1
            | '[' ->
                let close = p.IndexOf(']', i + 1)
                if close > i then
                    sb.Append(p.Substring(i, close - i + 1)) |> ignore
                    i <- close + 1
                else
                    sb.Append("\\[") |> ignore
                    i <- i + 1
            | c ->
                sb.Append(Regex.Escape(string c)) |> ignore
                i <- i + 1
        sb.Append("$") |> ignore
        Regex(sb.ToString(), RegexOptions.CultureInvariant)

    let isMatch (pattern: string) (path: string) =
        (patternRegex pattern).IsMatch(normalise path)

    let private hasWildcard (pattern: string) =
        pattern.IndexOfAny([| '*'; '?'; '[' |]) >= 0

    /// Enumerate regular files below baseDirectory matching pattern. Results
    /// are ordered by the normalised relative path so filesystem order never
    /// leaks into CSS order.
    let expand (baseDirectory: string) (pattern: string) : string list =
        let relativePattern = normalise pattern
        if not (hasWildcard relativePattern) then
            let full = Path.GetFullPath(Path.Combine(baseDirectory, relativePattern))
            if File.Exists full then [ full ] else []
        else
            let firstWild = relativePattern.IndexOfAny([| '*'; '?'; '[' |])
            let prefix = relativePattern.Substring(0, firstWild)
            let slash = prefix.LastIndexOf('/')
            let searchRelative = if slash >= 0 then prefix.Substring(0, slash) else ""
            let searchRoot = Path.GetFullPath(Path.Combine(baseDirectory, searchRelative))
            if not (Directory.Exists searchRoot) then []
            else
                let options =
                    EnumerationOptions(
                        RecurseSubdirectories = true,
                        IgnoreInaccessible = true,
                        AttributesToSkip = FileAttributes.ReparsePoint)
                Directory.EnumerateFiles(searchRoot, "*", options)
                |> Seq.choose (fun file ->
                    let rel = Path.GetRelativePath(baseDirectory, file).Replace('\\', '/')
                    if isMatch relativePattern rel then Some(rel, file) else None)
                |> Seq.sortBy fst
                |> Seq.map snd
                |> Seq.toList

namespace Zest.Compiler.Zess
open System
open System.Collections.Generic
open System.Text.RegularExpressions

// ============================================================
// Zess Parser — Main entry point
// ============================================================

module Parser =

    open CoreParser
    open System.Collections.Concurrent

    /// Parse result cache for improved performance.
    /// Maps from source hash + mode to parsed AST nodes.
    let private parseCache = ConcurrentDictionary<string, ZessNode list>()
    let private maxCacheEntries = 2048
    
    /// Simple hash function for cache keys.
    let private hashSource (source: string) : string =
        if String.IsNullOrWhiteSpace source then ""
        else
            use sha1 = System.Security.Cryptography.SHA1.Create()
            let bytes = System.Text.Encoding.UTF8.GetBytes(source)
            let hashBytes = sha1.ComputeHash(bytes)
            System.BitConverter.ToString(hashBytes).Replace("-", "").ToLowerInvariant()

    /// Mode-dispatched parse of pre-split lines, without caching or error
    /// handling. Shared by `parse` and by the Engine pipeline (imports and
    /// user content), which need the same mode detection without the result
    /// cache or the global error-bag lifecycle.
    let parseLines (lines: string array) (vars: IDictionary<string, string>) : ZessNode list =
        match detectMode lines with
        | BraceMode ->
            let res, _ = BraceParser.parseBraceBlock 0 lines vars
            res
        | IndentMode ->
            let res, _ = IndentParser.parseIndentBlock 0 lines 0 vars
            res
        | BracketMode ->
            // F#-style bracket syntax: `[ ... ]` blocks (F# list literals).
            // Convert block brackets to `{}` then reuse the brace parser.
            let res, _ = BraceParser.parseBraceBlock 0 (toBraceLines lines) vars
            res

    /// Strip comments, split into lines, extract variables, then parse.
    /// Returns the AST and the extracted variable dictionary — callers that
    /// merge variable scopes (e.g. @use imports) need both.
    let parseSource (source: string) : ZessNode list * IDictionary<string, string> =
        let cleaned = stripComments source
        let lines = cleaned.Split('\n') |> Array.map (fun l -> l.TrimEnd('\r'))
        let vars = extractVars lines
        parseLines lines vars, vars

    /// Parses Zess source text into an abstract syntax tree (AST).
    /// Supports three syntax modes automatically detected from the source:
    /// - BraceMode: CSS/SCSS-style with braces {}
    /// - IndentMode: Python-style with indentation
    /// - BracketMode: F#-style with brackets []
    /// Returns a list of ZessNode representing the parsed structure.
    /// Uses caching to avoid re-parsing identical sources.
    let parse (source: string) : ZessNode list =
        if String.IsNullOrWhiteSpace source then []
        else
            let sourceHash = hashSource source
            // Try to get from cache
            match parseCache.TryGetValue(sourceHash) with
            | true, cachedResult -> cachedResult
            | false, _ ->
                clearErrors()
                let result = fst (parseSource source)
                // Only clean parses are cached: a cached result would hide
                // diagnostics on the next call, which never re-parses.
                if getErrors().Length = 0 then
                    if parseCache.Count >= maxCacheEntries then parseCache.Clear()
                    parseCache.[sourceHash] <- result
                result

    /// Clears the parse cache. Useful for testing or when memory is a concern.
    let clearCache () = parseCache.Clear()

    /// Returns all parsing errors collected during the last parse operation.
    let getErrors () = CoreParser.getErrors()

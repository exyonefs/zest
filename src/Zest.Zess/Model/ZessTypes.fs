namespace Zest.Zess

open System

/// Severity of a diagnostic produced by the v2 compiler.
type ZessSeverity =
    | Failure
    | Warning
    | Info

/// A source diagnostic with a stable code and an exact source range.
type ZessDiagnostic = {
    Code: string
    Message: string
    File: string
    Line: int
    Column: int
    Severity: ZessSeverity
}

/// How relative url() values are handled in fragments.
type ZessAssetMode =
    /// Leave URLs exactly as written.
    | Preserve
    /// Resolve relative URLs against the declaring file, rewrite them to a
    /// root-relative path, and let BuildTo copy the referenced files.
    | RootRelative

/// A file referenced by url() in an output.
type ZessAsset = {
    SourcePath: string
    OutputRelative: string
}

/// Options for the bundling compiler. The root confines file resolution; it is
/// deliberately separate from the entry directory so shared partials can live
/// above an entry without exposing the whole filesystem.
type ZessBuildOptions = {
    RootDirectory: string
    CacheDirectory: string option
    SourceMap: bool
    MaxDegreeOfParallelism: int
    AllowEmptyGlobs: bool
    AssetMode: ZessAssetMode
} with
    static member Create(rootDirectory: string) =
        { RootDirectory = IO.Path.GetFullPath rootDirectory
          CacheDirectory = None
          SourceMap = false
          MaxDegreeOfParallelism = Environment.ProcessorCount
          AllowEmptyGlobs = false
          AssetMode = Preserve }

/// One CSS file produced for an entry.
type ZessBuildOutput = {
    EntryPath: string
    LogicalPath: string
    Css: string
    SourceMap: string option
    ContentHash: string
    Layers: string list
    Dependencies: string list
    Assets: ZessAsset list
}

/// Counters used to verify that incremental work was actually skipped.
type ZessWorkStats = {
    FilesRead: int
    FilesParsed: int
    FragmentsCompiled: int
    FragmentsReused: int
    DiskCacheHits: int
    ReadBytes: int64
    WrittenBytes: int64
}

/// Result of compiling one or more entries. A failed entry contributes no
/// output; independent entries in the same call may still succeed.
type ZessBuildResult = {
    Success: bool
    Outputs: ZessBuildOutput list
    Diagnostics: ZessDiagnostic list
    Stats: ZessWorkStats
    Elapsed: TimeSpan
}

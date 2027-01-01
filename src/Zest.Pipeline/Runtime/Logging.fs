namespace Zest.Pipeline

/// Diagnostic output shared by build hooks. The tag identifies which hook
/// emitted a line while the library itself stays unaware of Zest's hook names.
module Logging =

    /// Write one tagged line to standard error.
    let write (tag: string) (message: string) : unit =
        eprintfn "[%s] %s" tag message

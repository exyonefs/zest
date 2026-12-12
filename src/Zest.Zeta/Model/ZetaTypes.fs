namespace Zest.Zeta

// Zeta's public data contracts: the error type every render returns, and the
// filter signature hosts implement to extend the engine. These types are
// deliberately independent of the token representation.

/// <summary>
/// An error raised while tokenizing, evaluating, or rendering a Zeta
/// template.
/// </summary>
type ZetaError =
    /// Evaluation or rendering failed. Carries the source line when known.
    | RuntimeError of message: string * line: int
    /// A template referenced by an include/extends tag was not found.
    | NotFound of name: string
with
    override this.ToString() =
        match this with
        | RuntimeError(msg, line) -> sprintf "[Zeta] %s (line %d)" msg line
        | NotFound(name)          -> sprintf "[Zeta] Template not found: %s" name

/// <summary>
/// A Zeta filter: transforms an incoming value into an output value.
/// </summary>
/// <param name="value">The value produced by the expression preceding the filter.</param>
/// <param name="args">String forms of any filter arguments, in source order.</param>
/// <returns>The transformed value. Returning the input unchanged is the
/// conventional "unknown filter" fallback so a misnamed filter degrades to a
/// passthrough instead of aborting the whole render.</returns>
type ZetaFilter = obj -> string list -> obj

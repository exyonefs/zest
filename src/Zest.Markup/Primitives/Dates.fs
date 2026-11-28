namespace Zest.Markup

open System

// ============================================================
// Dates — Date formatting and URL encoding utilities
// ============================================================
// Thin authoring-facing wrappers over Zest.Compiler.Primitives.DateFormatter. The engine
// formats template and feed dates with the same module, so a date written in
// front matter renders identically inside a page script and inside a layout.
// ============================================================

module Dates =

    /// Format a date string to yyyy-MM-dd.
    let formatDate (dateStr: string) =
        Zest.Compiler.Primitives.DateFormatter.toIsoDate dateStr

    /// Format a date string with a custom format.
    let formatDateCustom (dateStr: string) (fmt: string) =
        Zest.Compiler.Primitives.DateFormatter.format fmt dateStr

    /// Format a date string to ISO 8601.
    let formatDateIso (dateStr: string) =
        Zest.Compiler.Primitives.DateFormatter.toIso8601 dateStr

    /// Format a date string to RFC 2822.
    let formatDateRfc (dateStr: string) =
        Zest.Compiler.Primitives.DateFormatter.toRfc2822 dateStr

    /// Add days to a date string.
    let dateAddDays (dateStr: string) (days: int) =
        match Zest.Compiler.Primitives.DateFormatter.tryParse dateStr with
        | Some d -> d.AddDays(float days).ToString("yyyy-MM-dd")
        | None -> dateStr

    /// Compute difference in days between two date strings.
    let dateDiff (date1: string) (date2: string) =
        match Zest.Compiler.Primitives.DateFormatter.tryParse date1, Zest.Compiler.Primitives.DateFormatter.tryParse date2 with
        | Some d1, Some d2 -> int (d2 - d1).TotalDays
        | _ -> 0

    /// Current date as yyyy-MM-dd.
    let now () = DateTime.Now.ToString("yyyy-MM-dd")

    /// Current year as string.
    let currentYear () = DateTime.Now.Year.ToString()

    /// URL-encode a string.
    let urlEncode (s: string) = Zest.Compiler.Primitives.DateFormatter.urlEncode s

    /// URL-decode a string.
    let urlDecode (s: string) = Zest.Compiler.Primitives.DateFormatter.urlDecode s

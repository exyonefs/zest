namespace Zest.Djot.Primitives

open System
open System.Text.RegularExpressions

/// Lua-compatible string scanning.
///
/// The reference implementation is written against Lua's byte-oriented
/// pattern matcher, where `%s`, `%a`, `%d`, `%p`, `%l` and `%u` are ASCII
/// classes and positions are 1-based inclusive indices. This module keeps the
/// same character classes and inclusive ranges, but uses 0-based indices so
/// the port can index .NET strings directly.
///
/// Anchoring: a Lua pattern beginning with `^` anchors at the *init*
/// position, while .NET's `^` anchors at the start of the string. Every
/// anchored pattern is therefore compiled with `\G` and matched with
/// `Match(input, startAt)`, which anchors at `startAt`.
module internal Scan =

    let inline isSpace (c: char) =
        c = ' ' || c = '\t' || c = '\n' || c = '\r' || c = '\011' || c = '\012'

    let inline isPunct (c: char) =
        (c >= '!' && c <= '/')
        || (c >= ':' && c <= '@')
        || (c >= '[' && c <= '`')
        || (c >= '{' && c <= '~')

    let inline isAlnum (c: char) =
        (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')

    /// Lua `string.sub(s, start, stop)` with 0-based, inclusive indices.
    let sub (s: string) (start: int) (stop: int) =
        if isNull s || start < 0 || stop < start || start >= s.Length then ""
        else
            let e = min stop (s.Length - 1)
            let length = e - start + 1
            if length <= 0 then "" else s.Substring(start, length)

    /// Lua `string.byte(s, i)`, returning -1 past the end.
    let byteAt (s: string) (i: int) =
        if isNull s || i < 0 || i >= s.Length then -1 else int s.[i]

    let charAt (s: string) (i: int) =
        if isNull s || i < 0 || i >= s.Length then '\000' else s.[i]

    /// Compile an anchored (`^`-in-Lua) pattern.
    let anchor (pattern: string) =
        Regex("\\G" + pattern, RegexOptions.CultureInvariant)

    /// Compile an unanchored pattern.
    let compiled (pattern: string) =
        Regex(pattern, RegexOptions.CultureInvariant)

    /// Match `re` exactly at `pos`.
    let matchAt (re: Regex) (s: string) (pos: int) : Match option =
        if isNull s || pos < 0 || pos > s.Length then None
        else
            let m = re.Match(s, pos)
            if m.Success && m.Index = pos then Some m else None

    /// Find the first match at or after `pos`.
    let findFrom (re: Regex) (s: string) (pos: int) : Match option =
        if isNull s || pos < 0 || pos > s.Length then None
        else
            let m = re.Match(s, pos)
            if m.Success then Some m else None

    /// Inclusive end index of a match (Lua's second return value).
    let lastIndex (m: Match) = m.Index + m.Length - 1

    /// Replace an ASCII-class Lua `%p` removal (`s:gsub("%p", "")`).
    let stripPunctuation (s: string) =
        s |> String.filter (isPunct >> not)

    /// Lua `string.format("%q")` for the value shapes the AST printer emits.
    let quote (s: string) =
        if isNull s then "nil"
        else
            let sb = Text.StringBuilder("\"")
            for c in s do
                match c with
                | '"' -> sb.Append("\\\"") |> ignore
                | '\\' -> sb.Append("\\\\") |> ignore
                | '\n' -> sb.Append("\\\n") |> ignore
                | '\r' -> sb.Append("\\r") |> ignore
                | c when c < ' ' -> sb.AppendFormat("\\{0:D3}", int c) |> ignore
                | c -> sb.Append(c) |> ignore
            sb.Append('"') |> ignore
            sb.ToString()

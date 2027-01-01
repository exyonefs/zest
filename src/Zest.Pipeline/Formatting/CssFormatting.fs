namespace Zest.Pipeline

open System
open System.Text

/// Single-pass CSS compression and pretty-printing. The scanners protect
/// strings, url() payloads and custom-property values, so punctuation inside
/// them is never rewritten.
module internal CssFormatting =

    let private isWhitespace (c: char) =
        c = ' ' || c = '\t' || c = '\r' || c = '\n' || c = '\f'

    let private isIdentChar (c: char) =
        Char.IsLetterOrDigit c || c = '_' || c = '-' || int c >= 128

    let private endsWithUrl (sb: StringBuilder) =
        let n = sb.Length
        if n < 3 then false
        elif not (Char.ToLowerInvariant sb.[n - 3] = 'u' &&
                  Char.ToLowerInvariant sb.[n - 2] = 'r' &&
                  Char.ToLowerInvariant sb.[n - 1] = 'l') then false
        else n = 3 || not (isIdentChar sb.[n - 4])

    /// Copy a quoted string starting at `start`; returns the index after the
    /// closing quote (or input length for an unterminated literal).
    let private copyString (text: string) (sb: StringBuilder) (start: int) =
        let quote = text.[start]
        sb.Append quote |> ignore
        let mutable i = start + 1
        let mutable closed = false
        while i < text.Length && not closed do
            let c = text.[i]
            sb.Append c |> ignore
            if c = '\\' && i + 1 < text.Length then
                sb.Append text.[i + 1] |> ignore
                i <- i + 2
            else
                if c = quote then closed <- true
                i <- i + 1
        i

    /// Copy an unquoted url(...) payload verbatim until its matching close
    /// parenthesis. Nested parentheses and escaped characters are balanced.
    let private copyUrlPayload (text: string) (sb: StringBuilder) (openParen: int) =
        let mutable i = openParen
        let mutable depth = 0
        let mutable quote = '\000'
        let mutable done_ = false
        while i < text.Length && not done_ do
            let c = text.[i]
            sb.Append c |> ignore
            if quote <> '\000' then
                if c = '\\' && i + 1 < text.Length then
                    sb.Append text.[i + 1] |> ignore
                    i <- i + 1
                elif c = quote then quote <- '\000'
            elif c = '"' || c = '\'' then quote <- c
            elif c = '(' then depth <- depth + 1
            elif c = ')' then
                depth <- depth - 1
                if depth = 0 then done_ <- true
            i <- i + 1
        i

    let private needsSpaceOutsideCustom (prev: char) (next: char) (parenDepth: int) =
        if prev = '\000' || next = '\000' then false
        elif prev = '{' || prev = '}' || prev = ';' || prev = ',' then false
        elif next = '}' || next = ';' || next = ',' then false
        elif prev = '(' || next = ')' then false
        elif prev = ':' then false
        elif parenDepth = 0 && (prev = '>' || next = '>' || prev = '+' || next = '+' || prev = '~' || next = '~') then false
        else true

    /// Single-pass CSS minifier. Only whitespace that is a separator is kept;
    /// strings, url() bodies and custom properties are copied with their token
    /// structure intact.
    let minify (css: string) : string =
        if String.IsNullOrEmpty css then ""
        else
            let sb = StringBuilder(css.Length)
            let mutable i = 0
            let mutable pendingSpace = false
            let mutable parenDepth = 0
            let mutable atDeclarationStart = true
            let mutable inCustom = false
            let mutable customBrace = 0
            let mutable customBracket = 0
            let mutable customParen = 0

            let lastChar () = if sb.Length = 0 then '\000' else sb.[sb.Length - 1]

            let appendSpaceIfNeeded (next: char) (customMode: bool) =
                if pendingSpace then
                    let prev = lastChar()
                    let keep =
                        if customMode then prev <> '\000'
                        else needsSpaceOutsideCustom prev next parenDepth
                    if keep then sb.Append(' ') |> ignore
                    pendingSpace <- false

            while i < css.Length do
                let c = css.[i]
                if c = '/' && i + 1 < css.Length && css.[i + 1] = '*' then
                    let close = css.IndexOf("*/", i + 2, StringComparison.Ordinal)
                    i <- if close < 0 then css.Length else close + 2
                    // A removed comment still separates adjacent tokens.
                    if sb.Length > 0 then pendingSpace <- true
                elif isWhitespace c then
                    let mutable j = i + 1
                    while j < css.Length && isWhitespace css.[j] do j <- j + 1
                    i <- j
                    if sb.Length > 0 then pendingSpace <- true
                elif c = '"' || c = '\'' then
                    if inCustom then
                        appendSpaceIfNeeded c true
                        i <- copyString css sb i
                    else
                        appendSpaceIfNeeded c false
                        i <- copyString css sb i
                        atDeclarationStart <- false
                elif c = '(' && not inCustom && endsWithUrl sb then
                    appendSpaceIfNeeded c false
                    i <- copyUrlPayload css sb i
                    parenDepth <- max 0 (parenDepth - 0)
                    atDeclarationStart <- false
                elif inCustom then
                    if c = ';' && customBrace = 0 && customParen = 0 && customBracket = 0 then
                        pendingSpace <- false
                        sb.Append(';') |> ignore
                        inCustom <- false
                        atDeclarationStart <- true
                        i <- i + 1
                    elif c = '}' && customBrace = 0 && customParen = 0 && customBracket = 0 then
                        pendingSpace <- false
                        inCustom <- false
                        atDeclarationStart <- false
                        // Reprocress the closing brace in normal mode.
                    else
                        if c = '"' || c = '\'' then
                            appendSpaceIfNeeded c true
                            i <- copyString css sb i
                        else
                            appendSpaceIfNeeded c true
                            if c = '{' then customBrace <- customBrace + 1
                            elif c = '}' then customBrace <- max 0 (customBrace - 1)
                            elif c = '(' then customParen <- customParen + 1
                            elif c = ')' then customParen <- max 0 (customParen - 1)
                            elif c = '[' then customBracket <- customBracket + 1
                            elif c = ']' then customBracket <- max 0 (customBracket - 1)
                            sb.Append c |> ignore
                            i <- i + 1
                elif c = '-' && i + 1 < css.Length && css.[i + 1] = '-' && atDeclarationStart then
                    pendingSpace <- false
                    sb.Append("--") |> ignore
                    inCustom <- true
                    customBrace <- 0
                    customParen <- 0
                    customBracket <- 0
                    atDeclarationStart <- false
                    i <- i + 2
                else
                    if c = ')' then
                        appendSpaceIfNeeded c false
                        parenDepth <- max 0 (parenDepth - 1)
                    elif c = '(' then
                        appendSpaceIfNeeded c false
                        parenDepth <- parenDepth + 1
                    elif c = '}' || c = ';' then
                        pendingSpace <- false
                        if c = '}' && sb.Length > 0 && sb.[sb.Length - 1] = ';' then
                            sb.Length <- sb.Length - 1
                        if c = '}' then parenDepth <- max 0 (parenDepth - 1)
                    else
                        appendSpaceIfNeeded c false
                    sb.Append c |> ignore
                    if c = '{' || c = ';' then atDeclarationStart <- true
                    elif c <> ' ' then atDeclarationStart <- false
                    i <- i + 1

            if pendingSpace && sb.Length > 0 then
                let t = sb.ToString()
                t.TrimEnd() 
            else sb.ToString().Trim()

    let private findCustomValueEnd (css: string) (start: int) =
        let mutable i = start
        let mutable braces = 0
        let mutable parens = 0
        let mutable brackets = 0
        let mutable quote = '\000'
        let mutable comment = false
        let mutable finished = false
        while i < css.Length && not finished do
            let c = css.[i]
            if comment then
                if c = '*' && i + 1 < css.Length && css.[i + 1] = '/' then
                    comment <- false
                    i <- i + 2
                else i <- i + 1
            elif quote <> '\000' then
                if c = '\\' then i <- i + 2
                else
                    if c = quote then quote <- '\000'
                    i <- i + 1
            elif c = '/' && i + 1 < css.Length && css.[i + 1] = '*' then
                comment <- true
                i <- i + 2
            elif c = '"' || c = '\'' then
                quote <- c
                i <- i + 1
            else
                match c with
                | '{' -> braces <- braces + 1; i <- i + 1
                | '}' when braces > 0 -> braces <- braces - 1; i <- i + 1
                | '(' -> parens <- parens + 1; i <- i + 1
                | ')' when parens > 0 -> parens <- parens - 1; i <- i + 1
                | '[' -> brackets <- brackets + 1; i <- i + 1
                | ']' when brackets > 0 -> brackets <- brackets - 1; i <- i + 1
                | ';' when braces = 0 && parens = 0 && brackets = 0 -> finished <- true
                | '}' when braces = 0 && parens = 0 && brackets = 0 -> finished <- true
                | _ -> i <- i + 1
        i

    /// Pretty-print CSS in one pass without materialising intermediate copies.
    let format (indentSize: int) (css: string) : string =
        if String.IsNullOrEmpty css then ""
        else
            let indentWidth = max 0 indentSize
            let indentText = String(' ', indentWidth)
            let sb = StringBuilder(css.Length + css.Length / 4)
            let mutable i = 0
            let mutable depth = 0
            let mutable atLineStart = true
            let mutable pendingSpace = false
            let mutable customName = false
            let mutable atDeclarationStart = true

            let ensureIndent () =
                if atLineStart then
                    for _ = 1 to depth do sb.Append(indentText) |> ignore
                    atLineStart <- false

            let newline () =
                if sb.Length > 0 && sb.[sb.Length - 1] <> '\n' then
                    sb.Append('\n') |> ignore
                atLineStart <- true
                pendingSpace <- false

            let flushSpace next =
                if pendingSpace && not atLineStart && sb.Length > 0 then
                    let prev = sb.[sb.Length - 1]
                    if prev <> '\n' && prev <> ' ' && prev <> '(' && next <> ')' && next <> ',' && next <> ';' then
                        sb.Append(' ') |> ignore
                pendingSpace <- false

            while i < css.Length do
                let c = css.[i]
                if c = '/' && i + 1 < css.Length && css.[i + 1] = '*' then
                    let close = css.IndexOf("*/", i + 2, StringComparison.Ordinal)
                    let stop = if close < 0 then css.Length else close + 2
                    ensureIndent()
                    flushSpace '/'
                    sb.Append(css, i, stop - i) |> ignore
                    newline ()
                    i <- stop
                elif isWhitespace c then
                    let mutable j = i + 1
                    while j < css.Length && isWhitespace css.[j] do j <- j + 1
                    i <- j
                    if sb.Length > 0 then pendingSpace <- true
                elif c = '"' || c = '\'' then
                    ensureIndent()
                    flushSpace c
                    i <- copyString css sb i
                    atDeclarationStart <- false
                elif c = '(' && endsWithUrl sb then
                    ensureIndent()
                    flushSpace c
                    i <- copyUrlPayload css sb i
                    atDeclarationStart <- false
                elif c = '-' && i + 1 < css.Length && css.[i + 1] = '-' && atDeclarationStart then
                    ensureIndent()
                    flushSpace '-'
                    sb.Append("--") |> ignore
                    customName <- true
                    atDeclarationStart <- false
                    i <- i + 2
                elif c = ':' && customName then
                    ensureIndent()
                    flushSpace ':'
                    sb.Append(':') |> ignore
                    customName <- false
                    let endIdx = findCustomValueEnd css (i + 1)
                    sb.Append(css, i + 1, endIdx - i - 1) |> ignore
                    i <- endIdx
                    atDeclarationStart <- false
                elif c = '{' then
                    ensureIndent()
                    flushSpace '{'
                    sb.Append('{') |> ignore
                    depth <- depth + 1
                    atDeclarationStart <- true
                    newline ()
                    i <- i + 1
                elif c = '}' then
                    if sb.Length > 0 && sb.[sb.Length - 1] = ' ' then
                        sb.Length <- sb.Length - 1
                    if not atLineStart then newline ()
                    depth <- max 0 (depth - 1)
                    ensureIndent()
                    sb.Append('}') |> ignore
                    atDeclarationStart <- false
                    newline ()
                    i <- i + 1
                elif c = ';' then
                    flushSpace ';'
                    ensureIndent()
                    sb.Append(';') |> ignore
                    atDeclarationStart <- true
                    newline ()
                    i <- i + 1
                else
                    ensureIndent()
                    flushSpace c
                    sb.Append c |> ignore
                    if c <> ' ' then
                        atDeclarationStart <- false
                    i <- i + 1

            sb.ToString().Trim()

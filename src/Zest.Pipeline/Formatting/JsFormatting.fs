namespace Zest.Pipeline

open System
open System.Collections.Generic
open System.Text
open System.Text.RegularExpressions

/// JavaScript compression and pretty-printing. The minifier is a single-pass
/// lexer that protects strings, template literals, regex literals and
/// comments, and preserves the newlines that automatic semicolon insertion
/// depends on.
module internal JsFormatting =

    let private isLineBreak (c: char) =
        c = '\n' || c = '\r' || c = '\u2028' || c = '\u2029'

    let private isWhitespace (c: char) =
        c = ' ' || c = '\t' || c = '\v' || c = '\f' || isLineBreak c

    let private isWordChar (c: char) =
        Char.IsLetterOrDigit c || c = '_' || c = '$' || c = '\\' || int c >= 128

    let private isDigit (c: char) = c >= '0' && c <= '9'

    let private literals = HashSet<string>([ "true"; "false"; "null"; "this"; "super" ], StringComparer.Ordinal)

    let private controlKeywords = HashSet<string>([ "if"; "while"; "for"; "with"; "switch"; "catch" ], StringComparer.Ordinal)

    let private asiRestricted = HashSet<string>([ "return"; "throw"; "break"; "continue"; "yield" ], StringComparer.Ordinal)

    let private keywordSpaceAfter = HashSet<string>([
        "return"; "throw"; "typeof"; "void"; "delete"; "new"; "instanceof"; "in"; "of"
        "yield"; "await"; "case"; "do"; "else"; "extends"
    ], StringComparer.Ordinal)

    let private allKeywords =
        let set = HashSet<string>(literals, StringComparer.Ordinal)
        set.UnionWith controlKeywords
        set.UnionWith keywordSpaceAfter
        for word in [ "if"; "else"; "function"; "class"; "const"; "let"; "var"; "import"; "export"
                      "from"; "as"; "default"; "async"; "static"; "get"; "set"; "try"; "finally"
                      "switch"; "while"; "for"; "with"; "catch" ] do
            set.Add word |> ignore
        set

    let private operators = [|
        ">>>="; "==="; "!=="; "**="; "<<="; ">>="; "&&="; "||="; "??="
        ">>>"; "..."; "=>"; "=="; "!="; "<="; ">="; "++"; "--"; "&&"; "||"; "??"; "?."
        "**"; "<<"; ">>"; "+="; "-="; "*="; "/="; "%="; "&="; "|="; "^="
    |]

    let private operatorsByFirst =
        let grouped = Dictionary<char, ResizeArray<string>>()
        for op in operators do
            let first = op.[0]
            match grouped.TryGetValue first with
            | true, list -> list.Add op
            | _ -> grouped.[first] <- ResizeArray([| op |])
        let result = Dictionary<char, string[]>()
        for kv in grouped do
            result.[kv.Key] <- kv.Value |> Seq.sortByDescending (fun op -> op.Length) |> Seq.toArray
        result

    let private skipString (js: string) (start: int) =
        let quote = js.[start]
        let mutable i = start + 1
        let mutable closed = false
        while i < js.Length && not closed do
            let c = js.[i]
            if c = '\\' then i <- min js.Length (i + 2)
            else
                if c = quote then closed <- true
                i <- i + 1
        i

    let rec private skipTemplate (js: string) (start: int) : int =
        let mutable i = start + 1
        let mutable finished = false
        while i < js.Length && not finished do
            let c = js.[i]
            if c = '\\' then i <- min js.Length (i + 2)
            elif c = '`' then
                finished <- true
                i <- i + 1
            elif c = '$' && i + 1 < js.Length && js.[i + 1] = '{' then
                i <- skipTemplateExpression js (i + 2)
            else i <- i + 1
        i

    and private skipTemplateExpression (js: string) (start: int) : int =
        let mutable i = start
        let mutable depth = 1
        while i < js.Length && depth > 0 do
            let c = js.[i]
            if c = '"' || c = '\'' then i <- skipString js i
            elif c = '`' then i <- skipTemplate js i
            elif c = '/' && i + 1 < js.Length && js.[i + 1] = '/' then
                i <- i + 2
                while i < js.Length && not (isLineBreak js.[i]) do i <- i + 1
            elif c = '/' && i + 1 < js.Length && js.[i + 1] = '*' then
                let close = js.IndexOf("*/", i + 2, StringComparison.Ordinal)
                i <- if close < 0 then js.Length else close + 2
            elif c = '{' then
                depth <- depth + 1
                i <- i + 1
            elif c = '}' then
                depth <- depth - 1
                i <- i + 1
            else i <- i + 1
        i

    /// Scan a regex literal. Returns None when no closing slash exists before
    /// a line break, in which case the caller treats `/` as division.
    let private tryScanRegex (js: string) (start: int) : int option =
        let mutable i = start + 1
        let mutable escaped = false
        let mutable inClass = false
        let mutable closed = false
        while i < js.Length && not escaped && not closed && not (isLineBreak js.[i]) do
            let c = js.[i]
            if c = '\\' then
                i <- i + 2
            elif c = '[' then
                inClass <- true
                i <- i + 1
            elif c = ']' then
                inClass <- false
                i <- i + 1
            elif c = '/' && not inClass then
                closed <- true
                i <- i + 1
            else i <- i + 1
        if not closed then None
        else
            while i < js.Length && Char.IsLetter js.[i] do i <- i + 1
            Some i

    let private scanWord (js: string) (start: int) =
        let mutable i = start + 1
        while i < js.Length && isWordChar js.[i] do i <- i + 1
        i

    let private scanNumber (js: string) (start: int) =
        let mutable i = start + 1
        while i < js.Length && (isWordChar js.[i] || js.[i] = '.') do
            if (js.[i] = 'e' || js.[i] = 'E') && i + 1 < js.Length && (js.[i + 1] = '+' || js.[i + 1] = '-') then
                i <- i + 2
            else i <- i + 1
        i

    let private continuationChar (c: char) =
        match c with
        | '(' | '[' | '.' | ',' | ';' | ')' | ']' | '}' | '+' | '-' | '*' | '/' | '%'
        | '?' | ':' | '=' | '!' | '&' | '|' | '^' | '~' | '<' | '>' | '`' -> true
        | _ -> false

    let private needsSpace (prev: char) (next: char) (prevWord: string) =
        if prev = '\000' || prev = '\n' then false
        elif isWordChar prev && isWordChar next then true
        elif (prev = '+' && next = '+') || (prev = '-' && next = '-') then true
        elif prev = '/' && (next = '/' || next = '*') then true
        elif prev = '<' && next = '!' then true
        else keywordSpaceAfter.Contains prevWord

    /// Single-pass JavaScript minifier with ASI-safe newline retention.
    let minify (js: string) : string =
        if String.IsNullOrEmpty js then ""
        else
            let sb = StringBuilder(js.Length)
            let mutable i = 0
            let mutable pendingSpace = false
            let mutable pendingNewline = false
            let mutable canEndExpression = false
            let mutable canStartRegex = true
            let mutable previousWord = ""
            let mutable lastWord = ""
            let parenStereo = ResizeArray<bool>()

            let lastChar () = if sb.Length = 0 then '\000' else sb.[sb.Length - 1]

            let prepareNext (nextChar: char) =
                if pendingSpace && sb.Length > 0 then
                    let prev = lastChar()
                    let keepNewline =
                        pendingNewline &&
                        (asiRestricted.Contains previousWord ||
                         (canEndExpression && not (continuationChar nextChar)))
                    if keepNewline then
                        if prev <> '\n' then sb.Append('\n') |> ignore
                    elif needsSpace prev nextChar previousWord then
                        sb.Append(' ') |> ignore
                pendingSpace <- false
                pendingNewline <- false

            while i < js.Length do
                let c = js.[i]
                if isWhitespace c then
                    let mutable j = i + 1
                    let mutable newline = isLineBreak c
                    while j < js.Length && isWhitespace js.[j] do
                        if isLineBreak js.[j] then newline <- true
                        j <- j + 1
                    i <- j
                    if sb.Length > 0 then
                        pendingSpace <- true
                        if newline then pendingNewline <- true
                elif c = '/' && i + 1 < js.Length && js.[i + 1] = '/' then
                    i <- i + 2
                    while i < js.Length && not (isLineBreak js.[i]) do i <- i + 1
                    if sb.Length > 0 then pendingSpace <- true
                elif c = '/' && i + 1 < js.Length && js.[i + 1] = '*' then
                    let close = js.IndexOf("*/", i + 2, StringComparison.Ordinal)
                    let stop = if close < 0 then js.Length else close + 2
                    let hasNewline =
                        js.IndexOf('\n', i, stop - i) >= 0 ||
                        js.IndexOf('\r', i, stop - i) >= 0
                    i <- stop
                    if sb.Length > 0 then
                        pendingSpace <- true
                        if hasNewline then pendingNewline <- true
                elif c = '"' || c = '\'' then
                    prepareNext c
                    let next = skipString js i
                    sb.Append(js, i, next - i) |> ignore
                    i <- next
                    canEndExpression <- true
                    canStartRegex <- false
                    previousWord <- ""
                    lastWord <- ""
                elif c = '`' then
                    prepareNext c
                    let next = skipTemplate js i
                    sb.Append(js, i, next - i) |> ignore
                    i <- next
                    canEndExpression <- true
                    canStartRegex <- false
                    previousWord <- ""
                    lastWord <- ""
                elif c = '/' && canStartRegex then
                    match tryScanRegex js i with
                    | Some next ->
                        prepareNext c
                        sb.Append(js, i, next - i) |> ignore
                        i <- next
                        canEndExpression <- true
                        canStartRegex <- false
                        previousWord <- ""
                        lastWord <- ""
                    | None ->
                        prepareNext c
                        sb.Append('/') |> ignore
                        i <- i + 1
                        canEndExpression <- false
                        canStartRegex <- true
                        previousWord <- ""
                        lastWord <- ""
                elif isDigit c || (c = '.' && i + 1 < js.Length && isDigit js.[i + 1]) then
                    prepareNext c
                    let next = scanNumber js i
                    sb.Append(js, i, next - i) |> ignore
                    i <- next
                    canEndExpression <- true
                    canStartRegex <- false
                    previousWord <- ""
                    lastWord <- ""
                elif Char.IsLetter c || c = '_' || c = '$' || c = '\\' || int c >= 128 then
                    let next = scanWord js i
                    prepareNext c
                    let word = js.Substring(i, next - i)
                    sb.Append(word) |> ignore
                    i <- next
                    if literals.Contains word then
                        canEndExpression <- true
                        canStartRegex <- false
                    elif allKeywords.Contains word then
                        canEndExpression <- false
                        canStartRegex <- true
                    else
                        canEndExpression <- true
                        canStartRegex <- false
                    previousWord <- word
                    lastWord <- word
                else
                    let mutable token = string c
                    match operatorsByFirst.TryGetValue c with
                    | true, candidates ->
                        let mutable found = false
                        for candidate in candidates do
                            if not found && candidate.Length <= js.Length - i &&
                               String.CompareOrdinal(js, i, candidate, 0, candidate.Length) = 0 then
                                token <- candidate
                                found <- true
                    | _ -> ()
                    prepareNext token.[0]
                    let wasEnd = canEndExpression
                    sb.Append(token) |> ignore
                    i <- i + token.Length
                    match token with
                    | "(" ->
                        let isControl = controlKeywords.Contains lastWord
                        parenStereo.Add isControl
                        canEndExpression <- false
                        canStartRegex <- true
                    | ")" ->
                        let isControl =
                            if parenStereo.Count > 0 then
                                let v = parenStereo.[parenStereo.Count - 1]
                                parenStereo.RemoveAt(parenStereo.Count - 1)
                                v
                            else false
                        canEndExpression <- not isControl
                        canStartRegex <- isControl
                    | "]" ->
                        canEndExpression <- true
                        canStartRegex <- false
                    | "{" ->
                        canEndExpression <- false
                        canStartRegex <- true
                    | "}" ->
                        canEndExpression <- true
                        canStartRegex <- true
                    | "++" | "--" ->
                        canEndExpression <- wasEnd
                        canStartRegex <- not wasEnd
                    | ";" | "," | ":" | "?" | "=>" | "..." ->
                        canEndExpression <- false
                        canStartRegex <- true
                    | _ ->
                        canEndExpression <- false
                        canStartRegex <- true
                    if token <> "." && token <> "?." then lastWord <- ""
                    previousWord <- ""

            sb.ToString().Trim()

    /// Pretty-print JavaScript in one pass. Indentation strings are cached per
    /// depth instead of being recreated for every line.
    let format (indentSize: int) (js: string) : string =
        if String.IsNullOrEmpty js then ""
        else
            let indents = Dictionary<int, string>()
            let indentFor depth =
                match indents.TryGetValue depth with
                | true, value -> value
                | _ ->
                    let value = String(' ', max 0 indentSize * depth)
                    indents.[depth] <- value
                    value
            let sb = StringBuilder(js.Length + js.Length / 4)
            let mutable i = 0
            let mutable depth = 0
            let mutable parenDepth = 0
            let mutable atLineStart = true
            let mutable pendingSpace = false
            let mutable pendingNewline = false
            let mutable canEndExpression = false
            let mutable canStartRegex = true
            let mutable previousWord = ""
            let mutable lastWord = ""
            let parenStereo = ResizeArray<bool>()

            let lastChar () = if sb.Length = 0 then '\000' else sb.[sb.Length - 1]

            let newline () =
                if sb.Length > 0 && sb.[sb.Length - 1] <> '\n' then sb.Append('\n') |> ignore
                atLineStart <- true
                pendingSpace <- false
                pendingNewline <- false

            let ensureIndent () =
                if atLineStart then
                    sb.Append(indentFor depth) |> ignore
                    atLineStart <- false

            let prepare nextChar =
                if pendingNewline &&
                   (asiRestricted.Contains previousWord ||
                    (canEndExpression && not (continuationChar nextChar))) then
                    newline ()
                elif pendingSpace && not atLineStart && sb.Length > 0 then
                    let prev = lastChar()
                    let skip =
                        prev = '\n' || prev = ' ' || prev = '(' || prev = '[' || prev = '.'
                        || nextChar = ')' || nextChar = ']' || nextChar = ',' || nextChar = ';' || nextChar = '.'
                    if not skip then sb.Append(' ') |> ignore
                pendingSpace <- false
                pendingNewline <- false

            let writeAtom (text: string) (nextChar: char) =
                prepare nextChar
                ensureIndent()
                sb.Append(text) |> ignore

            while i < js.Length do
                let c = js.[i]
                if isWhitespace c then
                    let mutable j = i + 1
                    let mutable hasNewline = isLineBreak c
                    while j < js.Length && isWhitespace js.[j] do
                        if isLineBreak js.[j] then hasNewline <- true
                        j <- j + 1
                    i <- j
                    if sb.Length > 0 then
                        pendingSpace <- true
                        if hasNewline then pendingNewline <- true
                elif c = '/' && i + 1 < js.Length && js.[i + 1] = '/' then
                    prepare '/'
                    ensureIndent()
                    let stop =
                        let mutable j = i + 2
                        while j < js.Length && not (isLineBreak js.[j]) do j <- j + 1
                        j
                    sb.Append(js, i, stop - i) |> ignore
                    i <- stop
                    newline ()
                elif c = '/' && i + 1 < js.Length && js.[i + 1] = '*' then
                    let start = i
                    let close = js.IndexOf("*/", i + 2, StringComparison.Ordinal)
                    let stop = if close < 0 then js.Length else close + 2
                    prepare '/'
                    ensureIndent()
                    sb.Append(js, start, stop - start) |> ignore
                    i <- stop
                    if js.IndexOf('\n', start, stop - start) >= 0 then newline ()
                    else pendingSpace <- true
                elif c = '"' || c = '\'' then
                    let next = skipString js i
                    writeAtom (js.Substring(i, next - i)) c
                    i <- next
                    canEndExpression <- true
                    canStartRegex <- false
                    previousWord <- ""
                    lastWord <- ""
                elif c = '`' then
                    let next = skipTemplate js i
                    writeAtom (js.Substring(i, next - i)) c
                    i <- next
                    canEndExpression <- true
                    canStartRegex <- false
                    previousWord <- ""
                    lastWord <- ""
                elif c = '/' && canStartRegex then
                    match tryScanRegex js i with
                    | Some next ->
                        writeAtom (js.Substring(i, next - i)) c
                        i <- next
                        canEndExpression <- true
                        canStartRegex <- false
                        previousWord <- ""
                        lastWord <- ""
                    | None ->
                        writeAtom "/" c
                        i <- i + 1
                        canEndExpression <- false
                        canStartRegex <- true
                        previousWord <- ""
                        lastWord <- ""
                elif isDigit c || (c = '.' && i + 1 < js.Length && isDigit js.[i + 1]) then
                    let next = scanNumber js i
                    writeAtom (js.Substring(i, next - i)) c
                    i <- next
                    canEndExpression <- true
                    canStartRegex <- false
                    previousWord <- ""
                    lastWord <- ""
                elif Char.IsLetter c || c = '_' || c = '$' || c = '\\' || int c >= 128 then
                    let next = scanWord js i
                    let word = js.Substring(i, next - i)
                    writeAtom word c
                    i <- next
                    if literals.Contains word then
                        canEndExpression <- true
                        canStartRegex <- false
                    elif allKeywords.Contains word then
                        canEndExpression <- false
                        canStartRegex <- true
                    else
                        canEndExpression <- true
                        canStartRegex <- false
                    previousWord <- word
                    lastWord <- word
                else
                    let mutable token = string c
                    match operatorsByFirst.TryGetValue c with
                    | true, candidates ->
                        let mutable found = false
                        for candidate in candidates do
                            if not found && candidate.Length <= js.Length - i &&
                               String.CompareOrdinal(js, i, candidate, 0, candidate.Length) = 0 then
                                token <- candidate
                                found <- true
                    | _ -> ()
                    if token = "{" then
                        let mutable needSpace = not atLineStart && sb.Length > 0
                        if needSpace then
                            let prev = lastChar()
                            needSpace <- prev <> ' ' && prev <> '\n' && prev <> '{' && prev <> '('
                        if needSpace then sb.Append(' ') |> ignore
                        ensureIndent()
                        sb.Append('{') |> ignore
                        i <- i + 1
                        depth <- depth + 1
                        newline ()
                        canEndExpression <- false
                        canStartRegex <- true
                    elif token = "}" then
                        if not atLineStart then newline ()
                        depth <- max 0 (depth - 1)
                        ensureIndent()
                        sb.Append('}') |> ignore
                        i <- i + 1
                        newline ()
                        canEndExpression <- true
                        canStartRegex <- true
                    else
                        prepare token.[0]
                        ensureIndent()
                        let wasEnd = canEndExpression
                        sb.Append(token) |> ignore
                        i <- i + token.Length
                        match token with
                        | "(" ->
                            parenDepth <- parenDepth + 1
                            let isControl = controlKeywords.Contains lastWord
                            parenStereo.Add isControl
                            canEndExpression <- false
                            canStartRegex <- true
                        | ")" ->
                            parenDepth <- max 0 (parenDepth - 1)
                            let isControl =
                                if parenStereo.Count > 0 then
                                    let v = parenStereo.[parenStereo.Count - 1]
                                    parenStereo.RemoveAt(parenStereo.Count - 1)
                                    v
                                else false
                            canEndExpression <- not isControl
                            canStartRegex <- isControl
                        | "]" ->
                            canEndExpression <- true
                            canStartRegex <- false
                        | ";" ->
                            if parenDepth = 0 then newline ()
                            canEndExpression <- false
                            canStartRegex <- true
                        | "++" | "--" ->
                            canEndExpression <- wasEnd
                            canStartRegex <- not wasEnd
                        | _ ->
                            canEndExpression <- false
                            canStartRegex <- true
                        if token <> "." && token <> "?." then lastWord <- ""
                    previousWord <- ""
            sb.ToString().Trim()

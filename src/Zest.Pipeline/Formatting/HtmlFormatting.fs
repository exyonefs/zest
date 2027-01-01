namespace Zest.Pipeline
open System
open System.Collections.Generic
open System.Text
open System.Text.RegularExpressions

// ============================================================
// HTML Formatter & Minifier API
// ============================================================

/// Compression level for HTML minification.
type HtmlCompressionLevel =
    /// Remove only safe whitespace between tags — keeps text content spacing intact.
    | Safe = 0
    /// Aggressive whitespace removal including collapsing spaces in text content.
    | Aggressive = 1
    /// Maximum compression — removes all non-essential whitespace, comments, and redundant attributes.
    | Extreme = 2

/// Configuration options for HTML formatting and minification.
type HtmlFormatOptions =
    { /// Compression level for minification (default: Extreme).
      CompressionLevel : HtmlCompressionLevel

      /// If true, remove HTML comments (<!-- ... -->). Default: true.
      RemoveComments : bool

      /// If true, collapse multiple whitespace characters into a single space in text nodes. Default: true.
      CollapseWhitespace : bool

      /// If true, remove optional closing tags (e.g., </li>, </p>) — only in Extreme mode. Default: false.
      RemoveOptionalTags : bool

      /// If true, remove quotes from attribute values when safe (e.g., numeric values). Default: true.
      RemoveAttributeQuotes : bool

      /// If true, remove attributes with empty values. Default: true.
      RemoveEmptyAttributes : bool

      /// If true, remove redundant boolean attribute values (e.g., disabled="disabled" → disabled). Default: true.
      CollapseBooleanAttributes : bool

      /// If true, sort attributes alphabetically for consistent output. Default: false.
      SortAttributes : bool

      /// Number of spaces per indentation level for formatting (default: 2).
      IndentSize : int

      /// Maximum line length before wrapping attributes in formatting mode (default: 120).
      MaxLineLength : int

      /// If true, keep HTML5 void elements without closing slash (e.g., <br> not <br />).
      Html5VoidElements : bool }
    static member Default =
        { CompressionLevel        = HtmlCompressionLevel.Extreme
          RemoveComments          = true
          CollapseWhitespace      = true
          RemoveOptionalTags      = false
          RemoveAttributeQuotes   = true
          RemoveEmptyAttributes   = true
          CollapseBooleanAttributes = true
          SortAttributes          = false
          IndentSize              = 2
          MaxLineLength           = 120
          Html5VoidElements       = true }

    /// Safe defaults that preserve text content spacing.
    static member Safe =
        { HtmlFormatOptions.Default with
            CompressionLevel   = HtmlCompressionLevel.Safe
            RemoveComments     = false
            CollapseWhitespace = false
            RemoveAttributeQuotes = false
            RemoveEmptyAttributes = false }

    /// Aggressive defaults for maximum compression without breaking layout.
    static member Aggressive =
        { HtmlFormatOptions.Default with
            CompressionLevel = HtmlCompressionLevel.Aggressive }

/// HTML compression and pretty-printing implementation.
module internal HtmlFormatting =

    // ── Private helpers ──────────────────────────────────────────────

    let private voidTags = set [
        "area"; "base"; "br"; "col"; "embed"; "hr"; "img"; "input"
        "link"; "meta"; "param"; "source"; "track"; "wbr"
    ]

    /// Inline (phrasing) elements that should not increase indentation
    /// depth. Their text content stays on the same line as the tag.
    let private inlineTags = set [
        "a"; "abbr"; "b"; "bdi"; "bdo"; "cite"; "code"; "data"; "dfn"
        "em"; "i"; "kbd"; "mark"; "q"; "rp"; "rt"; "ruby"; "s"; "samp"
        "small"; "span"; "strong"; "sub"; "sup"; "time"; "title"; "u"; "var"
    ]

    let private optionalClosingTags = set [
        "li"; "p"; "dt"; "dd"; "rt"; "rp"; "optgroup"; "option"
        "colgroup"; "thead"; "tbody"; "tfoot"; "tr"; "th"; "td"
    ]

    let private booleanAttributes = set [
        "disabled"; "readonly"; "required"; "checked"; "selected"
        "multiple"; "autofocus"; "autoplay"; "controls"; "loop"
        "muted"; "default"; "reversed"; "ismap"; "nohref"
        "noshade"; "nowrap"; "open"; "compact"; "declare"
        "defer"; "async"; "hidden"; "draggable"; "spellcheck"
        "contenteditable"; "formnovalidate"; "itemscope"; "novalidate"
        "playsinline"; "crossorigin"
    ]

    let private commentRe = Regex(@"<!--(?!\s*\[if\s).*?-->", RegexOptions.Compiled ||| RegexOptions.Singleline)
    let private protectBlocksRe =
        Regex(@"<(pre|script|style|textarea)\b[^>]*>.*?</\1>",
              RegexOptions.Compiled ||| RegexOptions.Singleline ||| RegexOptions.IgnoreCase)
    let private horizontalSpaceRe = Regex(@"[ \t]+", RegexOptions.Compiled)
    let private repeatedNewlineRe = Regex(@"\n\s*\n", RegexOptions.Compiled)
    let private newlineIndentRe = Regex(@"\n[ \t]+", RegexOptions.Compiled)
    let private leadingSpaceRe = Regex(@"^[ \t]+", RegexOptions.Compiled ||| RegexOptions.Multiline)
    let private trailingSpaceRe = Regex(@"[ \t]+$", RegexOptions.Compiled ||| RegexOptions.Multiline)
    let private interTagSpaceRe = Regex(@">\s+<", RegexOptions.Compiled)
    let private attrQuotesRe = Regex(@"([A-Za-z_:][\w:.-]*)=""([a-zA-Z0-9_\-\.\+]+)""", RegexOptions.Compiled)
    let private emptyAttrRe = Regex(@"\s+[A-Za-z_:][\w:.-]*=""""", RegexOptions.Compiled)
    let private booleanAttrRe =
        let names = booleanAttributes |> Seq.map Regex.Escape |> String.concat "|"
        Regex(@"\b(" + names + @")=""\1""", RegexOptions.Compiled ||| RegexOptions.IgnoreCase)
    let private optionalCloseRe =
        let names = optionalClosingTags |> Seq.map Regex.Escape |> String.concat "|"
        Regex(@"</(?:" + names + @")>", RegexOptions.Compiled ||| RegexOptions.IgnoreCase)
    let private blockTags =
        "div|p|h[1-6]|ul|ol|li|table|tr|td|th|thead|tbody|tfoot|section|article|header|footer|nav|main|aside|blockquote|pre|hr|br|form|fieldset|figure|figcaption|details|summary|dl|dt|dd|address|template|noscript|canvas|video|audio|picture|dialog|menu"
    let private beforeBlockRe =
        Regex(@"\s+(</?(?:" + blockTags + ")[^>]*>)", RegexOptions.Compiled ||| RegexOptions.IgnoreCase)
    let private afterBlockRe =
        Regex(@"(</?(?:" + blockTags + @")[^>]*>)\s+", RegexOptions.Compiled ||| RegexOptions.IgnoreCase)
    let private tagTokensRe =
        Regex(@"(<!--.*?-->|<!DOCTYPE[^>]*>|<\?[^?]*\?>|</?[a-zA-Z][a-zA-Z0-9\-]*[^>]*/?>|[^<]+)",
              RegexOptions.Compiled ||| RegexOptions.Singleline ||| RegexOptions.IgnoreCase)
    let private blankLinesRe = Regex(@"\n{2,}", RegexOptions.Compiled)

    /// Remove HTML comments: <!-- ... -->
    let private removeComments (html: string) : string =
        commentRe.Replace(html, "")

    /// Collapse multiple whitespace to single space, preserving pre/script/style content.
    let private collapseWhitespace (html: string) : string =
        let protectedBlocks = ResizeArray<string>()
        let mutable idx = 0
        // Protect <pre>, <script>, <style>, <textarea> content
        let protected0 = protectBlocksRe.Replace(html, fun m ->
            let key = sprintf "\x00PROTECTED%d\x00" idx
            protectedBlocks.Add(m.Value)
            idx <- idx + 1
            key)
        // Collapse whitespace outside protected blocks
        let collapsed =
            protected0
                .Replace("\r\n", "\n").Replace('\r', '\n')
        let collapsed = horizontalSpaceRe.Replace(collapsed, " ")
        let collapsed = repeatedNewlineRe.Replace(collapsed, "\n")
        let collapsed = newlineIndentRe.Replace(collapsed, "\n")
        let collapsed = leadingSpaceRe.Replace(collapsed, "")
        let collapsed = trailingSpaceRe.Replace(collapsed, "")
        let collapsed = interTagSpaceRe.Replace(collapsed, "><")
        // Restore protected blocks
        if idx > 0 then
            let mutable result = collapsed
            for i = 0 to idx - 1 do
                result <- result.Replace(sprintf "\x00PROTECTED%d\x00" i, protectedBlocks.[i])
            result
        else collapsed

    /// Remove quotes from attribute values when safe (no spaces, no special chars).
    let private removeAttributeQuotes (html: string) : string =
        attrQuotesRe.Replace(html, "$1=$2")

    /// Remove attributes with empty values (e.g., class="").
    let private removeEmptyAttributes (html: string) : string =
        emptyAttrRe.Replace(html, "")

    /// Collapse boolean attributes: checked="checked" → checked.
    let private collapseBooleanAttrs (html: string) : string =
        booleanAttrRe.Replace(html, "$1")

    /// Remove optional closing tags (in Extreme mode only).
    let private removeOptionalClosingTags (html: string) : string =
        optionalCloseRe.Replace(html, "")

    /// Remove whitespace between tags: >\s+< → ><.
    let private removeInterTagWhitespace (html: string) : string =
        interTagSpaceRe.Replace(html, "><")

    /// Remove leading/trailing whitespace from text nodes between tags.
    let private trimTextNodes (html: string) : string =
        // Trim whitespace around block-level tags
        let result = beforeBlockRe.Replace(html, "$1")
        afterBlockRe.Replace(result, "$1")

    // ── Public API ──────────────────────────────────────────────────

    /// Minify HTML string with the given options.
    /// Removes comments, collapses whitespace, and optionally removes redundant attributes.
    let minify (options: HtmlFormatOptions) (html: string) : string =
        let mutable result = html
        if options.RemoveComments then
            result <- removeComments result
        if options.CollapseWhitespace then
            match options.CompressionLevel with
            | HtmlCompressionLevel.Safe ->
                result <- removeInterTagWhitespace result
            | HtmlCompressionLevel.Aggressive ->
                result <- collapseWhitespace result
                result <- removeInterTagWhitespace result
            | HtmlCompressionLevel.Extreme ->
                result <- collapseWhitespace result
                result <- removeInterTagWhitespace result
                result <- trimTextNodes result
            | _ -> ()
        if options.RemoveAttributeQuotes then
            result <- removeAttributeQuotes result
        if options.RemoveEmptyAttributes then
            result <- removeEmptyAttributes result
        if options.CollapseBooleanAttributes then
            result <- collapseBooleanAttrs result
        if options.RemoveOptionalTags then
            result <- removeOptionalClosingTags result
        result.Trim()

    /// Alias for minify with default (Extreme) options.
    let minifyDefault (html: string) : string =
        minify HtmlFormatOptions.Default html

    /// Minify HTML with safe options (preserves text content spacing).
    let minifySafe (html: string) : string =
        minify HtmlFormatOptions.Safe html

    /// Minify HTML with aggressive options.
    let minifyAggressive (html: string) : string =
        minify HtmlFormatOptions.Aggressive html

    /// Format (pretty-print) an HTML string with proper indentation and line breaks.
    /// Parses the HTML and re-outputs it with the given indent size.
    let format (options: HtmlFormatOptions) (html: string) : string =
        if String.IsNullOrEmpty html then "" else
        let indentWidth = max 0 options.IndentSize
        let indents = Dictionary<int, string>()
        let indentFor depth =
            match indents.TryGetValue depth with
            | true, value -> value
            | _ ->
                let value = String(' ', indentWidth * depth)
                indents.[depth] <- value
                value
        let sb = StringBuilder(html.Length + html.Length / 4)
        let mutable depth = 0
        let mutable inPre = false
        let mutable inScript = false
        let mutable inStyle = false
        let mutable inTextarea = false
        // Depth of inline element nesting. When > 0, text and whitespace
        // flow inline without newlines or indentation.
        let mutable inlineDepth = 0
        // True when we are inside an inline text flow at block level —
        // subsequent text / inline tags continue on the same line.
        let mutable pendingInline = false

        // Case-insensitive: HTML is, and `<!doctype html>` is a valid spelling
        // of the declaration. Matching only `<!DOCTYPE` used to leave the
        // lowercase form unrecognised and drop its leading `<` from the output.
        let matches = tagTokensRe.Matches(html)
        for m in matches do
            let token = m.Value
            if String.IsNullOrWhiteSpace(token) && not inScript && not inStyle && not inTextarea then
                if inlineDepth > 0 then
                    // Collapse whitespace to a single space inside inline flow.
                    sb.Append(' ') |> ignore
                else
                    () // skip whitespace-only tokens outside special elements
            elif token.StartsWith("<!--") then
                inlineDepth <- 0
                pendingInline <- false
                sb.Append('\n') |> ignore
                sb.Append(indentFor depth) |> ignore
                sb.Append(token) |> ignore
                sb.Append('\n') |> ignore
            elif token.StartsWith("<!DOCTYPE", System.StringComparison.OrdinalIgnoreCase) then
                inlineDepth <- 0
                pendingInline <- false
                sb.Append(token.Trim()) |> ignore
                sb.Append('\n') |> ignore
            elif token.StartsWith("<?") then
                // XML processing instruction — output as-is.
                inlineDepth <- 0
                pendingInline <- false
                sb.Append(token.Trim()) |> ignore
                sb.Append('\n') |> ignore
            elif token.StartsWith("</") then
                let tagName = token.Substring(2, token.Length - 3).TrimEnd('>')
                // A closing </pre> sits inside the preserved block: any newline
                // or indentation written before it stays part of the content
                // and renders as a blank line under the code. Remember the flag
                // before it is cleared below.
                let closingPre = inPre && tagName = "pre"
                if tagName = "pre" then inPre <- false
                elif tagName = "script" then inScript <- false
                elif tagName = "style" then inStyle <- false
                elif tagName = "textarea" then inTextarea <- false
                if inlineTags.Contains tagName then
                    // Inline closing tag — stay on the same line, don't change block depth.
                    if inlineDepth > 0 then inlineDepth <- inlineDepth - 1
                    sb.Append(token.Trim()) |> ignore
                else
                    inlineDepth <- 0
                    pendingInline <- false
                    if not (token.EndsWith("/>")) then
                        if depth > 0 then depth <- depth - 1
                    if closingPre then
                        // Stay flush against the last line of code, with no
                        // preceding newline or indent.
                        sb.Append(token.Trim()) |> ignore
                    else
                        sb.Append('\n') |> ignore
                        sb.Append(indentFor depth) |> ignore
                        sb.Append(token.Trim()) |> ignore
            elif token.StartsWith("<") && token.EndsWith("/>") then
                // Self-closing tag — add trailing newline so the next
                // token starts on a fresh line regardless of its type.
                inlineDepth <- 0
                pendingInline <- false
                sb.Append('\n') |> ignore
                sb.Append(indentFor depth) |> ignore
                sb.Append(token.Trim()) |> ignore
                sb.Append('\n') |> ignore
            elif token.StartsWith("<") then
                // Opening tag
                let trimmed = token.Trim()
                let mutable isVoid = false
                let mutable tagName = ""
                let spaceIdx = trimmed.IndexOf(' ')
                let gtIdx = trimmed.IndexOf('>')
                let nameEnd = if spaceIdx > 0 && spaceIdx < gtIdx then spaceIdx else gtIdx
                if nameEnd > 1 then
                    tagName <- trimmed.Substring(1, nameEnd - 1).ToLowerInvariant()
                    isVoid <- voidTags.Contains tagName
                    if tagName = "pre" then inPre <- true
                    elif tagName = "script" then inScript <- true
                    elif tagName = "style" then inStyle <- true
                    elif tagName = "textarea" then inTextarea <- true
                // Check if this is a closing tag actually (e.g., </div>)
                if trimmed.StartsWith("</") then
                    let closingTag = trimmed.Substring(2, trimmed.Length - 3).TrimEnd('>')
                    if closingTag = "pre" then inPre <- false
                    elif closingTag = "script" then inScript <- false
                    elif closingTag = "style" then inStyle <- false
                    elif closingTag = "textarea" then inTextarea <- false
                    if inlineTags.Contains closingTag then
                        if inlineDepth > 0 then inlineDepth <- inlineDepth - 1
                        sb.Append(trimmed) |> ignore
                    else
                        inlineDepth <- 0
                        pendingInline <- false
                        if depth > 0 then depth <- depth - 1
                        sb.Append('\n') |> ignore
                        sb.Append(indentFor depth) |> ignore
                        sb.Append(trimmed) |> ignore
                else
                    // In script/style/textarea, preserve child content verbatim.
                    // In <pre>, only text content is preserved; child tags
                    // are formatted normally so they get proper indentation.
                    let isPreserveOpening =
                        tagName = "pre" || tagName = "script"
                        || tagName = "style" || tagName = "textarea"
                    if (inScript || inStyle || inTextarea) && not isPreserveOpening then
                        sb.Append(trimmed) |> ignore
                    elif inlineTags.Contains tagName then
                        // Inline element. If already in an inline flow,
                        // continue on the same line; otherwise start one.
                        // Inside <pre>, stay inline with the parent tag.
                        if inlineDepth = 0 then
                            if inPre then
                                () // stay on the same line — <pre> content must not be disturbed
                            elif pendingInline then
                                sb.Append(' ') |> ignore
                            else
                                if sb.Length > 0 && sb.[sb.Length - 1] <> '\n' then
                                    sb.Append('\n') |> ignore
                                sb.Append(indentFor depth) |> ignore
                        inlineDepth <- inlineDepth + 1
                        sb.Append(trimmed) |> ignore
                    else
                        inlineDepth <- 0
                        pendingInline <- false
                        sb.Append('\n') |> ignore
                        sb.Append(indentFor depth) |> ignore
                        sb.Append(trimmed) |> ignore
                        // Trailing newline so children start on a fresh line.
                        // Skip for <pre> — its content must stay inline.
                        if tagName <> "pre" then
                            sb.Append('\n') |> ignore
                    if not isVoid && not (inlineTags.Contains tagName) then
                        depth <- depth + 1
            elif inPre || inScript || inStyle || inTextarea then
                // Text inside preserved blocks. <pre> keeps its original
                // formatting; <script>/<style> content is re-indented to
                // match the current nesting depth.
                if inPre then
                    sb.Append(token) |> ignore
                else
                    let normalized = token.Replace("\r\n", "\n")
                    let mutable firstLine = true
                    for line in normalized.Split('\n') do
                        let trimmed = line.Trim()
                        if trimmed.Length > 0 then
                            if not firstLine then sb.Append('\n') |> ignore
                            sb.Append(indentFor depth) |> ignore
                            sb.Append(trimmed) |> ignore
                            firstLine <- false
                    if not firstLine then sb.Append('\n') |> ignore
            else
                // Text content — inline when inside an inline element,
                // otherwise flows inline with preceding text/inline tags.
                let trimmed = token.Trim()
                if trimmed.Length > 0 then
                    if inlineDepth > 0 then
                        sb.Append(trimmed) |> ignore
                    elif pendingInline then
                        sb.Append(' ') |> ignore
                        sb.Append(trimmed) |> ignore
                    else
                        sb.Append('\n') |> ignore
                        sb.Append(indentFor depth) |> ignore
                        sb.Append(trimmed) |> ignore
                        pendingInline <- true

        let result = sb.ToString().TrimStart().Replace("\r\n", "\n")
        // Collapse consecutive blank lines
        let collapsed = blankLinesRe.Replace(result, "\n")
        collapsed

    /// Format HTML with default options (2-space indent).
    let formatDefault (html: string) : string =
        format HtmlFormatOptions.Default html

    /// Format HTML with custom indent size.
    let formatWithIndent (indentSize: int) (html: string) : string =
        format { HtmlFormatOptions.Default with IndentSize = indentSize } html

    /// Apply HTML optimization based on configured compression level.
    /// This is the main entry point for integration with the build pipeline.
    let optimize (options: HtmlFormatOptions) (html: string) : string =
        match options.CompressionLevel with
        | HtmlCompressionLevel.Safe | HtmlCompressionLevel.Aggressive | HtmlCompressionLevel.Extreme ->
            minify options html
        | _ -> html

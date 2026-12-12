namespace Zest.Djot.Primitives

open Zest.Djot.Model

/// Status of an incremental attribute parse.
type AttributeStatus =
    | Continue
    | Done
    | Fail

/// Incremental parser for djot attribute blocks: `{#id .class key=value %comment}`.
///
/// The grammar is fed slices of the subject (a block line, or the region
/// between special characters in inline content) and reports one of three
/// outcomes. Ported line-for-line from `djot/attributes.lua`.
module AttributeParser =

    type private State =
        | Scanning
        | ScanningId
        | ScanningClass
        | ScanningKey
        | ScanningValue
        | ScanningBareValue
        | ScanningQuotedValue
        | ScanningQuotedValueContinuation
        | ScanningEscaped
        | ScanningEscapedInContinuation
        | ScanningComment
        | Failed
        | Finished
        | Start

    [<AllowNullLiteral>]
    type Parser(subject: string) =

        let matches = ResizeArray<Event>(4)
        let mutable state = Start
        let mutable beginPos = -1
        let mutable lastPos = -1


        member private _.AddMatch(sp: int, ep: int, tag: string) =
            matches.Add { Start = sp; Stop = ep; Annot = tag }

        member private this.Step(pos: int) : State =
            let c = Scan.charAt subject pos
            match state with
            | Start ->
                if c = '{' then Scanning else Failed
            | Failed -> Failed
            | Finished -> Finished
            | Scanning ->
                if Scan.isSpace c then Scanning
                elif c = '}' then Finished
                elif c = '#' then
                    beginPos <- pos
                    ScanningId
                elif c = '%' then
                    beginPos <- pos
                    ScanningComment
                elif c = '.' then
                    beginPos <- pos
                    ScanningClass
                elif Scan.isAlnum c || c = '_' || c = ':' || c = '-' then
                    beginPos <- pos
                    ScanningKey
                else Failed
            | ScanningComment ->
                if c = '%' then Scanning
                elif c = '}' then Finished
                else ScanningComment
            | ScanningId ->
                if (not (Scan.isSpace c) && not (Scan.isPunct c)) || c = '_' || c = '-' || c = ':' then ScanningId
                elif c = '}' then
                    if lastPos > beginPos then this.AddMatch(beginPos + 1, lastPos, "id")
                    beginPos <- -1
                    Finished
                elif Scan.isSpace c then
                    if lastPos > beginPos then this.AddMatch(beginPos + 1, lastPos, "id")
                    beginPos <- -1
                    Scanning
                else Failed
            | ScanningClass ->
                if (not (Scan.isSpace c) && not (Scan.isPunct c)) || c = '_' || c = '-' || c = ':' then ScanningClass
                elif c = '}' then
                    if lastPos > beginPos then this.AddMatch(beginPos + 1, lastPos, "class")
                    beginPos <- -1
                    Finished
                elif Scan.isSpace c then
                    if lastPos > beginPos then this.AddMatch(beginPos + 1, lastPos, "class")
                    beginPos <- -1
                    Scanning
                else Failed
            | ScanningKey ->
                if c = '=' then
                    this.AddMatch(beginPos, lastPos, "key")
                    beginPos <- -1
                    ScanningValue
                elif Scan.isAlnum c || c = '_' || c = ':' || c = '-' then ScanningKey
                else Failed
            | ScanningValue ->
                if c = '"' then
                    beginPos <- pos
                    ScanningQuotedValue
                elif Scan.isAlnum c || c = '_' || c = ':' || c = '-' then
                    beginPos <- pos
                    ScanningBareValue
                else Failed
            | ScanningBareValue ->
                if Scan.isAlnum c || c = '_' || c = ':' || c = '-' then ScanningBareValue
                elif c = '}' then
                    this.AddMatch(beginPos, lastPos, "value")
                    beginPos <- -1
                    Finished
                elif Scan.isSpace c then
                    this.AddMatch(beginPos, lastPos, "value")
                    beginPos <- -1
                    Scanning
                else Failed
            | ScanningEscaped -> ScanningQuotedValue
            | ScanningEscapedInContinuation -> ScanningQuotedValueContinuation
            | ScanningQuotedValue ->
                if c = '"' then
                    this.AddMatch(beginPos + 1, lastPos, "value")
                    beginPos <- -1
                    Scanning
                elif c = '\n' then
                    this.AddMatch(beginPos + 1, lastPos, "value")
                    beginPos <- -1
                    ScanningQuotedValueContinuation
                elif c = '\\' then ScanningEscaped
                else ScanningQuotedValue
            | ScanningQuotedValueContinuation ->
                if beginPos < 0 then beginPos <- pos
                if c = '"' then
                    this.AddMatch(beginPos, lastPos, "value")
                    beginPos <- -1
                    Scanning
                elif c = '\n' then
                    this.AddMatch(beginPos, lastPos, "value")
                    beginPos <- -1
                    ScanningQuotedValueContinuation
                elif c = '\\' then ScanningEscapedInContinuation
                else ScanningQuotedValueContinuation

        /// Feed the slice `[startPos, endPos]`, returning the status and the
        /// position reached (`done` → final `}`, `fail` → offending char,
        /// `continue` → last parsed char).
        member this.Feed(startPos: int, endPos: int) : AttributeStatus * int =
            let mutable pos = startPos
            let mutable result = None
            while result.IsNone && pos <= endPos do
                state <- this.Step(pos)
                match state with
                | Finished -> result <- Some(AttributeStatus.Done, pos)
                | Failed ->
                    lastPos <- pos
                    result <- Some(AttributeStatus.Fail, pos)
                | _ ->
                    lastPos <- pos
                    pos <- pos + 1
            match result with
            | Some r -> r
            | None -> (AttributeStatus.Continue, endPos)

        member this.GetMatches() = matches :> seq<Event>

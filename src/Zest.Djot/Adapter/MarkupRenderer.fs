namespace Zest.Djot.Adapter

open System
open Zest.Djot
open Zest.Djot.Model

/// Markup dialect a pipeline can select at the file level.
type MarkupFormat =
    | Djot
    | Markdown

    member this.Extension =
        match this with
        | Djot -> ".djot"
        | Markdown -> ".md"

    member this.Name =
        match this with
        | Djot -> "djot"
        | Markdown -> "markdown"

/// Result of rendering one document: the HTML plus any parser warnings.
type RenderedDocument =
    { Html: string
      Warnings: Warning list }

/// Minimal contract a static-site pipeline needs from a markup engine.
///
/// The adapter deliberately depends on nothing but `Zest.Djot` itself, so a
/// host can treat Djot (or a Markdown engine implementing the same
/// interface) as one interchangeable stage.
type IMarkupRenderer =
    abstract Format: MarkupFormat
    /// Render markup, returning the HTML and the warnings raised.
    abstract Render: source: string -> RenderedDocument
    /// Render markup, discarding warnings.
    abstract RenderToHtml: source: string -> string

/// Djot implementation of `IMarkupRenderer`.
type DjotRenderer() =
    interface IMarkupRenderer with
        member _.Format = Djot

        member _.Render(source: string) =
            let warnings = ResizeArray<Warning>()
            let html = Djot.toHtmlWith warnings.Add source
            { Html = html; Warnings = List.ofSeq warnings }

        member _.RenderToHtml(source: string) = Djot.toHtml source

/// Helpers for hosts that pick an engine by extension.
module MarkupAdapter =

    let formatOfExtension (extension: string) =
        match extension.ToLowerInvariant() with
        | ".djot" -> Some Djot
        | ".md" | ".markdown" -> Some Markdown
        | _ -> None

    /// The default renderer for a format, when the package provides one.
    let tryCreate (format: MarkupFormat) : IMarkupRenderer option =
        match format with
        | Djot -> Some(DjotRenderer() :> IMarkupRenderer)
        | Markdown -> None

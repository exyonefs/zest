namespace Zest.Djot.Model

open System
open System.Collections.Generic
open System.Text.RegularExpressions

/// Attribute map for an AST node.
///
/// Sorted by ordinal key so iteration is deterministic and matches the
/// reference implementation, which sorts attribute keys before rendering.
type Attributes = SortedDictionary<string, string>

module Attributes =

    let create () = SortedDictionary<string, string>(StringComparer.Ordinal)

    let ofSeq (pairs: (string * string) seq) =
        let d = create ()
        for (k, v) in pairs do d.[k] <- v
        d

    let copy (source: Attributes) =
        if isNull source then create ()
        else
            let d = create ()
            for kv in source do d.[kv.Key] <- kv.Value
            d

    let private spaces = Regex("[ \t\n\r\f\v]+", RegexOptions.CultureInvariant)

    /// Insert one attribute, normalizing whitespace and merging `class`.
    let insert (attr: Attributes) (key: string) (value: string) =
        let v = spaces.Replace(value, " ")
        if key = "class" then
            match attr.TryGetValue "class" with
            | true, existing -> attr.["class"] <- existing + " " + v
            | _ -> attr.["class"] <- v
        else
            attr.[key] <- v

    /// Copy every attribute from `source` into `target`.
    let copyInto (target: Attributes) (source: Attributes) =
        if not (isNull source) then
            for kv in Seq.toArray source do
                insert target kv.Key kv.Value

    let tryGet (attr: Attributes) (key: string) =
        if isNull attr then None
        else
            match attr.TryGetValue key with
            | true, v -> Some v
            | _ -> None

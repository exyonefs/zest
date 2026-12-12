namespace Zest.Djot.Model

open System

/// A parser event: an inclusive source range and an annotation such as
/// `+para`, `-strong`, `str`, `blankline` or `+list_item|-`.
///
/// Positions are 0-based internally; the public event API converts them to
/// the 1-based byte positions used by the reference implementation.
[<Struct>]
type Event =
    { Start: int
      Stop: int
      Annot: string }

/// A parser warning. `Position` is a 0-based source index.
type Warning =
    { Position: int
      Message: string }

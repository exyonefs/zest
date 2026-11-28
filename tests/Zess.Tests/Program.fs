module Zess.Tests.Program

open System
open Zest.Compiler.Zess

let mutable failures = 0

let check name condition =
    if condition then printfn "PASS %s" name
    else
        failures <- failures + 1
        eprintfn "FAIL %s" name

let cssOf (source: string) =
    Zess.clearCaches()
    Parser.clearCache()
    CssWriter.CompileCache.clearCache()
    Zess.processText source

let contains (needle: string) (text: string) = text.Contains(needle, StringComparison.Ordinal)

[<EntryPoint>]
let main _ =
    check "variables_and_color_functions"
        (contains "color: #3b82f6;" (cssOf "$primary: #3b82f6\r\n.a { color: $primary; }"))

    check "mixin_with_parameters"
        (contains "padding: 16px;" (cssOf "@mixin c($p) {\r\n  padding: $p;\r\n}\r\n.a {\r\n  @include c(16px);\r\n}"))

    check "calc_expression"
        (contains "calc(25px)" (cssOf "$w: 100px;\r\n.a { width: calc($w / 4); }"))

    check "each_map_expansion"
        (let css = cssOf "$palette: (primary: #3b82f6, accent: #ef4444);\r\n@each $k, $v in $palette {\r\n  .text-#{$k} { color: $v; }\r\n}"
         contains ".text-primary" css && contains "#3b82f6" css && contains ".text-accent" css)

    check "else_if_false_condition"
        (let css = cssOf "@if 1 > 2 {\r\n  .a { color: red }\r\n} @else if 1 > 2 {\r\n  .b { color: green }\r\n} @else {\r\n  .c { color: blue }\r\n}"
         (not (contains ".b" css)) && contains ".c" css)

    check "else_if_true_condition"
        (contains ".b" (cssOf "@if 1 > 2 {\r\n  .a { color: red }\r\n} @else if 3 > 2 {\r\n  .b { color: green }\r\n} @else {\r\n  .c { color: blue }\r\n}"))

    check "apply_composition_class"
        (contains "align-items: center;" (cssOf ".x {\r\n  @apply flex-center;\r\n}"))

    check "ampersand_in_middle_of_selector"
        (contains ".active .card" (cssOf ".card {\r\n  .active & { color: red }\r\n}"))

    check "nested_supports_keeps_parent"
        (contains ".card {\r\n  display: grid;" (cssOf ".card {\r\n  @supports (display: grid) {\r\n    display: grid;\r\n  }\r\n}"))

    check "builtin_output_within_2020_field_baseline"
        (let css = cssOf "@use \"zest:all\";\r\n.probe { color: red; }"
         let forbidden = [ "aspect-ratio:"; "backdrop-filter:"; "margin-inline:"; "padding-inline:"
                           "margin-block:"; "padding-block:"; "inset:"; "color-mix("; "oklch("; "@container"; "@layer" ]
         forbidden |> List.forall (fun field -> not (contains field css)))

    check "gap_utilities_use_2020_safe_sibling_margins"
        (let css = cssOf "@use \"zest:utilities\";\r\n.probe { color: red; }"
         contains ".gap-1 > * + *" css && contains "margin-left: 0.25rem;" css)

    check "hue_complement_function"
        (contains "#00ffff" (cssOf ".a { color: hue-complement(#ff0000); }"))

    check "source_map_has_vlq_mappings"
        (let css, map = Zess.processTextWithMap "sample.zess" ".a { color: red; }"
         contains "sourceMappingURL=data:application/json;base64," css
         && contains "\"mappings\"" map
         && contains "\"sources\":[\"sample.zess\"]" map)

    check "parse_errors_not_cached"
        (Parser.clearCache()
         CoreParser.clearErrors()
         let bad = ".a {\r\n  color: red;\r\n  ???\r\n}"
         Parser.parse bad |> ignore
         let first = CoreParser.getErrors().Length
         Parser.parse bad |> ignore
         first > 0 && CoreParser.getErrors().Length > 0)

    check "error_bag_is_isolated_after_clear"
        (CoreParser.clearErrors()
         CoreParser.getErrors().Length = 0)

    if failures > 0 then
        eprintfn "%d test(s) failed." failures
        1
    else
        printfn "All Zess tests passed."
        0

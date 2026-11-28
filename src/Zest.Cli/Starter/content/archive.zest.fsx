// @layout default
// @title Archive
// @description Every post, grouped by year.

open Zest.Markup

// sitePages() returns every content page with its front matter already parsed.
// The feeds use the same call; dates are always "yyyy-MM-dd" strings. Grouping
// by year is the reason this page stays in F# — Zeta has no group-by.
let posts =
    sitePages ()
    |> Array.filter (fun p -> p.date <> "")
    |> Array.sortByDescending (fun p -> p.date)

let sections =
    posts
    |> Array.groupBy (fun p -> p.date.Substring(0, 4))
    |> Array.sortByDescending fst
    |> Array.map (fun (year, items) ->
        let list =
            items
            |> Array.map (fun p ->
                // Same shape as the home listing: a linked title and, when the
                // front matter has one, the description that tells the reader
                // what the post is about without opening it.
                let children =
                    [ timeClass "post-list__date" p.date [ text p.date ]
                      h3Class "post-list__title" [ aHref p.url p.title ] ]
                    @ (if p.description = "" then
                           []
                       else
                           [ pClass "post-list__excerpt" [ text p.description ] ])

                liClass "post-list__item" [ fragmentLines children ])
            |> String.concat "\n"
        sectionClass "archive__year"
            [ h2 [ text year ]
              olClass "post-list" [ list ] ])
    |> String.concat "\n"

printfn "%s" (divClass "archive" [ sections ])

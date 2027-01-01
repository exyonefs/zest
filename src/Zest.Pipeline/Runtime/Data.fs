namespace Zest.Pipeline

open System
open System.Collections.Generic
open System.IO
open System.Text.Json

/// Structured data helpers for build scripts. Paths are resolved against the
/// supplied root; the functions do not know which project directory that is.
module Data =

    let private resolve (root: string) (path: string) =
        if Path.IsPathRooted path then path else Path.Combine(root, path)

    let rec private jsonNative (element: JsonElement) : obj =
        match element.ValueKind with
        | JsonValueKind.Object ->
            element.EnumerateObject()
            |> Seq.map (fun property -> property.Name, jsonNative property.Value)
            |> dict
            |> box
        | JsonValueKind.Array ->
            element.EnumerateArray()
            |> Seq.map jsonNative
            |> Seq.toArray
            |> box
        | JsonValueKind.String -> box (element.GetString())
        | JsonValueKind.Number ->
            match element.TryGetInt64() with
            | true, value -> box value
            | _ -> box (element.GetDouble())
        | JsonValueKind.True -> box true
        | JsonValueKind.False -> box false
        | _ -> null

    /// Parse a JSON file into dictionaries, arrays and scalar .NET values.
    let loadJson (root: string) (path: string) : obj =
        let full = resolve root path
        jsonNative (JsonSerializer.Deserialize<JsonElement>(File.ReadAllText full))

    /// Read the flat `key = value` subset of TOML historically exposed to
    /// scripts. Sections and comments are skipped; values remain strings.
    let loadToml (root: string) (path: string) : IDictionary<string, obj> =
        let full = resolve root path
        let values = Dictionary<string, obj>()
        for line in File.ReadAllLines full do
            let trimmed = line.Trim()
            if not (trimmed.StartsWith("#") || trimmed.StartsWith("[") || String.IsNullOrWhiteSpace trimmed) then
                let separator = trimmed.IndexOf('=')
                if separator > 0 then
                    let key = trimmed.[..separator - 1].Trim()
                    let value = trimmed.[separator + 1..].Trim().Trim('"', '\'')
                    values.[key] <- box value
        values :> IDictionary<string, obj>

    /// Read an environment variable. An unset or empty variable is `None`;
    /// callers do not have to distinguish an empty string from absence.
    let loadEnv (key: string) : string option =
        match Environment.GetEnvironmentVariable(key) with
        | null -> None
        | value when value = "" -> None
        | value -> Some value

    /// Serialize a script value to indented JSON.
    let toJson (value: obj) : string =
        JsonSerializer.Serialize(value, JsonSerializerOptions(WriteIndented = true))

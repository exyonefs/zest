namespace Zest.Zess

open System
open System.IO
open System.Security.Cryptography
open System.Text

/// One immutable CSS fragment plus the cascade layers it introduces relative
/// to its own output position.
type ZessArtifact = {
    Css: string
    Layers: string list
    Assets: ZessAsset list
}

/// Disposable content-addressed store for compiled fragments. The key already
/// includes the compiler revision, options and every input hash, so entries
/// need no invalidation protocol. A missing or corrupt entry is a miss.
module ZessArtifactStore =

    let private formatVersion = "ZESS3"

    let private hashText (text: string) =
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes text)).ToLowerInvariant()

    let private entryPath (directory: string) (key: string) =
        Path.Combine(directory, "v2", key.Substring(0, 2), key + ".zcss")

    let tryRead (directory: string) (key: string) : ZessArtifact option =
        try
            let path = entryPath directory key
            if not (File.Exists path) then None
            else
                let text = File.ReadAllText(path, Encoding.UTF8)
                let first = text.IndexOf('\n')
                if first < 0 then None
                else
                    let secondRelStart = first + 1
                    let secondRel = text.IndexOf('\n', secondRelStart)
                    let thirdRel = if secondRel < 0 then -1 else text.IndexOf('\n', secondRel + 1)
                    if secondRel < 0 || thirdRel < 0 then None
                    else
                        let cssStart = thirdRel + 1
                        let header = text.Substring(0, first).TrimEnd('\r')
                        let layerLine = text.Substring(secondRelStart, secondRel - secondRelStart).TrimEnd('\r')
                        let assetLine = text.Substring(secondRel + 1, thirdRel - secondRel - 1).TrimEnd('\r')
                        let css = text.Substring(cssStart)
                        let parts = header.Split(' ')
                        if parts.Length <> 2 || parts.[0] <> formatVersion || parts.[1] <> hashText css then None
                        elif not (layerLine.StartsWith("layers:", StringComparison.Ordinal)) then None
                        elif not (assetLine.StartsWith("assets:", StringComparison.Ordinal)) then None
                        else
                            let payload = layerLine.Substring("layers:".Length)
                            let layers =
                                if payload.Length = 0 then []
                                else payload.Split('|') |> Array.toList
                            let assetPayload = assetLine.Substring("assets:".Length)
                            let assets =
                                if assetPayload.Length = 0 then []
                                else
                                    assetPayload.Split(',')
                                    |> Array.choose (fun item ->
                                        let bits = item.Split('|')
                                        if bits.Length = 2 then
                                            try
                                                Some { SourcePath = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String bits.[0])
                                                       OutputRelative = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String bits.[1]) }
                                            with _ -> None
                                        else None)
                                    |> Array.toList
                            Some { Css = css; Layers = layers; Assets = assets }
        with _ -> None

    let write (directory: string) (key: string) (artifact: ZessArtifact) =
        try
            let path = entryPath directory key
            let dir = Path.GetDirectoryName path
            Directory.CreateDirectory(dir) |> ignore
            let layers = String.Join("|", artifact.Layers)
            let b64 (v: string) = Convert.ToBase64String(Encoding.UTF8.GetBytes v)
            let assets =
                artifact.Assets
                |> List.map (fun a -> b64 a.SourcePath + "|" + b64 a.OutputRelative)
                |> String.concat ","
            let text =
                formatVersion + " " + hashText artifact.Css + "\n" +
                "layers:" + layers + "\n" +
                "assets:" + assets + "\n" + artifact.Css
            let temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp"
            File.WriteAllText(temp, text, UTF8Encoding(false))
            File.Move(temp, path, true)
        with _ ->
            // The cache is an accelerator. A read-only or racing directory
            // must never turn a correct compilation into a failed build.
            ()

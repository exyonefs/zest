module Zest.Cli.IntegrationTests.CliProcess

open System
open System.Diagnostics
open System.IO

/// Outcome of one CLI invocation.
type CliResult =
    { ExitCode: int
      Output: string
      Error: string }

/// Path to the CLI assembly copied next to the test assembly by ProjectReference.
let cliDll =
    let candidate = Path.Combine(AppContext.BaseDirectory, "zest.dll")
    if not (File.Exists candidate) then
        failwithf "CLI assembly not found at '%s'. Build the test project first." candidate
    candidate

/// Run `dotnet zest.dll <args>` in a separate process with a bounded lifetime.
let run (workingDirectory: string) (args: string list) : CliResult =
    let psi = ProcessStartInfo("dotnet")
    psi.ArgumentList.Add cliDll
    for arg in args do
        psi.ArgumentList.Add arg
    psi.WorkingDirectory <- workingDirectory
    psi.RedirectStandardOutput <- true
    psi.RedirectStandardError <- true
    psi.UseShellExecute <- false

    use child = new Process()
    child.StartInfo <- psi
    child.Start() |> ignore
    let stdout = child.StandardOutput.ReadToEndAsync()
    let stderr = child.StandardError.ReadToEndAsync()
    if not (child.WaitForExit(120_000)) then
        try child.Kill(true) with _ -> ()
        failwithf "CLI process timed out after 120s: %A" args
    child.WaitForExit()
    { ExitCode = child.ExitCode
      Output = stdout.Result
      Error = stderr.Result }

/// Isolated temporary site directory, always removed afterwards.
let withTempSite (action: string -> unit) =
    let dir = Path.Combine(Path.GetTempPath(), "zest-cli-tests-" + Guid.NewGuid().ToString("N"))
    Directory.CreateDirectory dir |> ignore
    try action dir
    finally
        if Directory.Exists dir then Directory.Delete(dir, true)

let writeFile (path: string) (content: string) =
    let parent = Path.GetDirectoryName path
    if not (String.IsNullOrEmpty parent) then Directory.CreateDirectory parent |> ignore
    File.WriteAllText(path, content)

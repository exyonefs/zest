namespace Zest.Pipeline

open System.Diagnostics

/// Captured result of an external command.
type ExecResult = {
    code: int
    stdout: string
    stderr: string
}

/// Run external tools from a build script without inheriting their output
/// into the host log. The caller decides what to report.
module Processes =

    let private quote (argument: string) =
        if argument.Contains ' ' then "\"" + argument + "\"" else argument

    /// Execute `command` with `args`, wait for completion, and return its exit
    /// code plus captured standard output and error.
    let run (command: string) (args: string list) : ExecResult =
        use proc = new Process()
        proc.StartInfo.FileName <- command
        proc.StartInfo.Arguments <- args |> List.map quote |> String.concat " "
        proc.StartInfo.UseShellExecute <- false
        proc.StartInfo.RedirectStandardOutput <- true
        proc.StartInfo.RedirectStandardError <- true
        proc.Start() |> ignore
        let stdout = proc.StandardOutput.ReadToEndAsync()
        let stderr = proc.StandardError.ReadToEndAsync()
        proc.WaitForExit()
        { code = proc.ExitCode; stdout = stdout.Result; stderr = stderr.Result }

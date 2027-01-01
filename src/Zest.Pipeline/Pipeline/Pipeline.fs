namespace Zest.Pipeline

open System

/// Where a pipeline stopped and which earlier stages had already completed.
type PipelineFailure = {
    /// Names of stages that completed successfully, in execution order.
    CompletedStages: string list
    /// Name of the stage that returned an error or threw.
    FailedStage: string
    /// Error returned by the stage, or the exception message it threw.
    Message: string
}

type Stage<'state> = internal {
    Name: string
    Execute: 'state -> Result<'state, string>
}

/// An ordered sequence of named stages over one typed state value.
///
/// The model is deliberately small: stages run sequentially, each receives the
/// previous stage's successful state, and a failure stops the run and reports
/// its position. It owns no scheduler, filesystem layout or site model.
type Pipeline<'state> = private {
    Stages: Stage<'state> list
} with

    /// A pipeline with no stages.
    static member Empty : Pipeline<'state> = { Stages = [] }

    /// Append a stage that can succeed with the next state or report an error.
    member this.Then(name: string, run: 'state -> Result<'state, string>) : Pipeline<'state> =
        if String.IsNullOrWhiteSpace name then
            invalidArg "name" "A pipeline stage requires a non-empty name."
        { Stages = this.Stages @ [ { Name = name; Execute = run } ] }

    /// Append a stage that transforms the state and always succeeds.
    member this.ThenTransform(name: string, transform: 'state -> 'state) : Pipeline<'state> =
        this.Then(name, fun state -> Ok(transform state))

    /// Execute every stage in order. Exceptions are captured as failures of
    /// the stage that threw, so callers get the same completed/failed report
    /// whether a stage returned `Error` or raised.
    member this.Run(initial: 'state) : Result<'state, PipelineFailure> =
        let rec runCompleted (completed: string list) (state: 'state) (remaining: Stage<'state> list) =
            match remaining with
            | [] -> Ok state
            | stage :: rest ->
                let outcome =
                    try stage.Execute state
                    with ex -> Error ex.Message
                match outcome with
                | Ok next -> runCompleted (stage.Name :: completed) next rest
                | Error message ->
                    Error {
                        CompletedStages = List.rev completed
                        FailedStage = stage.Name
                        Message = message
                    }
        runCompleted [] initial this.Stages

    /// Names of configured stages in execution order.
    member this.StageNames : string list =
        this.Stages |> List.map (fun stage -> stage.Name)

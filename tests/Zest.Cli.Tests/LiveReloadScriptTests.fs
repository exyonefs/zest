namespace Zest.Cli.Tests

open System
open Xunit
open Zest.Cli.Runtime

module LiveReloadScriptTests =

    let private occurrences (needle: string) (text: string) =
        text.Split([| needle |], StringSplitOptions.None).Length - 1

    /// The injected client used to retry WebSocket and SSE independently: the
    /// fallback path opened a fresh EventSource every few seconds and never
    /// closed the previous one, so streams piled up on the server and flooded
    /// its request log. One creation site per transport is what keeps at most
    /// one stream alive.
    [<Fact>]
    let GetLiveReloadScript_DeclaresOneConnectionPerTransport () =
        use hub = new LiveReloadHub(8081)
        let script = hub.GetLiveReloadScript()
        Assert.Equal(1, occurrences "new WebSocket(" script)
        Assert.Equal(1, occurrences "new EventSource(" script)

    /// Falling back to SSE is terminal: once it is chosen the WebSocket ladder
    /// must not restart beside the SSE one.
    [<Fact>]
    let GetLiveReloadScript_AfterFallback_StopsRetryingWebSocket () =
        use hub = new LiveReloadHub(8081)
        Assert.Contains("if (mode === 'sse') return;", hub.GetLiveReloadScript())

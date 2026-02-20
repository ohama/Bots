# Domain Pitfalls: F# Slack Bot Port

**Domain:** Python-to-F# port — Slack Socket Mode bots with subprocess management
**Researched:** 2026-02-20
**Confidence:** HIGH — all pitfalls verified against dotnet/runtime issues, Slack official docs, and community post-mortems

---

## Critical Pitfalls

Mistakes that cause silent failures, permanent deadlocks, or complete rewrites.

---

### Pitfall 1: ClientWebSocket Concurrent Send Deadlock

**What goes wrong:** `ClientWebSocket` in .NET enforces a strict constraint: at most one outstanding `SendAsync` and one outstanding `ReceiveAsync` may be in-flight simultaneously. Calling `SendAsync` from two places at the same time (e.g., sending an acknowledgment while a heartbeat ping sender fires) throws `InvalidOperationException: There is already one outstanding 'SendAsync' call for this WebSocket instance`. In F# async workflows this surfaces as an `AggregateException` wrapping the real error, making it hard to diagnose.

**Why it happens:** The Slack Socket Mode loop needs to do two things concurrently: (1) continuously receive messages from Slack, and (2) send acknowledgment frames back. Without a send serializer, any concurrent code that calls `SendAsync` will race.

**Consequences:** Bot crashes with an unhandled exception, drops the WebSocket connection, and Slack begins retrying events — which means duplicate processing when reconnect occurs.

**Prevention:**
- Use a dedicated `MailboxProcessor` or `SemaphoreSlim(1,1)` as a send queue. All outgoing frames (acks, pings) go through this single serialized sender.
- Never call `ws.SendAsync` directly from event handler code. Always post to the send queue.
- Pattern: one long-running `receiveLoop` and one `sendAgent` that serializes all writes.

**Detection:** `InvalidOperationException` mentioning "outstanding SendAsync". Also watch for bot connection drops that correlate with high message volume.

**Phase:** Connection foundation phase (WebSocket implementation).

---

### Pitfall 2: Slack Envelope Acknowledgment Must Happen Within 3 Seconds — Before Business Logic

**What goes wrong:** Slack Socket Mode requires your app to reply with `{"envelope_id": "<id>"}` within 3 seconds of receiving any event. If you start processing the event (e.g., spawning a Claude CLI subprocess that runs for 120 seconds) before sending the ack, Slack will retry the event — causing duplicate processing of the same message.

**Why it happens:** The natural port of the Python `slack_bolt` framework hides this: bolt sends the ack automatically before calling your handler. Without bolt, you must implement the ack-first pattern explicitly.

**Consequences:** Every Claude bot invocation gets retried 2–3 times by Slack, triggering multiple Claude subprocess calls per user message. Session guards help but the race window exists.

**Prevention:**
- Ack immediately upon parsing the envelope: send `{"envelope_id": envelope_id}` before doing any work.
- Process the business logic asynchronously after the ack is sent.
- Pattern: `parse envelope → send ack → Async.Start(handleEvent)`
- The existing Python bots rely on bolt's auto-ack; this must be reimplemented explicitly.

**Detection:** Slack logs show `x-slack-retry-num: 1` or `x-slack-retry-num: 2` headers on events. Bot produces duplicate responses.

**Phase:** Slack protocol implementation phase.

---

### Pitfall 3: Process Output Buffer Deadlock When Capturing Claude CLI Stdout + Stderr

**What goes wrong:** When redirecting both `StandardOutput` and `StandardError` on a `System.Diagnostics.Process`, the OS allocates fixed-size pipes. If Claude CLI writes enough output to fill the pipe buffer and the parent process is not reading it (e.g., blocked on `WaitForExit`), the child process blocks on its next write. The parent is waiting for the child to exit; the child is waiting for the parent to drain the buffer. Neither can proceed: permanent deadlock.

**Why it happens:** This is a known .NET pitfall documented in `ProcessStartInfo.RedirectStandardOutput` remarks. Claude CLI can produce large outputs (responses can be thousands of characters), making buffer overflow a real risk.

**Consequences:** Bot hangs indefinitely, never responds, and the 120-second timeout never fires because the bot never reaches the `WaitForExit` call.

**Prevention:**
- Use `BeginOutputReadLine()` / `BeginErrorReadLine()` with event handlers for async reading. Do NOT call `process.StandardOutput.ReadToEnd()` synchronously while also calling `WaitForExit()`.
- Alternative: read stdout and stderr on separate threads (or tasks) concurrently with waiting for exit.
- In F# async: use `Async.StartChild` to read both streams concurrently, then `WaitForExitAsync` (available in .NET 5+).
- Pattern (safe):
  ```fsharp
  let readOutputAsync (proc: Process) = async {
      let! stdout = proc.StandardOutput.ReadToEndAsync() |> Async.AwaitTask
      let! stderr = proc.StandardError.ReadToEndAsync() |> Async.AwaitTask
      return stdout, stderr
  }
  // Run reads concurrently with process, not after WaitForExit
  ```
  Note: even `ReadToEndAsync` called sequentially can deadlock if stderr fills before stdout is read. Both must run concurrently.

**Detection:** Bot hangs on Claude subprocess calls with no timeout firing. Process remains alive indefinitely. Add a watchdog log before and after `WaitForExitAsync`.

**Phase:** Claude subprocess implementation phase.

---

### Pitfall 4: F# `Async.AwaitTask` Wraps Exceptions in `AggregateException`

**What goes wrong:** When a .NET `Task` (returned by `ClientWebSocket.ReceiveAsync`, `SendAsync`, `Process.WaitForExitAsync`, etc.) fails with an exception, `Async.AwaitTask` wraps it in an `AggregateException`. If your `try/with` block catches `WebSocketException` or `OperationCanceledException`, it will never match — the actual exception is buried inside the `AggregateException.InnerException`.

**Why it happens:** F# `async` and .NET `Task` have different exception-propagation conventions. C# `await` automatically unwraps the first inner exception; `Async.AwaitTask` does not.

**Consequences:** Exception handlers never fire. Reconnection logic never triggers. Bot appears to hang silently on connection drops.

**Prevention:**
- Use the community `AwaitTaskCorrect` helper that unwraps single inner exceptions:
  ```fsharp
  let awaitTask (t: Task) = async {
      let! _ = Async.AwaitTask t
      ()
  }
  // Or use task { } CE directly throughout — it handles exceptions like C# await
  ```
- Prefer the `task { }` computation expression (available natively in .NET 6+ / F# 6+) for code that heavily interoperates with Task-returning APIs. Reserve `async { }` for pure F# code.
- When using `async { }`, always test exception handling paths explicitly.

**Detection:** `try/with` blocks that never trigger on network failures. Silent failures in reconnect logic.

**Phase:** Connection foundation phase; must be resolved before implementing reconnect logic.

---

### Pitfall 5: MailboxProcessor Silently Dies on Unhandled Exception

**What goes wrong:** If any exception propagates out of a `MailboxProcessor`'s body function, the agent stops processing messages. No error is surfaced by default — the queue fills up, `Post` calls succeed (the queue is still there), but messages are never consumed. The bot appears to be running but stops responding.

**Why it happens:** `MailboxProcessor` is designed for actor-model concurrency; it does not restart automatically or propagate exceptions to callers by default.

**Consequences:** Session guard agents, send queue agents, or event dispatch agents silently stop. Bot accepts Slack messages but never processes them.

**Prevention:**
- Every `MailboxProcessor` body must have a top-level `try/with` that catches all exceptions, logs them, and re-enters the receive loop (or restarts the agent).
- Subscribe to `mailbox.Error` event for observability:
  ```fsharp
  agent.Error.Add(fun ex ->
      log $"Agent crashed: {ex.Message}"
      // restart logic here
  )
  ```
- Pattern: wrap the entire `let rec loop ()` in `try/with` with restart semantics.

**Detection:** Bot receives Slack events (WebSocket alive) but produces no responses. Agent message queue depth grows without bound.

**Phase:** Any phase that introduces MailboxProcessor agents.

---

## Moderate Pitfalls

Mistakes that cause incorrect behavior or significant debugging time.

---

### Pitfall 6: Porting Python's Global Mutable Dicts Directly to F# `ref` or `mutable`

**What goes wrong:** The Python bots use module-level mutable dictionaries (`SESSION_RUNNING`, `THREAD_DIRS`) for state. The temptation when porting is to translate these directly to `let mutable sessionRunning = Dictionary<string, bool>()` at module scope. This works but is an anti-pattern in F# that causes race conditions: `mutable` values cannot be safely shared across async workflows without explicit locking, and F# closures over `mutable` values capture the variable by value at the time of capture (not by reference).

**Why it happens:** Python's GIL provides implicit protection for simple dict operations. .NET's thread pool has no such protection — concurrent async continuations can corrupt the dictionary.

**Consequences:** Race conditions in session guards; the existing Python bug (race between lock release and next request) is made worse in .NET where concurrency is truly parallel.

**Prevention:**
- Model shared state as a `MailboxProcessor<StateMsg>` agent. The single-reader guarantee of MailboxProcessor makes all state transitions sequential without locks.
- Alternative: use `ConcurrentDictionary<'K,'V>` for simple cases.
- Do not use `Dictionary` with `lock` unless you have proven understanding of what's being locked.
- Pattern:
  ```fsharp
  type StateMsg =
      | IsRunning of string * AsyncReplyChannel<bool>
      | SetRunning of string * bool
  ```

**Detection:** Intermittent "already processing" responses when the bot was not actually processing. Lost state entries.

**Phase:** State management phase; design this before implementing any bot logic.

---

### Pitfall 7: Slack Socket Mode WebSocket URL Expires and Must Be Refreshed

**What goes wrong:** The WebSocket URL returned by `apps.connections.open` is not permanent. Slack sends a `{"type": "disconnect", "reason": "refresh_requested"}` message periodically (roughly every few hours). If the bot treats this as a fatal error and exits (or if reconnect logic calls `apps.connections.open` only on startup), the bot goes silent without any container restart.

**Why it happens:** Unlike a static endpoint, Socket Mode URL is session-scoped. Most tutorial implementations show the happy path but don't implement the reconnect loop.

**Consequences:** Bot silently stops receiving events after a few hours. Only restarting the Docker container recovers it. This matches the real-world issue observed in Node.js SDK deployments where "socket mode stops responding after a few days."

**Prevention:**
- Parse every WebSocket message for `type = "disconnect"`.
- On `disconnect`, close the current WebSocket cleanly, call `apps.connections.open` again for a fresh URL, and reconnect.
- Implement an outer reconnect loop that wraps the inner receive loop:
  ```fsharp
  let rec connectAndRun () = async {
      let! url = openConnection token
      try
          do! receiveLoop url
      with ex ->
          log $"Connection dropped: {ex.Message}"
      do! Async.Sleep 5000
      return! connectAndRun ()
  }
  ```
- Test reconnect explicitly using `&debug_reconnects=true` URL parameter (shortens reconnect cycle to 360 seconds).

**Detection:** Bot responds normally for hours, then stops responding with no container restart. WebSocket connection state shows `Closed`.

**Phase:** Connection foundation phase.

---

### Pitfall 8: Not Handling Slack's Retry Events Causes Duplicate Processing

**What goes wrong:** When Slack retries an event (because ack was late or missed), the duplicate event arrives with an `x-slack-retry-num` header. In Socket Mode, this appears in the JSON payload as a `retry_attempt` field or in connection headers. Without deduplication, the Claude bot spawns a second subprocess for the same user message.

**Why it happens:** The Python bolt framework filters retries automatically. Reimplementing Socket Mode from scratch means reimplementing this filter too.

**Consequences:** User receives multiple responses. Two Claude subprocesses compete for the same session ID. Session guard (`SESSION_RUNNING`) may block the second attempt, but the first still fires.

**Prevention:**
- Track recently seen `envelope_id` values in a bounded cache (e.g., last 100 envelope IDs with a TTL of 60 seconds).
- Reject any envelope whose ID is already in the cache.
- Alternatively: rely on the session guard for the Claude bot (it already blocks concurrent runs per thread), but log and discard the duplicate attempt explicitly.

**Detection:** User reports receiving two identical bot responses. Logs show same `thread_ts` processed twice within seconds.

**Phase:** Slack protocol implementation phase.

---

### Pitfall 9: F# `async { }` Cold Semantics — Computation Not Started Until Explicitly Run

**What goes wrong:** In Python, calling an `async def` function immediately schedules it. In F#, `async { }` creates a cold computation — nothing runs until you call `Async.Start`, `Async.RunSynchronously`, or `Async.StartWithContinuations`. The common mistake is writing `let _ = handleEvent event` where `handleEvent` returns `Async<unit>` and assuming it runs — it does not. The computation is created and immediately garbage-collected.

**Why it happens:** Python async and F# async have opposite default behaviors. Python is hot; F# async is cold.

**Consequences:** Event handlers silently do nothing. No exceptions, no logs — the computation is simply never executed.

**Prevention:**
- After creating an async computation that should run in the background, always call `Async.Start` (fire-and-forget) or `Async.StartChild` (supervised).
- Lint rule: treat any `Async<unit>` that isn't bound with `let!` or started as a bug.
- Prefer `task { }` CE when interoperating with .NET; tasks are hot and start immediately.

**Detection:** Event handlers produce no log output and no responses. No exceptions thrown.

**Phase:** Any phase; should be caught in echo bot implementation (simplest bot) before moving to complex bots.

---

### Pitfall 10: Docker Image Uses SDK Image in Final Stage

**What goes wrong:** Multi-stage .NET Docker builds require two stages: `mcr.microsoft.com/dotnet/sdk` for building and `mcr.microsoft.com/dotnet/runtime` (or `aspnet`) for running. A common mistake is forgetting the second stage and shipping the SDK image, which is 800MB+ vs. ~220MB for the runtime image.

**Why it happens:** Single-stage builds work locally; the size penalty isn't obvious until CI or deployment.

**Consequences:** Image sizes over 1GB. Long pull times on deployment. Security exposure from build tooling in production.

**Prevention:**
- Always use two-stage Dockerfile:
  ```dockerfile
  FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
  WORKDIR /app
  COPY *.fsproj .
  RUN dotnet restore          # separate layer for cache
  COPY . .
  RUN dotnet publish -c Release -o /out

  FROM mcr.microsoft.com/dotnet/runtime:9.0
  WORKDIR /app
  COPY --from=build /out .
  ENTRYPOINT ["dotnet", "BotName.dll"]
  ```
- Use `-slim` or `alpine` variants if startup time is critical.
- Copy `.fsproj` and run `restore` before copying source — preserves Docker layer cache across source-only changes.

**Detection:** Final Docker image size is over 500MB. `docker images` shows SDK layer in the final image.

**Phase:** Docker/deployment phase.

---

### Pitfall 11: `CancellationToken` Not Threaded Through the WebSocket Lifecycle

**What goes wrong:** `ClientWebSocket.ReceiveAsync` and `SendAsync` both accept a `CancellationToken`. If the token passed is `CancellationToken.None`, there is no way to cleanly shut down the WebSocket loop (e.g., on SIGTERM or Docker stop). The process hangs for 30 seconds before Docker force-kills it, leaving Slack in a state where it keeps retrying the last event.

**Why it happens:** Adding cancellation tokens after the fact is painful; skipping them initially is the path of least resistance.

**Consequences:** Unclean shutdown leaves the TCP connection open. Slack may retry the last event. On restart, duplicate processing occurs.

**Prevention:**
- Create a `CancellationTokenSource` at startup and thread its token through all async operations.
- Wire `Console.CancelKeyPress` and SIGTERM handlers to cancel the token.
- In F#, `Async.CancellationToken` provides the current token within a workflow; use it when calling Task-returning APIs:
  ```fsharp
  let! token = Async.CancellationToken
  let! result = ws.ReceiveAsync(buffer, token) |> Async.AwaitTask
  ```

**Detection:** `docker stop` takes longer than 10 seconds. Slack logs show reconnect attempts from the bot's old connection after restart.

**Phase:** Connection foundation phase; design from the start.

---

## Minor Pitfalls

Mistakes that cause annoyance but are fixable without rewrites.

---

### Pitfall 12: Subprocess Working Directory Not Inherited Correctly

**What goes wrong:** The Claude bot's `/cd` command sets a per-thread working directory stored in `THREAD_DIRS`. When spawning the Claude subprocess, this directory must be passed as `WorkingDirectory` on `ProcessStartInfo`. Forgetting to set it means Claude always runs in the container's default directory, and `/pwd` always returns the wrong path.

**Prevention:**
- Set `ProcessStartInfo.WorkingDirectory` explicitly for every subprocess invocation.
- Validate the directory exists before spawning: if the directory was deleted since the last `/cd`, return a user-visible error rather than falling back silently.

**Phase:** Claude subprocess implementation phase.

---

### Pitfall 13: F# Discriminated Unions Not Used for Slack Message Types

**What goes wrong:** Parsing Slack Socket Mode messages as raw `JsonElement` or `Dictionary<string,obj>` throughout the codebase leads to runtime key-not-found exceptions when Slack changes its payload shape (or when an unexpected message type arrives). This is the Python-style approach and loses the main benefit of porting to F#.

**Prevention:**
- Define a discriminated union for all known Slack message types:
  ```fsharp
  type SlackMessage =
      | Hello of {| numConnections: int |}
      | Disconnect of {| reason: string |}
      | EventsApi of {| envelopeId: string; payload: SlackEvent |}
      | Unknown of string
  ```
- Deserialize into the union at the boundary; use `Unknown` for unrecognized types rather than crashing.
- The `Unknown` case also serves as the retry-detection point.

**Detection:** Runtime `KeyNotFoundException` on Slack payloads. Unhandled message types crash the bot.

**Phase:** Slack protocol implementation phase.

---

### Pitfall 14: Thread-Per-Slack-Event Model Exhausts Thread Pool

**What goes wrong:** Each Slack event handling spawns a long-running operation (Claude CLI, 120 seconds). If `Async.Start` is called for each event, and the thread pool is exhausted (default .NET thread pool saturates at ~1000 threads but each long-running task holds a thread), new events time out waiting for a thread.

**Prevention:**
- Use `Async.StartChild` with `Async.Parallel` bounded by a semaphore, or use the existing session guard (which already prevents concurrent runs per thread) as the natural back-pressure mechanism.
- Log a warning when the session guard rejects a request — this indicates load the bot was not designed for.
- For the Run bot (fast commands), `Async.Start` is fine since commands complete in < 1 second.

**Phase:** Claude subprocess implementation phase.

---

### Pitfall 15: Missing `thread_ts` in Slack Reply Causes Top-Level Channel Post

**What goes wrong:** The Python echo bot already has this bug: `say()` without `thread_ts` posts to the channel top-level instead of as a thread reply. When porting, replicating this bug means users receive replies in the channel rather than in the thread where they mentioned the bot.

**Prevention:**
- When calling `chat.postMessage` via REST API, always include `thread_ts` from the original event:
  ```fsharp
  let threadTs = event.TryGetProperty("thread_ts") |> Option.defaultWith (fun () -> event.GetProperty("ts"))
  ```
- The fallback of `ts` (top-level message timestamp) is correct: if the mention was top-level, start a new thread; if it was in a thread, reply in that thread.

**Detection:** Bot replies appear at channel top level. Users see disjointed conversations.

**Phase:** Echo bot implementation phase (catch early, prevent in all bots).

---

## Phase-Specific Warnings

| Phase Topic | Likely Pitfall | Mitigation |
|-------------|---------------|------------|
| WebSocket connection setup | Concurrent SendAsync crash (#1), no CancellationToken (#11) | Build send queue agent before any logic; thread token from day 1 |
| Slack protocol parsing | No envelope ack before processing (#2), duplicate retry (#8) | Ack-first pattern is non-negotiable; implement dedup cache early |
| Echo bot (first bot) | Cold async semantics (#9), missing thread_ts in reply (#15) | Validate both in echo bot before building more complex bots |
| Reconnect logic | URL expiry disconnect handling (#7), AggregateException masking (#4) | Use `task {}` CE for WebSocket interop; test with `debug_reconnects=true` |
| Run bot subprocess | Process output buffer deadlock (#3) | Read stdout+stderr concurrently from day 1 |
| Claude bot subprocess | Process deadlock (#3), working directory (#12), session state races (#6) | MailboxProcessor for state; async concurrent stream reads |
| Docker packaging | SDK image in final stage (#10) | Two-stage Dockerfile in template before first build |
| State management | Global mutable dict race conditions (#6), MailboxProcessor silent death (#5) | Actor model for all shared state; Error event subscription mandatory |

---

## Sources

- [dotnet/runtime #79171: Deadlock with ClientWebSocket and LazyThreadSafetyMode](https://github.com/dotnet/runtime/issues/79171)
- [dotnet/runtime #16810: Deadlock in ClientWebSocket when CancellationToken cancelled during ConnectAsync](https://github.com/dotnet/runtime/issues/16810)
- [dotnet/runtime #15373: WebSocket concurrent Send/ReceiveAsync semantics](https://github.com/dotnet/runtime/issues/15373)
- [dotnet/runtime #110496: ClientWebSocket ReceiveAsync infinite await](https://github.com/dotnet/runtime/issues/110496)
- [dotnet/runtime #48246: ClientWebSocket.State still Open after remote party closed](https://github.com/dotnet/runtime/issues/48246)
- [Slack Docs: Using Socket Mode](https://docs.slack.dev/apis/events-api/using-socket-mode/)
- [Slack API: Socket Mode](https://api.slack.com/apis/socket-mode)
- [Slack API: Socket Mode Implementation Guide](https://api.slack.com/apis/connections/socket-implement)
- [slackapi/node-slack-sdk #1652: Socket mode stops responding after some time](https://github.com/slackapi/node-slack-sdk/issues/1652)
- [slackapi/bolt-python #731: X-Slack-Retry-Num access](https://github.com/slackapi/bolt-python/issues/731)
- [fsharp/fslang-suggestions #840: Async.AwaitTask AggregateException behavior](https://github.com/fsharp/fslang-suggestions/issues/840)
- [dotnet/fsharp #6285: MailboxProcessor.PostAndAsyncReply never returns](https://github.com/dotnet/fsharp/issues/6285)
- [F# Snippets: MailboxProcessor with exception handling](https://www.fssnip.net/p2)
- [F# Snippets: AwaitTaskCorrect](https://www.fssnip.net/7Rc/title/AsyncAwaitTaskCorrect)
- [Microsoft Learn: ProcessStartInfo.RedirectStandardOutput — deadlock warning](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.processstartinfo.redirectstandardoutput)
- [dotnet/runtime #81896: Running Process with async stdout/stderr redirection blocks ThreadPool](https://github.com/dotnet/runtime/issues/81896)
- [Process Class Deadlocks on Long Lines when Redirecting Output](https://www.asawicki.info/news_1423_process_class_deadlocks_on_long_lines_when_redirecting_output)
- [Stephen Cleary: Don't Block on Async Code](https://blog.stephencleary.com/2012/07/dont-block-on-async-code.html)
- [Microsoft Learn: F# Async and Task Programming](https://learn.microsoft.com/en-us/dotnet/fsharp/tutorials/async)
- [Microsoft Learn: F# Task Expressions](https://learn.microsoft.com/en-us/dotnet/fsharp/language-reference/task-expressions)
- [FsToolkit.ErrorHandling: Result + Async composition](https://github.com/demystifyfp/FsToolkit.ErrorHandling)
- [Scott Hanselman: Optimizing ASP.NET Core Docker Image Sizes](https://www.hanselman.com/blog/optimizing-aspnet-core-docker-image-sizes)
- [Medium: Avoid Slack 3-Second Timeout with ack-first pattern](https://medium.com/@geetansh2k1/scalable-serverless-slack-bot-design-avoid-slacks-3-second-timeout-with-aws-lambda-sqs-7c91367c161d)

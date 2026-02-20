module Bot.Claude.SessionState

open System
open System.Collections.Concurrent
open System.Security.Cryptography
open System.Text

/// UUID5 NAMESPACE_URL constant (RFC 4122 section 4.3)
let private namespaceUrl = Guid("6ba7b811-9dad-11d1-80b4-00c04fd430c8")

/// Generate a UUID5 from namespace + name using SHA1, matching Python uuid.uuid5 exactly.
/// .NET uses little-endian Guid byte order; RFC 4122 requires network byte order for SHA1 input.
let private uuid5 (ns: Guid) (name: string) : Guid =
    let nsBytes = ns.ToByteArray()
    let nsNet = Array.copy nsBytes
    nsNet.[0] <- nsBytes.[3]; nsNet.[1] <- nsBytes.[2]
    nsNet.[2] <- nsBytes.[1]; nsNet.[3] <- nsBytes.[0]
    nsNet.[4] <- nsBytes.[5]; nsNet.[5] <- nsBytes.[4]
    nsNet.[6] <- nsBytes.[7]; nsNet.[7] <- nsBytes.[6]
    let nameBytes = Encoding.UTF8.GetBytes(name)
    let hash = SHA1.HashData(Array.append nsNet nameBytes)
    hash.[6] <- (hash.[6] &&& 0x0Fuy) ||| 0x50uy
    hash.[8] <- (hash.[8] &&& 0x3Fuy) ||| 0x80uy
    let result = Array.init 16 (fun i -> hash.[i])
    let swap (arr: byte[]) i j =
        let tmp = arr.[i] in arr.[i] <- arr.[j]; arr.[j] <- tmp
    swap result 0 3; swap result 1 2; swap result 4 5; swap result 6 7
    Guid(result)

/// Generate deterministic session ID for a thread key.
/// Matches Python: str(uuid.uuid5(uuid.NAMESPACE_URL, f"hama:{threadKey}"))
let sessionId (threadKey: string) : string =
    uuid5 namespaceUrl (sprintf "hama:%s" threadKey) |> string

type ClaudeState = {
    ThreadDirs: ConcurrentDictionary<string, string>
    SessionGuard: ConcurrentDictionary<string, bool>
    /// Threads where the bot has replied — subsequent messages auto-respond without @mention
    ActiveThreads: ConcurrentDictionary<string, bool>
}

let create () : ClaudeState = {
    ThreadDirs = ConcurrentDictionary<string, string>()
    SessionGuard = ConcurrentDictionary<string, bool>()
    ActiveThreads = ConcurrentDictionary<string, bool>()
}

let tryAcquireSession (state: ClaudeState) (threadKey: string) : bool =
    state.SessionGuard.TryAdd(threadKey, true)

let releaseSession (state: ClaudeState) (threadKey: string) : unit =
    state.SessionGuard.TryRemove(threadKey) |> ignore

namespace odm.onvif

    open System
    open System.Collections.Concurrent
    open System.ServiceModel
    open System.Threading

    /// What is known about how much a camera can take.
    type private CameraLine() =
        let gate = new SemaphoreSlim(1, 1)
        /// Held by the one request that may be out to a camera that gets too busy.
        member this.Gate = gate
        /// The camera has said it was too busy, so from now on it gets one request at a time.
        member val OneAtATime = false with get, set
        member val LastBusy = DateTime.MinValue with get, set

    /// Requests to a camera. Small cameras answer 503 (too busy) when several requests come together.
    /// Such a request wasn't handled, so it is sent again after a pause.
    type CameraCall private () =
        static let lines = new ConcurrentDictionary<string, CameraLine>(StringComparer.OrdinalIgnoreCase)
        static let pauses = [500; 1000; 2000; 4000]
        static let lineOf (host:string) = lines.GetOrAdd(host, fun _ -> new CameraLine())

        static let lineOfProxy (proxy:obj) =
            match proxy with
            | :? IClientChannel as channel when not (isNull channel.RemoteAddress) -> lineOf channel.RemoteAddress.Uri.Host
            | _ -> new CameraLine()

        /// The result, or None when the camera was too busy.
        static let tryOnce (line:CameraLine) (call:Async<'T>) = async{
            try
                let! result = call
                return Some result
            with :? ServerTooBusyException ->
                line.LastBusy <- DateTime.UtcNow
                line.OneAtATime <- true
                return None
        }

        static let rec again (line:CameraLine) (call:Async<'T>) (pauses:int list) = async{
            match pauses with
            | [] -> return! call
            | pause :: rest ->
                do! Async.Sleep pause
                let! result = tryOnce line call
                match result with
                | Some value -> return value
                | None -> return! again line call rest
        }

        static let inTurn (line:CameraLine) (work:Async<'T>) = async{
            let! ct = Async.CancellationToken
            do! line.Gate.WaitAsync(ct) |> Async.AwaitTask
            try
                return! work
            finally
                line.Gate.Release() |> ignore
        }

        /// Whether the camera said a moment ago that it was too busy. It is there, then.
        static member IsBusy(uri:Uri) =
            match lines.TryGetValue(uri.Host) with
            | true, line -> DateTime.UtcNow - line.LastBusy < TimeSpan.FromSeconds 30.0
            | _ -> false

        static member Run(proxy:obj, request:'A, beginAction:('A * AsyncCallback * obj -> IAsyncResult), endAction:(IAsyncResult -> 'T)) : Async<'T> = async{
            let line = lineOfProxy proxy
            let call = Async.FromBeginEnd(request, beginAction, endAction)
            let withRetries = async{
                let! first = tryOnce line call
                match first with
                | Some value -> return value
                | None -> return! again line call pauses
            }
            if line.OneAtATime then
                return! inTurn line withRetries
            else
                let! first = tryOnce line call
                match first with
                | Some value -> return value
                | None -> return! inTurn line (again line call pauses)
        }

        /// For a request that the camera holds until it has something to say. It doesn't keep others waiting.
        static member Wait(proxy:obj, request:'A, beginAction:('A * AsyncCallback * obj -> IAsyncResult), endAction:(IAsyncResult -> 'T)) : Async<'T> = async{
            let line = lineOfProxy proxy
            let call = Async.FromBeginEnd(request, beginAction, endAction)
            let! first = tryOnce line call
            match first with
            | Some value -> return value
            | None -> return! again line call pauses
        }

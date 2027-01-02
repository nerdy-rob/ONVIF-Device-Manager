namespace odm.core//.onvif
    open System
    open System.Collections.Generic
    open System.Globalization
    open System.Linq
    open System.Net
    open System.Net.NetworkInformation
    open System.Net.Sockets
    open System.IO
    open System.ServiceModel
    open System.Text
    open System.Threading
    open System.Reactive.Concurrency
    open System.Reactive.Disposables
    open System.Reactive.Linq
    open System.Reactive.Subjects
    open System.Xml

    open onvif.services
    open onvif
    open utils
    open utils.fsharp

    type NvtIdentity(endpointReference:String, uris:Uri[], scopes:Uri[]) = class
        member d.uris = uris
        member d.scopes = scopes
        member d.endpointReference = endpointReference
    end

    type INvtNode = interface
        abstract identity: NvtIdentity with get
        abstract RegisterRemovalHandler: Action -> IDisposable
    end
    
    type INvtManager = interface
        abstract ListenHelloBye: unit->IDisposable
        abstract RegisterRemovalHandler: (INvtNode->unit)->IDisposable
        abstract Discover: duration:TimeSpan->IDisposable
        abstract Discover: ip:IPAddress*duration:TimeSpan->IDisposable
        //abstract Discover: uri:Uri*duration:TimeSpan->unit
        //abstract Enumerate: unit->IEnumerable<INvtNode>
        abstract Observe: unit->IObservable<INvtNode>
    end

    type internal NvtOnlineDescriptor = class
        new(identity: NvtIdentity, msgSeq: DiscoveryMessageSequence) = {
            msgSeq = msgSeq
            identity = identity
            removed = false
            removal_handlers = new LinkedList<unit->unit>()
        }
        val identity: NvtIdentity
        val mutable msgSeq: DiscoveryMessageSequence
        val mutable removed: bool
        val removal_handlers: LinkedList<unit->unit>

        member this.SetRemoved() = 
            lock this.removal_handlers (fun ()->
                let removing = not (this.removed)
                this.removed <- true
                (fun ()-> 
                    if removing then 
                        for h in this.removal_handlers do 
                            try 
                                h() 
                            with err -> 
                                //swallow error 
                                dbg.Error(err)
                )
            ) ()
        

        interface INvtNode with
            member this.identity = 
                this.identity

            member this.RegisterRemovalHandler (handler:Action) :IDisposable = 
                lock this.removal_handlers (fun ()->
                    if this.removed then
                        (fun ()-> 
                            handler.Invoke()
                            Disposable.Empty
                        )
                    else
                        let flag = new BooleanDisposable()
                        let node = this.removal_handlers.AddLast(fun ()->
                            // ensure that handler already has been called or never will be
                            lock flag (fun ()->
                                if not (flag.IsDisposed) then 
                                    try 
                                        handler.Invoke() 
                                    with err-> 
                                        //swallow error 
                                        dbg.Error(err)
                            )
                        )
                        (fun()->Disposable.Create(fun ()->
                            lock this.removal_handlers (fun ()->
                                if not(this.removed) then this.removal_handlers.Remove(node)
                            )
                            // ensure that handler already has been called or never will be
                            lock flag (fun ()->flag.Dispose())
                        ))
                )() 
        end
    end

    type internal NvtOfflineDescriptor = class
        new(msgSeq: DiscoveryMessageSequence) = {
            msgSeq = msgSeq
        }
        val mutable msgSeq: DiscoveryMessageSequence
    end
        
    /// A camera's answer to a probe, or its announcement: what discovery needs to list it.
    [<AllowNullLiteral>]
    type UnicastProbeAnswer(metadata:EndpointDiscoveryMetadata, sequence:DiscoveryMessageSequence) = class
        member this.metadata = metadata
        member this.sequence = sequence
    end

    /// Some cameras never answer the multicast probe, only one sent straight to them.
    /// So discovery also sends the probe to every address of each local IPv4 subnet
    /// (subnets of up to 1024 addresses; link-local ones are skipped), paced, and takes
    /// the answers to it like multicast ones. Parse is public for unit testing.
    type UnicastProbe() = class
        static let generated = new DiscoveryMessageSequenceGenerator()
        /// types: what to look for, as in the Types of a Probe
        static member ProbeMessage(messageId:string, types:string) =
            String.Concat(
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>",
                "<e:Envelope xmlns:e=\"http://www.w3.org/2003/05/soap-envelope\" ",
                "xmlns:w=\"http://schemas.xmlsoap.org/ws/2004/08/addressing\" ",
                "xmlns:d=\"http://schemas.xmlsoap.org/ws/2005/04/discovery\" ",
                "xmlns:dn=\"http://www.onvif.org/ver10/network/wsdl\" ",
                "xmlns:tds=\"http://www.onvif.org/ver10/device/wsdl\">",
                "<e:Header><w:MessageID>" + messageId + "</w:MessageID>",
                "<w:ReplyTo><w:Address>http://schemas.xmlsoap.org/ws/2004/08/addressing/role/anonymous</w:Address></w:ReplyTo>",
                "<w:To e:mustUnderstand=\"true\">urn:schemas-xmlsoap-org:ws:2005:04:discovery</w:To>",
                "<w:Action e:mustUnderstand=\"true\">http://schemas.xmlsoap.org/ws/2005/04/discovery/Probe</w:Action>",
                "</e:Header><e:Body><d:Probe><d:Types>" + types + "</d:Types></d:Probe></e:Body></e:Envelope>"
            )

        static member ProbeMessage(messageId:string) = UnicastProbe.ProbeMessage(messageId, "dn:NetworkVideoTransmitter")

        /// The device's own AppSequence (from the WS-Discovery header), so that its later Bye can
        /// be compared with it; a generated one when the answer has none.
        static member Sequence(instanceId:string, sequenceId:string, messageNumber:string) : DiscoveryMessageSequence =
            // (InstanceId and MessageNumber are xs:unsignedInt)
            let parse (s:string) = UInt32.TryParse((if IsNull(s) then "" else s.Trim()), NumberStyles.None, CultureInfo.InvariantCulture)
            let okInstance, instance = parse instanceId
            let okNumber, number = parse messageNumber
            if not (okInstance && okNumber) then
                generated.Next()
            else
                let okSequence, sequence =
                    if String.IsNullOrWhiteSpace(sequenceId) then false, null
                    else Uri.TryCreate(sequenceId.Trim(), UriKind.Absolute)
                new DiscoveryMessageSequence(int64 instance, (if okSequence then sequence else null), int64 number)

        /// The answer in a datagram, if it is a ProbeMatch answering our probe (probeMessageId,
        /// "uuid:..."); null if not: not XML, XML with a DTD (never processed - datagrams come from
        /// any host on the network), an answer to another probe, or no endpoint and addresses.
        static member Parse(text:string, probeMessageId:string) : UnicastProbeAnswer =
            UnicastProbe.Read(text, "ProbeMatch", probeMessageId)

        /// The Hello or Bye (kind) in a datagram, with the same care; null if it is something else.
        /// A Bye has no addresses; a Hello without them is of no use.
        static member ParseAnnouncement(text:string, kind:string) : UnicastProbeAnswer =
            UnicastProbe.Read(text, kind, null)

        static member private Read(text:string, kind:string, probeMessageId:string) : UnicastProbeAnswer =
            try
                let settings = new XmlReaderSettings(DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null)
                use reader = XmlReader.Create(new StringReader(text), settings)
                let doc = new XmlDocument()
                doc.XmlResolver <- null
                doc.Load(reader)
                let node xpath = doc.SelectSingleNode(xpath)
                let value xpath =
                    match node xpath with
                    | null -> null
                    | n -> n.InnerText
                let header = "/*[local-name()='Envelope']/*[local-name()='Header']/*[local-name()='"
                let relatesTo = value (header + "RelatesTo']")
                let matchPath = "//*[local-name()='" + kind + "']/*[local-name()='"
                let address = value (matchPath + "EndpointReference']/*[local-name()='Address']")
                let xaddrs = value (matchPath + "XAddrs']")
                let scopes = value (matchPath + "Scopes']")
                let split (s:string) = s.Split([|' '; '\t'; '\r'; '\n'|], StringSplitOptions.RemoveEmptyEntries)
                let isAnswer = IsNull(probeMessageId) || (NotNull(relatesTo) && relatesTo.Trim() = probeMessageId)
                if not isAnswer || String.IsNullOrWhiteSpace(address) || (String.IsNullOrWhiteSpace(xaddrs) && kind <> "Bye") then
                    null
                else
                    let meta = new EndpointDiscoveryMetadata()
                    meta.Address <- new EndpointAddress(address.Trim())
                    for x in split (if IsNull(xaddrs) then "" else xaddrs) do
                        let ok, uri = Uri.TryCreate(x, UriKind.Absolute)
                        if ok then meta.ListenUris.Add(uri)
                    if NotNull(scopes) then
                        for x in split scopes do
                            let ok, uri = Uri.TryCreate(x, UriKind.Absolute)
                            if ok then meta.Scopes.Add(uri)
                    if meta.ListenUris.Count = 0 && kind <> "Bye" then
                        null
                    else
                        let attribute (name:string) : string =
                            match node (header + "AppSequence']") with
                            | null -> null
                            | n -> match n.Attributes.GetNamedItem(name) with
                                   | null -> null
                                   | a -> a.Value
                        new UnicastProbeAnswer(meta, UnicastProbe.Sequence(attribute "InstanceId", attribute "SequenceId", attribute "MessageNumber"))
            with err ->
                null

        /// each local IPv4 address, with the other addresses of its subnet
        static member Subnets():(System.Net.IPAddress * System.Net.IPAddress[]) list =
            let toUInt (b:byte[]) = (uint32 b.[0] <<< 24) ||| (uint32 b.[1] <<< 16) ||| (uint32 b.[2] <<< 8) ||| uint32 b.[3]
            let toAddress (v:uint32) = new System.Net.IPAddress([| byte (v >>> 24); byte (v >>> 16); byte (v >>> 8); byte v |])
            [ for ni in NetworkInterface.GetAllNetworkInterfaces() do
                if ni.OperationalStatus = OperationalStatus.Up &&
                   ni.NetworkInterfaceType <> NetworkInterfaceType.Loopback &&
                   ni.NetworkInterfaceType <> NetworkInterfaceType.Tunnel then
                    for ua in ni.GetIPProperties().UnicastAddresses do
                        if ua.Address.AddressFamily = AddressFamily.InterNetwork && NotNull(ua.IPv4Mask) then
                            let ip = toUInt(ua.Address.GetAddressBytes())
                            let mask = toUInt(ua.IPv4Mask.GetAddressBytes())
                            let count = (~~~mask) + 1u
                            let linkLocal = (ip >>> 16) = 0xA9FEu
                            if not linkLocal && count >= 4u && count <= 1024u then
                                let network = ip &&& mask
                                let hosts = [| for h in network + 1u .. network + count - 2u do if h <> ip then yield toAddress h |]
                                yield (ua.Address, hosts) ]

        /// probes every subnet address (twice, a moment apart; 16 datagrams then a 10 ms pause, about
        /// 1 s for 1024 addresses with Windows' timer resolution) and hands each answer to found until
        /// duration is up; answers wait in a 256 KB receive buffer while a round is being sent
        static member Sweep(duration:TimeSpan, found:EndpointDiscoveryMetadata * DiscoveryMessageSequence -> unit):IDisposable =
            let cancel = new CancellationTokenSource()
            for (local, hosts) in UnicastProbe.Subnets() do
                let socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)
                try
                    socket.Bind(new IPEndPoint(local, 0))
                    socket.ReceiveBufferSize <- 256 * 1024
                    // (no "connection reset" errors from the ICMP answers of addresses with nothing on them)
                    let SIO_UDP_CONNRESET = -1744830452
                    socket.IOControl(SIO_UDP_CONNRESET, [| 0uy; 0uy; 0uy; 0uy |], null) |> ignore
                    let probeId = "uuid:" + Guid.NewGuid().ToString()
                    let message = Encoding.UTF8.GetBytes(UnicastProbe.ProbeMessage(probeId))
                    let work() =
                        try
                            try
                                let until = DateTime.UtcNow + duration
                                let buffer = Array.zeroCreate<byte> 65536
                                let mutable sweeps = 0
                                let mutable nextSweep = DateTime.UtcNow
                                while not cancel.IsCancellationRequested && DateTime.UtcNow < until do
                                    if sweeps < 2 && DateTime.UtcNow >= nextSweep then
                                        hosts |> Array.iteri (fun i host ->
                                            if not cancel.IsCancellationRequested then
                                                try
                                                    socket.SendTo(message, new IPEndPoint(host, 3702)) |> ignore
                                                with err -> ()
                                                if i % 16 = 15 then Thread.Sleep(10)
                                        )
                                        sweeps <- sweeps + 1
                                        nextSweep <- DateTime.UtcNow + TimeSpan.FromSeconds(1.0)
                                    if socket.Poll(200000, SelectMode.SelectRead) then
                                        try
                                            let n = socket.Receive(buffer)
                                            match UnicastProbe.Parse(Encoding.UTF8.GetString(buffer, 0, n), probeId) with
                                            | null -> ()
                                            | answer -> found(answer.metadata, answer.sequence)
                                        with err -> ()
                            with err ->
                                dbg.Error(err)
                        finally
                            socket.Close()
                    let thread = new Thread(work)
                    thread.IsBackground <- true
                    thread.Start()
                with err ->
                    dbg.Error(err)
                    socket.Close()
            Disposable.Create(fun () -> cancel.Cancel())
    end

    /// WS-Discovery by multicast (2005/04, as ONVIF uses it), over IPv4 and IPv6 on every network adapter.
    type MulticastDiscovery() = class
        static let port = 3702
        static let groupV4 = System.Net.IPAddress.Parse("239.255.255.250")
        static let groupV6 = System.Net.IPAddress.Parse("ff02::c")

        static let adapters() =
            System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            |> Array.filter (fun ni -> ni.OperationalStatus = OperationalStatus.Up && ni.SupportsMulticast)

        /// the PC's own addresses to send from: each IPv4 one, and one IPv6 one (the link-local) for each adapter
        static let senders() =
            [ for ni in adapters() do
                let addresses = [ for ua in ni.GetIPProperties().UnicastAddresses -> ua.Address ]
                yield! addresses |> List.filter (fun a -> a.AddressFamily = AddressFamily.InterNetwork)
                let v6 = addresses |> List.filter (fun a -> a.AddressFamily = AddressFamily.InterNetworkV6)
                match v6 |> List.tryFind (fun a -> a.IsIPv6LinkLocal), v6 with
                | Some a, _ -> yield a
                | None, a :: _ -> yield a
                | _ -> () ]

        static let index (ni:System.Net.NetworkInformation.NetworkInterface) (v6:bool) =
            try
                let p = ni.GetIPProperties()
                if v6 then p.GetIPv6Properties().Index else p.GetIPv4Properties().Index
            with _ -> -1 // (the adapter doesn't do this protocol)

        static let receive (socket:Socket) (buffer:byte[]) =
            // (an error here is about one datagram, such as one that is too long)
            try Encoding.UTF8.GetString(buffer, 0, socket.Receive(buffer)) with :? SocketException -> ""

        static let run (name:string) (work:unit->unit) =
            let thread = new Thread((fun () -> try work() with err -> dbg.Error(err)), IsBackground = true, Name = name)
            thread.Start()

        /// Sends a probe, three times in the first second since datagrams get lost, and hands each
        /// answer to found until duration is up. An answer to each sending is an answer more: the
        /// caller sorts out the ones it knows.
        static member Probe(types:string, duration:TimeSpan, found:EndpointDiscoveryMetadata * DiscoveryMessageSequence -> unit):IDisposable =
            let cancel = new CancellationTokenSource()
            let probeId = "uuid:" + Guid.NewGuid().ToString()
            let message = Encoding.UTF8.GetBytes(UnicastProbe.ProbeMessage(probeId, types))
            for local in senders() do
                try
                    let socket = new Socket(local.AddressFamily, SocketType.Dgram, ProtocolType.Udp)
                    try
                        let target =
                            if local.AddressFamily = AddressFamily.InterNetworkV6 then
                                socket.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.MulticastInterface, int local.ScopeId)
                                new IPEndPoint(new System.Net.IPAddress(groupV6.GetAddressBytes(), local.ScopeId), port)
                            else
                                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes())
                                new IPEndPoint(groupV4, port)
                        socket.Bind(new IPEndPoint(local, 0))
                        socket.ReceiveBufferSize <- 256 * 1024
                        run "discovery probe" (fun () ->
                            use socket = socket
                            let started = DateTime.UtcNow
                            let buffer = Array.zeroCreate<byte> 65536
                            let mutable sendings = [0.0; 0.3; 1.0]
                            while not cancel.IsCancellationRequested && DateTime.UtcNow - started < duration do
                                match sendings with
                                | at :: rest when (DateTime.UtcNow - started).TotalSeconds >= at ->
                                    sendings <- rest
                                    // (an adapter without a network refuses it)
                                    try socket.SendTo(message, target) |> ignore with :? SocketException -> ()
                                | _ -> ()
                                if socket.Poll(100000, SelectMode.SelectRead) then
                                    match UnicastProbe.Parse(receive socket buffer, probeId) with
                                    | null -> ()
                                    | answer -> found(answer.metadata, answer.sequence))
                    with _ ->
                        socket.Dispose()
                        reraise()
                with err ->
                    // the other addresses are still probed
                    log.WriteInfo(sprintf "no discovery from %O: %s" local err.Message)
            Disposable.Create(fun () -> cancel.Cancel())

        /// Listens for the cameras that say they are there (Hello) or leave (Bye).
        static member Listen(hello:EndpointDiscoveryMetadata * DiscoveryMessageSequence -> unit, bye:EndpointDiscoveryMetadata * DiscoveryMessageSequence -> unit):IDisposable =
            let cancel = new CancellationTokenSource()
            let listen (v6:bool) =
                try
                    let socket = new Socket((if v6 then AddressFamily.InterNetworkV6 else AddressFamily.InterNetwork), SocketType.Dgram, ProtocolType.Udp)
                    try
                        // Windows itself listens on this port too
                        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true)
                        socket.Bind(new IPEndPoint((if v6 then System.Net.IPAddress.IPv6Any else System.Net.IPAddress.Any), port))
                        for ni in adapters() do
                            let i = index ni v6
                            if i >= 0 then
                                try
                                    if v6 then socket.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.AddMembership, new IPv6MulticastOption(groupV6, int64 i))
                                    else socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(groupV4, i))
                                with err -> log.WriteInfo(sprintf "no announcements on %s: %s" ni.Name err.Message)
                        run "discovery announcements" (fun () ->
                            use socket = socket
                            let buffer = Array.zeroCreate<byte> 65536
                            while not cancel.IsCancellationRequested do
                                if socket.Poll(250000, SelectMode.SelectRead) then
                                    let text = receive socket buffer
                                    for (kind, handler) in ["Hello", hello; "Bye", bye] do
                                        if text.Contains(kind) then
                                            match UnicastProbe.ParseAnnouncement(text, kind) with
                                            | null -> ()
                                            | a -> handler(a.metadata, a.sequence))
                    with _ ->
                        socket.Dispose()
                        reraise()
                with err ->
                    log.WriteError(sprintf "no announcements of cameras over IPv%d: %s" (if v6 then 6 else 4) err.Message)
            listen false
            listen true
            Disposable.Create(fun () -> cancel.Cancel())
    end

    /// IPv4 is used whenever a camera has it; IPv6 stays as the way in for cameras without it.
    /// (discovered IPv6 addresses are often link-local, and not everything works over them)
    type NvtAddresses() = class
        static member IsIPv6(uri:Uri) = uri.IsAbsoluteUri && uri.HostNameType = UriHostNameType.IPv6

        /// 169.254.x.x: an address a camera gives itself, which a PC on the normal network can't reach
        static member IsSelfAssigned(uri:Uri) =
            uri.IsAbsoluteUri && uri.HostNameType = UriHostNameType.IPv4 && uri.Host.StartsWith("169.254.")

        /// 0 for the IPv4 addresses and names, 1 for self-assigned IPv4, 2 for IPv6
        static member private Rank(uri:Uri) =
            if NvtAddresses.IsIPv6 uri then 2 elif NvtAddresses.IsSelfAssigned uri then 1 else 0

        static member private BestRank(uris:Uri[]) =
            if Array.isEmpty uris then 3 else uris |> Array.map NvtAddresses.Rank |> Array.min

        /// whether a better address may still follow in another answer
        static member OnlySecondChoice(uris:Uri[]) = NvtAddresses.BestRank uris > 0

        /// the IPv4 addresses and names first, otherwise in the order given
        static member IPv4First(uris:Uri[]) : Uri[] =
            uris |> Array.toList |> List.sortBy NvtAddresses.Rank |> List.toArray

        /// the addresses to show: self-assigned and IPv6 ones only if there are no others
        static member ToShow(uris:Uri[]) : Uri[] =
            let best = NvtAddresses.BestRank uris
            uris |> Array.filter (fun uri -> NvtAddresses.Rank uri = best)

        /// Whether a later answer of a known camera replaces its addresses. A camera can answer
        /// once over each address: an answer with only IPv6 addresses doesn't replace IPv4 ones.
        static member Replaces(known:Uri[], answer:Uri[]) =
            not (known.SequenceEqual(answer)) && NvtAddresses.BestRank answer <= NvtAddresses.BestRank known
    end

    type NvtManager() = class
        let m_subj = new Subject<INvtNode>()
        let tramp = new Trampoline()
        let online_nodes = new Dictionary<string, NvtOnlineDescriptor>()
        let offline_nodes = new Dictionary<string, NvtOfflineDescriptor>()

        let notify_offline (node:NvtOnlineDescriptor) = tramp.Drop(fun()->
            node.SetRemoved()
        )

        let notify_online (node:NvtOnlineDescriptor) = tramp.Drop(fun()->
            m_subj.OnNext(node :> INvtNode)
        )

        let rec process_answer waited (ep_meta:EndpointDiscoveryMetadata, msgSeq:DiscoveryMessageSequence) = 
            let ep_ref = ep_meta.Address.Uri.OriginalString
            let uris = NvtAddresses.IPv4First(ep_meta.ListenUris.ToArray())
            let scopes = ep_meta.Scopes.ToArray()
            let identity = new NvtIdentity(ep_ref, uris, scopes)
            let node  = new NvtOnlineDescriptor(identity, msgSeq)
            tramp.Drop(fun ()->
                let exist, origin_node = online_nodes.TryGetValue(ep_ref)
                if not exist && not waited && NvtAddresses.OnlySecondChoice uris then
                    //its answer over the normal IPv4 address may be just behind, and it is the one to use
                    async {
                        do! Async.Sleep 2000
                        process_answer true (ep_meta, msgSeq)
                    } |> Async.Start
                elif not exist then
                    let conflicted_nodes = 
                        online_nodes |> Seq.filter (fun kv ->
                            kv.Value.identity.uris.Intersect(uris).Any()
                        ) |> Seq.toArray

                    conflicted_nodes |> Seq.iter (fun kv-> notify_offline kv.Value)
                    conflicted_nodes |> Seq.iter (fun kv->
                        online_nodes.Remove(kv.Key) |> ignore
                    )
                    online_nodes.Add(ep_ref, node)
                    notify_online node
                else
                    let need_to_refresh =
                        NvtAddresses.Replaces(origin_node.identity.uris, uris)

                    if need_to_refresh then
                        notify_offline origin_node
                        online_nodes.[ep_ref] <- node
                        notify_online node
            )

        let process_online = process_answer false

        let process_offline (ep_meta:EndpointDiscoveryMetadata, msgSeq:DiscoveryMessageSequence) = 
            tramp.Drop(fun ()->
                let ep_ref = ep_meta.Address.Uri.OriginalString
                let is_online, node = online_nodes.TryGetValue(ep_ref)
                let need_to_remove = 
                    is_online && //not phantom
                    msgSeq.CanCompareTo(node.msgSeq) && // same sequence context ???
                    msgSeq.CompareTo(node.msgSeq)>=0 // not reordered

                if need_to_remove then 
                    online_nodes.Remove(ep_ref) |> ignore
                    notify_offline node
                    //offline_nodes.Add(ep_ref, new NvtOfflineDescriptor(msgSeq))
            )

        
        let subscribe = 
            let subscriber_cnt = ref 0
            let gate = new obj();
            let srv_disp = new SerialDisposable()
            let start_srv() = 
                srv_disp.Disposable <- null
                srv_disp.Disposable <- MulticastDiscovery.Listen(process_online, process_offline)
            
            let stop_srv() = 
                srv_disp.Disposable <- null
            
            //TODO: remote discovery
//            let cts = new CancellationTokenSource()
//            disp.Add(cts)
//            Async.StartImmediate(async{
//                let dp = new DiscoveryLookupAsync(null) :> IDiscoveryLookupAsync
//                //let types = new XmlQualifiedName
//                let scopesType = new ScopesType()
//                scopesType.MatchBy <- findCriteria.ScopeMatchBy.OriginalString
//                scopesType.Text <- findCriteria.Scopes |> Seq.map(fun x->x.OriginalString) |> Seq.toArray
//                let! r = dp.Probe(findCriteria.ContractTypeNames, scopesType)
//                for x in r do
//                    ()
//                    //let ep = new WsDiscoveredEndpoint(x. .EndpointDiscoveryMetadata, x.MessageSequence)
//                    //try observer.OnNext(ep) with err->Assert.FailWithError err
//            }, cts.Token)

            fun (observer:IObserver<INvtNode>) ->
                lock gate (fun()->    
                    subscriber_cnt := !subscriber_cnt+1
                    if !subscriber_cnt = 1 then
                        //TODO: create async variant
                        start_srv()
                )
                let subscription = new SingleAssignmentDisposable()
                tramp.Drop(fun()->
                    for kv in online_nodes do observer.OnNext(kv.Value)
                    subscription.Disposable <- m_subj.Subscribe(observer)
                )
                Disposable.Create(fun () -> 
                    lock gate (fun () ->
                        subscriber_cnt := !subscriber_cnt-1
                        if !subscriber_cnt = 0 then
                            stop_srv()
                    )
                    subscription.Dispose()
                )

        interface INvtManager with
            member o.ListenHelloBye() =   
                failwith "not implemented"

            member o.RegisterRemovalHandler handler = 
                failwith "not implemented"

            member o.Discover(duration:TimeSpan):IDisposable = 
                //let discovery_duration = duration;
                let probe types = MulticastDiscovery.Probe(types, duration, process_online)
                let disp = [|
                    yield probe "dn:NetworkVideoTransmitter"
                    yield probe "tds:Device"
                    yield UnicastProbe.Sweep(duration, process_online)
                |]
                upcast new CompositeDisposable(disp)
                
            member o.Discover(ip:IPAddress, duration:TimeSpan):IDisposable = 
                failwith "not implemented"

//            member o.Discover(uri:Uri, duration:TimeSpan):unit = 
//                failwith "not implemented"
            
//            member o.Enumerate():IEnumerable<INvtNode> = 
//                failwith "not implemented"

            member o.Observe():IObservable<INvtNode> = 
                Observable.Create<INvtNode>(fun (observer:IObserver<INvtNode>) ->
                    subscribe observer
                )
                

        end
        member this.Subscribe(observer:IObserver<(NvtIdentity->IDisposable)->IDisposable>) = 
            let observable = this :> INvtManager
            let transform(node:INvtNode):(NvtIdentity->IDisposable)->IDisposable =
                let remove_disp = new SingleAssignmentDisposable()
                let reg_disp = node.RegisterRemovalHandler(fun()->
                    remove_disp.Dispose()
                )
                (fun f->
                    remove_disp.Disposable <- 
                        try
                            f(node.identity)
                        with err->
                            reg_disp.Dispose()
                            null

                    Disposable.Create(fun()->
                        reg_disp.Dispose()
                        remove_disp.Dispose()
                    )
                )
            (observable.Observe() |> Observable.map(transform)).Subscribe(observer)

        //member this.Subscribe(observer:IObserver<Func<Func<NvtIdentity, IDisposable>, IDisposable>) = 
            
    end
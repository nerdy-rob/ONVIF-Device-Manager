namespace odm.core

    open System
    open System.Collections.Generic
    open System.ServiceModel
    open System.Threading

    // .NET itself no longer has WS-Discovery. These stand for what the app used of it.

    /// What a device tells about itself: its endpoint reference, addresses and scopes.
    type EndpointDiscoveryMetadata() = class
        member val Address:EndpointAddress = null with get, set
        member val ListenUris = new List<Uri>() with get
        member val Scopes = new List<Uri>() with get
    end

    /// The AppSequence of a message, which tells in what order a device sent its messages.
    [<AllowNullLiteral>]
    type DiscoveryMessageSequence(instanceId:int64, sequenceId:Uri, messageNumber:int64) = class
        /// goes up each time the device starts
        member this.InstanceId = instanceId
        /// null if the device gives none
        member this.SequenceId = sequenceId
        member this.MessageNumber = messageNumber

        member this.CanCompareTo(other:DiscoveryMessageSequence) =
            not (isNull other) && (instanceId <> other.InstanceId || sequenceId = other.SequenceId)

        /// above 0 if this message is the later one
        member this.CompareTo(other:DiscoveryMessageSequence) =
            match compare instanceId other.InstanceId with
            | 0 -> compare messageNumber other.MessageNumber
            | c -> c
    end

    /// Sequences for devices that give none.
    type DiscoveryMessageSequenceGenerator() = class
        let instanceId = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        let mutable number = 0L
        member this.Next() = new DiscoveryMessageSequence(instanceId, null, Interlocked.Increment(&number))
    end

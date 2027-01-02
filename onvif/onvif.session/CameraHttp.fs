namespace odm.core

    open System
    open System.Net
    open System.Net.Http
    open System.ServiceModel.Channels
    open System.ServiceModel.Description
    open System.Threading
    open System.Threading.Tasks

    /// Evens out how cameras use HTTP, before WCF sees it.
    type CameraHttpHandler(inner:HttpMessageHandler) =
        inherit DelegatingHandler(inner)

        /// Whether the answer is a SOAP message that WCF would throw away because of its status.
        static let hasUnseenFault (response:HttpResponseMessage) =
            let contentType = response.Content.Headers.ContentType
            int response.StatusCode >= 400
            && response.StatusCode <> HttpStatusCode.InternalServerError
            && response.StatusCode <> HttpStatusCode.ServiceUnavailable // (too busy: see CameraCall)
            && not (isNull contentType)
            && String.Equals(contentType.MediaType, "application/soap+xml", StringComparison.OrdinalIgnoreCase)

        override this.SendAsync(request:HttpRequestMessage, cancellationToken:CancellationToken) : Task<HttpResponseMessage> =
            // small cameras don't know "Expect: 100-continue"
            request.Headers.ExpectContinue <- Nullable false
            let answer = base.SendAsync(request, cancellationToken)
            task {
                let! response = answer
                // Cameras send faults with 400 or 401 too. WCF reads a fault with 500 only.
                if hasUnseenFault response then
                    response.StatusCode <- HttpStatusCode.InternalServerError
                return response
            }

    /// Puts CameraHttpHandler into the channels of a factory.
    type CameraHttpBehavior() =
        interface IEndpointBehavior with
            member this.AddBindingParameters(_, parameters) =
                parameters.Add(new Func<HttpClientHandler, HttpMessageHandler>(fun inner -> new CameraHttpHandler(inner) :> HttpMessageHandler))
            member this.ApplyClientBehavior(_, _) = ()
            member this.ApplyDispatchBehavior(_, _) = ()
            member this.Validate(_) = ()

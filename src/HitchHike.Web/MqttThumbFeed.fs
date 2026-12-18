namespace HitchHike.Web

open System
open System.Buffers
open System.Collections.Generic
open System.Text.Json
open System.Threading
open System.Threading.Channels
open System.Threading.Tasks
open HitchHike.Domain
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.Hosting
open Microsoft.Extensions.Logging
open MQTTnet
open MQTTnet.Exceptions
open MQTTnet.Protocol

type ThumbLocation =
    { Latitude: decimal
      Longitude: decimal }

type ThumbMarker =
    { User: string
      Location: ThumbLocation
      Timestamp: DateTimeOffset
      ReceivedAt: DateTimeOffset }

type ThumbFeedSubscription internal (initial: ThumbMarker array, reader: ChannelReader<ThumbMarker>, dispose: unit -> unit) =
    member _.Initial = initial
    member _.Reader = reader

    interface IDisposable with
        member _.Dispose() = dispose ()

type ThumbFeed(timeProvider: TimeProvider) =
    let gate = obj ()
    let ttl = TimeSpan.FromMinutes 10.0
    let markers = Dictionary<string, ThumbMarker * DateTimeOffset>(StringComparer.Ordinal)
    let subscribers = Dictionary<Guid, Channel<ThumbMarker>>()

    let removeExpired now =
        let expired =
            markers
            |> Seq.choose (fun (KeyValue(user, (_, receivedAt))) ->
                if now - receivedAt >= ttl then Some user else None)
            |> Seq.toArray

        for user in expired do
            markers.Remove user |> ignore

    new() = ThumbFeed(TimeProvider.System)

    member _.Publish(marker: ThumbMarker) =
        lock gate (fun () ->
            let now = timeProvider.GetUtcNow()
            removeExpired now
            let marker = { marker with ReceivedAt = now }
            markers[marker.User] <- marker, now

            for subscriber in subscribers.Values do
                subscriber.Writer.TryWrite marker |> ignore)

    member _.Subscribe() =
        lock gate (fun () ->
            let now = timeProvider.GetUtcNow()
            removeExpired now
            let id = Guid.NewGuid()

            let channel =
                Channel.CreateBounded<ThumbMarker>(
                    BoundedChannelOptions(
                        32,
                        FullMode = BoundedChannelFullMode.DropOldest,
                        SingleReader = true,
                        SingleWriter = true
                    )
                )

            subscribers.Add(id, channel)

            let initial =
                markers.Values
                |> Seq.map fst
                |> Seq.toArray

            new ThumbFeedSubscription(
                initial,
                channel.Reader,
                fun () ->
                    lock gate (fun () ->
                        match subscribers.TryGetValue id with
                        | true, existing ->
                            existing.Writer.TryComplete() |> ignore
                            subscribers.Remove id |> ignore
                        | false, _ -> ())
            ))

type MqttThumbFeedSettings =
    { Host: string
      Port: int
      Username: string
      Password: string
      UseTls: bool }

module MqttThumbFeedSettings =
    let private requiredString (configuration: IConfiguration) key =
        match configuration[key] with
        | null -> raise (InvalidOperationException($"Required setting '{key}' is missing."))
        | value when String.IsNullOrWhiteSpace value ->
            raise (InvalidOperationException($"Required setting '{key}' is missing."))
        | value -> value

    let fromConfiguration (configuration: IConfiguration) =
        let port =
            match configuration["Mqtt:Port"] with
            | null
            | "" -> 1883
            | value ->
                match Int32.TryParse value with
                | true, port when port > 0 && port <= 65535 -> port
                | _ -> raise (InvalidOperationException("Mqtt:Port must be an integer between 1 and 65535."))

        let useTls =
            match configuration["Mqtt:UseTls"] with
            | null
            | "" -> false
            | value ->
                match Boolean.TryParse value with
                | true, useTls -> useTls
                | _ -> raise (InvalidOperationException("Mqtt:UseTls must be true or false."))

        let host =
            match configuration["Mqtt:Host"] with
            | null
            | "" -> "127.0.0.1"
            | value -> value

        { Host = host
          Port = port
          Username = requiredString configuration "Mqtt:SubscriberUsername"
          Password = requiredString configuration "Mqtt:SubscriberPassword"
          UseTls = useTls }

module private ThumbPayload =
    type Error =
        | MalformedJson of JsonException
        | InvalidContract
        | InvalidThumb of Thumb.WriteError

    let private property (name: string) (element: JsonElement) =
        let mutable value = Unchecked.defaultof<JsonElement>

        if element.ValueKind = JsonValueKind.Object && element.TryGetProperty(name, &value) then
            Some value
        else
            None

    let private stringValue (element: JsonElement) =
        if element.ValueKind = JsonValueKind.String then
            Option.ofObj (element.GetString())
        else
            None

    let private decimalValue (element: JsonElement) =
        let mutable value = 0M

        if element.ValueKind = JsonValueKind.Number && element.TryGetDecimal(&value) then
            Some value
        else
            None

    let private timestampValue (element: JsonElement) =
        let mutable value = DateTimeOffset.MinValue

        if element.ValueKind = JsonValueKind.String && element.TryGetDateTimeOffset(&value) then
            Some value
        else
            None

    let decode (payload: byte array) =
        try
            use document = JsonDocument.Parse payload
            let root = document.RootElement

            let user =
                property "user" root
                |> Option.bind stringValue

            let location = property "location" root

            let latitude =
                location
                |> Option.bind (property "latitude")
                |> Option.bind decimalValue

            let longitude =
                location
                |> Option.bind (property "longitude")
                |> Option.bind decimalValue

            let timestamp =
                property "timestamp" root
                |> Option.bind timestampValue

            match user, latitude, longitude, timestamp with
            | Some user, Some latitude, Some longitude, Some timestamp ->
                match Thumb.write user latitude longitude timestamp with
                | Ok thumb ->
                    Ok
                        { User = Thumb.user thumb
                          Location =
                            { Latitude = Thumb.latitude thumb
                              Longitude = Thumb.longitude thumb }
                          Timestamp = Thumb.timestamp thumb
                          ReceivedAt = DateTimeOffset.MinValue }
                | Error error -> Error(InvalidThumb error)
            | _ -> Error InvalidContract
        with :? JsonException as error ->
            Error(MalformedJson error)

type MqttThumbFeedService(settings: MqttThumbFeedSettings, feed: ThumbFeed, logger: ILogger<MqttThumbFeedService>) =
    inherit BackgroundService()

    override _.ExecuteAsync(stoppingToken: CancellationToken) =
        task {
            let factory = MqttClientFactory()
            use client = factory.CreateMqttClient()

            client.add_ApplicationMessageReceivedAsync(
                Func<MqttApplicationMessageReceivedEventArgs, Task>(fun args ->
                    task {
                        let payload = args.ApplicationMessage.Payload.ToArray()

                        match ThumbPayload.decode payload with
                        | Ok marker -> feed.Publish marker
                        | Error(ThumbPayload.MalformedJson error) ->
                            logger.LogError(error, "Discarded an unreadable Thumb alert received from MQTT")
                        | Error(ThumbPayload.InvalidContract | ThumbPayload.InvalidThumb _) ->
                            logger.LogError("Discarded an invalid Thumb alert received from MQTT")

                        return ()
                    })
            )

            let clientOptions =
                let builder =
                    MqttClientOptionsBuilder()
                        .WithTcpServer(settings.Host, Nullable settings.Port)
                        .WithClientId($"hitch-hike-web-{Guid.NewGuid():N}")
                        .WithCredentials(settings.Username, settings.Password)

                if settings.UseTls then
                    builder.WithTlsOptions(Action<MqttClientTlsOptionsBuilder>(fun tls -> tls.UseTls() |> ignore))
                    |> ignore

                builder.Build()

            let subscription =
                factory
                    .CreateTopicFilterBuilder()
                    .WithTopic("hitch-hike/v1/thumbs")
                    .WithAtLeastOnceQoS()
                    .Build()
                |> fun filter -> factory.CreateSubscribeOptionsBuilder().WithTopicFilter(filter).Build()

            while not stoppingToken.IsCancellationRequested do
                try
                    let mutable retry = false

                    if not client.IsConnected then
                        let! connectResult = client.ConnectAsync(clientOptions, stoppingToken)

                        if connectResult.ResultCode = MqttClientConnectResultCode.Success then
                            let! _ = client.SubscribeAsync(subscription, stoppingToken)
                            ()
                        else
                            logger.LogError("MQTT rejected the web subscriber connection: {Reason}", connectResult.ResultCode)
                            retry <- true

                    do! Task.Delay(TimeSpan.FromSeconds(if retry then 5.0 else 1.0), stoppingToken)
                with
                | :? OperationCanceledException when stoppingToken.IsCancellationRequested -> ()
                | :? MqttCommunicationException as error ->
                    logger.LogError(error, "The web subscriber could not connect to MQTT")
                    do! Task.Delay(TimeSpan.FromSeconds 5.0, stoppingToken)
        }

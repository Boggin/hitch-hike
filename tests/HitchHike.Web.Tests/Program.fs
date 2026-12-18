namespace HitchHike.Web.Tests

open System
open System.Net
open System.Net.Sockets
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Expecto
open HitchHike.MqttBroker
open HitchHike.Web
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.Logging.Abstractions
open MQTTnet
open MQTTnet.Protocol

type private ManualTimeProvider(initialTime: DateTimeOffset) =
    inherit TimeProvider()

    let mutable now = initialTime

    override _.GetUtcNow() = now

    member _.Advance(duration: TimeSpan) =
        now <- now.Add duration

module ThumbFeedTests =
    let private findAvailablePort () =
        use listener = new TcpListener(IPAddress.Loopback, 0)
        listener.Start()
        (listener.LocalEndpoint :?> IPEndPoint).Port

    let private marker user latitude longitude timestamp =
        { User = user
          Location =
            { Latitude = latitude
              Longitude = longitude }
          Timestamp = timestamp
          ReceivedAt = timestamp }

    [<Tests>]
    let tests =
        testList "Live Thumb feed" [
            testCase "serializes a Thumb submission with the API location contract" <| fun _ ->
                let request: Program.WriteRequest =
                    { User = "roadfriend"
                      Location =
                        { Latitude = 54.84673M
                          Longitude = -2.56481M }
                      Timestamp = DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero) }

                use document =
                    JsonDocument.Parse(
                        JsonSerializer.Serialize(request, JsonSerializerOptions(JsonSerializerDefaults.Web))
                    )

                let location = document.RootElement.GetProperty("location")
                Expect.equal (document.RootElement.GetProperty("user").GetString()) "roadfriend" "The user is required by the API"
                Expect.equal (location.GetProperty("latitude").GetDecimal()) 54.84673M "The API requires a latitude"
                Expect.equal (location.GetProperty("longitude").GetDecimal()) -2.56481M "The API requires a longitude"

            testCase "keeps recent markers in memory and expires them after ten minutes" <| fun _ ->
                let clock = ManualTimeProvider(DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero))
                let feed = ThumbFeed(clock)
                let thumb = marker "roadfriend" 54.84673M -2.56481M (clock.GetUtcNow())
                feed.Publish thumb

                use initial = feed.Subscribe()
                Expect.equal initial.Initial [| thumb |] "New subscribers should see the recent in-memory snapshot"

                clock.Advance(TimeSpan.FromMinutes 11.0)
                use expired = feed.Subscribe()
                Expect.isEmpty expired.Initial "Expired locations must not be sent to new drivers"
                ()

            testCaseAsync "forwards validated MQTT alerts to the driver feed" <| async {
                let port = findAvailablePort ()
                use configuration = new ConfigurationManager()
                configuration["MqttBroker:Host"] <- IPAddress.Loopback.ToString()
                configuration["MqttBroker:Port"] <- string port
                configuration["MqttBroker:PublisherUsername"] <- "api-user"
                configuration["MqttBroker:PublisherPassword"] <- "api-password"
                configuration["MqttBroker:SubscriberUsername"] <- "web-subscriber"
                configuration["MqttBroker:SubscriberPassword"] <- "web-secret"

                use broker = new MqttBrokerService(MqttBrokerSettings.fromConfiguration configuration)
                do! broker.StartAsync(CancellationToken.None) |> Async.AwaitTask

                let feed = ThumbFeed()
                use subscription = feed.Subscribe()
                let subscriberSettings =
                    { Host = IPAddress.Loopback.ToString()
                      Port = port
                      Username = "web-subscriber"
                      Password = "web-secret"
                      UseTls = false }

                use subscriber =
                    new MqttThumbFeedService(
                        subscriberSettings,
                        feed,
                        NullLogger<MqttThumbFeedService>.Instance
                    )

                do! subscriber.StartAsync(CancellationToken.None) |> Async.AwaitTask

                let factory = MqttClientFactory()
                use publisher = factory.CreateMqttClient()
                let options =
                    MqttClientOptionsBuilder()
                        .WithTcpServer(IPAddress.Loopback.ToString(), Nullable port)
                        .WithClientId("web-feed-test-publisher")
                        .WithCredentials("api-user", "api-password")
                        .Build()

                let! _ = publisher.ConnectAsync(options, CancellationToken.None) |> Async.AwaitTask

                let timestamp = DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero)
                let payload =
                    JsonSerializer.SerializeToUtf8Bytes(
                        {| User = "roadfriend"
                           Location = {| Latitude = 54.846739M; Longitude = -2.564819M |}
                           Timestamp = timestamp |},
                        JsonSerializerOptions(JsonSerializerDefaults.Web)
                    )

                let message =
                    MqttApplicationMessageBuilder()
                        .WithTopic("hitch-hike/v1/thumbs")
                        .WithPayload(payload)
                        .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                        .Build()

                let mutable publishReason = None
                let mutable attempt = 0

                while publishReason <> Some MqttClientPublishReasonCode.Success && attempt < 30 do
                    let! result = publisher.PublishAsync(message, CancellationToken.None) |> Async.AwaitTask
                    publishReason <- Some result.ReasonCode
                    if result.ReasonCode = MqttClientPublishReasonCode.NoMatchingSubscribers then
                        do! Task.Delay(100) |> Async.AwaitTask
                    attempt <- attempt + 1

                Expect.equal publishReason (Some MqttClientPublishReasonCode.Success) "The server-side subscriber should be connected"
                let read = subscription.Reader.ReadAsync().AsTask()

                let! received = read.WaitAsync(TimeSpan.FromSeconds 5.0) |> Async.AwaitTask
                Expect.equal received.User "roadfriend" "The user label should be delivered"
                Expect.equal received.Location.Latitude 54.84673M "The feed should preserve domain coordinate precision"
                Expect.equal received.Location.Longitude -2.56481M "The feed should preserve domain coordinate precision"
                Expect.equal received.Timestamp timestamp "The event timestamp should be delivered"

                do! subscriber.StopAsync(CancellationToken.None) |> Async.AwaitTask
                do! broker.StopAsync(CancellationToken.None) |> Async.AwaitTask
            }
        ]

module Program =
    [<EntryPoint>]
    let main args =
        runTestsWithCLIArgs [] args ThumbFeedTests.tests

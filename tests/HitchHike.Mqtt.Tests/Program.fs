namespace HitchHike.Mqtt.Tests

open System
open System.Buffers
open System.Net
open System.Net.Sockets
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Expecto
open HitchHike.Api
open HitchHike.Api.Controllers
open HitchHike.Domain
open HitchHike.MqttBroker
open Microsoft.AspNetCore.Mvc
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.Logging.Abstractions
open MQTTnet
open MQTTnet.Protocol

module MqttPublishingTests =
    let private findAvailablePort () =
        use listener = new TcpListener(IPAddress.Loopback, 0)
        listener.Start()
        (listener.LocalEndpoint :?> IPEndPoint).Port

    let private connectSubscriber (factory: MqttClientFactory) port clientId =
        task {
            let client = factory.CreateMqttClient()
            let received = TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously)

            client.add_ApplicationMessageReceivedAsync(
                Func<MqttApplicationMessageReceivedEventArgs, Task>(fun args ->
                    received.TrySetResult(args.ApplicationMessage.Payload.ToArray())
                    |> ignore

                    Task.CompletedTask)
            )

            let options =
                MqttClientOptionsBuilder()
                    .WithTcpServer(IPAddress.Loopback.ToString(), Nullable port)
                    .WithClientId(clientId)
                    .WithCredentials("subscriber-user", "subscriber-password")
                    .Build()

            let! _ = client.ConnectAsync(options, CancellationToken.None)

            let filter =
                factory
                    .CreateTopicFilterBuilder()
                    .WithTopic(ThumbTopic.value)
                    .WithAtLeastOnceQoS()
                    .Build()

            let subscribeOptions = factory.CreateSubscribeOptionsBuilder().WithTopicFilter(filter).Build()
            let! _ = client.SubscribeAsync(subscribeOptions, CancellationToken.None)

            return client, received
        }

    type private RecordingThumbPublisher() =
        let mutable publishCount = 0

        member _.PublishCount = publishCount

        interface IThumbPublisher with
            member _.Publish (_: Thumb) (_: CancellationToken) =
                publishCount <- publishCount + 1
                Task.FromResult(Ok())

    [<Tests>]
    let tests =
        testList "MQTT Thumb publishing" [
            testCaseAsync "publishes one JSON alert to every subscriber on the versioned topic" <| async {
                let port = findAvailablePort ()
                use configuration = new ConfigurationManager()
                configuration["MqttBroker:Host"] <- IPAddress.Loopback.ToString()
                configuration["MqttBroker:Port"] <- string port
                configuration["MqttBroker:PublisherUsername"] <- "api-user"
                configuration["MqttBroker:PublisherPassword"] <- "api-password"
                configuration["MqttBroker:SubscriberUsername"] <- "subscriber-user"
                configuration["MqttBroker:SubscriberPassword"] <- "subscriber-password"

                let brokerSettings = MqttBrokerSettings.fromConfiguration configuration
                use broker = new MqttBrokerService(brokerSettings)
                do! broker.StartAsync(CancellationToken.None) |> Async.AwaitTask

                let mqttFactory = MqttClientFactory()
                let! firstClient, firstMessage =
                    connectSubscriber mqttFactory port "thumb-subscriber-1"
                    |> Async.AwaitTask

                let! secondClient, secondMessage =
                    connectSubscriber mqttFactory port "thumb-subscriber-2"
                    |> Async.AwaitTask

                use firstClient = firstClient
                use secondClient = secondClient

                let settings =
                    { Host = IPAddress.Loopback.ToString()
                      Port = port
                      Username = "api-user"
                      Password = "api-password"
                      UseTls = false }

                use publisher =
                    new MqttThumbPublisher(settings, NullLogger<MqttThumbPublisher>.Instance)

                let timestamp = DateTimeOffset(2026, 12, 18, 11, 0, 0, TimeSpan.Zero)

                let controller =
                    HitchhikerController(publisher, NullLogger<HitchhikerController>.Instance)

                let request: WriteHitchhikerRequest =
                    { User = "boggin"
                      Location =
                        { Latitude = 54.846739M
                          Longitude = 2.564819M }
                      Timestamp = timestamp }

                let! result =
                    controller.Write(request, CancellationToken.None)
                    |> Async.AwaitTask

                Expect.isTrue (result :? OkObjectResult) "The API should accept the request after publishing"

                let spoofedMessage =
                    MqttApplicationMessageBuilder()
                        .WithTopic(ThumbTopic.value)
                        .WithPayload("not a validated Thumb")
                        .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                        .Build()

                let! rejected =
                    firstClient.PublishAsync(spoofedMessage, CancellationToken.None)
                    |> Async.AwaitTask

                Expect.equal rejected.ReasonCode MqttClientPublishReasonCode.NotAuthorized "Subscribers must not publish Thumb alerts"

                let! firstPayload =
                    firstMessage.Task.WaitAsync(TimeSpan.FromSeconds(5.0))
                    |> Async.AwaitTask

                let! secondPayload =
                    secondMessage.Task.WaitAsync(TimeSpan.FromSeconds(5.0))
                    |> Async.AwaitTask

                Expect.sequenceEqual firstPayload secondPayload "Each subscriber should receive the same payload"

                use document = JsonDocument.Parse(firstPayload)
                let root = document.RootElement
                let location = root.GetProperty("location")

                Expect.equal (root.GetProperty("user").GetString()) "boggin" "The alert should identify the hitchhiker"
                Expect.equal (location.GetProperty("latitude").GetDecimal()) 54.84673M "Latitude should use domain precision"
                Expect.equal (location.GetProperty("longitude").GetDecimal()) 2.56481M "Longitude should use domain precision"
                Expect.equal (root.GetProperty("timestamp").GetDateTimeOffset()) timestamp "The timestamp should be preserved"
            }

            testCaseAsync "does not publish an invalid Thumb" <| async {
                let publisher = RecordingThumbPublisher()
                let controller =
                    HitchhikerController(publisher, NullLogger<HitchhikerController>.Instance)

                let request: WriteHitchhikerRequest =
                    { User = " "
                      Location =
                        { Latitude = 54.84673M
                          Longitude = 2.56481M }
                      Timestamp = DateTimeOffset(2026, 12, 18, 11, 0, 0, TimeSpan.Zero) }

                let! result =
                    controller.Write(request, CancellationToken.None)
                    |> Async.AwaitTask

                Expect.isTrue (result :? BadRequestObjectResult) "Invalid input should be rejected"
                Expect.equal publisher.PublishCount 0 "Invalid input must not be sent to MQTT"
            }

            testCaseAsync "rejects a missing location without publishing" <| async {
                let publisher = RecordingThumbPublisher()
                let controller =
                    HitchhikerController(publisher, NullLogger<HitchhikerController>.Instance)

                let request: WriteHitchhikerRequest =
                    { User = "boggin"
                      Location = Unchecked.defaultof<LocationRequest>
                      Timestamp = DateTimeOffset(2026, 12, 18, 11, 0, 0, TimeSpan.Zero) }

                let! result =
                    controller.Write(request, CancellationToken.None)
                    |> Async.AwaitTask

                Expect.isTrue (result :? BadRequestObjectResult) "A null location should be rejected"
                Expect.equal publisher.PublishCount 0 "A missing location must not be sent to MQTT"
            }

            testCaseAsync "accepts a broker-acknowledged alert when no subscriber is connected" <| async {
                let port = findAvailablePort ()
                use configuration = new ConfigurationManager()
                configuration["MqttBroker:Host"] <- IPAddress.Loopback.ToString()
                configuration["MqttBroker:Port"] <- string port
                configuration["MqttBroker:PublisherUsername"] <- "api-user"
                configuration["MqttBroker:PublisherPassword"] <- "api-password"
                configuration["MqttBroker:SubscriberUsername"] <- "subscriber-user"
                configuration["MqttBroker:SubscriberPassword"] <- "subscriber-password"

                let brokerSettings = MqttBrokerSettings.fromConfiguration configuration
                use broker = new MqttBrokerService(brokerSettings)
                do! broker.StartAsync(CancellationToken.None) |> Async.AwaitTask

                let settings =
                    { Host = IPAddress.Loopback.ToString()
                      Port = port
                      Username = "api-user"
                      Password = "api-password"
                      UseTls = false }

                use publisher =
                    new MqttThumbPublisher(settings, NullLogger<MqttThumbPublisher>.Instance)

                let controller =
                    HitchhikerController(publisher, NullLogger<HitchhikerController>.Instance)

                let request: WriteHitchhikerRequest =
                    { User = "boggin"
                      Location =
                        { Latitude = 54.84673M
                          Longitude = 2.56481M }
                      Timestamp = DateTimeOffset(2026, 12, 18, 11, 0, 0, TimeSpan.Zero) }

                let! result =
                    controller.Write(request, CancellationToken.None)
                    |> Async.AwaitTask

                Expect.isTrue (result :? OkObjectResult) "The broker's NoMatchingSubscribers acknowledgement is still a successful publish"
            }

            testCaseAsync "returns service unavailable when the broker cannot be reached" <| async {
                let port = findAvailablePort ()

                let settings =
                    { Host = IPAddress.Loopback.ToString()
                      Port = port
                      Username = "test-user"
                      Password = "test-password"
                      UseTls = false }

                use publisher =
                    new MqttThumbPublisher(settings, NullLogger<MqttThumbPublisher>.Instance)

                let controller =
                    HitchhikerController(publisher, NullLogger<HitchhikerController>.Instance)

                let request: WriteHitchhikerRequest =
                    { User = "boggin"
                      Location =
                        { Latitude = 54.84673M
                          Longitude = 2.56481M }
                      Timestamp = DateTimeOffset(2026, 12, 18, 11, 0, 0, TimeSpan.Zero) }

                let! result =
                    controller.Write(request, CancellationToken.None)
                    |> Async.AwaitTask

                match result with
                | :? ObjectResult as objectResult ->
                    Expect.equal objectResult.StatusCode (Nullable 503) "An unavailable broker should fail the API request"
                | _ -> failtestf "Expected service unavailable, got %A" result
            }
        ]

module Program =
    [<EntryPoint>]
    let main args =
        runTestsWithCLIArgs [] args MqttPublishingTests.tests

namespace HitchHike.MqttBroker

open System
open System.Net
open System.Security.Cryptography.X509Certificates
open System.Threading
open System.Threading.Tasks
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.Hosting
open MQTTnet
open MQTTnet.Protocol
open MQTTnet.Server

type MqttBrokerSettings =
    { BindAddress: IPAddress
      Port: int
      PublisherUsername: string
      PublisherPassword: string
      SubscriberUsername: string
      SubscriberPassword: string
      UseTls: bool
      CertificatePath: string option
      CertificatePassword: string }

module MqttBrokerSettings =
    let private requiredString (configuration: IConfiguration) key =
        match configuration[key] with
        | null -> raise (InvalidOperationException($"Required setting '{key}' is missing."))
        | value when String.IsNullOrWhiteSpace value ->
            raise (InvalidOperationException($"Required setting '{key}' is missing."))
        | value -> value

    let fromConfiguration (configuration: IConfiguration) =
        let bindAddress =
            match configuration["MqttBroker:Host"] with
            | null
            | "" -> IPAddress.Loopback
            | value -> IPAddress.Parse(value)

        let useTls =
            match configuration["MqttBroker:UseTls"] with
            | null
            | "" -> false
            | value ->
                match Boolean.TryParse value with
                | true, useTls -> useTls
                | _ -> raise (InvalidOperationException("MqttBroker:UseTls must be true or false."))

        let port =
            match configuration["MqttBroker:Port"] with
            | null
            | "" -> if useTls then 8883 else 1883
            | value ->
                match Int32.TryParse value with
                | true, port when port > 0 && port <= 65535 -> port
                | _ -> raise (InvalidOperationException("MqttBroker:Port must be an integer between 1 and 65535."))

        if not useTls && not (IPAddress.IsLoopback bindAddress) then
            raise (InvalidOperationException("MqttBroker:UseTls must be true when binding outside loopback."))

        let certificatePath =
            if useTls then
                Some(requiredString configuration "MqttBroker:CertificatePath")
            else
                None

        let certificatePassword =
            if useTls then
                match configuration["MqttBroker:CertificatePassword"] with
                | null -> ""
                | value -> value
            else
                ""

        let publisherUsername = requiredString configuration "MqttBroker:PublisherUsername"
        let publisherPassword = requiredString configuration "MqttBroker:PublisherPassword"
        let subscriberUsername = requiredString configuration "MqttBroker:SubscriberUsername"
        let subscriberPassword = requiredString configuration "MqttBroker:SubscriberPassword"

        if publisherUsername = subscriberUsername then
            raise (InvalidOperationException("MQTT publisher and subscriber usernames must be different."))

        { BindAddress = bindAddress
          Port = port
          PublisherUsername = publisherUsername
          PublisherPassword = publisherPassword
          SubscriberUsername = subscriberUsername
          SubscriberPassword = subscriberPassword
          UseTls = useTls
          CertificatePath = certificatePath
          CertificatePassword = certificatePassword }

type MqttBrokerService(settings: MqttBrokerSettings) =
    inherit BackgroundService()

    override _.ExecuteAsync(stoppingToken: CancellationToken) =
        task {
            let factory = MqttServerFactory()

            let certificate =
                settings.CertificatePath
                |> Option.map (fun path -> X509CertificateLoader.LoadPkcs12FromFile(path, settings.CertificatePassword))

            let optionsBuilder = factory.CreateServerOptionsBuilder()

            match certificate with
            | Some cert ->
                optionsBuilder
                    .WithEncryptionCertificate(cert)
                    .WithEncryptedEndpoint()
                    .WithEncryptedEndpointPort(settings.Port)
                    .WithEncryptedEndpointBoundIPAddress(settings.BindAddress)
                |> ignore
            | None ->
                optionsBuilder
                    .WithDefaultEndpoint()
                    .WithDefaultEndpointPort(settings.Port)
                    .WithDefaultEndpointBoundIPAddress(settings.BindAddress)
                |> ignore

            let options = optionsBuilder.Build()
            use server = factory.CreateMqttServer(options)

            server.add_ValidatingConnectionAsync(
                Func<ValidatingConnectionEventArgs, Task>(fun connection ->
                    let isPublisher =
                        connection.UserName = settings.PublisherUsername
                        && connection.Password = settings.PublisherPassword

                    let isSubscriber =
                        connection.UserName = settings.SubscriberUsername
                        && connection.Password = settings.SubscriberPassword

                    if not isPublisher && not isSubscriber then
                        connection.ReasonCode <- MqttConnectReasonCode.BadUserNameOrPassword

                    Task.CompletedTask)
            )

            server.add_InterceptingPublishAsync(
                Func<InterceptingPublishEventArgs, Task>(fun message ->
                    if
                        message.UserName <> settings.PublisherUsername
                        || message.ApplicationMessage.Topic <> "hitch-hike/v1/thumbs"
                    then
                        message.Response.ReasonCode <- MqttPubAckReasonCode.NotAuthorized
                        message.ProcessPublish <- false

                    Task.CompletedTask)
            )

            server.add_InterceptingSubscriptionAsync(
                Func<InterceptingSubscriptionEventArgs, Task>(fun subscription ->
                    if
                        subscription.UserName <> settings.SubscriberUsername
                        || subscription.TopicFilter.Topic <> "hitch-hike/v1/thumbs"
                    then
                        subscription.Response.ReasonCode <- MqttSubscribeReasonCode.NotAuthorized

                    Task.CompletedTask)
            )

            try
                try
                    do! server.StartAsync()
                    do! Task.Delay(Timeout.Infinite, stoppingToken)
                with :? OperationCanceledException when stoppingToken.IsCancellationRequested ->
                    ()

                do! server.StopAsync()
            finally
                certificate |> Option.iter (fun cert -> cert.Dispose())
        }

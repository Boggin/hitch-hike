namespace HitchHike.Api

open System
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open HitchHike.Domain
open Microsoft.Extensions.Logging
open MQTTnet
open MQTTnet.Exceptions
open MQTTnet.Protocol

type MqttSettings =
    { Host: string
      Port: int
      Username: string
      Password: string
      UseTls: bool }

type ThumbPublishError =
    | BrokerUnavailable of Exception
    | BrokerRejected of string

type IThumbPublisher =
    abstract Publish: Thumb -> CancellationToken -> Task<Result<unit, ThumbPublishError>>

module ThumbTopic =
    [<Literal>]
    let value = "hitch-hike/v1/thumbs"

type MqttThumbPublisher(settings: MqttSettings, logger: ILogger<MqttThumbPublisher>) =
    let client = MqttClientFactory().CreateMqttClient()
    let gate = new SemaphoreSlim(1, 1)

    let clientOptions =
        let builder =
            MqttClientOptionsBuilder()
                .WithTcpServer(settings.Host, Nullable settings.Port)
                .WithClientId($"hitch-hike-api-{Guid.NewGuid():N}")
                .WithCredentials(settings.Username, settings.Password)

        if settings.UseTls then
            builder.WithTlsOptions(Action<MqttClientTlsOptionsBuilder>(fun tls -> tls.UseTls() |> ignore))
            |> ignore

        builder.Build()

    let jsonOptions = JsonSerializerOptions(JsonSerializerDefaults.Web)

    interface IThumbPublisher with
        member _.Publish (thumb: Thumb) (cancellationToken: CancellationToken) =
            task {
                do! gate.WaitAsync(cancellationToken)

                try
                    try
                        let! connectionResult =
                            task {
                                if client.IsConnected then
                                    return Ok()
                                else
                                    let! connectResult = client.ConnectAsync(clientOptions, cancellationToken)

                                    if connectResult.ResultCode = MqttClientConnectResultCode.Success then
                                        return Ok()
                                    else
                                        return Error(string connectResult.ResultCode)
                            }

                        match connectionResult with
                        | Error reason ->
                            logger.LogError("MQTT broker rejected the API connection: {Reason}", reason)
                            return Error(BrokerRejected reason)
                        | Ok() ->
                            let alert =
                                { User = Thumb.user thumb
                                  Location =
                                    { Latitude = Thumb.latitude thumb
                                      Longitude = Thumb.longitude thumb }
                                  Timestamp = Thumb.timestamp thumb }

                            let payload = JsonSerializer.SerializeToUtf8Bytes(alert, jsonOptions)

                            let message =
                                MqttApplicationMessageBuilder()
                                    .WithTopic(ThumbTopic.value)
                                    .WithPayload(payload)
                                    .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
                                    .WithRetainFlag(false)
                                    .Build()

                            let! publishResult = client.PublishAsync(message, cancellationToken)

                            if
                                publishResult.ReasonCode = MqttClientPublishReasonCode.Success
                                || publishResult.ReasonCode = MqttClientPublishReasonCode.NoMatchingSubscribers
                            then
                                return Ok()
                            else
                                let reason = string publishResult.ReasonCode
                                logger.LogError("MQTT broker rejected a Thumb alert: {Reason}", reason)
                                return Error(BrokerRejected reason)
                    with :? MqttCommunicationException as error ->
                        logger.LogError(error, "Unable to publish Thumb alert to MQTT")
                        return Error(BrokerUnavailable error)
                finally
                    gate.Release() |> ignore
            }

    interface IDisposable with
        member _.Dispose() =
            client.Dispose()
            gate.Dispose()

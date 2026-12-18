namespace HitchHike.Api.Controllers

open System.Threading
open System.Threading.Tasks
open HitchHike.Domain
open Microsoft.Extensions.Logging
open Microsoft.AspNetCore.Mvc
open HitchHike.Api
open Microsoft.AspNetCore.Http

[<ApiController>]
[<Route("v1/hitchhikers")>]
type HitchhikerController(publisher: IThumbPublisher, logger: ILogger<HitchhikerController>) =
    inherit ControllerBase()

    [<HttpPost>]
    member this.Write(request: WriteHitchhikerRequest, cancellationToken: CancellationToken) : Task<IActionResult> =
        task {
            match
                Thumb.write
                    request.User
                    request.Location.Latitude
                    request.Location.Longitude
                    request.Timestamp
            with
            | Error error ->
                let message =
                    match error with
                    | Thumb.MissingUser -> "The user is required."
                    | Thumb.MissingTimestamp -> "The timestamp is required."
                    | Thumb.LatitudeOutOfRange -> "Latitude must be between -90 and 90."
                    | Thumb.LongitudeOutOfRange -> "Longitude must be between -180 and 180."

                return this.BadRequest({ Error = message } : ErrorResponse) :> IActionResult
            | Ok thumb ->
                let! publishResult = publisher.Publish thumb cancellationToken

                match publishResult with
                | Ok() ->
                    let response =
                        { User = Thumb.user thumb
                          Location =
                            { Latitude = Thumb.latitude thumb
                              Longitude = Thumb.longitude thumb }
                          Timestamp = Thumb.timestamp thumb }

                    return this.Ok(response) :> IActionResult
                | Error(BrokerUnavailable error) ->
                    logger.LogError(error, "MQTT broker unavailable while publishing Thumb alert")
                    return
                        this.StatusCode(
                            StatusCodes.Status503ServiceUnavailable,
                            box ({ Error = "Thumb alert could not be published." } : ErrorResponse)
                        )
                        :> IActionResult
                | Error(BrokerRejected reason) ->
                    logger.LogError("MQTT broker rejected Thumb alert: {Reason}", reason)
                    return
                        this.StatusCode(
                            StatusCodes.Status503ServiceUnavailable,
                            box ({ Error = "Thumb alert could not be published." } : ErrorResponse)
                        )
                        :> IActionResult
        }

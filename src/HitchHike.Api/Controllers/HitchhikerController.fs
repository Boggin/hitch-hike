namespace HitchHike.Api.Controllers

open Microsoft.AspNetCore.Mvc
open HitchHike.Api
open HitchHike.Domain

[<ApiController>]
[<Route("v1/hitchhikers")>]
type HitchhikerController() =
    inherit ControllerBase()

    [<HttpPost>]
    member this.Write(request: WriteHitchhikerRequest) : IActionResult =
        match
            Thumb.write
                request.User
                request.Location.Latitude
                request.Location.Longitude
                request.Timestamp
        with
        | Ok thumb ->
            let response =
                { User = Thumb.user thumb
                  Location =
                    { Latitude = Thumb.latitude thumb
                      Longitude = Thumb.longitude thumb }
                  Timestamp = Thumb.timestamp thumb }

            this.Ok(response) :> IActionResult
        | Error error ->
            let message =
                match error with
                | Thumb.MissingUser -> "The user is required."
                | Thumb.MissingTimestamp -> "The timestamp is required."
                | Thumb.LatitudeOutOfRange -> "Latitude must be between -90 and 90."
                | Thumb.LongitudeOutOfRange -> "Longitude must be between -180 and 180."

            this.BadRequest({ Error = message } : ErrorResponse) :> IActionResult

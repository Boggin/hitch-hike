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
            Hitchhiker.write
                request.User
                request.Location.Latitude
                request.Location.Longitude
                request.Timestamp
        with
        | Ok hitchhiker ->
            let response =
                { User = Hitchhiker.user hitchhiker
                  Location =
                    { Latitude = Hitchhiker.latitude hitchhiker
                      Longitude = Hitchhiker.longitude hitchhiker }
                  Timestamp = Hitchhiker.timestamp hitchhiker }

            this.Ok(response) :> IActionResult
        | Error error ->
            let message =
                match error with
                | Hitchhiker.MissingUser -> "The user is required."
                | Hitchhiker.MissingTimestamp -> "The timestamp is required."
                | Hitchhiker.LatitudeOutOfRange -> "Latitude must be between -90 and 90."
                | Hitchhiker.LongitudeOutOfRange -> "Longitude must be between -180 and 180."

            this.BadRequest({ Error = message } : ErrorResponse) :> IActionResult

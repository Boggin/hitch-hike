namespace HitchHike.Api

open System

[<CLIMutable>]
type LocationRequest =
    { Latitude: decimal
      Longitude: decimal }

[<CLIMutable>]
type WriteHitchhikerRequest =
    { User: string
      Location: LocationRequest
      Timestamp: DateTimeOffset }

type HitchhikerResponse =
    { User: string
      Location: LocationRequest
      Timestamp: DateTimeOffset }

type ThumbAlert =
    { User: string
      Location: LocationRequest
      Timestamp: DateTimeOffset }

type ErrorResponse =
    { Error: string }

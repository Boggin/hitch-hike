namespace HitchHike.Api

open System

type LocationRequest =
    { Latitude: decimal
      Longitude: decimal }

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

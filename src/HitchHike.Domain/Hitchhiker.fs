namespace HitchHike.Domain

open System

type private Location =
    { Latitude: decimal
      Longitude: decimal }

type Hitchhiker =
    private
    | Hitchhiker of user: string * location: Location * timestamp: DateTimeOffset

module Hitchhiker =
    type WriteError =
        | MissingUser
        | MissingTimestamp
        | LatitudeOutOfRange
        | LongitudeOutOfRange

    let private truncateCoordinate value =
        Decimal.Truncate(value * 100000M) / 100000M

    let write user latitude longitude timestamp =
        if String.IsNullOrWhiteSpace user then
            Error MissingUser
        elif timestamp = DateTimeOffset.MinValue then
            Error MissingTimestamp
        elif latitude < -90M || latitude > 90M then
            Error LatitudeOutOfRange
        elif longitude < -180M || longitude > 180M then
            Error LongitudeOutOfRange
        else
            let location =
                { Latitude = truncateCoordinate latitude
                  Longitude = truncateCoordinate longitude }

            Ok(Hitchhiker(user, location, timestamp))

    let user (Hitchhiker(user, _, _)) = user
    let latitude (Hitchhiker(_, location, _)) = location.Latitude
    let longitude (Hitchhiker(_, location, _)) = location.Longitude
    let timestamp (Hitchhiker(_, _, timestamp)) = timestamp

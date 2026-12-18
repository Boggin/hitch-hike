namespace HitchHike.Domain

open System

type private Location =
    { Latitude: decimal
      Longitude: decimal }

type Thumb =
    private
    | Thumb of user: string * location: Location * timestamp: DateTimeOffset

module Thumb =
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

            Ok(Thumb(user, location, timestamp))

    let user (Thumb(user, _, _)) = user
    let latitude (Thumb(_, location, _)) = location.Latitude
    let longitude (Thumb(_, location, _)) = location.Longitude
    let timestamp (Thumb(_, _, timestamp)) = timestamp

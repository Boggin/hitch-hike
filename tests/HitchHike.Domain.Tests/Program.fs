namespace HitchHike.Domain.Tests

open System
open Expecto
open HitchHike.Domain

module ThumbTests =
    [<Tests>]
    let tests =
        testList "Thumb" [
            testCase "write records identity, location, and timestamp at five decimal places" <| fun _ ->
                let timestamp = DateTimeOffset(2026, 12, 17, 15, 25, 8, TimeSpan.Zero)

                match Thumb.write "bög" 54.846739M 2.564819M timestamp with
                | Ok thumb ->
                    Expect.equal (Thumb.user thumb) "bög" "The identity should be preserved"
                    Expect.equal (Thumb.latitude thumb) 54.84673M "Latitude should be truncated"
                    Expect.equal (Thumb.longitude thumb) 2.56481M "Longitude should be truncated"
                    Expect.equal (Thumb.timestamp thumb) timestamp "The timestamp should be preserved"
                | Error error ->
                    failtestf "Expected a valid thumb, got %A" error

            testCase "write truncates negative coordinates toward zero" <| fun _ ->
                let timestamp = DateTimeOffset(2026, 12, 17, 15, 25, 8, TimeSpan.Zero)

                match Thumb.write "boggin" -54.846739M -2.564819M timestamp with
                | Ok thumb ->
                    Expect.equal (Thumb.latitude thumb) -54.84673M "Latitude should be truncated toward zero"
                    Expect.equal (Thumb.longitude thumb) -2.56481M "Longitude should be truncated toward zero"
                | Error error ->
                    failtestf "Expected valid coordinates, got %A" error

            testCase "write rejects an empty user" <| fun _ ->
                let timestamp = DateTimeOffset(2026, 12, 17, 15, 25, 8, TimeSpan.Zero)

                Expect.equal
                    (Thumb.write " " 54.84673M 2.56481M timestamp)
                    (Error Thumb.MissingUser)
                    "A thumb must have an identity"

            testCase "write rejects out-of-range coordinates" <| fun _ ->
                let timestamp = DateTimeOffset(2026, 12, 17, 15, 25, 8, TimeSpan.Zero)

                Expect.equal
                    (Thumb.write "boggin" 90.00001M 2.56481M timestamp)
                    (Error Thumb.LatitudeOutOfRange)
                    "Latitude must be within WGS84 bounds"

                Expect.equal
                    (Thumb.write "boggin" 54.84673M 180.00001M timestamp)
                    (Error Thumb.LongitudeOutOfRange)
                    "Longitude must be within WGS84 bounds"

            testCase "write rejects a missing timestamp" <| fun _ ->
                Expect.equal
                    (Thumb.write "boggin" 54.84673M 2.56481M DateTimeOffset.MinValue)
                    (Error Thumb.MissingTimestamp)
                    "The timestamp is required"
        ]

module Program =
    [<EntryPoint>]
    let main args =
        runTestsWithCLIArgs [] args ThumbTests.tests

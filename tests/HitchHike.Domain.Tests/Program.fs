namespace HitchHike.Domain.Tests

open System
open Expecto
open HitchHike.Domain

module HitchhikerTests =
    [<Tests>]
    let tests =
        testList "Hitchhiker" [
            testCase "write records identity, location, and timestamp at five decimal places" <| fun _ ->
                let timestamp = DateTimeOffset(2026, 12, 17, 15, 25, 8, TimeSpan.Zero)

                match Hitchhiker.write "bög" 54.846739M 2.564819M timestamp with
                | Ok hitchhiker ->
                    Expect.equal (Hitchhiker.user hitchhiker) "bög" "The identity should be preserved"
                    Expect.equal (Hitchhiker.latitude hitchhiker) 54.84673M "Latitude should be truncated"
                    Expect.equal (Hitchhiker.longitude hitchhiker) 2.56481M "Longitude should be truncated"
                    Expect.equal (Hitchhiker.timestamp hitchhiker) timestamp "The timestamp should be preserved"
                | Error error ->
                    failtestf "Expected a valid hitchhiker, got %A" error

            testCase "write truncates negative coordinates toward zero" <| fun _ ->
                let timestamp = DateTimeOffset(2026, 12, 17, 15, 25, 8, TimeSpan.Zero)

                match Hitchhiker.write "boggin" -54.846739M -2.564819M timestamp with
                | Ok hitchhiker ->
                    Expect.equal (Hitchhiker.latitude hitchhiker) -54.84673M "Latitude should be truncated toward zero"
                    Expect.equal (Hitchhiker.longitude hitchhiker) -2.56481M "Longitude should be truncated toward zero"
                | Error error ->
                    failtestf "Expected valid coordinates, got %A" error

            testCase "write rejects an empty user" <| fun _ ->
                let timestamp = DateTimeOffset(2026, 12, 17, 15, 25, 8, TimeSpan.Zero)

                Expect.equal
                    (Hitchhiker.write " " 54.84673M 2.56481M timestamp)
                    (Error Hitchhiker.MissingUser)
                    "A hitchhiker must have an identity"

            testCase "write rejects out-of-range coordinates" <| fun _ ->
                let timestamp = DateTimeOffset(2026, 12, 17, 15, 25, 8, TimeSpan.Zero)

                Expect.equal
                    (Hitchhiker.write "boggin" 90.00001M 2.56481M timestamp)
                    (Error Hitchhiker.LatitudeOutOfRange)
                    "Latitude must be within WGS84 bounds"

                Expect.equal
                    (Hitchhiker.write "boggin" 54.84673M 180.00001M timestamp)
                    (Error Hitchhiker.LongitudeOutOfRange)
                    "Longitude must be within WGS84 bounds"

            testCase "write rejects a missing timestamp" <| fun _ ->
                Expect.equal
                    (Hitchhiker.write "boggin" 54.84673M 2.56481M DateTimeOffset.MinValue)
                    (Error Hitchhiker.MissingTimestamp)
                    "The timestamp is required"
        ]

module Program =
    [<EntryPoint>]
    let main args =
        runTestsWithCLIArgs [] args HitchhikerTests.tests

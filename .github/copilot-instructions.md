# Hitch-Hike repository instructions

## Stack and layout

- This is an F#/.NET solution targeting `net11.0`.
- `HitchHike.slnx` contains:
  - `src/HitchHike.Domain`: domain types and validation.
  - `src/HitchHike.Api`: ASP.NET Core HTTP API.
  - `src/HitchHike.MqttBroker`: standalone MQTTnet broker host.
  - `src/HitchHike.Web`: server-rendered FSharp.ViewEngine homepage and app host.
  - `tests/HitchHike.Domain.Tests`: Expecto executable test project.
  - `tests/HitchHike.Mqtt.Tests`: MQTT publishing and fan-out integration tests.
  - `tests/HitchHike.Web.Tests`: web MQTT feed and location-expiry tests.
- F# projects use explicit `<Compile Include>` lists in their `.fsproj` files. Add or move `.fs` files in dependency order in the appropriate project file.

## Build, run, and test

- Restore/build the solution:
  - `dotnet restore HitchHike.slnx`
  - `dotnet build HitchHike.slnx --no-restore`
- Run the API:
  - `dotnet run --project src/HitchHike.Api/HitchHike.Api.fsproj`
  - HTTPS profile: `dotnet run --project src/HitchHike.Api/HitchHike.Api.fsproj --launch-profile https`
  - Run the MQTT broker: `dotnet run --project src/HitchHike.MqttBroker/HitchHike.MqttBroker.fsproj`
  - Run the web frontend: `dotnet run --project src/HitchHike.Web/HitchHike.Web.fsproj`
  - Before starting both services, configure separate `MqttBroker__PublisherUsername` / `MqttBroker__PublisherPassword` and `MqttBroker__SubscriberUsername` / `MqttBroker__SubscriberPassword` values. Set `Mqtt__Username` and `Mqtt__Password` to the publisher credentials for the API. See `docs/NOTES.md` for TLS and listener configuration.
  - The web host also needs `Mqtt__SubscriberUsername` / `Mqtt__SubscriberPassword` and `Api__BaseUrl`; see `docs/NOTES.md`.
- The test project is an executable rather than a conventional `dotnet test` adapter. Run the suite with:
  - `dotnet run --project tests/HitchHike.Domain.Tests/HitchHike.Domain.Tests.fsproj -- --summary`
  - MQTT integration tests: `dotnet run --project tests/HitchHike.Mqtt.Tests/HitchHike.Mqtt.Tests.fsproj -- --summary`
  - Web feed tests: `dotnet run --project tests/HitchHike.Web.Tests/HitchHike.Web.Tests.fsproj -- --summary`
- Run one Expecto test by its case name:
  - `dotnet run --project tests/HitchHike.Domain.Tests/HitchHike.Domain.Tests.fsproj -- --filter-test-case "write rejects an empty user"`
  - `dotnet run --project tests/HitchHike.Mqtt.Tests/HitchHike.Mqtt.Tests.fsproj -- --filter-test-case "publishes one JSON alert"`
  - `dotnet run --project tests/HitchHike.Web.Tests/HitchHike.Web.Tests.fsproj -- --filter-test-case "forwards validated MQTT alerts"`
- List tests or discover more runner options:
  - `dotnet run --project tests/HitchHike.Domain.Tests/HitchHike.Domain.Tests.fsproj -- --list-tests`
  - `dotnet run --project tests/HitchHike.Domain.Tests/HitchHike.Domain.Tests.fsproj -- --help`
- There is no configured lint/format tool or CI workflow in the repository.

## Architecture

- `HitchHike.Domain.Thumb` is the core domain event. Its private representation can only be created through `Thumb.write`; accessors preserve encapsulation.
- `Thumb.write` returns `Result<Thumb, WriteError>` and enforces required fields, WGS84 bounds, and coordinate precision.
- The API validates a thumb before publishing it. `HitchhikerController` maps invalid input to HTTP 400, publishes valid events through `IThumbPublisher`, and returns HTTP 503 if MQTT cannot accept the message.
- `MqttThumbPublisher` uses MQTTnet's client and connects to the separately hosted broker. Publisher and subscriber credentials are separate; the broker restricts publishing/subscribing to the Thumb topic. It defaults to loopback; non-loopback binds require TLS.
- Thumb alerts use topic `hitch-hike/v1/thumbs`, QoS 1, and non-retained JSON matching `ThumbAlert` in `src/HitchHike.Api/Contracts.fs`. Keep transport DTOs separate from domain types.
- API startup is configured in `src/HitchHike.Api/Program.fs`; controllers are discovered by `AddControllers()` and `MapControllers()`.
- The current HTTP route is `POST /v1/hitchhikers`.
- `HitchHike.Web` serves the homepage/app based on the request host and forwards its no-JavaScript Thumb form to the configured API. Its MQTT subscriber feeds a bounded, ten-minute in-memory cache and SSE stream at `/v1/thumbs/events`; this endpoint is currently public because there is no user authentication. Treat the consent UI and deployment privacy warning as required until access control is designed.

## Domain and testing conventions

- Coordinates use `decimal`, latitude is bounded to `[-90, 90]`, and longitude to `[-180, 180]`.
- Valid coordinates are truncated to five decimal places (`0.00001`) toward zero, not rounded. Preserve this behavior in tests and API responses.
- A user is considered missing when `null`, empty, or whitespace. A timestamp is missing when it is `DateTimeOffset.MinValue`.
- Add domain Expecto cases to `ThumbTests.tests` in `tests/HitchHike.Domain.Tests/Program.fs`. MQTT integration cases belong in `tests/HitchHike.Mqtt.Tests/Program.fs`.
- Keep domain validation independent of ASP.NET; controller tests should assert HTTP mapping only when controller test infrastructure is added.
- The domain vocabulary follows `docs/NOTES.md`: `hitchhiker`, `driver`, `lift`, and `thumb` have established meanings. A `Thumb` is the event of a hitchhiker requesting a lift.
- Treat location precision, UTC/offset timestamps, privacy, and the mobile-first server architecture as product requirements described in `docs/NOTES.md`.

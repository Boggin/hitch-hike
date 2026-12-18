# Hitch-Hike repository instructions

## Stack and layout

- This is an F#/.NET solution targeting `net11.0`.
- `HitchHike.slnx` contains:
  - `src/HitchHike.Domain`: domain types and validation.
  - `src/HitchHike.Api`: ASP.NET Core HTTP API.
  - `tests/HitchHike.Domain.Tests`: Expecto executable test project.
- F# projects use explicit `<Compile Include>` lists in their `.fsproj` files. Add or move `.fs` files in dependency order in the appropriate project file.

## Build, run, and test

- Restore/build the solution:
  - `dotnet restore HitchHike.slnx`
  - `dotnet build HitchHike.slnx --no-restore`
- Run the API:
  - `dotnet run --project src/HitchHike.Api/HitchHike.Api.fsproj`
  - HTTPS profile: `dotnet run --project src/HitchHike.Api/HitchHike.Api.fsproj --launch-profile https`
- The test project is an executable rather than a conventional `dotnet test` adapter. Run the suite with:
  - `dotnet run --project tests/HitchHike.Domain.Tests/HitchHike.Domain.Tests.fsproj -- --summary`
- Run one Expecto test by its case name:
  - `dotnet run --project tests/HitchHike.Domain.Tests/HitchHike.Domain.Tests.fsproj -- --filter-test-case "write rejects an empty user"`
- List tests or discover more runner options:
  - `dotnet run --project tests/HitchHike.Domain.Tests/HitchHike.Domain.Tests.fsproj -- --list-tests`
  - `dotnet run --project tests/HitchHike.Domain.Tests/HitchHike.Domain.Tests.fsproj -- --help`
- There is no configured lint/format tool or CI workflow in the repository.

## Architecture

- `HitchHike.Domain.Hitchhiker` is the core domain boundary. It exposes a private union case and private `Location` type, with public accessor functions that preserve encapsulation.
- `Hitchhiker.write` is the domain smart constructor. It returns `Result<Hitchhiker, WriteError>` and is responsible for required-field checks, WGS84 bounds, and coordinate precision.
- The API is intentionally thin. `HitchhikerController` calls `Hitchhiker.write`, maps success to `HitchhikerResponse`, and maps each domain error to an HTTP 400 `ErrorResponse`.
- API request/response wire types live in `src/HitchHike.Api/Contracts.fs`. Keep transport DTOs separate from domain types.
- API startup is configured in `src/HitchHike.Api/Program.fs`; controllers are discovered by `AddControllers()` and `MapControllers()`.
- The current HTTP route is `POST /v1/hitchhikers`.

## Domain and testing conventions

- Coordinates use `decimal`, latitude is bounded to `[-90, 90]`, and longitude to `[-180, 180]`.
- Valid coordinates are truncated to five decimal places (`0.00001`) toward zero, not rounded. Preserve this behavior in tests and API responses.
- A user is considered missing when `null`, empty, or whitespace. A timestamp is missing when it is `DateTimeOffset.MinValue`.
- Add Expecto cases to `HitchhikerTests.tests` in `tests/HitchHike.Domain.Tests/Program.fs`. Tests use `testCase`, `testList`, `Expect.equal`, and `failtestf`.
- Keep domain validation independent of ASP.NET; controller tests should assert HTTP mapping only when controller test infrastructure is added.
- The domain vocabulary follows `docs/NOTES.md`: `hitchhiker`, `driver`, `lift`, and `thumb` have established meanings.
- Treat location precision, UTC/offset timestamps, privacy, and the mobile-first server architecture as product requirements described in `docs/NOTES.md`.

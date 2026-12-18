namespace HitchHike.Web

open System
open System.Globalization
open System.Net
open System.Net.Http
open System.Net.Http.Json
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Microsoft.AspNetCore.Builder
open Microsoft.AspNetCore.Http
open Microsoft.Extensions.Configuration
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Hosting
open Microsoft.Extensions.Logging
open Microsoft.Extensions.Http

module Program =
    [<CLIMutable>]
    type WriteLocation =
        { Latitude: decimal
          Longitude: decimal }

    [<CLIMutable>]
    type WriteRequest =
        { User: string
          Location: WriteLocation
          Timestamp: DateTimeOffset }

    let private statusFromForm (context: HttpContext) (message: string) =
        let role =
            context.Request.Form["role"].ToString()
            |> Views.roleFromString

        let roleValue =
            match role with
            | Views.Driver -> "driver"
            | Views.Hitchhiker -> "hitchhiker"

        context.Response.Redirect($"/?role={roleValue}&status={message}", false)

    let private parseDecimal (form: IFormCollection) (key: string) =
        match
            Decimal.TryParse(
                form[key].ToString(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture
            )
        with
        | true, value -> Some value
        | false, _ -> None

    let private apiErrorMessage (response: HttpResponseMessage) (cancellationToken: CancellationToken) =
        task {
            let! body = response.Content.ReadAsStringAsync(cancellationToken)

            try
                use document = JsonDocument.Parse body
                let mutable error = Unchecked.defaultof<JsonElement>

                if
                    document.RootElement.ValueKind = JsonValueKind.Object
                    && document.RootElement.TryGetProperty("error", &error)
                    && error.ValueKind = JsonValueKind.String
                then
                    return Option.ofObj (error.GetString())
                else
                    return None
            with :? JsonException ->
                return None
        }

    let private writeStatus (context: HttpContext) (isDatastar: bool) (status: string) (message: string) =
        task {
            if isDatastar then
                context.Response.StatusCode <- StatusCodes.Status200OK
                context.Response.ContentType <- "text/event-stream; charset=utf-8"
                context.Response.Headers.CacheControl <- "no-cache"
                let html = Views.statusContent status message
                do! context.Response.WriteAsync($"event: datastar-patch-elements\ndata: selector #thumb-status\ndata: mode inner\ndata: elements {html}\n\n", context.RequestAborted)
                do! context.Response.Body.FlushAsync(context.RequestAborted)
            else
                statusFromForm context status
        }

    let private submitThumb (client: HttpClient) (logger: ILogger) (context: HttpContext) =
        task {
            let! form = context.Request.ReadFormAsync(context.RequestAborted)
            let user = form["user"].ToString().Trim()
            let latitude = parseDecimal form "latitude"
            let longitude = parseDecimal form "longitude"
            let consented = form["consent"].ToString() = "on"
            let isDatastar = context.Request.Headers["Datastar-Request"].ToString() = "true"

            if not consented then
                do! writeStatus context isDatastar "consent" "Confirm that you understand your location is visible on the live map."
            else
                match latitude, longitude with
                | Some latitude, Some longitude when not (String.IsNullOrWhiteSpace user) ->
                    let request =
                        { User = user
                          Location =
                            { Latitude = latitude
                              Longitude = longitude }
                          Timestamp = DateTimeOffset.UtcNow }

                    try
                        let! response =
                            client.PostAsJsonAsync(
                                "v1/hitchhikers",
                                request,
                                context.RequestAborted
                            )

                        if response.IsSuccessStatusCode then
                            do! writeStatus context isDatastar "sent" "Thumb sent. The road is listening."
                        elif response.StatusCode = HttpStatusCode.BadRequest then
                            let! error = apiErrorMessage response context.RequestAborted
                            let message =
                                error
                                |> Option.filter (String.IsNullOrWhiteSpace >> not)
                                |> Option.defaultValue "Check the name and coordinates, then try again."

                            do! writeStatus context isDatastar "invalid" message
                        else
                            logger.LogError("The API returned {StatusCode} while publishing a Thumb", response.StatusCode)
                            do! writeStatus context isDatastar "unavailable" "The signal network is unavailable. No Thumb was sent."
                    with
                    | :? OperationCanceledException when context.RequestAborted.IsCancellationRequested -> ()
                    | :? TaskCanceledException as error ->
                        logger.LogError(error, "The API timed out while publishing a Thumb")
                        do! writeStatus context isDatastar "unavailable" "The signal network is unavailable. No Thumb was sent."
                    | :? HttpRequestException as error ->
                        logger.LogError(error, "The API could not publish a Thumb")
                        do! writeStatus context isDatastar "unavailable" "The signal network is unavailable. No Thumb was sent."
                | _ ->
                    do! writeStatus context isDatastar "invalid" "Enter a name and a valid location, then try again."
        }

    let private sendEvent (context: HttpContext) eventName data =
        task {
            do! context.Response.WriteAsync($"event: {eventName}\ndata: {data}\n\n", context.RequestAborted)
            do! context.Response.Body.FlushAsync(context.RequestAborted)
        }

    let private streamThumbs (feed: ThumbFeed) (context: HttpContext) =
        task {
            context.Response.StatusCode <- StatusCodes.Status200OK
            context.Response.ContentType <- "text/event-stream; charset=utf-8"
            context.Response.Headers.CacheControl <- "no-cache, no-store"
            context.Response.Headers["X-Accel-Buffering"] <- "no"

            use subscription = feed.Subscribe()
            let jsonOptions = JsonSerializerOptions(JsonSerializerDefaults.Web)
            let snapshot = JsonSerializer.Serialize(subscription.Initial, jsonOptions)
            do! sendEvent context "snapshot" snapshot

            let mutable isConnected = true
            let mutable available = subscription.Reader.WaitToReadAsync(context.RequestAborted).AsTask()

            while isConnected && not context.RequestAborted.IsCancellationRequested do
                let heartbeat = Task.Delay(TimeSpan.FromSeconds 20.0, context.RequestAborted)
                let! completed = Task.WhenAny(available, heartbeat)

                if obj.ReferenceEquals(completed, available) then
                    let! hasData = available

                    if hasData then
                        let mutable marker = Unchecked.defaultof<ThumbMarker>

                        while subscription.Reader.TryRead(&marker) do
                            let json = JsonSerializer.Serialize(marker, jsonOptions)
                            do! sendEvent context "thumb" json
                    else
                        isConnected <- false

                    if hasData then
                        available <- subscription.Reader.WaitToReadAsync(context.RequestAborted).AsTask()
                elif not context.RequestAborted.IsCancellationRequested then
                    do! context.Response.WriteAsync(": keep-alive\n\n", context.RequestAborted)
                    do! context.Response.Body.FlushAsync(context.RequestAborted)
        }

    let private isAppHost (context: HttpContext) =
        let host = context.Request.Host.Host
        host.Equals("app.hitch-hike.com", StringComparison.OrdinalIgnoreCase)
        || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)

    [<EntryPoint>]
    let main args =
        let builder = WebApplication.CreateBuilder(args)
        let mqttSettings = MqttThumbFeedSettings.fromConfiguration builder.Configuration

        let apiBaseAddress =
            match builder.Configuration["Api:BaseUrl"] with
            | null
            | "" -> Uri("http://127.0.0.1:5295/")
            | value ->
                match Uri.TryCreate(value, UriKind.Absolute) with
                | true, uri when uri.Scheme = Uri.UriSchemeHttp || uri.Scheme = Uri.UriSchemeHttps ->
                    if value.EndsWith("/", StringComparison.Ordinal) then uri else Uri(value + "/")
                | _ -> raise (InvalidOperationException("Api:BaseUrl must be an absolute HTTP or HTTPS URL."))

        builder.Services.AddSingleton(mqttSettings) |> ignore
        builder.Services.AddSingleton<ThumbFeed>(ThumbFeed(TimeProvider.System)) |> ignore
        builder.Services.AddHostedService<MqttThumbFeedService>() |> ignore
        builder.Services.AddHttpClient("hitch-hike-api")
            .ConfigureHttpClient(Action<HttpClient>(fun client -> client.BaseAddress <- apiBaseAddress))
        |> ignore

        let app = builder.Build()
        app.UseStaticFiles() |> ignore

        app.MapGet(
            "/",
            Func<HttpContext, Task>(
                fun context ->
                    task {
                    if isAppHost context then
                        let role = context.Request.Query["role"].ToString() |> Views.roleFromString
                        let status = context.Request.Query["status"].ToString()
                        context.Response.ContentType <- "text/html; charset=utf-8"
                        do! context.Response.WriteAsync(Views.app role status)
                    else
                        context.Response.ContentType <- "text/html; charset=utf-8"
                        do! context.Response.WriteAsync(Views.homepage ())
                    }
            )
        )
        |> ignore

        app.MapGet(
            "/home",
            Func<HttpContext, Task>(
                fun context ->
                    context.Response.ContentType <- "text/html; charset=utf-8"
                    context.Response.WriteAsync(Views.homepage ())
            )
        )
        |> ignore

        app.MapGet(
            "/app",
            Func<HttpContext, Task>(
                fun context ->
                    let role = context.Request.Query["role"].ToString() |> Views.roleFromString
                    let status = context.Request.Query["status"].ToString()
                    context.Response.ContentType <- "text/html; charset=utf-8"
                    context.Response.WriteAsync(Views.app role status)
            )
        )
        |> ignore

        app.MapPost(
            "/thumb",
            Func<HttpContext, Task>(
                fun context ->
                    let client = context.RequestServices.GetRequiredService<IHttpClientFactory>().CreateClient("hitch-hike-api")
                    let logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("ThumbSubmission")
                    submitThumb client logger context
            )
        )
        |> ignore

        app.MapGet(
            "/v1/thumbs/events",
            Func<HttpContext, Task>(
                fun context ->
                    let feed = context.RequestServices.GetRequiredService<ThumbFeed>()
                    streamThumbs feed context
            )
        )
        |> ignore

        app.MapGet("/healthz", Func<HttpContext, string>(fun _ -> "ok")) |> ignore
        app.Run()
        0

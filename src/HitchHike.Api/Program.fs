namespace HitchHike.Api
#nowarn "20"
open Microsoft.AspNetCore.Builder
open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Configuration

module Program =
    let private requiredSetting (configuration: IConfiguration) key =
        match configuration[key] with
        | null
        | "" -> raise (System.InvalidOperationException($"Required setting '{key}' is missing."))
        | value when System.String.IsNullOrWhiteSpace value ->
            raise (System.InvalidOperationException($"Required setting '{key}' is missing."))
        | value -> value

    let private mqttSettings (configuration: IConfiguration) =
        let host =
            match configuration["Mqtt:Host"] with
            | null
            | "" -> "127.0.0.1"
            | value -> value

        let port =
            match configuration["Mqtt:Port"] with
            | null
            | "" -> 1883
            | value ->
                match System.Int32.TryParse value with
                | true, port when port > 0 && port <= 65535 -> port
                | _ -> raise (System.InvalidOperationException("Mqtt:Port must be an integer between 1 and 65535."))

        let useTls =
            match configuration["Mqtt:UseTls"] with
            | null
            | "" -> false
            | value ->
                match System.Boolean.TryParse value with
                | true, useTls -> useTls
                | _ -> raise (System.InvalidOperationException("Mqtt:UseTls must be true or false."))

        { Host = host
          Port = port
          Username = requiredSetting configuration "Mqtt:Username"
          Password = requiredSetting configuration "Mqtt:Password"
          UseTls = useTls }

    [<EntryPoint>]
    let main args =
        let builder = WebApplication.CreateBuilder(args)
        let mqttSettings = mqttSettings builder.Configuration
        builder.Services.AddControllers()
        builder.Services.AddSingleton(mqttSettings) |> ignore
        builder.Services.AddSingleton<IThumbPublisher, MqttThumbPublisher>() |> ignore
        let app = builder.Build()
        app.UseHttpsRedirection()
        app.MapControllers() |> ignore
        app.Run()
        0

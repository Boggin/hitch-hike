namespace HitchHike.MqttBroker

open Microsoft.Extensions.DependencyInjection
open Microsoft.Extensions.Hosting

module Program =
    [<EntryPoint>]
    let main args =
        let builder = Host.CreateApplicationBuilder(args)
        let settings = MqttBrokerSettings.fromConfiguration builder.Configuration
        builder.Services.AddSingleton(settings) |> ignore
        builder.Services.AddHostedService<MqttBrokerService>() |> ignore

        use host = builder.Build()
        host.Run()
        0

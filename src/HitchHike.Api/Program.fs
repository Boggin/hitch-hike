namespace HitchHike.Api
#nowarn "20"
open Microsoft.AspNetCore.Builder
open Microsoft.Extensions.DependencyInjection

module Program =
    [<EntryPoint>]
    let main args =
        let builder = WebApplication.CreateBuilder(args)
        builder.Services.AddControllers()
        let app = builder.Build()
        app.UseHttpsRedirection()
        app.MapControllers() |> ignore
        app.Run()
        0

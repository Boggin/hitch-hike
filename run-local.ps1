$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

$envNames = @(
    "ASPNETCORE_URLS", "Api__BaseUrl",
    "MqttBroker__Host", "MqttBroker__Port",
    "MqttBroker__PublisherUsername", "MqttBroker__PublisherPassword",
    "MqttBroker__SubscriberUsername", "MqttBroker__SubscriberPassword",
    "Mqtt__Host", "Mqtt__Port", "Mqtt__Username", "Mqtt__Password",
    "Mqtt__SubscriberUsername", "Mqtt__SubscriberPassword"
)
$originalEnv = @{}
foreach ($name in $envNames) {
    $originalEnv[$name] = [Environment]::GetEnvironmentVariable($name, "Process")
}

$processes = [System.Collections.Generic.List[System.Diagnostics.Process]]::new()
function Start-LocalService($project, $assembly) {
    $directory = Join-Path $root "src\$project"
    $dll = Join-Path $directory "bin\Release\net11.0\$assembly.dll"
    $processes.Add((Start-Process dotnet -ArgumentList "`"$dll`"" -WorkingDirectory $directory -NoNewWindow -PassThru))
}

function Wait-ForPort([int]$port) {
    $deadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $deadline) {
        $client = [System.Net.Sockets.TcpClient]::new()
        try {
            $client.Connect("127.0.0.1", $port)
            return
        } catch {
            Start-Sleep -Milliseconds 250
        } finally {
            $client.Dispose()
        }
    }
    throw "A local service did not start on port $port."
}

try {
    & dotnet build (Join-Path $root "HitchHike.slnx") -c Release
    if ($LASTEXITCODE -ne 0) { throw "The solution build failed." }

    $env:MqttBroker__Host = "127.0.0.1"
    $env:MqttBroker__Port = "1883"
    $env:MqttBroker__PublisherUsername = "local-publisher"
    $env:MqttBroker__PublisherPassword = "local-publisher-password"
    $env:MqttBroker__SubscriberUsername = "local-subscriber"
    $env:MqttBroker__SubscriberPassword = "local-subscriber-password"
    Start-LocalService "HitchHike.MqttBroker" "HitchHike.MqttBroker"
    Wait-ForPort 1883

    $env:ASPNETCORE_URLS = "http://127.0.0.1:5295"
    $env:Mqtt__Host = "127.0.0.1"
    $env:Mqtt__Port = "1883"
    $env:Mqtt__Username = $env:MqttBroker__PublisherUsername
    $env:Mqtt__Password = $env:MqttBroker__PublisherPassword
    Start-LocalService "HitchHike.Api" "HitchHike.Api"
    Wait-ForPort 5295

    $env:ASPNETCORE_URLS = "http://127.0.0.1:5296"
    $env:Api__BaseUrl = "http://127.0.0.1:5295/"
    $env:Mqtt__SubscriberUsername = $env:MqttBroker__SubscriberUsername
    $env:Mqtt__SubscriberPassword = $env:MqttBroker__SubscriberPassword
    Start-LocalService "HitchHike.Web" "HitchHike.Web"
    Wait-ForPort 5296

    Write-Host "`nHomepage: http://localhost:5296/home"
    Write-Host "App:      http://localhost:5296/app"
    Write-Host "Press Ctrl+C to stop the services."
    while ($true) {
        if ($processes | Where-Object { $_.HasExited }) {
            throw "A local service stopped unexpectedly."
        }
        Start-Sleep -Seconds 1
    }
} finally {
    foreach ($process in $processes) {
        if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force }
    }
    foreach ($name in $envNames) {
        [Environment]::SetEnvironmentVariable($name, $originalEnv[$name], "Process")
    }
}

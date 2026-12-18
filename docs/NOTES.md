# NOTES

## Introduction

Two kinds of users:

- hitchhikers and
- those who offer lifts, called drivers (as Dentrassis cooks aren't around to
  let you on board).

The hitchhiker shares their location in the hope of getting a lift from a
driver.

## Hitchhiker

One who thumbs a lift. Nothing more is expected of them. Keep your feet off the
furniture.

The hitchhiker will provide their current location and possibly their next
destination, or ultimate destination, if they're feeling lucky.

Hitchhikers don't see the locations of drivers. No pressure on the driver and no
expectations either. They may have a blinking notification if there are drivers
around, like the Sub-Etha Sens-O-Matic.

## Driver

The bored and/or kindly owner of a conveyance. Be nice.

The driver's app will show their current location, on a map, with the locations
of hitchhikers. The driver can set the warning level, their destination, and how
far ahead to look for hitchhikers.

## Tone

The tone is light.

## Technology

The application is developed mobile first.

There is an "app.hitch-hike.com" endpoint for the application and a
"www.hitch-hike.com" URL for the homepage, which offers an introduction to the
application.

### Backend

The backend programming language is F#. Domain Driven Design is used (ref.
"Domain Modelling Made Functional" by Scott Wlaschin).

The messaging layer uses MQTT. Why? It could be a distributed application.

### Frontend

The frontend is developed with
[FSharp.ViewEngine](https://github.com/meiermade/FSharp.ViewEngine) for page
layout. The [components](https://fve.meiermade.com/components) are developed
with Tailwind CSS.

It's a progressive web app, meaning it works without requiring Javascript. It is
then progressively enhanced with [Datastar](data-star.dev).

A lightweight cache in front of the web server takes the load off.

The pages are server side rendered (SSR) and served as static web pages (if
possible). Any updates are usually via a web API,
`https://app.hitch-hike.com/v1/`.

The remote communications between server and client must be very light to allow
for frequent areas of poor radio reception.

The `HitchHike.Web` host serves the introduction at `www.hitch-hike.com` and the
mobile-first application at `app.hitch-hike.com`. For local development, `/`
serves the app on `localhost`, `/app` is an explicit app route, and `/home`
serves the homepage. The app is server-rendered with FSharp.ViewEngine; its
ordinary form posts a Thumb through the web host to the API configured by
`Api__BaseUrl`. Datastar enhances role selection and form feedback. Without
JavaScript, the role links and manual coordinate form still work.

The map uses Leaflet and OpenStreetMap roads. Selecting a point sets the
coordinates; device location is requested only after the user chooses the
location button. The app has an installable web manifest and caches its local
shell assets, but online OSM tiles and live updates require a network.

The web host subscribes to MQTT with the subscriber credentials on the server
and streams recent Thumbs to driver maps at `/v1/thumbs/events`. It retains the
latest Thumb per user in memory for up to ten minutes, then expires it; no
location history is written to disk. The browser never receives MQTT
credentials. The current app has no user authentication, so the driver feed is
public to anyone who can reach the app. Hitchhikers must explicitly confirm that
visibility before sending a Thumb. Do not use real or sensitive locations until
an access-control model is in place.

For one-command local startup, run `.\run-local.ps1` from the repository root.
It builds the solution, starts the broker, API, and web host with local-only
credentials, and prints the homepage and app URLs. Press Ctrl+C to stop them.

For manual local development, start the broker and API as above, then share the
subscriber credentials with the web host and set its API base URL:

```powershell
$env:Mqtt__SubscriberUsername = $env:MqttBroker__SubscriberUsername
$env:Mqtt__SubscriberPassword = $env:MqttBroker__SubscriberPassword
$env:Api__BaseUrl = "http://127.0.0.1:5295/"
dotnet run --project src/HitchHike.Web/HitchHike.Web.fsproj
```

In deployment, route both `www.hitch-hike.com` and `app.hitch-hike.com` to the
web host; it selects the homepage or app from the request host. Configure
`Api__BaseUrl` with the API's internal address and configure `Mqtt__Host`,
`Mqtt__Port`, `Mqtt__UseTls`, `Mqtt__SubscriberUsername`, and
`Mqtt__SubscriberPassword` for the broker. Keep subscriber secrets server-side.

### Location

This should be the only permission the app asks the mobile for. A location can
be entered by selecting a point on the map, too.

Maps are from Open Street Map, roads only as they are about half the size. App
can deal with online tiles but encourages offline tiles.

- [ ] ? How to deal with timeouts? The hitchhiker may have got a lift, or given
      up, and not cancelled the thumb.

#### Precision of coordinates

DD.dddddd (WGS84)  
5 decimal places for 1.112 meters precision. (At 4 d.p. it's 11.112 m, which is
loose.)

The device may offer more precision but it's not required so truncate the
measurement.

(cf.
[Precision of coordinates](https://wiki.openstreetmap.org/wiki/Precision_of_coordinates)
on OpenStreetMap Wiki)

#### Location message

| Field     | Type     | Example                                     | Notes                    |
| --------- | -------- | ------------------------------------------- | ------------------------ |
| location  | object   | `{"latitude":54.84673,"longitude":2.56481}` | to 5 d.p., ~1m precision |
| timestamp | datetime | 2026-12-17T15:25:08+00:00                   | ISO 8601 inc. UTC offset |
| user      | string   | boggin                                      | unicode                  |

Thumb alerts are published to the non-retained MQTT topic `hitch-hike/v1/thumbs`
with QoS 1. The MQTT broker is hosted separately from the API; the API publishes
only after domain validation succeeds.

For local development, configure separate publisher and subscriber credentials
before starting `src/HitchHike.MqttBroker`. Only the publisher account can send
to the Thumb topic; subscriber accounts can only subscribe to that topic.

```powershell
$env:MqttBroker__PublisherUsername = "local-publisher"
$env:MqttBroker__PublisherPassword = "local-publisher-password"
$env:MqttBroker__SubscriberUsername = "local-subscriber"
$env:MqttBroker__SubscriberPassword = "local-subscriber-password"
$env:Mqtt__Username = $env:MqttBroker__PublisherUsername
$env:Mqtt__Password = $env:MqttBroker__PublisherPassword
```

Start the broker with
`dotnet run --project src/HitchHike.MqttBroker/HitchHike.MqttBroker.fsproj`,
then start the API. MQTT clients use the subscriber credentials to subscribe to
`hitch-hike/v1/thumbs`.

The broker binds to `127.0.0.1:1883` by default. A non-loopback bind requires
`MqttBroker__UseTls=true`, a PFX at `MqttBroker__CertificatePath`, and
optionally `MqttBroker__CertificatePassword`. Set the API's `Mqtt__UseTls=true`
and its `Mqtt__Host` and `Mqtt__Port` to match the TLS broker endpoint.

### Testing

[Expecto](https://github.com/haf/expecto). [Playwright](https://playwright.dev).

### Coding Standards

Two top-level directories: `src` and `tests`. Others, such as `docs`, are added
as required.

#### Test Driven Development

The test is written before the functionality. Test and functionality iterate
together. Tests are unit tests, behaviour tests or integration tests. Tests
minimise the use of mocks.

After the functionality is satisfied more tests can be added to cover all code
paths, to fuzz the code and to consider edge case inputs, amongest other
possibilities. Testing should be comprehensive.

## Privacy

The app is privacy focussed.

- No tracking, no cookies, no logging (other than errors).
- Error logs are not kept.
- There are no social logins.
- Users are encouraged to create new identities for using the app.
  - They will be able to add contact information for any alerts that might be
    delivered outside of the app.
- !? How to prevent abuse of the app? Fakes would ruin it.

## Safety

The application does not make any offers of safety. You have a mobile phone in
your hands, use that (and your common sense).

## Multi-lingual

The app can be translated into any language.

## Ubiquitous dictionary

Stick to the terms defined here and their definitions.

| Word       | Definition              |
| :--------- | :---------------------- |
| hitchhiker | one travelling by thumb |
| driver     | one who offers a lift   |
| lift       | a trip in a vehicle     |
| thumb      | a request for a lift    |

The URL for the application is "hitch-hike.com".  
This is the only place the word "hitchhike" is hyphenated. Deal with it.

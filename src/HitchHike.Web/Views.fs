namespace HitchHike.Web

open System
open FSharp.ViewEngine
open type Html

module Views =
    type Role =
        | Hitchhiker
        | Driver

    let roleFromString (value: string) =
        if String.Equals(value, "driver", StringComparison.OrdinalIgnoreCase) then Driver else Hitchhiker

    let private roleName (role: Role) =
        match role with
        | Hitchhiker -> "hitchhiker"
        | Driver -> "driver"

    let private statusMessage (status: string) =
        match status with
        | "sent" -> Some "Thumb sent. The road is listening."
        | "unavailable" -> Some "The signal network is unavailable. No Thumb was sent."
        | "invalid" -> Some "Enter a name and a valid location, then try again."
        | "consent" -> Some "Confirm that you understand your location is visible on the live map."
        | _ -> None

    let statusContent (status: string) (message: string) =
        p {
            _role "status"
            _ariaLive "polite"
            _class (if status = "sent" then "status-success" else "status-error")
            message
        }
        |> Render.toString

    let private document (pageTitle: string) (headExtras: HtmlElement list) (content: HtmlElement) =
        html {
            _lang "en"

            head {
                meta { _charset "utf-8" }
                meta { _name "viewport"; _content "width=device-width, initial-scale=1" }
                meta { _name "theme-color"; _content "#f4f1e8" }
                meta { _name "description"; _content "A small electronic thumb for the open road." }
                title { pageTitle }
                link { _rel "stylesheet"; _href "/assets/site.css" }
                link { _rel "manifest"; _href "/manifest.webmanifest" }
                for element in headExtras do element
            }

            body { content }
        }
        |> Render.toHtmlDocString

    let homepage () =
        document
            "hitch-hike — an electronic thumb"
            []
            (main {
                _class "home"

                p { _class "eyebrow"; "An electronic thumb for the open road." }
                h1 { "Looking for a lift?" }
                p {
                    "Hitch-hike helps people looking for a lift and people offering one find each other."
                }
                p {
                    "Share where you are. See who is nearby. Make your own decisions, and be kind."
                }
                p {
                    a { _href "https://app.hitch-hike.com"; _class "primary-link"; "Open the app" }
                }
                p { _class "small-note"; "No tracking. No promises about safety. Just a signal." }
            })

    let app (role: Role) (status: string) =
        let selectedRole = roleName role

        let appScript =
            script {
                _src "/assets/app.js"
                _defer true
            }

        let mapCss =
            link {
                _rel "stylesheet"
                _href "https://unpkg.com/leaflet@1.9.4/dist/leaflet.css"
                _attr ("integrity", "sha256-p4NxAoJBhIIN+hmNHrzRCf9tD/miZyoHS5obTRR9BMY=")
                _attr ("crossorigin", "anonymous")
            }

        let mapScript =
            script {
                _src "https://unpkg.com/leaflet@1.9.4/dist/leaflet.js"
                _attr ("integrity", "sha256-20nQCchB9co0qIjJZRGuk2/Z9VM+kNiyxNV1lvTlZBo=")
                _attr ("crossorigin", "anonymous")
                _defer true
            }

        let dataStarScript =
            script {
                _type "module"
                _src "https://cdn.jsdelivr.net/gh/starfederation/datastar@v1.0.5/bundles/datastar.js"
            }

        let statusMarkup =
            match statusMessage status with
            | Some message -> p { _role "status"; _ariaLive "polite"; message }
            | None -> p { _role "status"; _ariaLive "polite"; "Choose your role to get started." }

        document
            "hitch-hike — the app"
            [ mapCss; mapScript; dataStarScript ]
            (fragment {
                main {
                    _id "app"
                    _class "app-shell"
                    _attr ("data-signals:role", $"'{selectedRole}'")
                    _attr ("data-initial-role", selectedRole)

                    header {
                        _class "app-header"

                        a { _href "/"; _class "wordmark"; "hitch-hike" }
                        p { "A little signal for the open road." }
                    }

                    section {
                        _class "role-picker"
                        _ariaLabel "Choose your role"

                        a {
                            _href "/?role=hitchhiker"
                            _class (if role = Hitchhiker then "role-link is-selected" else "role-link")
                            _attr ("data-role", "hitchhiker")
                            _attr ("data-on:click", "evt.preventDefault(); $role = 'hitchhiker'")
                            _attr ("data-class:is-selected", "$role === 'hitchhiker'")
                            _attr ("data-attr:aria-pressed", "$role === 'hitchhiker'")
                            "Hitchhiker"
                        }

                        a {
                            _href "/?role=driver"
                            _class (if role = Driver then "role-link is-selected" else "role-link")
                            _attr ("data-role", "driver")
                            _attr ("data-on:click", "evt.preventDefault(); $role = 'driver'")
                            _attr ("data-class:is-selected", "$role === 'driver'")
                            _attr ("data-attr:aria-pressed", "$role === 'driver'")
                            "Driver"
                        }
                    }

                    div { _id "thumb-status"; statusMarkup }

                    section {
                        _class "app-content"

                        div {
                            _class "map-panel"
                            div {
                                _id "map"
                                _class "map"
                                _role "region"
                                _ariaLabel "OpenStreetMap"
                            }
                            noscript {
                                p { "Interactive maps need JavaScript. You can still enter coordinates below." }
                            }
                            p {
                                _class "map-hint"
                                "Select a point on the map, or use your current location."
                            }
                        }

                        section {
                            _class "role-panel hitchhiker-panel"
                            _attr ("data-show", "$role === 'hitchhiker'")
                            _attr ("data-attr:hidden", "$role !== 'hitchhiker'")
                            if role = Driver then _attr ("hidden", "hidden")
                            _attr ("aria-label", "Hitchhiker controls")

                            h1 { "Need a lift?" }
                            p {
                                "Your location will be visible to anyone viewing the live driver map for up to ten minutes."
                            }

                            form {
                                _method "post"
                                _action "/thumb"
                                _attr ("data-on:submit", "@post('/thumb', {contentType: 'form', retry: 'never'})")

                                label {
                                    _for "user"
                                    "Name or pseudonym"
                                }
                                input {
                                    _id "user"
                                    _name "user"
                                    _type "text"
                                    _autocomplete "off"
                                    _attr ("maxlength", "80")
                                    _required true
                                    _placeholder "Something to call you"
                                }

                                label {
                                    input {
                                        _id "consent"
                                        _name "consent"
                                        _type "checkbox"
                                        _required true
                                    }
                                    " I understand my location is visible on the live map."
                                }

                                div {
                                    _class "coordinate-fields"

                                    div {
                                        label { _for "latitude"; "Latitude" }
                                        input {
                                            _id "latitude"
                                            _name "latitude"
                                            _type "number"
                                            _min "-90"
                                            _max "90"
                                            _step "0.00001"
                                            _required true
                                            _placeholder "54.84673"
                                        }
                                    }

                                    div {
                                        label { _for "longitude"; "Longitude" }
                                        input {
                                            _id "longitude"
                                            _name "longitude"
                                            _type "number"
                                            _min "-180"
                                            _max "180"
                                            _step "0.00001"
                                            _required true
                                            _placeholder "-2.56481"
                                        }
                                    }
                                }

                                button {
                                    _id "locate"
                                    _type "button"
                                    _class "secondary-button"
                                    "Use my location"
                                }

                                input { _type "hidden"; _name "role"; _value selectedRole }

                                button {
                                    _type "submit"
                                    _class "thumb-button"
                                    _attr ("data-indicator:publishing", "")
                                    _attr ("data-attr:disabled", "$publishing")
                                    span { _attr ("data-show", "!$publishing"); "Thumb!" }
                                    span {
                                        _class "button-wait"
                                        _attr ("data-show", "$publishing")
                                        "Sending..."
                                    }
                                }
                            }
                        }

                        section {
                            _class "role-panel driver-panel"
                            _attr ("data-show", "$role === 'driver'")
                            _attr ("data-attr:hidden", "$role !== 'driver'")
                            if role = Hitchhiker then _attr ("hidden", "hidden")
                            _attr ("aria-label", "Driver controls")

                            h1 { "Offering a lift?" }
                            p { "Recent Thumbs appear on the map while they are still fresh." }
                            button {
                                _id "locate-driver"
                                _type "button"
                                _class "secondary-button"
                                "Show my location"
                            }
                            p {
                                _id "feed-status"
                                _role "status"
                                _ariaLive "polite"
                                "Waiting for live signals."
                            }
                            p { _class "small-note"; "Recent locations are public and remain in memory for up to ten minutes." }
                            div { _id "thumb-markers"; _class "sr-only"; _ariaLive "polite" }
                        }
                    }

                    footer {
                        p {
                            a { _href "https://www.hitch-hike.com"; "About hitch-hike" }
                        }
                        p { "Use your common sense. No app can promise safety." }
                    }
                }

                appScript
            })

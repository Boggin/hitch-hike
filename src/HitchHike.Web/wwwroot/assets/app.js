(() => {
  const root = document.getElementById("app");
  const mapElement = document.getElementById("map");
  if (!root || !mapElement || !window.L) return;

  const latitude = document.getElementById("latitude");
  const longitude = document.getElementById("longitude");
  const locateButtons = [document.getElementById("locate"), document.getElementById("locate-driver")].filter(Boolean);
  const feedStatus = document.getElementById("feed-status");
  const markerStatus = document.getElementById("thumb-markers");
  const thumbMarkers = new Map();
  const expiresAfter = 10 * 60 * 1000;
  let eventSource;
  let ownMarker;

  const map = L.map(mapElement).setView([20, 0], 2);
  L.tileLayer("https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png", {
    maxZoom: 19,
    attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors',
  }).addTo(map);

  function setPosition(lat, lon, zoom = 14) {
    latitude.value = Number(lat).toFixed(5);
    longitude.value = Number(lon).toFixed(5);
    const position = [Number(latitude.value), Number(longitude.value)];
    map.setView(position, zoom);
    if (!ownMarker) ownMarker = L.circleMarker(position, { radius: 8, color: "#165c49", fillOpacity: 1 }).addTo(map);
    else ownMarker.setLatLng(position);
  }

  map.on("click", (event) => setPosition(event.latlng.lat, event.latlng.lng));

  for (const locateButton of locateButtons) locateButton.addEventListener("click", () => {
    if (!navigator.geolocation) {
      locateButton.textContent = "Location is not available on this device";
      return;
    }

    locateButton.disabled = true;
    locateButton.textContent = "Finding you...";
    navigator.geolocation.getCurrentPosition(
      ({ coords }) => {
        setPosition(coords.latitude, coords.longitude);
        locateButton.disabled = false;
        locateButton.textContent = "Use my location";
      },
      () => {
        locateButton.disabled = false;
        locateButton.textContent = "Location unavailable - choose on the map";
      },
      { enableHighAccuracy: false, timeout: 10000, maximumAge: 60000 },
    );
  });

  function updateMarker(thumb) {
    if (!thumb || typeof thumb.user !== "string" || !thumb.location) return;
    const point = [Number(thumb.location.latitude), Number(thumb.location.longitude)];
    if (!point.every(Number.isFinite)) return;

    let entry = thumbMarkers.get(thumb.user);
    if (!entry) {
      const marker = L.circleMarker(point, {
        radius: 7,
        color: "#a64728",
        fillColor: "#d47924",
        fillOpacity: 0.9,
      }).addTo(map);
      const label = document.createElement("span");
      label.textContent = thumb.user;
      marker.bindTooltip(label);
      entry = { marker, seenAt: Date.parse(thumb.receivedAt) || Date.now() };
      thumbMarkers.set(thumb.user, entry);
    } else {
      entry.marker.setLatLng(point);
      entry.seenAt = Date.parse(thumb.receivedAt) || Date.now();
    }

    markerStatus.textContent = `${thumbMarkers.size} recent hitchhiker${thumbMarkers.size === 1 ? "" : "s"} on the map.`;
  }

  function clearMarkers() {
    for (const { marker } of thumbMarkers.values()) map.removeLayer(marker);
    thumbMarkers.clear();
    markerStatus.textContent = "No recent Thumbs yet.";
  }

  function connectFeed() {
    if (eventSource) return;
    eventSource = new EventSource("/v1/thumbs/events");
    eventSource.addEventListener("open", () => {
      feedStatus.textContent = "Live signals connected.";
    });
    eventSource.addEventListener("error", () => {
      feedStatus.textContent = "Reconnecting to live signals...";
    });
    eventSource.addEventListener("snapshot", (event) => {
      clearMarkers();
      try {
        for (const thumb of JSON.parse(event.data)) updateMarker(thumb);
      } catch {
        feedStatus.textContent = "A live signal could not be read.";
      }
    });
    eventSource.addEventListener("thumb", (event) => {
      try {
        updateMarker(JSON.parse(event.data));
      } catch {
        feedStatus.textContent = "A live signal could not be read.";
      }
    });
  }

  function disconnectFeed() {
    eventSource?.close();
    eventSource = undefined;
    clearMarkers();
    feedStatus.textContent = "Live signals paused.";
  }

  function setRole(role) {
    if (role === "driver") connectFeed();
    else disconnectFeed();
  }

  document.addEventListener("click", (event) => {
    const link = event.target.closest("a[data-role]");
    if (link) setRole(link.dataset.role);
  });

  setRole(root.dataset.initialRole);

  window.setInterval(() => {
    const cutoff = Date.now() - expiresAfter;
    for (const [user, entry] of thumbMarkers) {
      if (entry.seenAt < cutoff) {
        map.removeLayer(entry.marker);
        thumbMarkers.delete(user);
      }
    }
    markerStatus.textContent = `${thumbMarkers.size} recent hitchhiker${thumbMarkers.size === 1 ? "" : "s"} on the map.`;
  }, 30000);

  if ("serviceWorker" in navigator && location.protocol === "https:") {
    navigator.serviceWorker.register("/service-worker.js").catch((error) => {
      console.error("Could not register the offline app shell.", error);
    });
  }
})();

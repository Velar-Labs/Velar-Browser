(function () {
  "use strict";

  var DEFAULT_SITES = [
    { title: "YouTube", url: "https://www.youtube.com", color: "#ff0033", letter: "Y" },
    { title: "Google", url: "https://www.google.com", color: "#4285f4", letter: "G" },
    { title: "GitHub", url: "https://github.com", color: "#24292f", letter: "GH" }
  ];

  var ENGINES = {
    "default": { name: "Padrão", color: "#2dd4a7", letter: "V", template: "" },
    "google": { name: "Google", color: "#4285f4", letter: "G", template: "https://www.google.com/search?q={0}" },
    "duck": { name: "Duck", color: "#de5833", letter: "D", template: "https://duckduckgo.com/?q={0}" },
    "bing": { name: "Bing", color: "#008373", letter: "b", template: "https://www.bing.com/search?q={0}" },
    "brave": { name: "Brave", color: "#fb542b", letter: "B", template: "https://search.brave.com/search?q={0}" }
  };

  var AI_TOOLS = [
    { name: "Meta AI", letter: "M", color: "#6b5bd2", url: "https://www.meta.ai/", query: false },
    { name: "ChatGPT", letter: "C", color: "#10a37f", url: "https://chatgpt.com/", query: true },
    { name: "Gemini", letter: "G", color: "#1a73e8", url: "https://gemini.google.com/app", query: false },
    { name: "Copilot", letter: "Co", color: "#0f6cbd", url: "https://copilot.microsoft.com/", query: true },
    { name: "Claude", letter: "Cl", color: "#c96f4a", url: "https://claude.ai/new", query: true },
    { name: "DeepSeek", letter: "Ds", color: "#4d6bfe", url: "https://chat.deepseek.com/", query: false },
    { name: "Perplexity", letter: "P", color: "#20808d", url: "https://www.perplexity.ai/search", query: true },
    { name: "Grok", letter: "X", color: "#1c1c1c", url: "https://grok.com/", query: true }
  ];

  var GOOGLE_APPS = [
    { name: "Gmail", url: "https://mail.google.com", color: "#ea4335", letter: "M" },
    { name: "Drive", url: "https://drive.google.com", color: "#1ea362", letter: "D" },
    { name: "Documentos", url: "https://docs.google.com/document/u/0/", color: "#4285f4", letter: "W" },
    { name: "Planilhas", url: "https://docs.google.com/spreadsheets/u/0/", color: "#0f9d58", letter: "S" },
    { name: "Agenda", url: "https://calendar.google.com", color: "#4285f4", letter: "31" },
    { name: "Fotos", url: "https://photos.google.com", color: "#fbbc04", letter: "Ph" },
    { name: "Maps", url: "https://maps.google.com", color: "#34a853", letter: "M" },
    { name: "Meet", url: "https://meet.google.com", color: "#00897b", letter: "V" },
    { name: "Tradutor", url: "https://translate.google.com", color: "#1a73e8", letter: "T" },
    { name: "YouTube", url: "https://www.youtube.com", color: "#ff0033", letter: "Y" },
    { name: "Play", url: "https://play.google.com", color: "#01875f", letter: "▶" },
    { name: "Notícias", url: "https://news.google.com", color: "#4285f4", letter: "N" }
  ];

  var CITIES = [
    { name: "São Paulo", lat: -23.55, lon: -46.63 },
    { name: "Rio de Janeiro", lat: -22.91, lon: -43.17 },
    { name: "Belo Horizonte", lat: -19.92, lon: -43.94 },
    { name: "Brasília", lat: -15.79, lon: -47.88 },
    { name: "Curitiba", lat: -25.43, lon: -49.27 },
    { name: "Porto Alegre", lat: -30.03, lon: -51.23 },
    { name: "Salvador", lat: -12.97, lon: -38.50 },
    { name: "Recife", lat: -8.05, lon: -34.88 },
    { name: "Fortaleza", lat: -3.72, lon: -38.54 },
    { name: "Manaus", lat: -3.12, lon: -60.02 },
    { name: "Campinas", lat: -22.91, lon: -47.06 },
    { name: "Goiânia", lat: -16.68, lon: -49.25 },
    { name: "Florianópolis", lat: -27.59, lon: -48.55 },
    { name: "Vitória", lat: -20.32, lon: -40.34 },
    { name: "Joinville", lat: -26.30, lon: -48.85 }
  ];

  var store = {
    get: function (key, fallback) {
      try {
        var raw = localStorage.getItem("velar." + key);
        return raw === null ? fallback : JSON.parse(raw);
      } catch (e) { return fallback; }
    },
    set: function (key, value) {
      try { localStorage.setItem("velar." + key, JSON.stringify(value)); } catch (e) { }
    }
  };

  var config = { searchTemplate: "https://www.google.com/search?q={0}", theme: "dark", engine: "Google", background: "photo", accent: "#2dd4a7", sites: [] };
  var selectedEngine = store.get("engine", "default");
  var city = store.get("city", CITIES[0].name);
  var cityInfo = store.get("cityInfo", null);
  var prefs = store.get("widgets", { clock: true, weather: true, dock: true, ai: false });

  var $ = function (id) { return document.getElementById(id); };

  function send(message) {
    if (window.chrome && window.chrome.webview) window.chrome.webview.postMessage(message);
  }

  function openUrl(url) {
    if (!url) return;
    send({ type: "velar-open", url: url });
  }

  function applyAccent(hex) {
    if (!/^#[0-9a-f]{6}$/i.test(hex || "")) return;
    document.documentElement.style.setProperty("--accent", hex);
    var r = parseInt(hex.slice(1, 3), 16), g = parseInt(hex.slice(3, 5), 16), b = parseInt(hex.slice(5, 7), 16);
    var luminance = (0.299 * r + 0.587 * g + 0.114 * b) / 255;
    document.documentElement.style.setProperty("--accent-ink", luminance > 0.62 ? "#07120f" : "#04130e");
  }

  function applyBackground(name) {
    if (name !== "photo" && name !== "dark" && name !== "light") name = "photo";
    document.body.dataset.bg = name;
    var swatches = document.querySelectorAll(".swatch");
    for (var i = 0; i < swatches.length; i++) {
      swatches[i].setAttribute("aria-pressed", swatches[i].dataset.swatch === name ? "true" : "false");
    }
  }

  function greetingFor(hour) {
    if (hour < 12) return "Bom dia";
    if (hour < 18) return "Boa tarde";
    return "Boa noite";
  }

  function renderGreeting() {
    var hour = new Date().getHours();
    var base = greetingFor(hour);
    var nickname = store.get("nickname", "");
    $("greetingLine").textContent = nickname ? base + ", " + nickname + "!" : base + "!";
    $("greetingNameText").textContent = nickname || "Clique aqui para editar";
  }

  function tickClock() {
    var now = new Date();
    var date = now.toLocaleDateString("pt-BR", { weekday: "long", day: "numeric" });
    $("clockDate").textContent = date;
    var hh = String(now.getHours()).padStart(2, "0");
    var mm = String(now.getMinutes()).padStart(2, "0");
    $("clockTime").innerHTML = hh + "<small>:</small>" + mm;
    $("clockCard").title = date + " · " + hh + ":" + mm + " — abrir Google Agenda";
  }

  function engineTemplate(key) {
    if (key === "default") return config.searchTemplate || ENGINES.default.template;
    var engine = ENGINES[key];
    return engine ? engine.template : config.searchTemplate;
  }

  function buildSearchUrl(text, key) {
    var template = engineTemplate(key || selectedEngine);
    if (!template) return "";
    return template.split("{0}").join(encodeURIComponent(text));
  }

  function renderEngines() {
    var host = $("engines");
    host.querySelectorAll(".chip").forEach(function (chip) { chip.remove(); });
    Object.keys(ENGINES).forEach(function (key) {
      var engine = ENGINES[key];
      var button = document.createElement("button");
      button.type = "button";
      button.className = "chip";
      button.dataset.engine = key;
      button.setAttribute("aria-pressed", key === selectedEngine ? "true" : "false");
      button.title = key === "default" ? "Usar o mecanismo padrão do navegador" : "Pesquisar com " + engine.name;
      var mark = document.createElement("span");
      mark.className = "mark";
      mark.style.background = engine.color;
      mark.textContent = engine.letter;
      var label = document.createElement("span");
      label.textContent = engine.name;
      var dot = document.createElement("span");
      dot.className = "dot";
      button.appendChild(mark);
      button.appendChild(label);
      button.appendChild(dot);
      button.addEventListener("click", function () {
        selectedEngine = key;
        store.set("engine", key);
        if (engineTemplate(key) !== config.searchTemplate) {
          send({ type: "velar-pref", key: "engine", value: key === "duck" ? "DuckDuckGo" : key === "google" ? "Google" : key === "bing" ? "Bing" : "Brave" });
        }
        renderEngines();
        $("q").focus();
      });
      host.appendChild(button);
    });
  }

  function renderAiTools() {
    var host = $("aiRow");
    host.innerHTML = "";
    AI_TOOLS.forEach(function (tool) {
      var chip = document.createElement("button");
      chip.type = "button";
      chip.className = "chip";
      chip.title = "Abrir " + tool.name;
      var mark = document.createElement("span");
      mark.className = "mark";
      mark.style.background = tool.color;
      mark.textContent = tool.letter;
      var label = document.createElement("span");
      label.textContent = tool.name;
      chip.appendChild(mark);
      chip.appendChild(label);
      chip.addEventListener("click", function () {
        var text = $("q").value.trim();
        var url = tool.url;
        if (text && tool.query) url += (url.indexOf("?") >= 0 ? "&" : "?") + "q=" + encodeURIComponent(text);
        openUrl(url);
      });
      host.appendChild(chip);
    });
  }

  function renderDock() {
    var host = $("dock");
    host.innerHTML = "";
    DEFAULT_SITES.forEach(function (site) {
      var link = document.createElement("a");
      link.href = site.url;
      link.title = site.title;
      link.setAttribute("aria-label", site.title);
      link.style.background = site.color;
      link.textContent = site.letter;
      var image = document.createElement("img");
      image.alt = "";
      image.referrerPolicy = "no-referrer";
      image.src = "https://www.google.com/s2/favicons?sz=64&domain=" + new URL(site.url).hostname;
      image.onload = function () {
        link.textContent = "";
        link.style.background = "var(--glass-strong)";
        link.appendChild(image);
      };
      link.addEventListener("click", function (event) {
        event.preventDefault();
        send({ type: "velar-navigate", url: site.url });
      });
      host.appendChild(link);
    });
  }

  function renderApps() {
    var host = $("appsGrid");
    host.innerHTML = "";
    GOOGLE_APPS.forEach(function (app) {
      var link = document.createElement("a");
      link.href = app.url;
      link.title = app.name;
      var mark = document.createElement("span");
      mark.className = "mark";
      mark.style.background = app.color;
      mark.textContent = app.letter;
      var label = document.createElement("span");
      label.textContent = app.name;
      link.appendChild(mark);
      link.appendChild(label);
      link.addEventListener("click", function (event) {
        event.preventDefault();
        openUrl(app.url);
        closePanels();
      });
      host.appendChild(link);
    });
  }

  function cityPlace(name) {
    if (cityInfo && cityInfo.name === name) return cityInfo;
    return CITIES.filter(function (item) { return item.name === name; })[0] || CITIES[0];
  }

  function selectCity(place) {
    city = place.name;
    cityInfo = { name: place.name, lat: place.lat, lon: place.lon, region: place.region || "" };
    store.set("city", city);
    store.set("cityInfo", cityInfo);
    $("weatherCityText").textContent = city;
    $("cityStatus").textContent = "";
    $("cityResults").innerHTML = "";
    $("cityQuery").value = "";
    closePanels();
    loadWeather();
  }

  function renderCities() {
    var host = $("citiesList");
    host.innerHTML = "";
    CITIES.forEach(function (item) {
      var button = document.createElement("button");
      button.className = "city";
      button.textContent = item.name;
      button.addEventListener("click", function () { selectCity(item); });
      host.appendChild(button);
    });
  }

  function renderCityResults(list) {
    var host = $("cityResults");
    host.innerHTML = "";
    list.forEach(function (item) {
      var button = document.createElement("button");
      button.className = "city-result";
      button.textContent = item.name;
      var detail = [item.admin1, item.country].filter(Boolean).join(", ");
      if (detail) {
        var small = document.createElement("small");
        small.textContent = detail;
        button.appendChild(small);
      }
      button.addEventListener("click", function () {
        selectCity({ name: item.name, lat: item.latitude, lon: item.longitude, region: detail });
      });
      host.appendChild(button);
    });
  }

  var citySearchToken = 0;
  function searchCity() {
    var query = $("cityQuery").value.trim();
    if (!query) return;
    var token = ++citySearchToken;
    $("cityStatus").textContent = "Buscando…";
    $("cityResults").innerHTML = "";
    var url = "https://geocoding-api.open-meteo.com/v1/search?count=8&language=pt&format=json&name=" +
      encodeURIComponent(query);
    fetch(url, { cache: "no-store" })
      .then(function (response) { return response.ok ? response.json() : Promise.reject(new Error("HTTP")); })
      .then(function (data) {
        if (token !== citySearchToken) return;
        var results = (data && data.results) || [];
        if (!results.length) {
          $("cityStatus").textContent = "Cidade não encontrada. Tente outro nome.";
          return;
        }
        $("cityStatus").textContent = "Toque para escolher:";
        renderCityResults(results);
      })
      .catch(function () {
        if (token !== citySearchToken) return;
        $("cityStatus").textContent = "Não foi possível buscar agora.";
      });
  }

  var weatherToken = 0;
  function loadWeather() {
    var place = cityPlace(city);
    $("weatherCityText").textContent = place.name;
    var token = ++weatherToken;
    var url = "https://api.open-meteo.com/v1/forecast?latitude=" + place.lat + "&longitude=" + place.lon +
      "&current=temperature_2m,relative_humidity_2m&daily=temperature_2m_min,temperature_2m_max" +
      "&timezone=auto&forecast_days=1";
    fetch(url, { cache: "no-store" })
      .then(function (response) { return response.ok ? response.json() : Promise.reject(new Error("HTTP")); })
      .then(function (data) {
        if (token !== weatherToken) return;
        var current = data.current || {};
        var daily = data.daily || {};
        var temp = Math.round(current.temperature_2m);
        var min = Math.round((daily.temperature_2m_min || [])[0]);
        var max = Math.round((daily.temperature_2m_max || [])[0]);
        var humidity = Math.round(current.relative_humidity_2m);
        $("weatherRange").textContent = isFinite(min) && isFinite(max) ? "Mín " + min + "° ~ Máx " + max + "°" : "Mín ~ Máx";
        $("weatherHumidity").textContent = isFinite(humidity) ? humidity + "%" : "—";
        $("weatherCard").title = isFinite(temp) ? "Agora: " + temp + "°C em " + place.name : "Previsão do tempo";
      })
      .catch(function () {
        if (token !== weatherToken) return;
        $("weatherRange").textContent = "Sem dados agora";
        $("weatherHumidity").textContent = "—";
      });
  }

  function applyPrefs() {
    $("clockCard").classList.toggle("hidden", !prefs.clock);
    $("weatherCard").classList.toggle("hidden", !prefs.weather);
    document.querySelector(".right-stack .round-row").classList.toggle("hidden", false);
    $("dock").classList.toggle("hidden", !prefs.dock);
    $("aiRow").classList.toggle("open", !!prefs.ai);
    var aiPill = $("btnAi");
    aiPill.setAttribute("aria-expanded", prefs.ai ? "true" : "false");
    var switches = document.querySelectorAll(".switch[data-toggle]");
    for (var i = 0; i < switches.length; i++) {
      var key = switches[i].dataset.toggle;
      if (key === "city") {
        switches[i].setAttribute("aria-checked", prefs.city ? "true" : "false");
      } else {
        switches[i].setAttribute("aria-checked", prefs[key] ? "true" : "false");
      }
    }
    store.set("widgets", prefs);
  }

  function closePanels() {
    $("appsPanel").classList.remove("open");
    $("customizePanel").classList.remove("open");
    $("citiesPanel").classList.remove("open");
  }

  function togglePanel(panel) {
    var wasOpen = panel.classList.contains("open");
    closePanels();
    if (!wasOpen) panel.classList.add("open");
  }

  function editGreeting() {
    var current = store.get("nickname", "");
    var input = document.createElement("input");
    input.className = "greeting-input";
    input.placeholder = "Seu nome (Enter para salvar)";
    input.value = current;
    var line = $("greetingLine");
    line.textContent = "";
    line.appendChild(input);
    var cancel = document.createElement("button");
    cancel.type = "button";
    cancel.className = "greeting-cancel";
    cancel.textContent = "cancelar";
    line.appendChild(cancel);
    var commit = function (save) {
      if (save) store.set("nickname", input.value.trim());
      renderGreeting();
    };
    input.addEventListener("keydown", function (event) {
      if (event.key === "Enter") { event.preventDefault(); commit(true); }
      if (event.key === "Escape") commit(false);
    });
    cancel.addEventListener("click", function () { commit(false); });
    input.focus();
    input.select();
  }

  function initMic() {
    var Recognition = window.SpeechRecognition || window.webkitSpeechRecognition;
    if (!Recognition) return;
    var button = $("micBtn");
    button.style.display = "flex";
    var listening = false;
    button.addEventListener("click", function () {
      var recognition = new Recognition();
      recognition.lang = "pt-BR";
      recognition.interimResults = false;
      recognition.maxAlternatives = 1;
      listening = true;
      button.classList.add("live");
      recognition.onresult = function (event) {
        var text = event.results[0][0].transcript;
        $("q").value = text;
        $("searchForm").requestSubmit();
      };
      recognition.onend = function () { listening = false; button.classList.remove("live"); };
      recognition.onerror = function () { listening = false; button.classList.remove("live"); };
      if (!listening) return;
      try { recognition.start(); } catch (e) { button.classList.remove("live"); }
    });
  }

  function bindUi() {
    $("brand").addEventListener("click", function () { send({ type: "velar-settings" }); });
    $("btnBookmarks").addEventListener("click", function () { send({ type: "velar-bookmarks" }); });
    $("btnApps").addEventListener("click", function (event) {
      event.stopPropagation();
      togglePanel($("appsPanel"));
    });
    $("btnCustomize").addEventListener("click", function (event) {
      event.stopPropagation();
      togglePanel($("customizePanel"));
    });
    $("btnHelp").addEventListener("click", function (event) {
      event.stopPropagation();
      togglePanel($("customizePanel"));
    });
    $("btnOpenSettings").addEventListener("click", function () {
      closePanels();
      send({ type: "velar-settings" });
    });
    $("btnEditGreeting").addEventListener("click", function () {
      closePanels();
      editGreeting();
    });
    $("greetingName").addEventListener("click", editGreeting);
    $("clockCard").addEventListener("click", function () {
      openUrl("https://calendar.google.com/calendar/u/0/r");
    });
    $("weatherCity").addEventListener("click", function (event) {
      event.stopPropagation();
      $("cityStatus").textContent = "Cidade atual: " + city;
      togglePanel($("citiesPanel"));
      if ($("citiesPanel").classList.contains("open")) {
        setTimeout(function () { $("cityQuery").focus(); }, 30);
      }
    });
    $("citySearchBtn").addEventListener("click", function (event) {
      event.stopPropagation();
      searchCity();
    });
    $("cityQuery").addEventListener("click", function (event) { event.stopPropagation(); });
    $("cityQuery").addEventListener("keydown", function (event) {
      if (event.key === "Enter") {
        event.preventDefault();
        event.stopPropagation();
        searchCity();
      }
    });
    $("btnTheme").addEventListener("click", function () {
      var order = ["photo", "dark", "light"];
      var next = order[(order.indexOf(document.body.dataset.bg) + 1) % order.length];
      setBackground(next, true);
    });
    $("btnAi").addEventListener("click", function () {
      prefs.ai = !prefs.ai;
      applyPrefs();
    });
    $("searchForm").addEventListener("submit", function (event) {
      event.preventDefault();
      var text = $("q").value.trim();
      if (!text) return;
      var url = buildSearchUrl(text);
      if (url) location.href = url;
    });
    document.querySelectorAll(".swatch").forEach(function (button) {
      button.addEventListener("click", function () {
        setBackground(button.dataset.swatch, true);
      });
    });
    document.querySelectorAll(".switch[data-toggle]").forEach(function (button) {
      button.addEventListener("click", function () {
        var key = button.dataset.toggle;
        if (key === "city") {
          prefs.city = !prefs.city;
          if (prefs.city) $("citiesPanel").classList.add("open");
          applyPrefs();
        } else {
          prefs[key] = !prefs[key];
          if (key === "ai") $("aiRow").classList.toggle("open", prefs.ai);
          applyPrefs();
        }
      });
    });
    document.addEventListener("click", function (event) {
      if (event.target.closest(".panel") || event.target.closest("#btnApps") ||
          event.target.closest("#btnCustomize") || event.target.closest("#btnHelp") ||
          event.target.closest("#weatherCity")) return;
      closePanels();
    });
    document.addEventListener("keydown", function (event) {
      if (event.key === "Escape") closePanels();
      if (event.key === "/" && document.activeElement !== $("q")) {
        event.preventDefault();
        $("q").focus();
      }
    });
  }

  function setBackground(name, notify) {
    applyBackground(name);
    store.set("background", name);
    if (notify) send({ type: "velar-pref", key: "background", value: name });
  }

  function applyConfig(next) {
    if (!next) return;
    config = Object.assign(config, next);
    if (config.background) {
      applyBackground(config.background);
    } else {
      applyBackground(store.get("background", "photo"));
    }
    applyAccent(config.accent);
    renderEngines();
    renderDock();
    renderGreeting();
  }

  function ensureLogo() {
    var brand = $("brand");
    var image = document.createElement("img");
    image.alt = "";
    image.onerror = function () { image.remove(); brand.textContent = "V"; };
    image.src = "logo.png";
    brand.textContent = "";
    brand.appendChild(image);
  }

  // -------------------------------------------------------------- bootstrap
  renderApps();
  renderAiTools();
  renderCities();
  bindUi();
  initMic();
  tickClock();
  setInterval(tickClock, 1000);
  setInterval(renderGreeting, 60000);
  loadWeather();
  setInterval(loadWeather, 15 * 60 * 1000);
  applyPrefs();
  ensureLogo();

  var initial = window.__VELAR__ || null;
  if (initial) applyConfig(initial);
  else {
    applyBackground(store.get("background", "photo"));
    renderEngines();
    renderDock();
    renderGreeting();
  }
  $("weatherCityText").textContent = city;

  window.velarApply = applyConfig;

  if (window.chrome && window.chrome.webview) {
    window.chrome.webview.addEventListener("message", function (event) {
      var data = event.data;
      if (data && data.type === "velar-config") applyConfig(data.config);
    });
  }
})();

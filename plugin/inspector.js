/* global WebSocket */
"use strict";

const controls = document.getElementById("controls");
const drive = document.getElementById("drive");
const gpu = document.getElementById("gpu");
const brand = document.getElementById("brand");
let brands = [];
const translations = {
  ru: { drive: "Диск", gpu: "Видеокарта", brand: "Производитель", noBrand: "Без метки", defaultOption: "По умолчанию" },
  en: { drive: "Drive", gpu: "Graphics card", brand: "Manufacturer", noBrand: "No badge", defaultOption: "Default" }
};
let socket;
let context;
let action;
let settings = {};
let drives = [];
let gpus = [];
let language = "en";

function send(event, payload) {
  if (socket && socket.readyState === WebSocket.OPEN) {
    socket.send(JSON.stringify({ event, action, context, payload }));
  }
}

function setOptions(select, options, storedValue, emptyLabel = translations[language].defaultOption) {
  const selected = typeof storedValue === "string" ? storedValue : "";
  const available = Array.from(new Set(options.filter(value => typeof value === "string" && value)));
  select.textContent = "";
  select.add(new Option(emptyLabel, ""));
  for (const value of available) {
    select.add(new Option(value, value));
  }
  if (selected && !available.includes(selected)) {
    select.add(new Option(selected, selected));
  }
  select.value = selected;
}

function render() {
  setOptions(drive, drives, settings.drive);
  setOptions(gpu, gpus, settings.gpu);
  setOptions(brand, brands, brands.includes(settings.brand) ? settings.brand : "", translations[language].noBrand);
}

function update(name, value) {
  settings = { ...settings, [name]: value };
  send("setSettings", settings);
  send("sendToPlugin", { settings });
  render();
}

window.connectElgatoStreamDeckSocket = function (port, uuid, registerEvent, info, actionInfo) {
  const app = (typeof info === "string" ? JSON.parse(info || "{}") : info || {}).application;
  const locale = app && app.language || "";
  language = /^ru(?:$|[-_])/i.test(locale) ? "ru" : "en";
  document.documentElement.lang = language;
  document.getElementById("drive-label").textContent = translations[language].drive;
  document.getElementById("gpu-label").textContent = translations[language].gpu;
  const descriptor = JSON.parse(actionInfo);
  context = uuid;
  action = descriptor.action;
  settings = descriptor.payload && descriptor.payload.settings || {};
  const metric = action.split(".").pop();
  document.getElementById("drive-row").hidden = !["disk", "ssd"].includes(metric);
  document.getElementById("gpu-row").hidden = !["gpu", "gpu-load", "gpu-power", "vram"].includes(metric);
  render();
  brands = metric.startsWith("cpu") || /^ccd[12]$/.test(metric) ? ["AMD", "Intel"]
    : metric.startsWith("gpu") || metric === "vram" ? ["AMD", "NVIDIA"] : [];
  document.getElementById("brand-label").textContent = translations[language].brand;
  document.getElementById("brand-row").hidden = brands.length === 0;
  render();
  socket = new WebSocket("ws://127.0.0.1:" + port);
  socket.onopen = () => {
    socket.send(JSON.stringify({ event: registerEvent, uuid }));
    controls.disabled = false;
    send("sendToPlugin", { request: "options" });
  };
  socket.onmessage = ({ data }) => {
    const message = JSON.parse(data);
    if (message.event !== "sendToPropertyInspector" || !message.payload) return;
    if (Array.isArray(message.payload.drives)) drives = message.payload.drives;
    if (Array.isArray(message.payload.gpus)) gpus = message.payload.gpus;
    render();
  };
  socket.onclose = () => { controls.disabled = true; };
};

window.connectSocket = window.connectElgatoStreamDeckSocket;
drive.addEventListener("change", () => update("drive", drive.value));
gpu.addEventListener("change", () => update("gpu", gpu.value));
brand.addEventListener("change", () => update("brand", brand.value));

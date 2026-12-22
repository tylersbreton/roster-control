// The Data tab: what the Worker's database holds, kind by kind, to find and remove (lib/manage.mjs on the server).
// A row's Remove asks once; removing several (picked, matching a search, older than, all) asks the admin to type how
// many, and the server removes them only if that's still how many there are. Every removal goes into the log below.

import { h, fmt } from "./charts.js";

const QUEUES = { 420: "Ranked solo/duo", 440: "Ranked flex", 400: "Normal draft", 430: "Normal blind", 450: "ARAM", 490: "Quickplay", 1700: "Arena" };
const REPO = "tylersbreton/roster-control";
const short = id => (String(id).length > 14 ? `${String(id).slice(0, 12)}…` : String(id));
const when = t => h("span", { title: new Date(t).toLocaleString("en-US") }, fmt.ago(new Date(t).toISOString()));
const two = (top, bottom) => [h("div", {}, top), bottom ? h("div", { class: "sub" }, bottom) : null];

/** Each kind as the page shows it: names for one and many, what it is, the search hint, columns and orders. */
const KINDS = {
  sync: {
    label: "Synced copies", one: "synced copy", many: "synced copies",
    about: "Encrypted copies kept for Sync between devices; only their size and dates can be seen. Removing one stops that sync on every device: each turns sync off the next time it tries.",
    search: "Copy id (its start)",
    columns: [["Copy", r => h("span", { class: "mono", title: r.id }, short(r.id))], ["Size", r => fmt.bytes(r.size), true], ["Last synced", r => when(r.seenAt)], ["Changed", r => when(r.updatedAt)], ["Started", r => fmt.day(r.createdAt)], ["Version", r => fmt.int(r.version), true]],
    orders: { recent: "Last synced, newest", oldest: "Last synced, oldest", largest: "Largest" },
  },
  shares: {
    label: "Share codes", one: "share code", many: "share codes",
    about: "Rosters and backups waiting to be claimed with a code, encrypted; each lasts 30 minutes. Removing one makes its code stop working.",
    search: "Code id (its start)",
    columns: [["Code", r => h("span", { class: "mono", title: r.id }, short(r.id))], ["Size", r => fmt.bytes(r.size), true], ["Made", r => when(r.createdAt)], ["Expires", r => (r.expiresAt < Date.now() ? "expired" : fmt.time(r.expiresAt))]],
    orders: { recent: "Newest", largest: "Largest" },
  },
  feedback: {
    label: "Feedback emails", one: "feedback email", many: "feedback emails",
    about: "Emails people chose to leave with feedback, kept only here. Removing one leaves its GitHub issue as it is.",
    search: "Email or issue number",
    columns: [["Issue", r => h("a", { href: `https://github.com/${REPO}/issues/${r.id}`, target: "_blank", rel: "noopener" }, `#${r.id}`)], ["Email", r => r.email], ["Left", r => when(r.createdAt)]],
    orders: { recent: "Newest", oldest: "Oldest" },
  },
  appErrors: {
    label: "App error reports", one: "app error kind", many: "app error kinds",
    about: "Error reports the apps sent, grouped by kind. Removing a kind removes its daily counts too; it comes back if it happens again.",
    search: "Type, message or page",
    columns: [["Error", r => two(r.type, r.message)], ["Where", r => two(r.context, `${r.lastPlatform} ${r.lastVersion}`)], ["Reports", r => fmt.int(r.count), true], ["Last", r => when(r.lastSeen)], ["First", r => fmt.day(r.firstSeen)]],
    orders: { recent: "Newest", oldest: "Oldest", most: "Most reports" },
  },
  workerErrors: {
    label: "Worker errors", one: "Worker error kind", many: "Worker error kinds",
    about: "Requests to the Worker that threw, grouped by kind. Removing a kind removes its daily counts too.",
    search: "Request kind or message",
    columns: [["Error", r => two(r.kind, r.message)], ["Count", r => fmt.int(r.count), true], ["Last", r => when(r.lastSeen)], ["First", r => fmt.day(r.firstSeen)]],
    orders: { recent: "Newest", oldest: "Oldest", most: "Most" },
  },
  games: {
    label: "Riot games", one: "game", many: "games",
    about: "Games fetched from Riot and kept so each is asked for once, with their timelines. A removed game is fetched again if someone looks it up. Searching by player reads every stored game.",
    search: "Match id, or a player: Name#TAG",
    columns: [["Game", r => two(h("span", { class: "mono" }, r.id), QUEUES[r.queue] ?? `Queue ${r.queue}`)], ["Region", r => r.platform], ["Patch", r => r.patch], ["Played", r => fmt.day(r.startedAt)], ["Fetched", r => when(r.fetchedAt)], ["Size", r => fmt.bytes(r.size), true]],
    orders: { recent: "Played, newest", oldest: "Played, oldest", largest: "Largest" },
  },
  gallery: {
    label: "Shared builds", one: "shared build", many: "shared builds",
    about: "Builds published to the build gallery. Removing one takes it and its reports out of the gallery for everyone. (Reported builds can also be kept or taken down on the Dashboard.)",
    search: "Name, champion, nickname or description",
    columns: [["Build", r => [h("div", {}, r.name, r.hidden ? h("span", { class: "badge critical", style: "margin-left:8px" }, "taken down") : null), h("div", { class: "sub" }, `${r.champion}${r.role ? ` · ${r.role}` : ""} · patch ${r.patch}`)]],
      ["By", r => r.nickname || "anonymous"], ["Copies", r => fmt.int(r.copies), true], ["Reports", r => fmt.int(r.reports), true], ["Updated", r => when(r.updatedAt)]],
    orders: { recent: "Updated, newest", oldest: "Updated, oldest", copies: "Most copied", reports: "Most reported" },
  },
};
const ORDER = Object.keys(KINDS);

export function dataTab({ getJson, post, demo }) {
  const s = { kind: "sync", q: "", region: "", order: "recent", page: 0, days: 180, picked: new Set(), list: null, error: null, busy: false, log: null, logError: null, note: null };
  let searchTimer, loadedOnce = false;
  const root = () => document.querySelector("#datalist .body");

  const params = () => new URLSearchParams({ kind: s.kind, q: s.q, region: s.region, order: s.order, page: String(s.page) });
  async function load() {
    s.busy = true;
    render();
    try {
      s.list = demo ? demo.dataList(s.kind, Object.fromEntries(params())) : await getJson(`/api/data?${params()}`);
      s.error = null;
    } catch (e) {
      s.error = String(e.message ?? e);
    } finally {
      s.busy = false;
    }
    render();
  }
  async function loadLog() {
    try {
      s.log = (demo ? { items: demo.dataLog() } : await getJson("/api/data?kind=log")).items;
      s.logError = null;
    } catch (e) {
      s.logError = String(e.message ?? e);
    }
    renderLog();
  }

  const call = body => (demo ? demo.dataPost(body) : post("/api/data", body));

  /** Asks how many a pick takes, then asks the admin (typing the count when it's more than one), then removes them. */
  async function removePick(pick, what) {
    const k = KINDS[s.kind];
    s.note = null;
    let c;
    try {
      c = await call({ action: "count", kind: s.kind, pick });
    } catch (e) {
      s.note = { bad: true, text: `Couldn't count them: ${e.message ?? e}` };
      return render();
    }
    if (c.n === 0) { s.note = { text: `No ${k.many} ${what}.` }; return render(); }
    const name = c.n === 1 ? k.one : k.many;
    const related = c.related ? ` It also removes ${fmt.int(c.related)} related ${c.related === 1 ? "row" : "rows"} (${s.kind === "games" ? "timelines" : s.kind === "gallery" ? "reports" : "daily counts"}).` : "";
    const ok = await confirmDialog({ title: `Remove ${fmt.int(c.n)} ${name}?`, text: `${what[0].toUpperCase()}${what.slice(1)}.${related} This can't be undone.`, typeCount: c.n > 1 ? c.n : null });
    if (!ok) return;
    try {
      const done = await call({ action: "remove", kind: s.kind, pick, expect: c.n });
      s.note = { text: `Removed ${fmt.int(done.removed)} ${done.removed === 1 ? k.one : k.many}.` };
      s.picked.clear();
    } catch (e) {
      s.note = { bad: true, text: `Not removed: ${e.message ?? e}` };
    }
    await Promise.all([load(), loadLog(), loadRules()]);
  }

  function confirmDialog({ title, text, typeCount }) {
    const dialog = document.getElementById("confirm");
    const input = document.getElementById("confirm-input");
    const okButton = document.getElementById("confirm-ok");
    document.getElementById("confirm-title").textContent = title;
    document.getElementById("confirm-text").textContent = text;
    document.getElementById("confirm-type").hidden = !typeCount;
    document.getElementById("confirm-count").textContent = typeCount ? String(typeCount) : "";
    input.value = "";
    const check = () => { okButton.disabled = !!typeCount && input.value.replace(/[,\s]/g, "") !== String(typeCount); };
    input.oninput = check;
    check();
    dialog.returnValue = "";
    dialog.showModal();
    (typeCount ? input : dialog.querySelector("button[value=cancel]")).focus();
    return new Promise(resolve => dialog.addEventListener("close", () => resolve(dialog.returnValue === "ok"), { once: true }));
  }

  const choose = kind => { if (kind === s.kind) return; Object.assign(s, { kind, q: "", region: "", order: "recent", page: 0, list: null, note: null }); s.picked.clear(); load(); };

  function render() {
    const el = root();
    if (!el) return;
    const k = KINDS[s.kind];
    const list = s.list?.kind === s.kind ? s.list : null;
    const searching = !!(s.q.trim() || s.region);
    const tabs = h("div", { class: "segmented kinds", role: "tablist", "aria-label": "Kind of data" },
      ORDER.map(name => h("button", { role: "tab", "aria-selected": String(name === s.kind), "aria-pressed": String(name === s.kind), onclick: () => choose(name) }, KINDS[name].label)));
    const search = h("input", { type: "search", class: "field grow", placeholder: k.search, value: s.q, "aria-label": "Search",
      oninput: e => { s.q = e.target.value; s.page = 0; s.picked.clear(); clearTimeout(searchTimer); searchTimer = setTimeout(load, 450); } });
    const order = h("select", { class: "field", "aria-label": "Order", onchange: e => { s.order = e.target.value; s.page = 0; load(); } },
      Object.entries(k.orders).map(([v, label]) => h("option", { value: v, selected: v === s.order ? "" : null }, label)));
    const region = list?.regions ? h("select", { class: "field", "aria-label": "Region", onchange: e => { s.region = e.target.value; s.page = 0; s.picked.clear(); load(); } },
      h("option", { value: "" }, "Every region"), list.regions.map(r => h("option", { value: r.region, selected: r.region === s.region ? "" : null }, `${r.region} (${fmt.int(r.n)})`))) : null;
    const days = h("input", { type: "number", class: "field days", min: "1", max: "3650", value: String(s.days), "aria-label": "Days", oninput: e => { s.days = Number(e.target.value); } });
    const bulk = h("div", { class: "bulk" },
      h("button", { class: "btn danger", disabled: s.picked.size ? null : "", onclick: () => removePick({ ids: [...s.picked] }, `the ${s.picked.size} picked in the list`) }, `Remove picked${s.picked.size ? ` (${s.picked.size})` : ""}…`),
      h("button", { class: "btn danger", disabled: searching ? null : "", title: searching ? null : "Search or pick a region first", onclick: () => removePick({ matching: true, q: s.q, region: s.region }, "matching the search") },
        `Remove all matching${searching && list ? ` (${fmt.int(list.total)})` : ""}…`),
      h("span", { class: "older" }, h("button", { class: "btn danger", onclick: () => Number.isInteger(s.days) && s.days >= 1 ? removePick({ days: s.days }, `older than ${s.days} days`) : null }, "Remove older than"), days, " days…"),
      h("button", { class: "btn danger", onclick: () => removePick({ all: true }, `all ${k.many}`) }, `Remove all ${k.many}…`));

    const body = [];
    if (s.error) body.push(h("div", { class: "error" }, `Couldn't load: ${s.error}`));
    if (s.note) body.push(h("div", { class: s.note.bad ? "error" : "done" }, s.note.text));
    if (list) {
      const ids = list.items.map(r => String(r.id));
      const allPicked = ids.length > 0 && ids.every(id => s.picked.has(id));
      const toggle = (id, on) => { on ? s.picked.add(id) : s.picked.delete(id); render(); };
      body.push(h("div", { class: "sub count" }, list.total === 0 ? (searching ? "Nothing matches." : `No ${k.many} stored.`)
        : `${fmt.int(list.total)} ${list.total === 1 ? k.one : k.many}${searching ? " match" : ""} · showing ${fmt.int(list.page * list.pageSize + 1)}–${fmt.int(list.page * list.pageSize + list.items.length)}`));
      if (list.items.length) {
        body.push(h("div", { class: "scroll tall" }, h("table", { class: "data" },
          h("thead", {}, h("tr", {}, h("th", { class: "pick" }, h("input", { type: "checkbox", "aria-label": "Pick every row on this page", checked: allPicked ? "" : null, onchange: e => { ids.forEach(id => (e.target.checked ? s.picked.add(id) : s.picked.delete(id))); render(); } })),
            k.columns.map(([label, , right]) => h("th", { class: right ? "num" : null }, label)), h("th", {}, ""))),
          h("tbody", {}, list.items.map(r => h("tr", { class: s.picked.has(String(r.id)) ? "selected" : null },
            h("td", { class: "pick" }, h("input", { type: "checkbox", "aria-label": "Pick", checked: s.picked.has(String(r.id)) ? "" : null, onchange: e => toggle(String(r.id), e.target.checked) })),
            k.columns.map(([, cell, right]) => h("td", { class: right ? "num" : null }, cell(r))),
            h("td", { class: "actions" }, h("button", { class: "btn danger", onclick: () => removePick({ ids: [String(r.id)] }, "this one") }, "Remove"))))))));
        const pages = Math.ceil(list.total / list.pageSize);
        if (pages > 1) body.push(h("div", { class: "pager" },
          h("button", { class: "btn", disabled: list.page === 0 ? "" : null, onclick: () => { s.page--; load(); } }, "Previous"),
          h("span", { class: "sub" }, `Page ${fmt.int(list.page + 1)} of ${fmt.int(pages)}`),
          h("button", { class: "btn", disabled: list.page + 1 >= pages ? "" : null, onclick: () => { s.page++; load(); } }, "Next")));
      }
    } else if (!s.error) body.push(h("div", { class: "empty" }, "Loading…"));

    const focused = document.activeElement?.type === "search";
    el.closest(".card").classList.toggle("loading", s.busy);
    el.replaceChildren(tabs, h("p", { class: "sub about" }, k.about), h("div", { class: "filters" }, search, region, order), bulk, ...body);
    if (focused) { search.focus(); search.setSelectionRange(search.value.length, search.value.length); }
  }

  function renderLog() {
    const el = document.querySelector("#datalog .body");
    if (!el) return;
    if (s.logError) return el.replaceChildren(h("div", { class: "error" }, `Couldn't load: ${s.logError}`));
    if (!s.log) return el.replaceChildren(h("div", { class: "empty" }, "Loading…"));
    if (!s.log.length) return el.replaceChildren(h("div", { class: "empty" }, "Nothing removed yet."));
    el.replaceChildren(h("div", { class: "scroll" }, h("table", { class: "data" },
      h("thead", {}, h("tr", {}, h("th", {}, "When"), h("th", {}, "Who"), h("th", {}, "What"), h("th", {}, "Picked"), h("th", { class: "num" }, "Removed"))),
      h("tbody", {}, s.log.map(r => h("tr", {}, h("td", {}, fmt.dayTime(r.at)), h("td", {}, r.admin || "–"), h("td", {}, r.label), h("td", {}, r.scope), h("td", { class: "num" }, fmt.int(r.count))))))));
  }

  // ---- Cleanup rules ----
  async function loadRules() {
    try {
      s.rules = (demo ? { items: demo.dataRules() } : await getJson("/api/data?kind=rules")).items;
      s.rulesError = null;
    } catch (e) {
      s.rulesError = String(e.message ?? e);
    }
    renderRules();
  }
  async function saveRule(rule) {
    s.rulesBusy = true;
    renderRules();
    try {
      await call({ action: "rule", rule });
      s.rulesNote = null;
    } catch (e) {
      s.rulesNote = `Not saved: ${e.message ?? e}`;
    } finally {
      s.rulesBusy = false;
    }
    await loadRules();
  }
  document.getElementById("add-rule")?.addEventListener("click", () => saveRule({ kind: "games", days: 365, enabled: false }));

  function renderRules() {
    const el = document.querySelector("#rules .body");
    if (!el) return;
    if (s.rulesError) return el.replaceChildren(h("div", { class: "error" }, `Couldn't load: ${s.rulesError}`));
    if (!s.rules) return el.replaceChildren(h("div", { class: "empty" }, "Loading…"));
    const rows = s.rules.map(r => {
      const change = patch => saveRule({ id: r.id, kind: r.kind, days: r.days, hidden: r.hidden, enabled: r.enabled, ...patch });
      let daysTimer;
      const kind = h("select", { class: "field", "aria-label": "What", disabled: s.rulesBusy ? "" : null, onchange: e => change({ kind: e.target.value, hidden: e.target.value === "gallery" && r.hidden }) },
        ORDER.map(k => h("option", { value: k, selected: k === r.kind ? "" : null }, KINDS[k].label)));
      const days = h("input", { type: "number", class: "field days", min: "1", max: "3650", value: String(r.days), "aria-label": "Days",
        oninput: e => { clearTimeout(daysTimer); const d = Number(e.target.value); if (Number.isInteger(d) && d >= 1) daysTimer = setTimeout(() => change({ days: d }), 700); } });
      const hidden = r.kind === "gallery" ? h("label", { class: "check" }, h("input", { type: "checkbox", checked: r.hidden ? "" : null, onchange: e => change({ hidden: e.target.checked }) }), "taken down only") : null;
      const next = r.total === null ? "–" : r.total === 0 ? "removes nothing" : r.next < r.total ? `removes ${fmt.int(r.next)} of ${fmt.int(r.total)} (the rest on later nights)` : `removes ${fmt.int(r.total)}`;
      const last = r.lastRun ? [when(r.lastRun), r.lastError ? h("span", { class: "error" }, ` · ${r.lastError}`) : ` · ${fmt.int(r.lastRemoved ?? 0)} removed`] : "never";
      return h("div", { class: `rule-row${r.enabled ? " on" : ""}` },
        h("label", { class: "switch", title: r.enabled ? "On: runs each night" : "Off" }, h("input", { type: "checkbox", role: "switch", "aria-label": "Run each night", checked: r.enabled ? "" : null, onchange: e => change({ enabled: e.target.checked }) }), h("span", {}, r.enabled ? "On" : "Off")),
        h("div", { class: "rule" }, "Remove", kind, hidden, "older than", days, "days"),
        h("div", { class: "rule-meta" }, h("div", {}, h("span", { class: "sub" }, "Next run: "), next), h("div", {}, h("span", { class: "sub" }, "Last run: "), last)),
        h("div", { class: "actions" }, h("button", { class: "btn danger", onclick: async () => { if (await confirmDialog({ title: "Delete this rule?", text: `${r.label}, ${r.hidden ? "taken down, " : ""}older than ${r.days} days. Nothing is removed by deleting it.` })) { await call({ action: "deleteRule", id: r.id }); loadRules(); } } }, "Delete")));
    });
    el.replaceChildren(
      s.rulesNote ? h("div", { class: "error" }, s.rulesNote) : "",
      rows.length ? h("div", { class: "rule-list" }, rows) : h("div", { class: "empty" }, "No rules. Add one to remove old data each night."));
  }

  // ---- Alerts ----
  async function loadAlerts() {
    try {
      s.alerts = demo ? demo.dataAlerts() : await getJson("/api/data?kind=alerts");
      s.alertsError = null;
    } catch (e) {
      s.alertsError = String(e.message ?? e);
    }
    renderAlerts();
  }
  function renderAlerts() {
    const el = document.querySelector("#alerts .body");
    if (!el) return;
    if (s.alertsError) return el.replaceChildren(h("div", { class: "error" }, `Couldn't load: ${s.alertsError}`));
    if (!s.alerts) return el.replaceChildren(h("div", { class: "empty" }, "Loading…"));
    const c = s.alerts.configured;
    const status = !c ? h("span", { class: "badge warning" }, "The Worker hasn't run its alerts yet (it does every 10 minutes once deployed)")
      : [h("span", { class: `badge ${c.discord ? "good" : "critical"}` }, c.discord ? "Discord set up" : "No Discord webhook (ALERTS_DISCORD_WEBHOOK): alerts are only kept here"),
        h("span", { class: `badge ${c.usage ? "good" : "warning"}` }, c.usage ? "Watching the free allowances" : "Not watching the allowances (no analytics token)"),
        h("span", { class: "sub" }, `checked ${fmt.ago(new Date(c.at).toISOString())}`)];
    const test = h("button", { class: "btn", disabled: s.testAsked ? "" : null, onclick: async () => {
      try { await call({ action: "testAlert" }); s.testAsked = true; s.testNote = "Asked: the Worker sends it on its next run, within 10 minutes."; } catch (e) { s.testNote = `Couldn't ask: ${e.message ?? e}`; }
      renderAlerts();
    } }, "Send a test alert");
    const items = s.alerts.items;
    el.replaceChildren(
      h("div", { class: "alert-status" }, status),
      h("div", { class: "alert-test" }, test, s.testNote ? h("span", { class: "sub" }, s.testNote) : null),
      items.length ? h("div", { class: "scroll" }, h("table", { class: "data" },
        h("thead", {}, h("tr", {}, h("th", {}, "When"), h("th", {}, "Alert"), h("th", {}, ""))),
        h("tbody", {}, items.map(a => h("tr", {}, h("td", { class: "nowrap" }, fmt.dayTime(a.at)),
          h("td", {}, h("div", { class: "alert-text" }, a.text.replace(/\nhttps:\/\/\S+$/, "").replaceAll("**", ""))),
          h("td", {}, a.sent ? h("span", { class: "badge good" }, "sent") : h("span", { class: "badge warning", title: "No webhook then, or Discord refused it" }, "not sent"))))))) : h("div", { class: "empty" }, "No alerts yet."));
  }

  return {
    /** Called when the tab is shown: loads the first time, then keeps what was there. */
    show() {
      if (!loadedOnce) { loadedOnce = true; load(); loadLog(); loadRules(); loadAlerts(); }
      render();
      renderLog();
      renderRules();
      renderAlerts();
    },
    refresh() { load(); loadLog(); loadRules(); loadAlerts(); },
  };
}

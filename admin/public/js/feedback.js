// The Feedback tab: what people sent with the app's Send feedback form (GitHub issues labelled "from app"), answered
// from here (lib/feedback.mjs on the server). A reply is a public comment posted as the owner; the sender's app shows
// it, with the issue's state and the "fixed in" label the next release adds to issues closed as done.

import { h, fmt } from "./charts.js";

const KIND = { bug: "Bug", idea: "Idea", other: "Other" };
const SHOW = { open: "Open", closed: "Closed", all: "All" };
/** replaceChildren without the parts left out (null, false). */
const put = (el, ...kids) => el.replaceChildren(...kids.flat().filter(k => k !== null && k !== undefined && k !== false));
const when = t => h("span", { title: new Date(t).toLocaleString("en-US") }, fmt.ago(new Date(t).toISOString()));

/** Where an issue stands, as a badge: open, done (fixed in 1.x.y once released), or not planned. */
function stateBadge(i) {
  if (i.state === "open") return h("span", { class: "badge warning" }, "open");
  if (i.reason === "not_planned") return h("span", { class: "badge" }, "not planned");
  return h("span", { class: "badge good" }, i.fixedIn ? `fixed in ${i.fixedIn}` : "done");
}

export function feedbackTab({ getJson, post, demo }) {
  const s = { show: "open", items: null, replies: [], error: null, busy: false, picked: null, issue: null, issueError: null, loadingIssue: false, draft: "", note: null, saving: false, savedName: "", naming: false };
  let loadedOnce = false;
  const listEl = () => document.querySelector("#fblist .body");
  const issueEl = () => document.querySelector("#fbissue .body");
  const call = body => (demo ? demo.feedbackPost(body) : post("/api/feedback", body));

  async function load() {
    s.busy = true;
    renderList();
    try {
      const r = demo ? demo.feedbackList() : await getJson("/api/feedback");
      s.items = r.items;
      s.replies = r.replies ?? [];
      s.error = null;
    } catch (e) {
      s.error = String(e.message ?? e);
    } finally {
      s.busy = false;
    }
    if (s.picked === null) {
      const first = shown()[0];
      if (first) return pick(first.issue);
    }
    renderList();
    renderIssue();
  }

  async function pick(number) {
    if (s.picked !== number) { s.draft = ""; s.note = null; s.naming = false; }
    s.picked = number;
    s.loadingIssue = true;
    s.issueError = null;
    renderList();
    renderIssue();
    try {
      s.issue = demo ? demo.feedbackIssue(number) : await getJson(`/api/feedback?issue=${number}`);
    } catch (e) {
      s.issue = null;
      s.issueError = String(e.message ?? e);
    } finally {
      s.loadingIssue = false;
    }
    renderIssue();
  }

  const shown = () => (s.items ?? []).filter(i => s.show === "all" || i.state === s.show);

  /** Posts an action; the server answers with the issue as it is now, which also updates its row in the list. */
  async function act(body, done) {
    if (s.busy) return;
    s.busy = true;
    s.note = null;
    renderIssue();
    try {
      const fresh = await call({ issue: s.picked, ...body });
      s.issue = fresh;
      s.items = (s.items ?? []).map(i => (i.issue === fresh.issue ? { ...i, state: fresh.state, reason: fresh.reason, fixedIn: fresh.fixedIn, comments: fresh.comments, updatedAt: fresh.updatedAt } : i));
      if (body.action === "reply") s.draft = "";
      s.note = { text: done };
    } catch (e) {
      s.note = { bad: true, text: `Not done: ${e.message ?? e}` };
    } finally {
      s.busy = false;
    }
    renderList();
    renderIssue();
  }

  async function savedCall(body, done) {
    s.saving = true;
    renderIssue();
    try {
      const r = await call(body);
      s.replies = r.replies;
      s.note = { text: done };
      s.naming = false;
      s.savedName = "";
    } catch (e) {
      s.note = { bad: true, text: `Not saved: ${e.message ?? e}` };
    } finally {
      s.saving = false;
    }
    renderIssue();
  }

  function renderList() {
    const el = listEl();
    if (!el) return;
    el.closest(".card").classList.toggle("loading", s.busy && !s.items);
    const counts = Object.fromEntries(Object.keys(SHOW).map(k => [k, (s.items ?? []).filter(i => k === "all" || i.state === k).length]));
    const tabs = h("div", { class: "segmented kinds", role: "group", "aria-label": "Which feedback" },
      Object.entries(SHOW).map(([k, label]) => h("button", { "aria-pressed": String(k === s.show), onclick: () => { s.show = k; renderList(); } }, s.items ? `${label} (${counts[k]})` : label)));
    const rows = shown();
    put(el, tabs,
      s.error ? h("div", { class: "error" }, `Couldn't load: ${s.error}`) : null,
      !s.items ? null : rows.length === 0 ? h("div", { class: "empty" }, s.show === "open" ? "Nothing open." : "None.") :
        h("ul", { class: "fb-list" }, rows.map(i => h("li", {},
          h("button", { class: "fb-row", "aria-current": i.issue === s.picked ? "true" : null, onclick: () => pick(i.issue) },
            h("div", { class: "fb-title" }, h("span", { class: `pill kind-${i.kind}` }, KIND[i.kind]), h("span", {}, i.title)),
            h("div", { class: "sub" }, stateBadge(i), ` #${i.issue} · `, when(i.createdAt),
              i.comments ? ` · ${i.comments} ${i.comments === 1 ? "comment" : "comments"}` : " · no reply yet", i.hasEmail ? " · email left" : ""))))));
  }

  function composer(i) {
    const area = h("textarea", { class: "field fb-reply", rows: "6", maxlength: "4000", placeholder: "Write a reply…", "aria-label": "Reply", disabled: s.busy ? "" : null,
      oninput: e => { s.draft = e.target.value; update(); } });
    area.value = s.draft;
    const savedPick = h("select", { class: "field", "aria-label": "Saved replies", disabled: s.replies.length ? null : "",
      onchange: e => {
        const r = s.replies.find(x => String(x.id) === e.target.value);
        if (r) { s.draft = s.draft.trim() ? `${s.draft.trimEnd()}\n\n${r.text}` : r.text; area.value = s.draft; update(); }
        e.target.value = "";
      } }, h("option", { value: "" }, s.replies.length ? "Insert a saved reply…" : "No saved replies yet"), s.replies.map(r => h("option", { value: String(r.id) }, r.name)));
    const empty = () => s.draft.trim().length === 0;
    const btn = (label, cls, onclick, needsText) => {
      const b = h("button", { class: `btn ${cls}`, onclick, disabled: s.busy || (needsText && empty()) ? "" : null }, label);
      b.dataset.needsText = needsText ? "1" : "";
      return b;
    };
    const buttons = i.state === "open"
      ? [btn("Reply", "accent", () => act({ action: "reply", body: s.draft }, "Reply posted."), true),
         btn("Reply and close as done", "", () => act({ action: "reply", body: s.draft, close: "completed" }, "Reply posted and closed as done."), true),
         btn("Close as done", "", () => act({ action: "close", reason: "completed" }, "Closed as done. It gets its 'fixed in' label at the next release."), false),
         btn("Close as not planned", "", () => act({ action: "close", reason: "not_planned" }, "Closed as not planned."), false)]
      : [btn("Reply", "accent", () => act({ action: "reply", body: s.draft }, "Reply posted."), true),
         btn("Reopen", "", () => act({ action: "reopen" }, "Reopened."), false)];
    const saveRow = s.naming
      ? h("div", { class: "fb-save" },
          h("input", { class: "field grow", maxlength: "60", placeholder: "Name for this saved reply", value: s.savedName, "aria-label": "Saved reply name", oninput: e => { s.savedName = e.target.value; } }),
          h("button", { class: "btn", disabled: s.saving ? "" : null, onclick: () => savedCall({ action: "saveReply", reply: { name: s.savedName, text: s.draft } }, "Saved reply added.") }, "Save"),
          h("button", { class: "btn", onclick: () => { s.naming = false; renderIssue(); } }, "Cancel"))
      : null;
    const manage = s.replies.length ? h("details", { class: "fb-saved" }, h("summary", {}, `Saved replies (${s.replies.length})`),
      h("ul", {}, s.replies.map(r => h("li", {}, h("div", {}, h("b", {}, r.name), h("div", { class: "sub fb-pre" }, r.text)),
        h("button", { class: "btn danger", disabled: s.saving ? "" : null, onclick: () => savedCall({ action: "deleteReply", id: r.id }, `Deleted "${r.name}".`) }, "Delete"))))) : null;
    const saveButton = h("button", { class: "btn", disabled: empty() || s.saving ? "" : null, onclick: () => { s.naming = true; renderIssue(); } }, "Save as a saved reply");
    function update() {
      for (const b of [...buttons, saveButton]) if (b === saveButton || b.dataset.needsText) b.disabled = s.busy || empty() || (b === saveButton && s.saving);
    }
    return h("div", { class: "fb-compose" },
      h("div", { class: "fb-tools" }, savedPick, saveButton),
      saveRow, area,
      h("div", { class: "sub" }, "Replies are public on GitHub, posted as you, and show in the sender's app the next time it checks."),
      h("div", { class: "fb-actions" }, buttons),
      manage);
  }

  function renderIssue() {
    const el = issueEl();
    if (!el) return;
    el.closest(".card").classList.toggle("loading", s.loadingIssue);
    if (s.picked === null) return put(el, h("div", { class: "empty" }, s.items && s.items.length === 0 ? "No feedback yet." : "Pick feedback on the left."));
    if (s.issueError) return put(el, h("div", { class: "error" }, `Couldn't load #${s.picked}: ${s.issueError}`));
    const i = s.issue;
    if (!i || i.issue !== s.picked) return put(el, h("div", { class: "empty" }, "Loading…"));
    const subject = `Re: ${i.title} (Roster Control feedback #${i.issue})`;
    put(el, 
      h("div", { class: "fb-head" },
        h("h4", {}, h("span", { class: `pill kind-${i.kind}` }, KIND[i.kind]), i.title),
        h("div", { class: "sub" }, stateBadge(i), ` #${i.issue} · sent `, when(i.createdAt), i.closedAt ? [" · closed ", when(i.closedAt)] : null, " · ",
          h("a", { href: i.url, target: "_blank", rel: "noopener" }, "On GitHub"))),
      s.note ? h("div", { class: s.note.bad ? "error" : "done" }, s.note.text) : null,
      h("div", { class: "fb-pre fb-text" }, i.text || "(nothing written)"),
      i.details ? h("details", { class: "fb-details" }, h("summary", {}, "Details the app sent"), h("pre", { class: "stack" }, i.details)) : null,
      h("div", { class: "fb-email" }, i.email
        ? [h("span", {}, "Email left (private): ", h("b", {}, i.email)), h("a", { class: "btn", href: `mailto:${encodeURIComponent(i.email).replace(/%40/g, "@")}?subject=${encodeURIComponent(subject)}` }, "Email")]
        : h("span", { class: "sub" }, "No email left: the app is the only way to answer.")),
      h("h5", {}, i.thread.length ? `Comments (${i.thread.length})` : "No comments yet"),
      i.thread.length ? h("ol", { class: "fb-thread" }, i.thread.map(c => h("li", { class: c.yours ? "yours" : null },
        h("div", { class: "sub" }, h("b", {}, c.yours ? "You" : c.by), " · ", when(c.at), c.yours ? " · shown in the app" : " · not shown in the app"),
        h("div", { class: "fb-pre" }, c.body)))) : null,
      composer(i));
  }

  return {
    show() {
      if (!loadedOnce) { loadedOnce = true; load(); }
      renderList();
      renderIssue();
    },
    refresh() { load(); if (s.picked !== null) pick(s.picked); },
  };
}

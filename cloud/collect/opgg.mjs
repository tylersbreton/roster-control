// OP.GG's public MCP server (https://mcp-api.op.gg/mcp): a minimal JSON-RPC client and a parser for the compact text its
// tools return, e.g.
//
//   class LolListChampions: data
//   class Data: champions
//   class Champion: champion_id,key,name
//
//   LolListChampions(Data([Champion(1,"Annie","Annie"),Champion(62,"MonkeyKing","Wukong")]))
//
// parse() turns that into plain objects: { data: { champions: [{ champion_id: 1, key: "Annie", name: "Annie" }, …] } }.

export const ENDPOINT = "https://mcp-api.op.gg/mcp";
export const CLIENT_APP = "RosterControl meta collector/1.0";

/** Parses an OP.GG MCP tool result text into objects keyed by the declared class fields. */
export function parse(text) {
  const classes = new Map();
  const lines = text.split("\n");
  let i = 0;
  for (; i < lines.length; i++) {
    const m = /^class (\w+): (.*)$/.exec(lines[i]);
    if (!m) break;
    classes.set(m[1], m[2].split(",").map(s => s.trim()));
  }
  const body = lines.slice(i).join("\n").trim();
  let pos = 0;

  const fail = msg => { throw new Error(`${msg} at ${pos}: ${body.slice(Math.max(0, pos - 30), pos + 30)}`); };
  const skip = () => { while (pos < body.length && /\s/.test(body[pos])) pos++; };

  function value() {
    skip();
    const c = body[pos];
    if (c === '"') return string();
    if (c === "[") return list();
    if (c === "-" || (c >= "0" && c <= "9")) return number();
    const m = /^[A-Za-z_]\w*/.exec(body.slice(pos));
    if (!m) fail("Unexpected character");
    pos += m[0].length;
    skip();
    if (body[pos] !== "(") {
      if (m[0] === "null" || m[0] === "None") return null;
      if (m[0] === "true" || m[0] === "True") return true;
      if (m[0] === "false" || m[0] === "False") return false;
      fail(`Unknown word ${m[0]}`);
    }
    const args = sequence("(", ")");
    const fields = classes.get(m[0]);
    if (!fields) return args;
    const obj = {};
    fields.forEach((f, n) => { obj[f] = n < args.length ? args[n] : null; });
    return obj;
  }

  function sequence(open, close) {
    if (body[pos] !== open) fail(`Expected ${open}`);
    pos++;
    const items = [];
    skip();
    if (body[pos] === close) { pos++; return items; }
    for (;;) {
      items.push(value());
      skip();
      if (body[pos] === ",") { pos++; continue; }
      if (body[pos] === close) { pos++; return items; }
      fail(`Expected , or ${close}`);
    }
  }

  const list = () => sequence("[", "]");

  function string() {
    let end = pos + 1;
    while (end < body.length && body[end] !== '"') end += body[end] === "\\" ? 2 : 1;
    if (end >= body.length) fail("Unterminated string");
    const s = JSON.parse(body.slice(pos, end + 1));
    pos = end + 1;
    return s;
  }

  function number() {
    const m = /^-?\d+(\.\d+)?([eE][-+]?\d+)?/.exec(body.slice(pos));
    if (!m) fail("Bad number");
    pos += m[0].length;
    return Number(m[0]);
  }

  const root = value();
  skip();
  if (pos !== body.length) fail("Trailing text");
  return root;
}

/** A session with the OP.GG MCP server. */
export class OpggClient {
  constructor({ fetchImpl = globalThis.fetch, endpoint = ENDPOINT, retries = 3, retryDelayMs = 2000 } = {}) {
    this.fetch = fetchImpl;
    this.endpoint = endpoint;
    this.retries = retries;
    this.retryDelayMs = retryDelayMs;
    this.session = null;
    this.id = 0;
  }

  async rpc(method, params, notification = false) {
    const headers = { "Content-Type": "application/json", Accept: "application/json, text/event-stream", "User-Agent": CLIENT_APP };
    if (this.session) headers["mcp-session-id"] = this.session;
    const body = { jsonrpc: "2.0", method, params };
    if (!notification) body.id = ++this.id;
    const res = await this.fetch(this.endpoint, { method: "POST", headers, body: JSON.stringify(body) });
    if (!res.ok) throw new Error(`OP.GG ${method}: HTTP ${res.status}`);
    const session = res.headers.get("mcp-session-id");
    if (session) this.session = session;
    if (notification) return null;
    let text = await res.text();
    // Streamable HTTP may answer as server-sent events: take the last "data:" line.
    if ((res.headers.get("content-type") ?? "").includes("text/event-stream"))
      text = text.split("\n").filter(l => l.startsWith("data:")).map(l => l.slice(5).trim()).pop() ?? "";
    const msg = JSON.parse(text);
    if (msg.error) throw new Error(`OP.GG ${method}: ${msg.error.message ?? JSON.stringify(msg.error)}`);
    return msg.result;
  }

  async connect() {
    await this.rpc("initialize", { protocolVersion: "2025-06-18", capabilities: {}, clientInfo: { name: "roster-control-meta", version: "1.0" } });
    await this.rpc("notifications/initialized", {}, true);
  }

  /** Calls a tool and parses its first text block. Retries network errors and rate limits. */
  async call(name, args) {
    for (let attempt = 1; ; attempt++) {
      try {
        const result = await this.rpc("tools/call", { name, arguments: { ...args, client_app: CLIENT_APP } });
        const text = result?.content?.find(c => c.type === "text")?.text;
        if (result?.isError) throw new Error(`OP.GG ${name}: ${text ?? "error"}`);
        if (!text) throw new Error(`OP.GG ${name}: empty result`);
        // Most tools answer in the compact class notation; the lane matchup guide answers in JSON.
        return text.trimStart().startsWith("{") ? JSON.parse(text) : parse(text);
      } catch (e) {
        // A champion/role OP.GG doesn't know won't work on a second try.
        if (attempt >= this.retries || /Invalid position or champion/i.test(e.message)) throw e;
        await new Promise(r => setTimeout(r, this.retryDelayMs * attempt));
      }
    }
  }
}

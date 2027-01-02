// Executes the shipped Factory hook runner with injected stdin, fetch, and a scratch state
// directory. No sockets, no owner HOME, no port 4318 traffic.
import assert from "node:assert/strict";
import { mkdtempSync, readFileSync, rmSync, existsSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { describe, it } from "node:test";
import { fileURLToPath, pathToFileURL } from "node:url";

const runnerPath = join(
  dirname(fileURLToPath(import.meta.url)),
  "..",
  "..",
  "server",
  "KyberDash.Application",
  "Capture",
  "Factory",
  "kyberdash-factory.mjs",
);
const { runHook } = await import(pathToFileURL(runnerPath).href);

const EVENTS = [
  ["SessionStart", "factory.session"],
  ["UserPromptSubmit", "factory.turn"],
  ["PreToolUse", "factory.tool"],
  ["PostToolUse", "factory.tool"],
  ["Stop", "factory.turn"],
  ["SessionEnd", "factory.session"],
];

function scratch() {
  return mkdtempSync(join(tmpdir(), "kw-factory-hook-"));
}

function payload(event, extra = {}) {
  return {
    hook_event_name: event,
    session_id: "sess-1",
    cwd: "/work",
    message_id: "msg-1",
    prompt: "hello",
    model: "test-model",
    tool_name: "Read",
    tool_call_id: "call-1",
    tool_input: { path: "a" },
    tool_status: "ok",
    tool_response: { ok: true },
    ...extra,
  };
}

function recordingFetch(ok = true) {
  const calls = [];
  const fetchFn = async (url, init) => {
    calls.push({ url, body: JSON.parse(init.body) });
    return { ok, status: ok ? 200 : 503, statusText: ok ? "OK" : "unavailable", body: null };
  };
  return { calls, fetchFn };
}

function spansOf(call) {
  return call.body.resourceSpans[0].scopeSpans[0].spans;
}

function attr(span, key) {
  return span.attributes.find((entry) => entry.key === key)?.value;
}

async function run(stateDir, stdin, options = {}) {
  const recorded = recordingFetch(options.ok ?? true);
  const code = await runHook({
    stateDir,
    readStdin: async () => stdin,
    env: options.env ?? {},
    fetchFn: recorded.fetchFn,
    stderr: () => {},
    consentPath: join(stateDir, "factory-plugin.json"),
  });
  return { code, calls: recorded.calls };
}

describe("shipped kyberdash-factory.mjs", () => {
  it("maps the six supported events onto contract-1 spans and delivers them", async () => {
    for (const [event, spanName] of EVENTS) {
      const stateDir = scratch();
      try {
        const { code, calls } = await run(stateDir, JSON.stringify(payload(event)), {
          env: { KYBERDASH_FACTORY_CONTEXT: "1" },
        });
        assert.equal(code, 0);
        assert.equal(calls.length, 1);
        assert.equal(calls[0].url, "http://127.0.0.1:4318/v1/traces");
        const spans = spansOf(calls[0]);
        assert.equal(spans.length, 1);
        assert.equal(spans[0].name, spanName);
        assert.equal(attr(spans[0], "factory.contract_version").stringValue, "1");
        assert.equal(attr(spans[0], "factory.session.id").stringValue, "sess-1");
      } finally {
        rmSync(stateDir, { recursive: true, force: true });
      }
    }
  });

  it("omits prompt text without consent and omitted optional fields", async () => {
    const stateDir = scratch();
    try {
      const denied = await run(
        stateDir,
        JSON.stringify(payload("UserPromptSubmit")),
        { env: { KYBERDASH_FACTORY_CONTEXT: "0" } },
      );
      assert.equal(denied.calls.length, 1);
      const deniedSpan = spansOf(denied.calls[0])[0];
      assert.equal(attr(deniedSpan, "factory.turn.prompt.text"), undefined);

      const omitted = await run(
        stateDir,
        JSON.stringify({ hook_event_name: "SessionStart", session_id: "sess-1" }),
      );
      const omittedSpan = spansOf(omitted.calls[0])[0];
      assert.equal(attr(omittedSpan, "factory.cwd"), undefined);
    } finally {
      rmSync(stateDir, { recursive: true, force: true });
    }
  });

  it("uses an anonymous session identity when session_id is missing", async () => {
    const stateDir = scratch();
    try {
      const body = { hook_event_name: "SessionStart", cwd: "/work" };
      const { calls } = await run(stateDir, JSON.stringify(body));
      const span = spansOf(calls[0])[0];
      assert.equal(attr(span, "factory.session.id"), undefined);
      assert.equal(span.traceId.length, 32);
      assert.notEqual(span.traceId, "0".repeat(32));
    } finally {
      rmSync(stateDir, { recursive: true, force: true });
    }
  });

  it("records a diagnostic and delivers nothing for bad stdin", async () => {
    const stateDir = scratch();
    try {
      const { code, calls } = await run(stateDir, "not-json");
      assert.equal(code, 0);
      assert.equal(calls.length, 0);
      const diagnostic = readFileSync(join(stateDir, "capture", "factory", "diagnostics.log"), "utf8");
      assert.match(diagnostic, /the hook payload is not a JSON object/);
    } finally {
      rmSync(stateDir, { recursive: true, force: true });
    }
  });

  it("uses a validated KYBER_OTLP_PORT and refuses an invalid one", async () => {
    const validDir = scratch();
    const invalidDir = scratch();
    try {
      const valid = await run(validDir, JSON.stringify(payload("SessionStart")), {
        env: { KYBER_OTLP_PORT: "55109" },
      });
      assert.equal(valid.calls[0].url, "http://127.0.0.1:55109/v1/traces");

      const invalid = await run(invalidDir, JSON.stringify(payload("SessionStart")), {
        env: { KYBER_OTLP_PORT: "http://example.invalid:4318" },
      });
      assert.equal(invalid.calls.length, 0);
      const spool = readFileSync(join(invalidDir, "capture", "factory", "spool.jsonl"), "utf8");
      assert.match(spool, /factory.session/);
    } finally {
      rmSync(validDir, { recursive: true, force: true });
      rmSync(invalidDir, { recursive: true, force: true });
    }
  });

  it("spools when delivery fails and drains the spool on the next success", async () => {
    const stateDir = scratch();
    try {
      const failed = await run(stateDir, JSON.stringify(payload("Stop")), { ok: false });
      assert.equal(failed.calls.length, 1);
      assert.equal(existsSync(join(stateDir, "capture", "factory", "spool.jsonl")), true);

      const recovered = recordingFetch(true);
      await runHook({
        stateDir,
        readStdin: async () => JSON.stringify(payload("SessionEnd")),
        env: {},
        fetchFn: recovered.fetchFn,
        stderr: () => {},
      });
      assert.equal(recovered.calls.length >= 1, true);
      assert.equal(existsSync(join(stateDir, "capture", "factory", "spool.jsonl")), false);
    } finally {
      rmSync(stateDir, { recursive: true, force: true });
    }
  });
});

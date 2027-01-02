// kyberdash-factory-plugin v1

// src/capture/harnesses/factory-plugin/entry.ts
import { readFileSync as readFileSync2 } from "node:fs";
import { homedir } from "node:os";
import { join as join2, resolve as resolvePath } from "node:path";
import { fileURLToPath } from "node:url";

// src/capture/consent-file.ts
import { randomBytes } from "node:crypto";
import { closeSync, fstatSync, fsyncSync, mkdirSync, openSync, readSync, renameSync, rmSync, writeFileSync } from "node:fs";
import { dirname } from "node:path";
var BOUNDED_READ_CHUNK_BYTES = 64 * 1024;
function readBoundedText(handle, max) {
  const chunks = [];
  let total = 0;
  while (total <= max) {
    const chunk = Buffer.allocUnsafe(Math.min(BOUNDED_READ_CHUNK_BYTES, max + 1 - total));
    const got = readSync(handle, chunk, 0, chunk.length, null);
    if (got === 0) break;
    chunks.push(got === chunk.length ? chunk : chunk.subarray(0, got));
    total += got;
  }
  if (total > max) return void 0;
  return Buffer.concat(chunks, total).toString("utf8");
}
function writeFileAtomic(path, data) {
  mkdirSync(dirname(path), { recursive: true });
  const temp = `${path}.${randomBytes(8).toString("hex")}.tmp`;
  try {
    const fd = openSync(temp, "wx", 420);
    try {
      writeFileSync(fd, data);
      fsyncSync(fd);
    } finally {
      closeSync(fd);
    }
    renameSync(temp, path);
  } catch (error) {
    rmSync(temp, { force: true });
    throw error;
  }
}

// src/capture/harnesses/factory-plugin/consent.ts
import { readFileSync } from "node:fs";
var FACTORY_CONSENT_FILE_NAME = "factory-plugin.json";
var KYBERDASH_FACTORY_CONTEXT_ENV = "KYBERDASH_FACTORY_CONTEXT";
var MAX_CONSENT_BYTES = 4096;
function readContentConsent(path, read = (p) => readFileSync(p, "utf8")) {
  try {
    const text = read(path);
    if (Buffer.byteLength(text, "utf8") > MAX_CONSENT_BYTES) return false;
    const parsed = JSON.parse(text);
    if (typeof parsed !== "object" || parsed === null || Array.isArray(parsed)) return false;
    const record = parsed;
    return record["version"] === 1 && record["content"] === true;
  } catch {
    return false;
  }
}
function resolveContentConsent(env, consentPath) {
  const override = env[KYBERDASH_FACTORY_CONTEXT_ENV];
  if (override === "1") return true;
  if (override === "0") return false;
  return readContentConsent(consentPath);
}

// src/capture/harnesses/factory-plugin/contract.ts
import { createHash } from "node:crypto";
var FACTORY_CONTRACT_VERSION = "1";
var FACTORY_KEYS = {
  contractVersion: "factory.contract_version",
  sessionId: "factory.session.id",
  cwd: "factory.cwd",
  messageId: "factory.message.id",
  turnOperation: "factory.turn.operation",
  promptText: "factory.turn.prompt.text",
  modelId: "factory.model.id",
  toolName: "factory.tool.name",
  toolCallId: "factory.tool.call_id",
  toolStatus: "factory.tool.status",
  toolErrorType: "factory.tool.error_type",
  toolInputBytes: "factory.tool.input_bytes",
  toolResultBytes: "factory.tool.result_bytes"
};
var SPAN_NAMES = {
  session: "factory.session",
  turn: "factory.turn",
  tool: "factory.tool"
};
function sha256Hex(text) {
  return createHash("sha256").update(text).digest("hex");
}
function field(value) {
  return value.replace(/[\\|]/g, "\\$&");
}
function traceIdFor(sessionId, anchorId) {
  return sha256Hex(`factory|trace|${field(sessionId)}|${field(anchorId)}`).slice(0, 32);
}
function spanIdFor(kind, sessionId, anchorId, role = "") {
  const parts = role === "" ? [kind, sessionId, anchorId] : [kind, role, sessionId, anchorId];
  return sha256Hex(`factory|${parts.map((part) => field(part)).join("|")}`).slice(0, 16);
}

// src/capture/harnesses/factory-plugin/mapper.ts
var MAX_PROMPT_BYTES = 64 * 1024;
var PROMPT_TRUNCATION_MARKER = "\n[kyberdash: truncated]";
function stringAttribute(key, value) {
  return { key, value: { stringValue: value } };
}
function countAttribute(key, value) {
  return { key, value: { intValue: String(Math.trunc(value)) } };
}
function contractAttribute() {
  return stringAttribute(FACTORY_KEYS.contractVersion, FACTORY_CONTRACT_VERSION);
}
function textOf(value) {
  return typeof value === "string" && value !== "" ? value : void 0;
}
function sessionIdOf(payload) {
  const session = textOf(payload["session_id"]);
  if (session !== void 0) return session;
  return `anon-${sha256Hex(JSON.stringify(payload)).slice(0, 16)}`;
}
function jsonBytes(value) {
  if (value === void 0 || value === null) return void 0;
  try {
    const text = JSON.stringify(value);
    return text === void 0 ? void 0 : Buffer.byteLength(text, "utf8");
  } catch {
    return void 0;
  }
}
function capPrompt(text) {
  if (Buffer.byteLength(text, "utf8") <= MAX_PROMPT_BYTES) return text;
  const budget = MAX_PROMPT_BYTES - Buffer.byteLength(PROMPT_TRUNCATION_MARKER, "utf8");
  let head = text.slice(0, budget);
  const last = head.charCodeAt(head.length - 1);
  if (last >= 55296 && last <= 56319) head = head.slice(0, -1);
  const bytes = Buffer.from(head, "utf8");
  let end = Math.min(budget, bytes.length);
  while (end > 0 && end < bytes.length && ((bytes[end] ?? 0) & 192) === 128) end -= 1;
  return `${bytes.toString("utf8", 0, end)}${PROMPT_TRUNCATION_MARKER}`;
}
function span(kind, sessionId, anchor, attributes, role = "") {
  return {
    traceId: traceIdFor(sessionId, anchor),
    spanId: spanIdFor(kind, sessionId, anchor, role),
    name: SPAN_NAMES[kind],
    kind: "SPAN_KIND_INTERNAL",
    attributes
  };
}
function sessionSpan(payload) {
  const sessionId = sessionIdOf(payload);
  const attributes = [contractAttribute()];
  const session = textOf(payload["session_id"]);
  if (session !== void 0) attributes.push(stringAttribute(FACTORY_KEYS.sessionId, session));
  const cwd = textOf(payload["cwd"]);
  if (cwd !== void 0) attributes.push(stringAttribute(FACTORY_KEYS.cwd, cwd));
  return span("session", sessionId, sessionId, attributes);
}
function promptTurnSpan(payload, options) {
  const sessionId = sessionIdOf(payload);
  const messageId = textOf(payload["message_id"]);
  const attributes = [contractAttribute()];
  const session = textOf(payload["session_id"]);
  if (session !== void 0) attributes.push(stringAttribute(FACTORY_KEYS.sessionId, session));
  if (messageId !== void 0) attributes.push(stringAttribute(FACTORY_KEYS.messageId, messageId));
  attributes.push(stringAttribute(FACTORY_KEYS.turnOperation, "llm.invoke"));
  if (options.contentAllowed) {
    const prompt = textOf(payload["prompt"]);
    if (prompt !== void 0) {
      attributes.push(stringAttribute(FACTORY_KEYS.promptText, capPrompt(prompt)));
    }
  }
  const model = textOf(payload["model"]);
  if (model !== void 0) attributes.push(stringAttribute(FACTORY_KEYS.modelId, model));
  return span("turn", sessionId, messageId ?? sessionId, attributes, "prompt");
}
function stopTurnSpan(payload) {
  const sessionId = sessionIdOf(payload);
  const messageId = textOf(payload["message_id"]);
  const attributes = [contractAttribute()];
  const session = textOf(payload["session_id"]);
  if (session !== void 0) attributes.push(stringAttribute(FACTORY_KEYS.sessionId, session));
  if (messageId !== void 0) attributes.push(stringAttribute(FACTORY_KEYS.messageId, messageId));
  return span("turn", sessionId, messageId ?? sessionId, attributes, "completion");
}
function toolSpan(payload, outcome) {
  const sessionId = sessionIdOf(payload);
  const callId = textOf(payload["tool_call_id"]);
  const attributes = [contractAttribute()];
  const session = textOf(payload["session_id"]);
  if (session !== void 0) attributes.push(stringAttribute(FACTORY_KEYS.sessionId, session));
  const toolName = textOf(payload["tool_name"]);
  if (toolName !== void 0) attributes.push(stringAttribute(FACTORY_KEYS.toolName, toolName));
  if (callId !== void 0) attributes.push(stringAttribute(FACTORY_KEYS.toolCallId, callId));
  const inputBytes = jsonBytes(payload["tool_input"]);
  if (inputBytes !== void 0) {
    attributes.push(countAttribute(FACTORY_KEYS.toolInputBytes, inputBytes));
  }
  if (outcome) {
    const status = textOf(payload["tool_status"]);
    if (status !== void 0) attributes.push(stringAttribute(FACTORY_KEYS.toolStatus, status));
    const errorType = textOf(payload["tool_error_type"]);
    if (errorType !== void 0) {
      attributes.push(stringAttribute(FACTORY_KEYS.toolErrorType, errorType));
    }
    const resultBytes = jsonBytes(payload["tool_response"]);
    if (resultBytes !== void 0) {
      attributes.push(countAttribute(FACTORY_KEYS.toolResultBytes, resultBytes));
    }
  }
  return span("tool", sessionId, callId ?? sessionId, attributes);
}
function mapHookEvent(payload, options = { contentAllowed: false }) {
  const event = textOf(payload["hook_event_name"]);
  if (event === void 0) return [];
  switch (event) {
    case "SessionStart":
      return [sessionSpan(payload)];
    case "UserPromptSubmit":
      return [promptTurnSpan(payload, options)];
    case "PreToolUse":
      return [toolSpan(payload, false)];
    case "PostToolUse":
      return [toolSpan(payload, true)];
    case "Stop":
      return [stopTurnSpan(payload)];
    case "SubagentStop":
      return [];
    case "SessionEnd":
      return [sessionSpan(payload)];
    case "PreCompact":
      return [];
    default:
      return [];
  }
}

// src/capture/harnesses/factory-plugin/spool.ts
import { closeSync as closeSync2, fstatSync as fstatSync2, mkdirSync as mkdirSync2, openSync as openSync2, rmSync as rmSync2 } from "node:fs";
import { join } from "node:path";
var SPOOL_MAX_EVENTS = 500;
var SPOOL_MAX_BYTES = 4 * 1024 * 1024;
var SPOOL_FILE_NAME = "spool.jsonl";
function factorySpoolDir(stateDir) {
  return join(stateDir, "capture", "factory");
}
function spoolPath(stateDir) {
  return join(factorySpoolDir(stateDir), SPOOL_FILE_NAME);
}
function readSpoolEvents(stateDir) {
  let handle;
  try {
    handle = openSync2(spoolPath(stateDir), "r");
  } catch {
    return [];
  }
  let text;
  try {
    const stat = fstatSync2(handle);
    if (!stat.isFile() || stat.size > SPOOL_MAX_BYTES) return [];
    text = readBoundedText(handle, SPOOL_MAX_BYTES);
    if (text === void 0) return [];
  } catch {
    return [];
  } finally {
    closeSync2(handle);
  }
  const events = [];
  for (const line of text.split("\n")) {
    if (line.trim() === "") continue;
    try {
      events.push(JSON.parse(line));
    } catch {
    }
  }
  return events;
}
function appendSpoolEvent(stateDir, event) {
  const events = [...readSpoolEvents(stateDir), event];
  writeSpoolEvents(stateDir, boundEvents(events));
}
function clearSpool(stateDir) {
  rmSync2(spoolPath(stateDir), { force: true });
}
function boundEvents(events) {
  const kept = [];
  let bytes = 0;
  for (let index = events.length - 1; index >= 0; index -= 1) {
    const line = serializeEvent(events[index]);
    if (line === void 0) continue;
    if (kept.length >= SPOOL_MAX_EVENTS) break;
    const size = Buffer.byteLength(line, "utf8") + 1;
    if (bytes + size > SPOOL_MAX_BYTES) break;
    kept.unshift(line);
    bytes += size;
  }
  return kept;
}
function serializeEvent(event) {
  const line = JSON.stringify(event);
  return line === void 0 ? void 0 : line;
}
function writeSpoolEvents(stateDir, lines) {
  mkdirSync2(factorySpoolDir(stateDir), { recursive: true });
  const text = lines.map((line) => `${line}
`).join("");
  writeFileAtomic(spoolPath(stateDir), text);
}

// src/capture/harnesses/transport/otlp-sender.ts
var OTLP_TRACES_PATH = "/v1/traces";
var DEFAULT_OTLP_PORT = 4318;
var DEFAULT_OTLP_ENDPOINT = `http://127.0.0.1:${DEFAULT_OTLP_PORT}${OTLP_TRACES_PATH}`;
var KYBER_OTLP_PORT_ENV = "KYBER_OTLP_PORT";
function resolveOtlpEndpoint(env = process.env) {
  const raw = env[KYBER_OTLP_PORT_ENV];
  if (raw === void 0 || raw === "") return DEFAULT_OTLP_ENDPOINT;
  if (!/^[1-9][0-9]{0,4}$/.test(String(raw).trim())) return null;
  const port = Number(String(raw).trim());
  if (!Number.isInteger(port) || port < 1 || port > 65535) return null;
  return `http://127.0.0.1:${port}${OTLP_TRACES_PATH}`;
}
var OtlpDeliveryError = class extends Error {
  statusCode;
  constructor(statusCode, statusText) {
    super(`OTLP delivery failed: ${statusCode} ${statusText}`.trim());
    this.name = "OtlpDeliveryError";
    this.statusCode = statusCode;
  }
};
var DEFAULT_SERVICE_NAME = "kyberdash-opencode-plugin";
var DEFAULT_SCOPE_NAME = "kyberdash.opencode-plugin";
var DEFAULT_SCOPE_VERSION = "1.0.0";
function buildOtlpTracesBody(spans, identity = {}) {
  const serviceName = identity.serviceName ?? DEFAULT_SERVICE_NAME;
  const scopeName = identity.scopeName ?? DEFAULT_SCOPE_NAME;
  const scopeVersion = identity.scopeVersion ?? DEFAULT_SCOPE_VERSION;
  return {
    resourceSpans: [
      {
        resource: {
          attributes: [{ key: "service.name", value: { stringValue: serviceName } }]
        },
        scopeSpans: [
          {
            scope: { name: scopeName, version: scopeVersion },
            spans: [...spans]
          }
        ]
      }
    ]
  };
}

// src/capture/harnesses/factory-plugin/entry.ts
var FACTORY_SERVICE_NAME = "kyberdash-factory-plugin";
var FACTORY_SCOPE_NAME = "kyberdash.factory-plugin";
var TAIL_CAP_BYTES = 64 * 1024;
var DEFAULT_REQUEST_TIMEOUT_MS = 2e3;
var BODY_DISPOSE_TIMEOUT_MS = 250;
var MAX_STDIN_BYTES = 1024 * 1024;
var STDIN_READ_TIMEOUT_MS = 5e3;
async function runHook(options = {}) {
  const stateDir = options.stateDir ?? defaultStateDir();
  try {
    await captureOnce(options, stateDir);
  } catch (error) {
    reportDiagnostic(stateDir, options.stderr, "hook", error);
  }
  return 0;
}
function diagnosticTailPath(stateDir) {
  return join2(stateDir, "capture", "factory", "diagnostics.log");
}
function appendDiagnosticTail(tailPath, text) {
  const combined = Buffer.from(`${readTextIfPresent(tailPath)}${text}`, "utf8");
  const kept = combined.length <= TAIL_CAP_BYTES ? combined : combined.subarray(combined.length - TAIL_CAP_BYTES);
  writeFileAtomic(tailPath, kept.toString("utf8"));
}
async function captureOnce(options, stateDir) {
  const readStdin = options.readStdin ?? readProcessStdin;
  const raw = await readStdin();
  const payload = parsePayload(raw);
  if (payload === void 0) {
    reportDiagnostic(stateDir, options.stderr, "payload", new Error("the hook payload is not a JSON object"));
    return;
  }
  const consentPath = options.consentPath ?? join2(stateDir, FACTORY_CONSENT_FILE_NAME);
  const contentAllowed = resolveContentConsent(options.env ?? process.env, consentPath);
  const spans = mapHookEvent(payload, { contentAllowed });
  await drainSpool(options, stateDir);
  if (spans.length === 0) return;
  const delivered = await deliver(options, stateDir, spans);
  if (!delivered) {
    for (const span2 of spans) appendSpoolEvent(stateDir, span2);
  }
}
async function drainSpool(options, stateDir) {
  const parked = readSpoolEvents(stateDir);
  if (parked.length === 0) return;
  const delivered = await deliver(options, stateDir, parked);
  if (delivered) clearSpool(stateDir);
}
async function deliver(options, stateDir, spans) {
  const endpoint = options.endpoint ?? resolveOtlpEndpoint(options.env ?? process.env);
  if (endpoint === null) {
    reportDiagnostic(stateDir, options.stderr, "deliver", new Error("KYBER_OTLP_PORT is not a loopback TCP port"));
    return false;
  }
  const fetchFn = options.fetchFn ?? ((url, init) => fetch(url, init));
  const requestTimeoutMs = Math.max(1, Math.floor(options.requestTimeoutMs ?? DEFAULT_REQUEST_TIMEOUT_MS));
  const body = JSON.stringify(
    buildOtlpTracesBody(spans.map((span2) => toWireSpan(span2)), {
      serviceName: FACTORY_SERVICE_NAME,
      scopeName: FACTORY_SCOPE_NAME
    })
  );
  const controller = new AbortController();
  const timer = setTimeout(() => {
    controller.abort(new Error(`the OTLP delivery timed out after ${requestTimeoutMs}ms`));
  }, requestTimeoutMs);
  try {
    const pending = fetchFn(endpoint, {
      method: "POST",
      headers: { "content-type": "application/json" },
      body,
      signal: controller.signal
    });
    const aborted = new Promise((_, reject) => {
      if (controller.signal.aborted) {
        reject(controller.signal.reason ?? new Error("the OTLP delivery was aborted"));
      } else {
        controller.signal.addEventListener(
          "abort",
          () => reject(controller.signal.reason ?? new Error("the OTLP delivery was aborted")),
          { once: true }
        );
      }
    });
    void aborted.catch(() => void 0);
    const response = await Promise.race([pending, aborted]);
    if (!response.ok) throw new OtlpDeliveryError(response.status, response.statusText);
    disposeBody(response);
    return true;
  } catch (error) {
    reportDiagnostic(stateDir, options.stderr, "deliver", error);
    return false;
  } finally {
    clearTimeout(timer);
  }
}
function disposeBody(response) {
  try {
    const cancelled = response.body?.cancel();
    if (cancelled !== void 0) {
      void Promise.race([
        cancelled.catch(() => void 0),
        new Promise((resolve) => setTimeout(resolve, BODY_DISPOSE_TIMEOUT_MS))
      ]);
    }
  } catch {
  }
}
function nanos(ms) {
  return (BigInt(Math.trunc(ms)) * 1000000n).toString();
}
function toWireSpan(event) {
  const span2 = typeof event === "object" && event !== null ? event : {};
  const at = nanos(Date.now());
  return {
    traceId: typeof span2.traceId === "string" ? span2.traceId : "",
    spanId: typeof span2.spanId === "string" ? span2.spanId : "",
    name: typeof span2.name === "string" ? span2.name : "",
    kind: "SPAN_KIND_INTERNAL",
    startTimeUnixNano: at,
    endTimeUnixNano: at,
    attributes: Array.isArray(span2.attributes) ? span2.attributes : []
  };
}
function parsePayload(raw) {
  let parsed;
  try {
    parsed = JSON.parse(raw);
  } catch {
    return void 0;
  }
  if (typeof parsed !== "object" || parsed === null || Array.isArray(parsed)) return void 0;
  return parsed;
}
async function readProcessStdin() {
  const chunks = [];
  let bytes = 0;
  const read = (async () => {
    for await (const chunk of process.stdin) {
      const buffer = Buffer.from(chunk);
      bytes += buffer.length;
      if (bytes > MAX_STDIN_BYTES) {
        process.stdin.destroy();
        throw new Error(`the hook payload is over the ${MAX_STDIN_BYTES} byte bound`);
      }
      chunks.push(buffer);
    }
    return Buffer.concat(chunks).toString("utf8");
  })();
  let timer;
  const expiry = new Promise((_, reject) => {
    timer = setTimeout(() => {
      process.stdin.destroy();
      reject(new Error(`the hook payload was not read within ${STDIN_READ_TIMEOUT_MS} ms`));
    }, STDIN_READ_TIMEOUT_MS);
  });
  try {
    return await Promise.race([read, expiry]);
  } finally {
    if (timer !== void 0) clearTimeout(timer);
  }
}
function defaultStateDir() {
  return join2(homedir(), ".kyberdash");
}
function readTextIfPresent(path) {
  try {
    return readFileSync2(path, "utf8");
  } catch {
    return "";
  }
}
function reportDiagnostic(stateDir, stderr, where, error) {
  const text = `${(/* @__PURE__ */ new Date()).toISOString()} ${where}: ${messageOf(error)}
`;
  try {
    appendDiagnosticTail(diagnosticTailPath(stateDir), text);
  } catch {
  }
  try {
    stderr?.(text);
  } catch {
  }
}
function messageOf(error) {
  return error instanceof Error ? error.message : String(error);
}

// src/capture/harnesses/factory-plugin/factory-plugin-bundle-entry.ts
export { runHook };
if (process.argv[1] && resolvePath(process.argv[1]) === fileURLToPath(import.meta.url)) {
  await runHook();
}

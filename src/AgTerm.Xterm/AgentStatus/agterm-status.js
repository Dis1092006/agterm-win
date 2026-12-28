// agterm-win-opencode-status-plugin
//
// OpenCode 1.x plugin installed by agterm-win's Install Agent Status Hooks… command. It reports the agent
// status through the installed status script and does nothing outside agterm-win.
//
// The plugin function must stay the only export: OpenCode treats every export as a plugin and throws on
// one that is not a function.

import { spawn, spawnSync } from "node:child_process";
import { homedir } from "node:os";
import { join } from "node:path";

const ACTIVE = ["active", "--blink"];
const BLOCKED = ["blocked"];
const COMPLETED = ["completed", "--auto-reset"];

// Esc ends a turn with one of these errors. It is not a failure, so the idle that follows reports completed.
const ABORT_ERROR_NAMES = new Set(["MessageAbortedError", "AbortError"]);

// With auto-compaction the turn goes on and the next event is busy. Without it the turn is over and the next
// event is idle. So this error is decided on the event after it.
const OVERFLOW_ERROR_NAME = "ContextOverflowError";

// By full path: a bare name can start a program of that name from the project directory or from PATH.
const systemTool = (name) => join(process.env.SystemRoot || "C:\\Windows", "System32", name);

const REPORT_TIMEOUT_MS = 10_000;
const EXIT_REPORT_TIMEOUT_MS = 5_000;

function defaultWrapperPath() {
  return join(homedir(), ".config", "agterm", "agent-status", "agterm-agent-status.cmd");
}

/** Sends one report at a time, so a slow one cannot overwrite the status of a later one. Never rejects:
 * a failed report must not reach OpenCode. */
function createReportQueue(send) {
  let last = Promise.resolve();
  let unsent = null;
  return {
    enqueue(args) {
      const report = { args };
      unsent = report;
      last = last
        .then(() => send(args))
        .catch(() => {})
        .then(() => {
          if (unsent === report) unsent = null;
        });
      return last;
    },
    /** The newest report while it is not delivered yet. */
    unsent: () => unsent?.args,
  };
}

const wrapperCommand = (wrapper, args) => ["/d", "/v:on", "/c", "call", wrapper, ...args, "agterm-win"];

let running = null;

function sendReport(wrapper, args) {
  return new Promise((resolve) => {
    let timer;
    const finish = () => {
      clearTimeout(timer);
      running = null;
      resolve();
    };
    const child = spawn(systemTool("cmd.exe"), wrapperCommand(wrapper, args), {
      stdio: "ignore",
      env: process.env,
      windowsHide: true,
    });
    running = child;
    child.on("error", finish);
    child.on("close", finish);
    // Killing cmd.exe alone leaves agtermctl running, and its late report could overwrite the next one.
    timer = setTimeout(() => {
      const kill = spawn(systemTool("taskkill.exe"), ["/pid", String(child.pid), "/T", "/F"], {
        stdio: "ignore",
        windowsHide: true,
      });
      kill.on("error", finish);
      kill.on("close", finish);
    }, REPORT_TIMEOUT_MS);
  });
}

let reports = null;

/** One queue for the process: OpenCode calls the plugin once per directory, and all of them report into the
 * same pane. */
function startReports(wrapper) {
  const queue = createReportQueue((args) => sendReport(wrapper, args));
  // `opencode run` exits as soon as the turn ends, and a report that is still on its way ends with it. So the
  // last status is sent once more, and the exit waits for it. An earlier report must not land after it.
  process.on("exit", () => {
    const args = queue.unsent();
    if (!args) return;
    // Not taskkill: it can take seconds, and an agtermctl that already runs is ahead of the new one.
    running?.kill();
    spawnSync(systemTool("cmd.exe"), wrapperCommand(wrapper, args), {
      stdio: "ignore",
      env: process.env,
      windowsHide: true,
      timeout: EXIT_REPORT_TIMEOUT_MS,
    });
  });
  return queue;
}

/**
 * All sessions of one OpenCode report into the same pane, so they are tracked together:
 * - active: sessions that are busy. Completed goes out only when none is left, so a subagent that ends does
 *   not complete its parent.
 * - errored: sessions whose turn ended with an error. OpenCode sends idle right after the error; that idle,
 *   and a later idle of another session, must not replace blocked with completed.
 * - overflow: sessions with a context overflow that the next event decides.
 * - pending: prompts that wait for an answer, request id to session id.
 */
export const AgtermStatusPlugin = async () => {
  if (!process.env.AGTERM_SESSION_ID) return {};

  const wrapper = process.env.AGTERM_STATUS_WRAPPER || defaultWrapperPath();
  reports ??= startReports(wrapper);
  const active = new Set();
  const errored = new Set();
  const overflow = new Set();
  const pending = new Map();

  function onBusy(sessionID) {
    if (sessionID) {
      active.add(sessionID);
      errored.delete(sessionID);
      overflow.delete(sessionID);
    }
    return ACTIVE;
  }

  function onIdle(sessionID) {
    // An interrupted turn drops its prompts without a reply event.
    for (const [id, owner] of pending) {
      if (owner === sessionID) pending.delete(id);
    }
    if (!sessionID || !active.delete(sessionID)) return null;
    if (overflow.delete(sessionID)) {
      errored.add(sessionID);
      return BLOCKED;
    }
    if (errored.has(sessionID) || active.size > 0) return null;
    if (errored.size > 0) {
      errored.clear();
      return null;
    }
    return COMPLETED;
  }

  function onError(sessionID, name) {
    if (!sessionID || !active.has(sessionID) || ABORT_ERROR_NAMES.has(name)) return null;
    if (name === OVERFLOW_ERROR_NAME) {
      overflow.add(sessionID);
      return null;
    }
    errored.add(sessionID);
    return BLOCKED;
  }

  function statusFor(event) {
    const properties = event?.properties ?? {};
    const sessionID = typeof properties.sessionID === "string" ? properties.sessionID : "";
    switch (event?.type) {
      case "session.status": {
        const status = properties.status;
        const kind = typeof status === "string" ? status : status?.type;
        if (kind === "busy" || kind === "retry") return onBusy(sessionID);
        return kind === "idle" ? onIdle(sessionID) : null;
      }
      case "session.error":
        return onError(sessionID, properties.error?.name);
      case "permission.asked":
      case "question.asked":
        if (typeof properties.id === "string") pending.set(properties.id, sessionID);
        return BLOCKED;
      case "permission.replied":
      case "question.replied":
      case "question.rejected":
        pending.delete(properties.requestID);
        // Blocked again while another prompt waits: the key that answered this one cleared the status.
        return pending.size > 0 ? BLOCKED : ACTIVE;
      // session.idle is deprecated and repeats session.status, so it is not handled.
      default:
        return null;
    }
  }

  return {
    event: async ({ event }) => {
      const args = statusFor(event);
      if (args) await reports.enqueue(args);
    },
  };
};

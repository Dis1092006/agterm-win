using System.Text.Json;
using AgTerm.Core.Protocol;

namespace AgTerm.Xterm;

/// <summary>One request a page sent: the body as JSON text, whether the main frame sent it, and the
/// answer, which goes back once: the result as a JSON object's text, or the error.</summary>
public sealed class HtmlBridgeMessage(string body, bool mainFrame, Action<string?, string?> reply)
{
    private bool _replied;

    public string Body { get; } = body;

    public bool MainFrame { get; } = mainFrame;

    public void Reply(string? result, string? error)
    {
        if (_replied) return;
        _replied = true;
        reply(result, error);
    }
}

/// <summary>What a page's requests run through (upstream HtmlOverlayRegistry.dispatch and windowID): the
/// window the page's store belongs to, and the dispatch the control pipe uses. Pages read both when a
/// request arrives.</summary>
public sealed class HtmlBridgeContext
{
    public string? Window { get; set; }

    public Func<ControlRequest, Task<ControlResponse>>? Dispatch { get; set; }
}

/// <summary>
/// The scripts of the bridge (upstream HtmlOverlayBridge, c63e5158). The adapter turns <c>data-agterm</c>
/// tags into requests. It runs in a world of its own, so it runs with the page's JavaScript off and the
/// page cannot replace it, while the DOM it listens on is shared with the page. A <c>--js</c> page also
/// gets <c>agterm.request</c> in its own world. Upstream posts to a WebKit message handler that answers
/// with a promise; here each script posts through a dev tools binding and the app answers by running
/// agtermReply in the script's world. No timer is involved: with JavaScript off timers never run, but
/// the promise jobs the reply queues do.
/// </summary>
public static class HtmlPageBridgeScripts
{
    // the binding a world posts through, and the reply the app runs there, keyed by the request's number
    private const string Transport = """
          const post = globalThis.{BINDING};
          const pending = new Map();
          let next = 0;
          Object.defineProperty(globalThis, 'agtermReply', {value: (id, result, error) => {
            const waiting = pending.get(id);
            if (!waiting) return;
            pending.delete(id);
            if (error === null) waiting.resolve(result); else waiting.reject(new Error(error));
          }});
          const handler = {postMessage: (body) => new Promise((resolve, reject) => {
            const id = ++next;
            pending.set(id, {resolve, reject});
            post(JSON.stringify({id, body}));
          })};
        """;

    // submit and click listeners run in the capture phase and cancel the default before anything awaits, so a
    // tagged form never navigates. A button inside a tagged form belongs to the form's submit; a tagged button
    // elsewhere must be type="button", or it would submit an untagged form it sits in as well. A key is refused
    // when it would take two values, because keeping either one silently drops the other.
    public static readonly string Adapter = """
        (() => {
          if (window !== window.top) return;
        """ + "\n" + Transport.Replace("{BINDING}", HtmlProtocolBridge.AdapterBinding) + "\n" + """
          const show = (el, text) => {
            const selector = el.getAttribute('data-agterm-into');
            const into = selector ? document.querySelector(selector) : null;
            if (into) into.textContent = text;
          };
          const shown = (result) => {
            if (result && typeof result.text === 'string') return result.text;
            return JSON.stringify(result ?? {});
          };
          const formArgs = (form, args, submitter) => {
            const seen = new Set();
            for (const control of form.elements) {
              const name = control.name;
              if (!name || control.matches(':disabled')) continue;
              const type = (control.type || '').toLowerCase();
              if (['submit', 'button', 'reset', 'image'].includes(type) && control !== submitter) continue;
              if (type === 'file') throw new Error(`file inputs are not supported: ${name}`);
              if (type === 'radio' && !control.checked) continue;
              let value;
              if (type === 'checkbox') {
                value = control.checked;
              } else if (type === 'number') {
                if (control.value === '') continue;
                value = control.valueAsNumber;
                if (!Number.isFinite(value)) throw new Error(`not a number: ${name}`);
              } else if (control instanceof HTMLSelectElement && control.multiple) {
                const picked = Array.from(control.selectedOptions);
                if (picked.length > 1) throw new Error(`more than one value for ${name}`);
                if (picked.length === 0) continue;
                value = picked[0].value;
              } else {
                value = control.value;
              }
              if (seen.has(name)) throw new Error(`more than one value for ${name}`);
              seen.add(name);
              args[name] = value;
            }
            return args;
          };
          const send = (el, form, submitter) => {
            const body = {cmd: el.getAttribute('data-agterm')};
            const target = el.getAttribute('data-agterm-target');
            if (target !== null) body.target = target;
            try {
              const base = el.getAttribute('data-agterm-args');
              let args = base === null ? undefined : JSON.parse(base);
              if (form) args = formArgs(form, args ?? {}, submitter);
              if (args !== undefined) body.args = args;
            } catch (error) {
              show(el, error.message);
              return;
            }
            handler.postMessage(body).then((result) => show(el, shown(result)), (error) => show(el, error.message));
          };
          document.addEventListener('submit', (event) => {
            const form = event.target;
            if (!(form instanceof HTMLFormElement) || !form.hasAttribute('data-agterm')) return;
            event.preventDefault();
            send(form, form, event.submitter);
          }, true);
          document.addEventListener('click', (event) => {
            const el = event.target instanceof Element ? event.target.closest('[data-agterm]') : null;
            if (!el || el instanceof HTMLFormElement || el.closest('form[data-agterm]')) return;
            if (el instanceof HTMLButtonElement && el.type !== 'button') return;
            event.preventDefault();
            send(el, null, null);
          }, true);
        })();
        """;

    // the page's own entry point; the second argument is the request envelope, not the arguments themselves
    public static readonly string Helper = """
        (() => {
          if (window !== window.top) return;
        """ + "\n" + Transport.Replace("{BINDING}", HtmlProtocolBridge.HelperBinding) + "\n" + """
          const request = (cmd, {target, args} = {}) => {
            const body = {cmd};
            if (target !== undefined) body.target = target;
            if (args !== undefined) body.args = args;
            return handler.postMessage(body);
          };
          Object.defineProperty(window, 'agterm', {value: Object.freeze({request}), enumerable: false});
        })();
        """;
}

/// <summary>
/// The bridge over the dev tools protocol, shared by both web view adapters. The adapter runs in an
/// isolated world, which runs whether or not page scripts are on, and posts through a binding only that
/// world has; the helper runs in the page's world and posts through a second binding. A request names the
/// context it came from, which gives its frame: anything outside the main frame is marked so the page can
/// refuse it. All members run on the web view's UI thread.
/// </summary>
public sealed class HtmlProtocolBridge
{
    public const string World = "agterm-bridge";
    public const string AdapterBinding = "agtermPost";
    public const string HelperBinding = "agtermPage";

    private readonly Func<string, string, Task<string>> _call;
    private readonly List<IDisposable> _subscriptions = [];
    private readonly Dictionary<int, (string? Frame, string? Name, bool IsDefault)> _contexts = [];
    private string? _mainFrame;
    private bool _closed;

    /// <param name="call">Calls a protocol method with its parameters as JSON and returns its result as JSON.</param>
    /// <param name="subscribe">
    /// Calls the handler with the parameters of every later event of the name, until the returned subscription
    /// is disposed. The subscription must hold the web view's event receiver: a receiver nobody holds is
    /// collected while its event is still hooked, and the next event then runs into freed memory.
    /// </param>
    public HtmlProtocolBridge(Func<string, string, Task<string>> call, Func<string, Action<string>, IDisposable> subscribe)
    {
        _call = call;
        _subscriptions.Add(subscribe("Runtime.executionContextCreated", OnContextCreated));
        _subscriptions.Add(subscribe("Runtime.executionContextDestroyed", OnContextDestroyed));
        _subscriptions.Add(subscribe("Runtime.executionContextsCleared", _ => _contexts.Clear()));
        _subscriptions.Add(subscribe("Page.frameNavigated", OnFrameNavigated));
        _subscriptions.Add(subscribe("Runtime.bindingCalled", OnBindingCalled));
    }

    public event Action<HtmlBridgeMessage>? Requested;

    /// <summary>Unhooks every event and drops later replies. Call it before the web view closes.</summary>
    public void Close()
    {
        if (_closed) return;
        _closed = true;
        foreach (var subscription in _subscriptions) subscription.Dispose();
        _subscriptions.Clear();
        _contexts.Clear();
    }

    /// <summary>Installs the adapter and, when given, the helper for every later document.</summary>
    public async Task StartAsync(string adapter, string? helper)
    {
        await _call("Runtime.enable", "{}");
        await _call("Page.enable", "{}");
        using (var tree = JsonDocument.Parse(await _call("Page.getFrameTree", "{}")))
            _mainFrame ??= tree.RootElement.GetProperty("frameTree").GetProperty("frame").GetProperty("id").GetString();
        await _call("Runtime.addBinding", JsonSerializer.Serialize(new { name = AdapterBinding, executionContextName = World }));
        await _call("Page.addScriptToEvaluateOnNewDocument", JsonSerializer.Serialize(new { source = adapter, worldName = World }));
        if (helper is null) return;
        await _call("Runtime.addBinding", JsonSerializer.Serialize(new { name = HelperBinding }));
        await _call("Page.addScriptToEvaluateOnNewDocument", JsonSerializer.Serialize(new { source = helper }));
    }

    private void OnContextCreated(string json)
    {
        using var document = JsonDocument.Parse(json);
        var context = document.RootElement.GetProperty("context");
        string? frame = null;
        var isDefault = false;
        if (context.TryGetProperty("auxData", out var aux))
        {
            if (aux.TryGetProperty("frameId", out var id)) frame = id.GetString();
            if (aux.TryGetProperty("isDefault", out var main)) isDefault = main.ValueKind == JsonValueKind.True;
        }
        var name = context.TryGetProperty("name", out var named) ? named.GetString() : null;
        _contexts[context.GetProperty("id").GetInt32()] = (frame, name, isDefault);
    }

    private void OnContextDestroyed(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.TryGetProperty("executionContextId", out var id)) _contexts.Remove(id.GetInt32());
    }

    private void OnFrameNavigated(string json)
    {
        using var document = JsonDocument.Parse(json);
        var frame = document.RootElement.GetProperty("frame");
        if (!frame.TryGetProperty("parentId", out _)) _mainFrame = frame.GetProperty("id").GetString();
    }

    private void OnBindingCalled(string json)
    {
        int contextId, id;
        string body;
        string? binding;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            binding = root.GetProperty("name").GetString();
            contextId = root.GetProperty("executionContextId").GetInt32();
            using var payload = JsonDocument.Parse(root.GetProperty("payload").GetString()!);
            id = payload.RootElement.GetProperty("id").GetInt32();
            body = payload.RootElement.TryGetProperty("body", out var sent) ? sent.GetRawText() : "null";
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException
                                       or FormatException or ArgumentNullException)
        {
            return;
        }
        if (!_contexts.TryGetValue(contextId, out var context)) return;
        // each binding answers only in the world its script runs in
        var expected = binding switch
        {
            AdapterBinding => context.Name == World,
            HelperBinding => context.IsDefault,
            _ => false,
        };
        if (!expected) return;
        var mainFrame = context.Frame is not null && context.Frame == _mainFrame;
        Requested?.Invoke(new HtmlBridgeMessage(body, mainFrame, (result, error) => _ = ReplyAsync(contextId, id, result, error)));
    }

    private async Task ReplyAsync(int contextId, int id, string? result, string? error)
    {
        if (_closed) return;
        var expression = $"globalThis.agtermReply({id}, {result ?? "undefined"}, {JsonSerializer.Serialize(error)})";
        try
        {
            await _call("Runtime.evaluate", JsonSerializer.Serialize(new { contextId, expression, userGesture = false }));
        }
        catch (Exception)
        {
            // the document that asked is gone, and nothing is left to answer
        }
    }
}

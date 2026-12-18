namespace AgTerm.Xterm.Tests;

// The protocol side of the HTML bridge, driven through scripted protocol calls and events.
public sealed class HtmlProtocolBridgeTests
{
    private readonly List<string> _calls = [];
    private readonly Dictionary<string, Action<string>> _handlers = [];
    private readonly List<Subscription> _subscriptions = [];

    private sealed class Subscription : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }

    private HtmlProtocolBridge Make() => new(
        (method, _) =>
        {
            _calls.Add(method);
            return Task.FromResult("{}");
        },
        (name, handler) =>
        {
            _handlers[name] = handler;
            var subscription = new Subscription();
            _subscriptions.Add(subscription);
            return subscription;
        });

    private HtmlBridgeMessage Request(HtmlProtocolBridge bridge)
    {
        HtmlBridgeMessage? received = null;
        bridge.Requested += message => received = message;
        _handlers["Page.frameNavigated"]("""{"frame":{"id":"MAIN"}}""");
        _handlers["Runtime.executionContextCreated"](
            """{"context":{"id":3,"name":"agterm-bridge","auxData":{"frameId":"MAIN","isDefault":false}}}""");
        _handlers["Runtime.bindingCalled"](
            """{"name":"agtermPost","executionContextId":3,"payload":"{\"id\":1,\"body\":{}}"}""");
        return received ?? throw new InvalidOperationException("no request");
    }

    // a web view frees an event receiver nobody holds, and its next event then reaches freed memory
    [Fact]
    public void The_bridge_holds_its_event_subscriptions_until_it_closes()
    {
        var bridge = Make();
        Assert.NotEmpty(_subscriptions);
        Assert.All(_subscriptions, subscription => Assert.False(subscription.Disposed));

        bridge.Close();

        Assert.All(_subscriptions, subscription => Assert.True(subscription.Disposed));
    }

    [Fact]
    public void A_closed_bridge_sends_no_reply()
    {
        var bridge = Make();
        var message = Request(bridge);

        bridge.Close();
        message.Reply("{}", null);

        Assert.DoesNotContain("Runtime.evaluate", _calls);
    }

    [Fact]
    public void An_open_bridge_replies_through_the_page()
    {
        var bridge = Make();

        Request(bridge).Reply("{}", null);

        Assert.Contains("Runtime.evaluate", _calls);
    }
}

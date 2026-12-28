namespace AgTerm.Xterm.Tests;

public sealed class XtermPageTextFieldFocusTests
{
    private readonly FakeScriptHost _host = new();

    private async Task<XtermPage> InitializedAsync()
    {
        var page = new XtermPage(_host);
        var init = page.InitializeAsync();
        _host.RaiseMessage("""{"type":"ready"}""");
        await init;
        return page;
    }

    [Fact]
    public async Task The_page_tells_when_its_text_field_takes_and_loses_the_focus()
    {
        var page = await InitializedAsync();
        List<bool> seen = [];
        page.TextFieldFocusChanged += () => seen.Add(page.TextFieldHasFocus);

        _host.RaiseMessage("""{"type":"textFieldFocus","focused":true}""");
        _host.RaiseMessage("""{"type":"textFieldFocus","focused":true}""");
        _host.RaiseMessage("""{"type":"textFieldFocus","focused":false}""");

        Assert.Equal([true, false], seen);
    }

    [Fact]
    public async Task A_message_without_the_focus_state_changes_nothing()
    {
        var page = await InitializedAsync();
        _host.RaiseMessage("""{"type":"textFieldFocus","focused":true}""");

        _host.RaiseMessage("""{"type":"textFieldFocus"}""");

        Assert.True(page.TextFieldHasFocus);
    }
}

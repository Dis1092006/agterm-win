using AgTerm.Xterm;

namespace AgTerm.Xterm.Tests;

public class PaneInputTests
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan BlockedWindow = TimeSpan.FromMilliseconds(300);

    private sealed class Recorder
    {
        private readonly object _lock = new();
        private readonly List<string> _entries = [];

        public void Add(string entry)
        {
            lock (_lock) _entries.Add(entry);
        }

        public string[] Snapshot()
        {
            lock (_lock) return [.. _entries];
        }
    }

    private static void Await(ManualResetEventSlim signal, string what) =>
        Assert.True(signal.Wait(Budget), $"timed out waiting for {what}");

    private static void Join(Task task, string what) =>
        Assert.True(task.Wait(Budget), $"timed out waiting for {what}");

    private static Task OnOtherThread(Action action, ManualResetEventSlim aboutToCall)
    {
        return Task.Run(() =>
        {
            aboutToCall.Set();
            action();
        });
    }

    private static PaneInput Wire(Recorder log, Func<string, bool>? writer = null)
    {
        var input = new PaneInput(text =>
        {
            log.Add($"write:{text}");
            return writer?.Invoke(text) ?? true;
        });
        input.TypedWritten += data => log.Add($"typed-event:{data}");
        input.ExternalWritten += () => log.Add("external-event");
        input.WriteFailed += () => log.Add("failed-event");
        return input;
    }

    [Fact]
    public void Typed_raises_TypedWritten_and_then_writes()
    {
        var log = new Recorder();
        var input = Wire(log);

        input.Typed("ab");

        Assert.Equal(["typed-event:ab", "write:ab"], log.Snapshot());
    }

    [Fact]
    public void Typed_raises_WriteFailed_after_the_write_when_the_pty_refuses()
    {
        var log = new Recorder();
        var input = Wire(log, _ => false);

        input.Typed("ab");

        Assert.Equal(["typed-event:ab", "write:ab", "failed-event"], log.Snapshot());
    }

    [Fact]
    public void External_raises_ExternalWritten_once_before_its_first_write()
    {
        var log = new Recorder();
        var input = Wire(log);

        input.External(write => { write("a"); write("b"); });

        Assert.Equal(["external-event", "write:a", "write:b"], log.Snapshot());
    }

    [Fact]
    public void External_raises_WriteFailed_once_and_stops_at_the_first_refused_piece()
    {
        var log = new Recorder();
        var input = Wire(log, text => text != "b");

        input.External(write => { write("a"); write("b"); write("c"); write("d"); });

        Assert.Equal(["external-event", "write:a", "write:b", "failed-event"], log.Snapshot());
    }

    [Fact]
    public void External_holds_the_gate_between_its_pieces_against_Typed_and_Sequenced_from_other_threads()
    {
        var log = new Recorder();
        var betweenPieces = new ManualResetEventSlim();
        var releaseBetween = new ManualResetEventSlim();
        var input = Wire(log);

        var external = Task.Run(() => input.External(write =>
        {
            write("a");
            betweenPieces.Set();
            Await(releaseBetween, "the release between pieces");
            write("b");
        }));
        Task typed, sequenced;
        try
        {
            Await(betweenPieces, "External to finish its first piece");
            var typedAbout = new ManualResetEventSlim();
            var sequencedAbout = new ManualResetEventSlim();
            typed = OnOtherThread(() => input.Typed("T"), typedAbout);
            sequenced = OnOtherThread(() => input.Sequenced(() => log.Add("sequenced")), sequencedAbout);
            Await(typedAbout, "the Typed thread to start");
            Await(sequencedAbout, "the Sequenced thread to start");
            Thread.Sleep(BlockedWindow);
            Assert.Equal(["external-event", "write:a"], log.Snapshot());
        }
        finally
        {
            releaseBetween.Set();
        }
        Join(external, "External");
        Join(typed, "Typed");
        Join(sequenced, "Sequenced");
        var all = log.Snapshot();
        Assert.Equal(["external-event", "write:a", "write:b"], all[..3]);
        Assert.Contains("typed-event:T", all[3..]);
        Assert.Contains("write:T", all[3..]);
        Assert.Contains("sequenced", all[3..]);
    }

    [Fact]
    public void Atomic_returns_Nothing_when_compose_gives_null_and_writes_nothing()
    {
        var log = new Recorder();
        var input = Wire(log);
        var writtenRan = false;

        var result = input.Atomic(() => null, () => writtenRan = true);

        Assert.Equal(AtomicWrite.Nothing, result);
        Assert.False(writtenRan);
        Assert.Empty(log.Snapshot());
    }

    [Fact]
    public void Atomic_writes_the_composed_text_and_runs_written_after_it()
    {
        var log = new Recorder();
        var input = Wire(log);

        var result = input.Atomic(() => "xy", () => log.Add("written"));

        Assert.Equal(AtomicWrite.Written, result);
        Assert.Equal(["write:xy", "written"], log.Snapshot());
    }

    [Fact]
    public void Atomic_keeps_the_gate_while_written_runs()
    {
        var log = new Recorder();
        var insideWritten = new ManualResetEventSlim();
        var releaseWritten = new ManualResetEventSlim();
        var input = Wire(log);

        var atomic = Task.Run(() => input.Atomic(() => "xy", () =>
        {
            log.Add("written-begin");
            insideWritten.Set();
            Await(releaseWritten, "the written release");
            log.Add("written-end");
        }));
        Task typed, sequenced;
        try
        {
            Await(insideWritten, "the written callback to start");
            var typedAbout = new ManualResetEventSlim();
            var sequencedAbout = new ManualResetEventSlim();
            typed = OnOtherThread(() => input.Typed("T"), typedAbout);
            sequenced = OnOtherThread(() => input.Sequenced(() => log.Add("sequenced")), sequencedAbout);
            Await(typedAbout, "the Typed thread to start");
            Await(sequencedAbout, "the Sequenced thread to start");
            Thread.Sleep(BlockedWindow);
            Assert.Equal(["write:xy", "written-begin"], log.Snapshot());
        }
        finally
        {
            releaseWritten.Set();
        }
        Join(atomic, "Atomic");
        Join(typed, "Typed");
        Join(sequenced, "Sequenced");
        var all = log.Snapshot();
        Assert.Equal(["write:xy", "written-begin", "written-end"], all[..3]);
        Assert.Contains("sequenced", all[3..]);
        Assert.Contains("write:T", all[3..]);
    }

    [Fact]
    public void Atomic_returns_Failed_and_raises_WriteFailed_once_without_running_written()
    {
        var log = new Recorder();
        var input = Wire(log, _ => false);
        var writtenRan = false;

        var result = input.Atomic(() => "xy", () => writtenRan = true);

        Assert.Equal(AtomicWrite.Failed, result);
        Assert.False(writtenRan);
        Assert.Equal(["write:xy", "failed-event"], log.Snapshot());
    }

    [Fact]
    public void Atomic_lets_an_exception_from_compose_through_and_writes_nothing()
    {
        var log = new Recorder();
        var input = Wire(log);

        Assert.Throws<InvalidOperationException>(() =>
            input.Atomic(() => throw new InvalidOperationException("compose")));

        Assert.Empty(log.Snapshot());
    }

    [Fact]
    public void Sequenced_actions_and_Typed_chunks_from_two_threads_never_run_inside_one_another()
    {
        var log = new Recorder();
        var insideSequenced = new ManualResetEventSlim();
        var releaseSequenced = new ManualResetEventSlim();
        var input = Wire(log);

        var sequenced = Task.Run(() => input.Sequenced(() =>
        {
            log.Add("sequenced-begin");
            insideSequenced.Set();
            Await(releaseSequenced, "the Sequenced release");
            log.Add("sequenced-end");
        }));
        Task typed;
        try
        {
            Await(insideSequenced, "the Sequenced action to start");
            var typedAbout = new ManualResetEventSlim();
            typed = OnOtherThread(() => input.Typed("T"), typedAbout);
            Await(typedAbout, "the Typed thread to start");
            Thread.Sleep(BlockedWindow);
            Assert.Equal(["sequenced-begin"], log.Snapshot());
        }
        finally
        {
            releaseSequenced.Set();
        }
        Join(sequenced, "Sequenced");
        Join(typed, "Typed");
        Assert.Equal(["sequenced-begin", "sequenced-end", "typed-event:T", "write:T"], log.Snapshot());
    }
}

using Vocabula.Core;

namespace Vocabula.Tests;

/// <summary>
/// One vocabula per user (vocabula/Core/SingleInstance.cs, TDD 4): the hand-over message, and a second start handing
/// its files to the first.  Each test uses names of its own, so a vocabula running on the machine is never touched.
/// </summary>
public sealed class SingleInstanceTests
{
    [Fact]
    public void The_message_carries_the_files()
    {
        string[] files = [@"C:\Termbases\Glossary.ttb", @"D:\Shared\Old one.sdltb"];
        Assert.Equal(files, SingleInstance.Decode(SingleInstance.Encode(files)));
        Assert.Empty(SingleInstance.Decode(SingleInstance.Encode([]))!);
        // Windows line ends are read too; anything else is not a hand-over.
        Assert.Equal(files, SingleInstance.Decode(SingleInstance.Header + "\r\n" + string.Join("\r\n", files) + "\r\n"));
        Assert.Null(SingleInstance.Decode("hello\nC:\\x.ttb"));
        Assert.Null(SingleInstance.Decode(""));
    }

    [Fact]
    public async Task A_second_start_hands_its_files_to_the_first()
    {
        var scope = "test-" + Guid.NewGuid().ToString("N");
        using var first = SingleInstance.Start([], scope);
        Assert.NotNull(first);
        IReadOnlyList<string>? received = null;
        using var got = new ManualResetEventSlim();
        first!.Listen(files => { received = files; got.Set(); });

        var sent = false;
        // From another thread, as a second start is another process: the thread holding a mutex could take it again.
        // A thread of its own, not the pool's, which could hand the work back to this very thread once it waits.
        SingleInstance? second = null;
        var other = new Thread(() => second = SingleInstance.Start([@"C:\Termbases\Glossary.ttb"], scope, beforeSend: () => sent = true));
        other.Start();
        await Task.Run(other.Join, TestContext.Current.CancellationToken);
        Assert.Null(second);
        Assert.True(sent);
        Assert.True(got.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal([@"C:\Termbases\Glossary.ttb"], received);
    }

    [Fact]
    public void A_start_after_the_first_lets_go_is_the_first()
    {
        var scope = "test-" + Guid.NewGuid().ToString("N");
        var first = SingleInstance.Start([], scope);
        Assert.NotNull(first);
        first!.Release();
        using var next = SingleInstance.Start([], scope, waitMs: 2000);
        Assert.NotNull(next);
        first.Dispose();
    }
}

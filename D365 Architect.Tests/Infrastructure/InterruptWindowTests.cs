using D365Architect.Infrastructure;
using D365Architect.Tests.TestSupport;
using Xunit;

namespace D365Architect.Tests.Infrastructure;

/// <summary>
/// <see cref="InterruptWindow"/>: open from <see cref="InterruptWindow.Open"/> until its handle is disposed, so a ribbon import can hold it open from its write to
/// the end of its publish and read-back and leave it however those end (<c>docs/ribbon-design.md</c>, "Rollback").
/// </summary>
public sealed class InterruptWindowTests
{
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void Open_IsOpenUntilTheHandleIsDisposed()
    {
        var window = new InterruptWindow();
        Expect.True(!window.IsOpen, "REQ-18: no window is open to begin with.");

        var handle = window.Open();
        Expect.True(window.IsOpen, "REQ-18: the window is open once opened.");

        handle.Dispose();
        Expect.True(!window.IsOpen, "REQ-18: disposing the handle leaves the window.");
    }

    // Windows may nest (a publish inside a larger stretch, say): the window stays open until the last handle is disposed, and disposing one handle twice closes it once.
    [Fact]
    [Trait("Requirement", "REQ-18")]
    public void Open_NestedWindows_StayOpenUntilTheLastHandleIsDisposedAndAHandleClosesOnlyOnce()
    {
        var window = new InterruptWindow();
        var outer = window.Open();
        var inner = window.Open();

        inner.Dispose();
        inner.Dispose();
        Expect.True(window.IsOpen, "REQ-18: the outer window is still open; disposing the inner handle twice closes only it.");

        outer.Dispose();
        Expect.True(!window.IsOpen, "REQ-18: the last handle disposed leaves the window.");
    }
}

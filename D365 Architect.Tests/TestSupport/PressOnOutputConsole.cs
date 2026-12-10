using Spectre.Console;
using Spectre.Console.Rendering;

namespace D365Architect.Tests.TestSupport;

/// <summary>
/// The console of a <see cref="ConsoleHarness"/>, which presses Ctrl+C once as soon as the printed output first holds a given line: a test uses it to press
/// between two steps that no fake call separates, such as just after the "Imported." line of an import and before its publish starts. Installed as
/// <see cref="AnsiConsole.Console"/> by <see cref="Install"/>; the harness puts the console it replaced back when it is disposed.
/// </summary>
internal sealed class PressOnOutputConsole : IAnsiConsole
{
    private readonly ConsoleHarness _harness;
    private readonly string _marker;
    private readonly Action _press;
    private bool _pressed;

    private PressOnOutputConsole(ConsoleHarness harness, string marker, Action press)
    {
        _harness = harness;
        _marker = marker;
        _press = press;
    }

    /// <summary>Makes <paramref name="harness"/>'s console, wrapped, the one the app prints to, calling <paramref name="press"/> once the output first contains <paramref name="marker"/>.</summary>
    public static void Install(ConsoleHarness harness, string marker, Action press) => AnsiConsole.Console = new PressOnOutputConsole(harness, marker, press);

    public Profile Profile => _harness.Console.Profile;
    public IExclusivityMode ExclusivityMode => _harness.Console.ExclusivityMode;
    public IAnsiConsoleInput Input => _harness.Console.Input;
    public RenderPipeline Pipeline => _harness.Console.Pipeline;
    public IAnsiConsoleCursor Cursor => _harness.Console.Cursor;
    public void WriteAnsi(Action<AnsiWriter> action) => _harness.Console.WriteAnsi(action);
    public void Clear(bool home) => _harness.Console.Clear(home);

    public void Write(IRenderable renderable)
    {
        _harness.Console.Write(renderable);
        if (!_pressed && _harness.Output.Contains(_marker, StringComparison.Ordinal))
        {
            _pressed = true;
            _press();
        }
    }
}

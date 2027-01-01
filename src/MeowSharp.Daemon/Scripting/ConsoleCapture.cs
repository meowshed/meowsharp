// SPDX-FileCopyrightText: 2026 MeowSharp Development Team
// SPDX-License-Identifier: Apache-2.0

using System.Text;

namespace MeowSharp.Daemon.Scripting;

/// <summary>Sends what a script writes to the console into its own answer.</summary>
internal sealed class ConsoleCapture : TextWriter
{
    private static readonly AsyncLocal<TextWriter?> Current = new();
    private static readonly TextWriter Shared = Synchronized(new ConsoleCapture());

    // An answer has the same text on every system.
    private ConsoleCapture() => NewLine = "\n";

    public override Encoding Encoding => Encoding.UTF8;

    /// <summary>Takes over the console of this process.</summary>
    public static void Install()
    {
        Console.SetOut(Shared);
        Console.SetError(Shared);
    }

    /// <summary>From here on, the current flow of execution and what it starts write to the target.</summary>
    /// <param name="target">A writer that any thread may use.</param>
    public static void Redirect(TextWriter target)
    {
        // An earlier script may have set another console, which would take the output of all sessions.
        Install();
        Current.Value = target;
    }

    public override void Write(char value) => Current.Value?.Write(value);

    public override void Write(string? value) => Current.Value?.Write(value);

    public override void Write(char[] buffer, int index, int count) => Current.Value?.Write(buffer, index, count);
}

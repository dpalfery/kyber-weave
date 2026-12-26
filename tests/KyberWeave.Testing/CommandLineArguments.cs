namespace KyberWeave.Tests;

/// <summary>Reads the arguments a test captured from a started program.</summary>
internal static class CommandLineArguments
{
    /// <summary>The argument that follows an option, or an empty string when the option is absent or last.</summary>
    /// <param name="arguments">The arguments, in order.</param>
    /// <param name="option">The option, spelled as it was passed.</param>
    /// <returns>The value.</returns>
    internal static string ValueOf(IReadOnlyList<string> arguments, string option)
    {
        for (int index = 0; index + 1 < arguments.Count; index++)
            if (arguments[index] == option)
                return arguments[index + 1];

        return string.Empty;
    }
}

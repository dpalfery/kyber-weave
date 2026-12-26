using System.Reflection;

namespace KyberWeave.Tests;

/// <summary>Reads the version an assembly was built with.</summary>
internal static class AssemblyVersionReader
{
    /// <summary>The informational version, else the assembly version, else <c>0.0.0</c>.</summary>
    internal static string Read(Assembly? assembly)
    {
        if (assembly is null)
        {
            return "0.0.0";
        }

        string? infoVersion =
            assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(infoVersion))
        {
            return infoVersion;
        }

        Version? nameVersion = assembly.GetName().Version;
        if (nameVersion is not null)
        {
            return nameVersion.ToString();
        }

        return "0.0.0";
    }
}

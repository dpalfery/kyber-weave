using System.Diagnostics;

namespace KyberWeave.Tests.Processes;

/// <summary>Asks the host whether a process is still there.</summary>
internal static class ProcessLiveness
{
    /// <summary>Whether a process exists and has not exited.</summary>
    /// <param name="processId">The process id.</param>
    /// <returns>True while it runs.</returns>
    internal static bool IsAlive(int processId)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}

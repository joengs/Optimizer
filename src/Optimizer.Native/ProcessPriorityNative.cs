using System.Diagnostics;

namespace Optimizer.Native;

public static class ProcessPriorityNative
{
    public static void KeepCurrentProcessResponsive()
    {
        try
        {
            Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.AboveNormal;
        }
        catch
        {
            // Best-effort: the optimizer should stay responsive during Game Mode.
        }
    }
}

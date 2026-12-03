using System.Runtime.InteropServices;

namespace BedroukMacroController.Services;

public sealed class TimerResolutionScope : IDisposable
{
    private const uint RequestedPeriodMs = 1;
    private bool _active;
    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod", SetLastError = true)]
    private static extern uint TimeBeginPeriod(uint uMilliseconds);
    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod", SetLastError = true)]
    private static extern uint TimeEndPeriod(uint uMilliseconds);
    public TimerResolutionScope()
    {
        try { _active = TimeBeginPeriod(RequestedPeriodMs) == 0; }
        catch (DllNotFoundException) { _active = false; }
        catch (EntryPointNotFoundException) { _active = false; }
    }
    public void Dispose()
    {
        if (!_active) return;
        _active = false;
        try { TimeEndPeriod(RequestedPeriodMs); }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }
}

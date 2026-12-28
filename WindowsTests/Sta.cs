using System.Runtime.ExceptionServices;

namespace DailyFinds;

internal static class Sta
{
    /// <summary>Runs on a thread Windows Forms accepts. No test window is ever shown.</summary>
    internal static void Run(Action test)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception error) { failure = ExceptionDispatchInfo.Capture(error); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}

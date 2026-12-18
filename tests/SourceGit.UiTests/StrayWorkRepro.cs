using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;

namespace SourceGit.UiTests
{
    // Reproduction of the intermittent PushFrame failure: work that outlives its test and touches Dispatcher.UIThread
    public class StrayWorkRepro
    {
        private static void Leak()
        {
            Task.Run(() =>
            {
                var end = System.Diagnostics.Stopwatch.StartNew();
                while (end.ElapsedMilliseconds < 300)
                {
                    Dispatcher.UIThread.Post(() => { });
                    Thread.SpinWait(200);
                }
            });
        }

        [AvaloniaFact] public async Task T1() { Leak(); await Task.Yield(); await Task.Delay(1); }
        [AvaloniaFact] public async Task T2() { Leak(); await Task.Yield(); await Task.Delay(1); }
        [AvaloniaFact] public async Task T3() { Leak(); await Task.Yield(); await Task.Delay(1); }
        [AvaloniaFact] public async Task T4() { Leak(); await Task.Yield(); await Task.Delay(1); }
        [AvaloniaFact] public async Task T5() { Leak(); await Task.Yield(); await Task.Delay(1); }
        [AvaloniaFact] public async Task T6() { Leak(); await Task.Yield(); await Task.Delay(1); }
    }
}

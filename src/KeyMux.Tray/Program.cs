namespace KeyMux.Tray;

static class Program
{
    // 二重起動を防ぐ名前付きミューテックス。トレイ常駐は 1 プロセスだけにする。
    // 複数動くと LL キーボードフックが二重に設置され、メニューキーの変換が重複して走る。
    private const string SingleInstanceMutexName = @"Local\KeyMux.Tray.SingleInstance";

    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(initiallyOwned: false, SingleInstanceMutexName, out _);

        var owned = false;
        try
        {
            owned = mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            // 前のプロセスが異常終了してミューテックスが残っていた場合。所有権は取れている。
            owned = true;
        }

        if (!owned)
            return;

        try
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new TrayContext());
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }
}

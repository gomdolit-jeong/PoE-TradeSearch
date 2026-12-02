using System.Threading;

namespace PoETradeSearch.App.Services;

/// <summary>
/// 앱을 하나만 실행되게 한다. 이미 실행 중이면 기존 프로그램에 종료를 요청하고, 끝나면 새로 켠 쪽이
/// 이어서 실행된다(새 버전 exe를 받아 켰을 때도 최신 쪽이 남는다).
/// 기존 프로그램이 요청을 듣지 못하는 이전 버전이면 정해진 시간 안에 끝나지 않으므로 false를 돌려준다.
/// </summary>
public static class SingleInstance
{
    private const string MutexName = @"Local\PoETradeSearch.Instance";
    private const string CloseEventName = @"Local\PoETradeSearch.CloseRequest";

    private static Mutex? _mutex;
    private static bool _owned;
    private static EventWaitHandle? _closeEvent;
    private static RegisteredWaitHandle? _closeWait;

    /// <summary>
    /// 실행 권한을 얻는다. 다른 프로그램이 쥐고 있으면 종료를 요청하고 <paramref name="wait"/>만큼 기다린다.
    /// UI 스레드에서 불러야 한다(뮤텍스는 얻은 스레드가 풀어야 한다).
    /// </summary>
    public static bool Acquire(TimeSpan wait)
    {
        _mutex = new Mutex(false, MutexName);
        _closeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, CloseEventName);
        if (TryTake(TimeSpan.Zero))
            return true;

        Log.Info("이미 실행 중인 프로그램에 종료를 요청합니다");
        _closeEvent.Set();
        return TryTake(wait);
    }

    private static bool TryTake(TimeSpan wait)
    {
        try
        {
            _owned = _mutex!.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            // 기존 프로그램이 풀지 않고 끝났다(강제 종료 등). 그래도 이제 이쪽 것이다.
            _owned = true;
        }
        return _owned;
    }

    /// <summary>
    /// 다른 실행이 종료를 요청하면 <paramref name="onCloseRequested"/>를 부른다(스레드 풀에서).
    /// 이전 버전이 남긴 요청 신호가 있을 수 있어 먼저 지운다.
    /// </summary>
    public static void ListenForCloseRequest(Action onCloseRequested)
    {
        if (_closeEvent is null)
            return;
        _closeEvent.Reset();
        _closeWait = ThreadPool.RegisterWaitForSingleObject(
            _closeEvent, (_, _) => onCloseRequested(), null, Timeout.Infinite, executeOnlyOnce: true);
    }

    /// <summary>앱이 끝날 때 UI 스레드에서 부른다.</summary>
    public static void Release()
    {
        _closeWait?.Unregister(null);
        if (_owned)
        {
            try
            {
                _mutex?.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // 다른 스레드에서 끝나는 중이면 풀 수 없다. 프로세스가 끝나면 OS가 정리한다.
            }
            _owned = false;
        }
        _mutex?.Dispose();
        _closeEvent?.Dispose();
    }
}

using System.Windows;
using PoETradeSearch.App.Services;

namespace PoETradeSearch.App;

public partial class App : Application
{
    /// <summary>업데이트 프로그램이 다시 시작시킨 실행인지(새 버전이 처음 실행됨).</summary>
    public static bool JustUpdated { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        // 앱을 죽게 할 예외는 먼저 로그에 남겨서 다른 PC에서도 원인을 볼 수 있게 한다.
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("처리되지 않은 오류 (UI)", args.Exception);
            MessageBox.Show("오류가 발생했습니다.\n\n" + args.Exception.Message,
                            "PoE Trade Search", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.Error("처리되지 않은 오류", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("처리되지 않은 비동기 오류", args.Exception);
            args.SetObserved();
        };

        // 업데이트 직후: 이전 exe가 끝나기를 기다렸다가 지운다.
        JustUpdated = Updater.FinishPendingUpdate(e.Args);

        base.OnStartup(e);
    }
}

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

        // 하나만 실행한다: 이미 켜져 있으면 기존 프로그램을 끄고 이쪽이 이어서 실행된다.
        // 개발용 스냅샷(--snapshot)은 쓰고 있는 프로그램을 끄지 않도록 빼 둔다.
        if (!e.Args.Contains("--snapshot") && !SingleInstance.Acquire(TimeSpan.FromSeconds(15)))
        {
            MessageBox.Show("PoE Trade Search가 이미 실행 중인데 종료하지 못했습니다.\n\n" +
                            "트레이 아이콘이나 작업 관리자에서 기존 프로그램을 끈 뒤 다시 실행해 주세요.",
                            "PoE Trade Search", MessageBoxButton.OK, MessageBoxImage.Information);
            Environment.Exit(0);
            return;
        }
        SingleInstance.ListenForCloseRequest(() =>
            Dispatcher.BeginInvoke(() => (MainWindow ?? Windows.OfType<Window>().FirstOrDefault())?.Close()));

        // 업데이트 직후: 이전 exe가 끝나기를 기다렸다가 지운다. 기존 프로그램이 위에서 끝났으므로
        // 그 프로그램이 쥐고 있던 .old 파일도 여기서 지워진다.
        JustUpdated = Updater.FinishPendingUpdate(e.Args);

        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SingleInstance.Release();
        base.OnExit(e);
    }
}

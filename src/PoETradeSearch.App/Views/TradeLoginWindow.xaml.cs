using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using PoETradeSearch.App.Services;
using PoETradeSearch.Core.Parsing;

namespace PoETradeSearch.App.Views;

/// <summary>
/// 내장 브라우저(WebView2)로 카카오·글로벌 거래소에 로그인해 POESESSID 쿠키를 받아온다.
/// /my-account로 이동하면 비로그인 시 로그인 페이지로 넘어가고, 로그인 후 다시 /my-account로 돌아오므로
/// 그 시점의 POESESSID를 읽어 자동으로 창을 닫는다.
/// </summary>
public partial class TradeLoginWindow : Window
{
    private readonly ClientLanguage _language;
    private readonly string _baseUrl;
    private readonly string _expectedHost;
    private bool _done;

    public TradeLoginWindow(ClientLanguage language)
    {
        InitializeComponent();
        _language = language;
        if (language == ClientLanguage.Korean)
        {
            _baseUrl = "https://poe.kakaogames.com";
            _expectedHost = "poe.kakaogames.com";
            Title = "카카오 거래소 로그인";
            TitleLabel.Text = "카카오 거래소 로그인 (PoE1 · PoE2 공통)";
        }
        else
        {
            _baseUrl = "https://www.pathofexile.com";
            _expectedHost = "www.pathofexile.com";
            Title = "글로벌 거래소 로그인";
            TitleLabel.Text = "글로벌 거래소 로그인 (PoE1 · PoE2 공통)";
        }

        Loaded += OnLoaded;
    }

    /// <summary>로그인 완료 후 추출한 POESESSID. 취소했으면 null.</summary>
    public string? SessionId { get; private set; }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var userDataDir = Path.Combine(TradeDataCache.CacheDirectory, "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataDir);
            await WebView.EnsureCoreWebView2Async(env);

            // 만료된 기존 세션 쿠키가 남아 있으면 지워서 새로 로그인하게 한다.
            var existing = await WebView.CoreWebView2.CookieManager.GetCookiesAsync(_baseUrl);
            foreach (var c in existing)
                if (c.Name.Equals("POESESSID", StringComparison.OrdinalIgnoreCase))
                    WebView.CoreWebView2.CookieManager.DeleteCookie(c);

            WebView.CoreWebView2.NavigationCompleted += CoreWebView2_NavigationCompleted;
            CompleteButton.IsEnabled = true;
            WebView.Source = new Uri(_baseUrl + "/my-account");
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show("Microsoft Edge WebView2 런타임이 설치되어 있지 않아 로그인 창을 열 수 없습니다.",
                            Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            DialogResult = false;
            Close();
        }
        catch (Exception ex)
        {
            Log.Error("로그인 창 초기화 실패", ex);
            MessageBox.Show("로그인 창을 열지 못했습니다.\n\n" + ex.Message,
                            Title, MessageBoxButton.OK, MessageBoxImage.Error);
            DialogResult = false;
            Close();
        }
    }

    private async void CoreWebView2_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (_done || !e.IsSuccess || WebView.Source is not { } uri)
            return;

        // 로그인 후 /my-account로 돌아오면 인증이 끝난 상태다.
        bool onTargetHost = uri.Host.Equals(_expectedHost, StringComparison.OrdinalIgnoreCase)
            || (_language == ClientLanguage.English && uri.Host.Equals("pathofexile.com", StringComparison.OrdinalIgnoreCase));
        if (onTargetHost && uri.AbsolutePath.StartsWith("/my-account", StringComparison.OrdinalIgnoreCase))
            await TryCaptureAndCloseAsync(showNotFoundMessage: false);
    }

    private async void CompleteButton_Click(object sender, RoutedEventArgs e) =>
        await TryCaptureAndCloseAsync(showNotFoundMessage: true);

    private async Task TryCaptureAndCloseAsync(bool showNotFoundMessage)
    {
        if (_done || WebView.CoreWebView2 is null)
            return;
        try
        {
            var cookies = await WebView.CoreWebView2.CookieManager.GetCookiesAsync(_baseUrl);
            var session = cookies.FirstOrDefault(c => c.Name.Equals("POESESSID", StringComparison.OrdinalIgnoreCase));
            if (session is { Value.Length: > 0 })
            {
                _done = true;
                SessionId = session.Value;
                DialogResult = true;
                Close();
                return;
            }
            if (showNotFoundMessage)
                HintLabel.Text = "아직 로그인 쿠키(POESESSID)를 찾지 못했습니다. 거래소 로그인을 완료한 뒤 다시 눌러 주세요.";
        }
        catch (Exception ex)
        {
            Log.Warn("로그인 쿠키 읽기 실패: " + ex.Message);
            if (showNotFoundMessage)
                HintLabel.Text = "쿠키를 읽지 못했습니다: " + ex.Message;
        }
    }
}

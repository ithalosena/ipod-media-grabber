using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using IpodMediaGrabber.Infrastructure;

namespace IpodMediaGrabber.Views;

/// <summary>
/// External-browser login: the user signs in on Amazon's own page (where any OTP/2FA/captcha is handled) and pastes
/// back the final redirect URL, which carries the OAuth authorization code AudibleApi exchanges for device tokens.
/// </summary>
public partial class LoginWindow : Window
{
    private readonly string _loginUrl = "";

    public LoginWindow() => InitializeComponent(); // designer

    public LoginWindow(string loginUrl) : this()
    {
        _loginUrl = loginUrl;
        LoginUrlBox.Text = loginUrl;

        OpenButton.Click += (_, _) => PlatformHelper.Open(_loginUrl);
        CopyButton.Click += async (_, _) =>
        {
            if (Clipboard is { } cb)
                await cb.SetTextAsync(_loginUrl);
        };
        CancelButton.Click += (_, _) => Close(null);
        OkButton.Click += OnOk;
    }

    private void OnOk(object? sender, RoutedEventArgs e)
    {
        var text = ResponseBox.Text?.Trim() ?? "";
        string? error = null;
        if (text.Length == 0)
            error = "Cole a URL final do navegador.";
        else if (!Uri.TryCreate(text, UriKind.Absolute, out _))
            error = "Isso não parece uma URL completa. Copie todo o conteúdo da barra de endereço.";
        else if (!text.Contains("openid.oa2.authorization_code=", StringComparison.Ordinal))
            error = "A URL não contém o código de autorização (openid.oa2.authorization_code). Termine o login até o fim e copie a URL da página final (/ap/maplanding).";

        if (error is not null)
        {
            ErrorText.Text = error;
            ErrorText.IsVisible = true;
            return;
        }
        Close(text);
    }
}

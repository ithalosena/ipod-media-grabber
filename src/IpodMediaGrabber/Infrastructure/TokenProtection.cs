using AudibleApi.Authorization;
using Dinah.Core.Security;

namespace IpodMediaGrabber.Infrastructure;

/// <summary>
/// Configures AudibleApi to encrypt identity secrets (access/refresh/ADP tokens, private key, cookies) at rest.
/// The AES-GCM master key is kept in the OS secret store — Windows DPAPI (bound to the user), macOS Keychain,
/// or Linux libsecret — so the <c>audible-identity.json</c> file is useless if copied to another machine/user.
/// If no OS store is available (e.g. headless Linux without a keyring), it fails open to plaintext with a warning
/// rather than breaking login.
/// </summary>
public static class TokenProtection
{
    public static void Configure()
    {
        try
        {
            var store = OsSecretStore.Create(AppPaths.AppName);
            if (store.IsAvailable)
            {
                IdentityTokenStorage.Configure(
                    TokenStorageMethod.Encrypted,
                    new AesGcmSecretProtector(store, AesGcmSecretProtector.DefaultMasterKeyName));
                AppLog.Write($"Tokens da Audible: cifrados em repouso ({store.Name}).");
                return;
            }

            IdentityTokenStorage.Configure(TokenStorageMethod.Plaintext, protector: null);
            AppLog.Write($"[AVISO] Cofre de segredos do sistema indisponível ({store.UnavailableReason}); " +
                         "os tokens da Audible ficarão em texto puro no arquivo de dados. Mantenha a pasta do app protegida.");
        }
        catch (Exception ex)
        {
            // Never let token-storage setup prevent the app from starting.
            IdentityTokenStorage.Configure(TokenStorageMethod.Plaintext, protector: null);
            AppLog.Write($"[AVISO] Não foi possível ativar a cifragem de tokens ({ex.Message}); usando texto puro.");
            AppLog.WriteFile(ex.ToString());
        }
    }
}
